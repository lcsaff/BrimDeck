using System.IO;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;

namespace BrimDeck.Notices;

internal sealed class NoticeArchive : INoticeArchive, IDisposable
{
    private readonly NoticesEnvironment environment;
    private readonly NoticeHub Hub;
    private readonly DispatcherTimer _saveTimer;
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2), MinorSaveDelay = TimeSpan.FromSeconds(12);
    private Task _deleting = Task.CompletedTask;
    private DeckSettings Settings => environment.Settings();
    private bool _enabled => !_disposed && Settings.NoticesEnabled;
    public string IconFolder { get; private set; } = "";
    public NoticeHistoryState HistoryState { get; private set; }
    public Func<string?,string?>? AgentIcon { get; set; }
    public event Action? Changed;
    private volatile NoticeHistory? _history;
    // Whether notices are kept on disk, for a save finishing on a worker thread (see NoticeHistory.Save).
    private volatile bool _keepHistory;
    // _historyLoaded (HistoryLoaded): the folder's file has been read into the list (or there was none); only then is the list
    // written over it (core-M4).
    private bool _historyLoaded, _loadingHistory, _saving, _savePending, _disposed;
    // What NoticeStorage.Prepare made of the folder; null until it has been checked, which happens in the background with the
    // first reading after the folder changed, not on every settings change (C-M2).
    private NoticeStorage.FolderTrust? _folderTrust;
    private sealed record ArchiveRead(NoticeStorage.FolderTrust Trust, NoticeHistoryState State, List<Notice> Notices,
        List<NoticeKnownApp> Apps, List<AgentSession> Agents, bool Closable);
    private Task<ArchiveRead>? _pendingRead;
    private bool _changedBeforeRead;
    // The folder the notices moved away from; its file goes once the list has been written in the new one.
    private NoticeHistory? _retired;
    // A folder whose file, never read, moves into the new folder once that one has been checked (NoticeHistoryStep.MoveOld).
    private string? _moveFrom;

    public NoticeArchive(NoticesEnvironment environment, NoticeHub hub)
    {
        this.environment = environment;
        Hub = hub;
        Hub.TrackRemovals = true;
        Hub.Persist += QueueSave;
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, environment.Dispatcher);
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); _ = SaveAsync(); };
    }
    public void Apply()
    {
        if (_disposed) return;
        UseHistoryFolder(Settings);
        if (_enabled) LoadHistory();
    }
    public void Dispose()
    {
        if (_disposed) return;
        Flush(); _disposed = true;
        Hub.Persist -= QueueSave;
        _saveTimer.Stop();
        Changed = null; AgentsLoaded = null; AgentHistory = null; AgentIcon = null;
    }

    // Follows the settings: where the notices are kept and whether (see NoticeHistoryPlan for what that does with the file).
    private void UseHistoryFolder(DeckSettings settings)
    {
        string folder = Path.Combine(environment.DataDirectory, "notices");
        bool keep = settings.NoticeHistory, kept = _keepHistory;
        // A folder not checked yet (notices were not kept) is left as it was before: only BrimDeck's own file names go, and
        // never through a link (NoticeHistory.Delete). A refused one is left alone.
        bool oldTrusted = _folderTrust is null or NoticeStorage.FolderTrust.Trusted;
        _keepHistory = keep;
        var old = _history;
        bool? loaded = _historyLoaded ? true : !_loadingHistory && HistoryState == NoticeHistoryState.Empty ? false : null;
        var steps = NoticeHistoryPlan.For(old?.DirectoryPath, folder, kept, keep, loaded);
        if (old is null || !NoticeHistoryPlan.SameFolder(old.DirectoryPath, folder))
        {
            _history = new NoticeHistory(folder, new NoticeProtection());
            SetLoaded(false); HistoryState = NoticeHistoryState.Empty;
            _folderTrust = null; _moveFrom = null;
        }
        // Switched on again: the folder is checked and its file read (the file was removed while off, so the list in memory
        // is written there next) before anything is saved, as at start-up.
        else if (keep && !kept && _folderTrust is null) SetLoaded(false);
        UseIconFolder();
        foreach (var step in steps)
            switch (step)
            {
                // After a save, the old file goes once the new one is written (SaveAsync); a refused folder is left alone.
                case NoticeHistoryStep.DeleteOld when steps.Contains(NoticeHistoryStep.Save): _retired = old; break;
                case NoticeHistoryStep.DeleteOld when oldTrusted: DeleteFiles(old!); break;
                // Moved in the background, once the new folder has been checked (LoadHistoryAsync).
                case NoticeHistoryStep.MoveOld when oldTrusted: _moveFrom = old!.DirectoryPath; break;
                // After a Load, the save follows the reading (LoadHistoryAsync).
                case NoticeHistoryStep.Save when !steps.Contains(NoticeHistoryStep.Load): QueueSave(); break;
            }
        // Not kept: no copy stays behind anywhere.
        if (!keep && _retired is { } retired) { _retired = null; DeleteFiles(retired); }
    }

    // Application icons are kept beside the saved notices only while notices are kept (memory only leaves nothing on disk),
    // and only once the folder was checked and found Trusted (N1): a refused folder is neither written to nor read from, and
    // one not created yet is created by Prepare, private, never by an icon's write with the parent's rights.
    private void UseIconFolder()
        => IconFolder = _keepHistory && _folderTrust == NoticeStorage.FolderTrust.Trusted && _history is { } history ? history.DirectoryPath : "";

    private void DeleteFiles(NoticeHistory history) => Remove(() => { history.Delete(); NoticeStorage.DeleteIcons(history.DirectoryPath); });

    // Disk work that removes old files, off the UI thread (L6): a folder on a network share that does not answer must not
    // freeze it. In order, after what was queued before; on exit it is done at once, before the process ends.
    private void Remove(Action work)
    {
        if (_disposed) { work(); return; }
        _deleting = _deleting.ContinueWith(_ => { try { work(); } catch (Exception ex) { environment.Log(ex); } }, TaskScheduler.Default);
    }

    // Whether the folder's file has been read; until then the hub remembers what was deleted or cleared (C-L2).
    private void SetLoaded(bool loaded) { _historyLoaded = loaded; Hub.TrackRemovals = !loaded; }

    private void LoadHistory()
    {
        if (_historyLoaded || _loadingHistory || _history is not { } history) return;
        if (!Settings.NoticeHistory) { Remove(history.Delete); SetLoaded(true); HistoryState = NoticeHistoryState.Empty; return; }
        // A refused folder stays refused until another is chosen (or the user closes it to other accounts).
        if (_folderTrust is { } trust && trust is not (NoticeStorage.FolderTrust.Trusted or NoticeStorage.FolderTrust.Unreachable)) { HistoryState = NoticeHistoryState.Refused; return; }
        _loadingHistory = true;
        var moveFrom = _moveFrom;
        var read = _pendingRead = ReadAsync(history, moveFrom, _folderTrust != NoticeStorage.FolderTrust.Trusted);
        _ = FinishReadAsync(read, history, moveFrom);
    }

    // Read in the background (perf-9). Notices arriving meanwhile join the list, and nothing is written until the file has
    // been read: a file that cannot be reached now is read again later instead of being written over (core-M4). The folder
    // is checked (and the default one created) here too, once per folder, before anything is moved into, read from or
    // written to it (sec-M1, C-M2): a network folder that does not answer holds up the reading, not the UI.
    private async Task<ArchiveRead> ReadAsync(NoticeHistory history, string? moveFrom, bool check)
    {
        await _deleting.ConfigureAwait(false);
        return await Task.Run(() =>
        {
            var trust = check ? NoticeStorage.Prepare(history.DirectoryPath) : NoticeStorage.FolderTrust.Trusted;
            if (trust != NoticeStorage.FolderTrust.Trusted) return new ArchiveRead(trust, NoticeHistoryState.Refused, [], [], [],
                trust == NoticeStorage.FolderTrust.Shared && NoticeStorage.Closable(history.DirectoryPath));
            if (moveFrom is not null) NoticeStorage.Move(moveFrom, history.DirectoryPath);
            NoticeStorage.MoveLegacy(history.DirectoryPath);
            var state = history.Load(out var notices, out var apps, out var agents);
            return new ArchiveRead(trust, state, notices, apps, agents, false);
        }).ConfigureAwait(false);
    }

    private async Task FinishReadAsync(Task<ArchiveRead> pending, NoticeHistory history, string? moveFrom)
    {
        try { var read = await pending; CompleteRead(pending, history, moveFrom, read); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!ReferenceEquals(_pendingRead, pending)) return;
            _pendingRead = null; _loadingHistory = false;
            HistoryState = NoticeHistoryState.Unavailable; environment.Log(ex);
        }
    }

    private void CompleteRead(Task<ArchiveRead> pending, NoticeHistory history, string? moveFrom, ArchiveRead read)
    {
        if (!ReferenceEquals(_pendingRead, pending)) return;
        _pendingRead = null; _loadingHistory = false;
        if (_disposed) return;
        // The folder changed meanwhile: the new one is read instead.
        if (_history != history) { if (_enabled) LoadHistory(); return; }
        // A folder that could not be checked now is checked again with the next reading.
        _folderTrust = read.Trust == NoticeStorage.FolderTrust.Unreachable ? null : read.Trust;
        HistoryClosable = read.Closable;
        UseIconFolder();
        if (read.Trust == NoticeStorage.FolderTrust.Trusted && _moveFrom == moveFrom) _moveFrom = null;
        HistoryState = read.Trust == NoticeStorage.FolderTrust.Unreachable ? NoticeHistoryState.Unavailable : read.State;
        if (read.State is NoticeHistoryState.Loaded or NoticeHistoryState.Empty)
        {
            // What arrived while the file was read, or the list that moved here from another folder, is written now.
            bool arrived = _changedBeforeRead || Hub.Notices.Count > 0;
            _changedBeforeRead = false;
            if (read.State == NoticeHistoryState.Loaded)
            {
                // Agents' notices kept by a version that gave them no icon get the tool's now.
                foreach (var kept in read.Notices) kept.IconRef ??= AgentIcon?.Invoke(kept.ReplaceKey);
                Hub.Load(read.Notices, read.Apps, DateTimeOffset.UtcNow);
                // The coding agents' sessions kept with them come back too (AgentCenter).
                LoadedAgents = read.Agents;
                AgentsLoaded?.Invoke(read.Agents);
            }
            SetLoaded(true);
            if (arrived || _retired is not null) QueueSave();
        }
        Changed?.Invoke();
    }

    // Reads a file that could not be reached again now (the settings page), instead of at the next maintenance.
    public void RetryHistory() { if (_enabled && HistoryState is NoticeHistoryState.Unavailable or NoticeHistoryState.Denied) LoadHistory(); }

    // What made BrimDeck refuse the folder, or null while it is used (or not checked yet).
    public string? FolderError => _folderTrust is { } trust && trust != NoticeStorage.FolderTrust.Trusted ? NoticeStorage.Describe(trust, HistoryClosable) : null;
    public bool CanRestrictFolder => _folderTrust == NoticeStorage.FolderTrust.Shared && HistoryClosable;

    // Whether a Shared folder can be made the user's own from the settings page (NoticeStorage.Closable, M3).
    public bool HistoryClosable { get; private set; }

    // Closes a folder of the user's own that other accounts may write in (the settings page) and reads it again.
    public async Task CloseHistoryFolderAsync()
    {
        if (_history is not { } history || _folderTrust != NoticeStorage.FolderTrust.Shared || !HistoryClosable) return;
        await Task.Run(() => NoticeStorage.Close(history.DirectoryPath));
        if (_disposed || _history != history) return;
        _folderTrust = null; HistoryState = NoticeHistoryState.Empty;
        UseIconFolder();
        if (_enabled) LoadHistory();
        Changed?.Invoke();
    }

    // Replaces a file that could not be read (damaged, not readable by this account, or a link in a folder BrimDeck uses)
    // with the current (empty or new) list.
    public void ResetHistory()
    {
        if (_folderTrust != NoticeStorage.FolderTrust.Trusted || _loadingHistory) return;
        // Off the UI thread like other deletions (Remove); the save that follows waits for it.
        if (_history is { } history) Remove(history.Delete);
        HistoryState = NoticeHistoryState.Empty;
        SetLoaded(true);
        QueueSave();
        Changed?.Invoke();
    }

    // The coding agents' sessions are kept with the notices (AgentCenter): what to save, what was read, and a change to save.
    public Func<IReadOnlyList<AgentSession>>? AgentHistory { get; set; }
    public List<AgentSession>? LoadedAgents { get; private set; }
    public event Action<List<AgentSession>>? AgentsLoaded;
    public void AgentsChanged() => QueueSave(minor: true);

    private bool CanSave => Settings.NoticeHistory && _history is not null && _historyLoaded && !_loadingHistory && _folderTrust == NoticeStorage.FolderTrust.Trusted;

    // A sooner save replaces a later one; a minor change never puts off one already due.
    private void QueueSave(bool minor = false)
    {
        if (_disposed) return;
        if (!CanSave)
        {
            if (!_historyLoaded && Settings.NoticeHistory) _changedBeforeRead = true;
            return;
        }
        var wait = minor ? MinorSaveDelay : SaveDelay;
        if (_saveTimer.IsEnabled && _saveTimer.Interval <= wait) return;
        _saveTimer.Interval = wait;
        _saveTimer.Start();
    }

    // The list is copied here, on the UI thread; encrypting and writing happen in the background, one save at a time.
    private async Task SaveAsync()
    {
        if (_history is not { } history || !CanSave) return;
        if (_saving) { _savePending = true; return; }
        _saving = true;
        bool codes = Settings.CodesHidden;
        var notices = Hub.Notices.Select(n => NoticeCodes.ForHistory(n, codes).Copy()).ToList();
        var apps = Hub.KnownApps.ToList();
        long order = history.NextOrder();
        bool written = false;
        var agents = AgentHistory?.Invoke() ?? LoadedAgents ?? [];
        try { await _deleting; written = await Task.Run(() => history.Save(notices, apps, () => _keepHistory && _history == history, order, agents)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }
        finally { _saving = false; }
        if (written) Retire(history);
        if (_savePending) { _savePending = false; QueueSave(); }
    }

    // The list is written in its new folder: the file it moved away from goes.
    private void Retire(NoticeHistory written)
    {
        if (_retired is not { } retired || _history != written) return;
        _retired = null;
        if (!NoticeHistoryPlan.SameFolder(retired.DirectoryPath, written.DirectoryPath)) DeleteFiles(retired);
    }

    // On exit: what is not saved yet is written now, and kept on the disk itself. A background save still under way may reach
    // the file before or after this one; its list was copied earlier, so NoticeHistory.Save skips it if it comes last, and the
    // newest list is the one left on disk.
    public void Flush()
    {
        if (_changedBeforeRead && _pendingRead is { } pending && _history is { } loading)
        {
            // The read touches only disk. Finish its merge here before a quick disable or shutdown drops the in-memory changes.
            try { CompleteRead(pending, loading, _moveFrom, pending.GetAwaiter().GetResult()); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { environment.Log(ex); }
        }
        if (!_saveTimer.IsEnabled && !_savePending && !_saving) return;
        _saveTimer.Stop(); _savePending = false;
        if (_history is not { } history || !CanSave) return;
        try { if (history.Save(Hub.Notices.Select(n => NoticeCodes.ForHistory(n, Settings.CodesHidden)).ToList(), Hub.KnownApps, agents: AgentHistory?.Invoke() ?? LoadedAgents)) Retire(history); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }
    }

}
