using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Protocol;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    public IReadOnlyList<DesktopPromptAction> PresentationActions(string instanceKey)
    {
        if (!Enabled || _presented is not { } current || current.Key != instanceKey ||
            Hub.Find(current.Id) is not { } notice) return [];
        var actions = new List<DesktopPromptAction>();
        if (CanAnswer(notice))
        {
            Add(Loc.T("挂断", "Decline"), () => AnswerAsync(notice, Native.CallAnswer.Decline));
            if (CanAnswer(notice, true)) Add(Loc.T("语音接听", "Answer with voice"), () => AnswerAsync(notice, Native.CallAnswer.Voice));
            Add(Loc.T("接听", "Answer"), () => AnswerAsync(notice, Native.CallAnswer.Accept));
        }
        foreach (var action in notice.Actions.Where(action => action.Kind != NoticeActionKind.Reply || notice.Awaited || CanSendAction(notice)))
            Add(action.Label, () => notice.Actions.Contains(action) &&
                (action.Kind != NoticeActionKind.Reply || _waiting.ContainsKey(notice.Id) || CanSendAction(notice))
                ? RunAsync(notice, action) : Task.CompletedTask);
        if (NoticeCodes.Code(notice, _environment!.Settings().NoticeCodeCopy) is { } code)
            Add(Loc.T("复制验证码", "Copy verification code"), () =>
            {
                CopyCode(code.CopyText, notice);
                return Task.CompletedTask;
            });
        return actions;

        void Add(string name, Func<Task> invoke) => actions.Add(new(name, () =>
            Enabled && _presented == current && ReferenceEquals(Hub.Find(current.Id), notice) ? invoke() : Task.CompletedTask));
    }

    private static bool CanSendAction(Notice notice) => notice.Distro is not null && notice.SourcePresent &&
        notice.Capabilities.HasFlag(NoticeCapabilities.Actions);

    public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request)
    {
        if (_environment is null || _hub is null) return null;
        if (contributionId == SettingsId) return SettingsView(request);
        if (contributionId == "brimdeck.notices.compact") return CompactView(request);
        if (contributionId != "brimdeck.notices.page") return null;
        if (request.Group == "toolbar.right") return (request.RelatedView as NoticePageView)?.BuildToolbar();
        return _desktop is { } desktop ? new NoticePageView(this, desktop, request) : null;
    }

    private FrameworkElement? CompactView(DesktopViewRequest request) =>
        _desktop is null ? null : new NoticeCompactPanel(this, request);

    private FrameworkElement? NoticeMark(Notice notice, DeckSettings settings, IPanelControls controls, double size, DesktopNoticeMarkSlot slot)
    {
        if (notice.IconRef is not { Length: > 0 } || _desktop is not { } desktop) return null;
        foreach (var provider in desktop.Providers<IDesktopNoticeMarkSource>())
        {
            try
            {
                if (provider.CreateNoticeMark(notice, settings, controls, size, slot) is { } mark) return mark;
            }
            catch (Exception ex) { desktop.Log(ex); }
        }
        return null;
    }

    private readonly Dictionary<string, BitmapSource?> _noticeIcons = new(StringComparer.Ordinal);
    private event Action<string>? NoticeIconLoaded;

    private BitmapSource? ReadNoticeIcon(string? reference)
    {
        if (string.IsNullOrEmpty(reference) || _disposed) return null;
        if (_noticeIcons.TryGetValue(reference, out var retained)) return retained;
        if (_noticeIcons.Count >= 192) _noticeIcons.Remove(_noticeIcons.Keys.First());
        var image = ReadPicture(reference);
        _noticeIcons[reference] = image;
        if (image is null && reference.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase)) _ = ReadNoticeLogo(reference);
        return image;
    }

    private async Task ReadNoticeLogo(string reference)
    {
        try
        {
            byte[]? bytes = await WindowsSource.LogoAsync(reference[6..]);
            if (_disposed || bytes is not { Length: > 0 } || !_noticeIcons.ContainsKey(reference)) return;
            using var stream = new MemoryStream(bytes, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 128;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            _noticeIcons[reference] = image;
            _environment?.Dispatcher.BeginInvoke(() =>
            {
                if (!_disposed) NoticeIconLoaded?.Invoke(reference);
            });
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            if (!_disposed) _environment?.Log(ex);
        }
    }

    private static System.Windows.Media.Color NoticeAccent(Notice notice, DeckSettings settings, System.Windows.Media.Color? icon = null)
    {
        if (!ThemeColor.TryParse(settings.NoticeRule(notice.AppKey)?.AccentColor, out var color))
        {
            if (icon is { } sampled) return sampled;
            var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(notice.AppKey));
            color = ThemeColor.Parse(AppPresets.Palette[hash[0] % 9]);
        }
        return System.Windows.Media.Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    private bool CopyCode(string code, Notice notice)
    {
        if (_disposed || !NoticeCodeClipboard.Copy(code)) return false;
        Hub.MarkViewed(notice.Id);
        return true;
    }

    private async Task<bool> OpenSourceAsync(Notice notice)
    {
        if (_disposed || _environment is not { } environment) return false;
        try
        {
            bool opened;
            if (notice.AppKey == WeChatRows.AppKey)
            {
                using var protocol = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(ChatRestore.WeChatScheme);
                if (protocol?.GetValue("URL Protocol") is null) return false;
                if (environment.OpenAsShell is { } open) opened = open(ChatRestore.WeChatUri);
                else
                {
                    using var process = Process.Start(new ProcessStartInfo(ChatRestore.WeChatUri) { UseShellExecute = true, ErrorDialog = false });
                    opened = true;
                }
            }
            else if (notice.AppKey == DingTalkPopups.AppKey)
                opened = NoticeAppWindows.TryFocus(NoticeAppWindows.Hint("ali.dingtalk.release", null), new Native.AppWindowSystem(), Environment.ProcessId);
            else if (notice.Actions.FirstOrDefault(action => action.Key == "default") is { } fallback && CanSendAction(notice))
            {
                await RunAsync(notice, fallback);
                opened = true;
            }
            else
            {
                uint? id = ToastActivation.NotificationId(notice.InstanceKey, notice.AppId);
                NoticeReplay? replay = id is not null || notice.Launch is not null ? new(id, notice.Launch) : null;
                opened = await WindowsSource.LaunchAsync(notice.AppKey == FeishuBanners.AppKey ? FeishuBanners.StartMenuId : notice.AppId, replay);
            }
            if (opened && notice.AppKey == WeChatRows.AppKey && WeChatRows.ChatOf(notice) is { } chat && _wechat is { } source)
                await source.OpenAsync(chat);
            if (opened && !_disposed) Hub.MarkViewed(notice.Id);
            return opened;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or
            System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        { environment.Log(ex); return false; }
    }

    private BitmapImage? ReadPicture(string reference)
    {
        if (_environment is not { } environment) return null;
        using var stream = reference.StartsWith("file:", StringComparison.Ordinal) &&
            (environment.ReadLocalIcon ?? Native.NoticePictures.ReadLocal)(reference[5..]) is { Length: > 0 } bytes
            ? new MemoryStream(bytes, writable: false)
            : reference.StartsWith("brand:", StringComparison.Ordinal)
                ? typeof(NoticesPlugin).Assembly.GetManifestResourceStream("BrimDeck.Apps." + reference[6..] + ".png") : null;
        if (stream is null) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.DecodePixelWidth = 256; bitmap.StreamSource = stream;
            bitmap.EndInit(); bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or InvalidOperationException) { return null; }
    }

    private static string? NoticeIconPath(string? reference)
        => reference is not { Length: > 0 } ? null :
            reference.StartsWith("glyph:", StringComparison.Ordinal) && NoticeGlyphs.Kind(reference[6..]) is { } glyph ? NoticeGlyphs.PathData(glyph) :
            reference.StartsWith("agent:", StringComparison.Ordinal) ? NoticeGlyphs.PathData(NoticeGlyph.Assistant) : null;

    private FrameworkElement Questions(Notice notice, IPanelControls controls)
    {
        NoticeQuestionForm? form=null;
        form=new NoticeQuestionForm(notice,controls,answers=>
        {
            if(!_waiting.ContainsKey(notice.Id))return;
            if(form!.IsKeyboardFocusWithin)_desktop?.EndTextInput(form);
            Hub.MarkViewed(notice.Id);
            EndWait(notice.Id,NoticeWaits.Action,"answer",answers);
        });
        return form;
    }

    private async Task RunAsync(Notice notice, NoticeAction action)
    {
        try
        {
            if (action.Kind == NoticeActionKind.Copy) Clipboard.SetDataObject(action.Value ?? "", true);
            if (action.Kind == NoticeActionKind.Open)
            {
                var target = action.Value ?? "";
                if (target.StartsWith(NoticeIntake.AppTarget, StringComparison.OrdinalIgnoreCase))
                {
                    if (!await WindowsSource.LaunchAsync(target[NoticeIntake.AppTarget.Length..])) return;
                }
                else
                {
                    bool web = Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
                    if (!web && !Directory.Exists(target) && !File.Exists(target)) return;
                    ProcessStartInfo start;
                    if (!web && File.Exists(target) && NoticeIntake.Runs(target))
                    {
                        start = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
                        start.ArgumentList.Add("/select," + target);
                    }
                    else start = new(target) { UseShellExecute = true };
                    using var process = Process.Start(start);
                }
            }
            if (_disposed) return;
            if (action.Kind == NoticeActionKind.Reply && notice.Distro is { } distro &&
                notice.Capabilities.HasFlag(NoticeCapabilities.Actions) &&
                NoticeProtocol.ToAgent(NoticeTypes.Action, notice.InstanceKey, action.Key) is { } message)
            {
                Wsl.Send(distro, message);
                Hub.SourceRemoved(notice.InstanceKey);
            }
            Hub.MarkViewed(notice.Id);
            EndWait(notice.Id, NoticeWaits.Action, action.Key);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        { _environment?.Log(ex); }
    }

}
