using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private readonly Dictionary<string, CallWindowWatch> _calls = [];
    private FeishuWatch? _feishu;
    private WeChatSource? _wechat;
    private DingTalkMessages? _dingTalkMessages;
    private bool _chatRecoveryChecked;
    private Task _chatCleanup = Task.CompletedTask;

    private void ApplyChats()
    {
        var env = _environment!;
        var settings = env.Settings();
        if (!_chatRecoveryChecked)
        {
            WeChatGate.Restore(env.DataDirectory);
            _chatRecoveryChecked = true;
        }
        UpdateCalls(WeChatRows.AppKey, CallWindowWatch.WeChat);
        UpdateCalls(DingTalkPopups.AppKey, CallWindowWatch.DingTalk);
        UpdateCalls(FeishuBanners.AppKey, CallWindowWatch.Feishu);
        if (Enabled && settings.NoticeRule(FeishuBanners.AppKey) is { Enabled: true, ReadContent: true })
            _feishu ??= new FeishuWatch(env.Dispatcher, ReceiveChat);
        else { _feishu?.Dispose(); _feishu = null; }
        if (Enabled && _context is { } context &&
            settings.NoticeRule(WeChatRows.AppKey) is { Enabled: true, ReadContent: true })
            _wechat ??= new WeChatSource(env.Dispatcher, env.DataDirectory, ReceiveChat, key => _hub?.SourceRemoved(key), ChatStateChanged, TrackChatTask, context.Lifetime);
        else { _wechat?.Dispose(); _wechat = null; }
        if (Enabled && settings.NoticeRule(DingTalkPopups.AppKey) is { Enabled: true, ReadContent: true })
            _dingTalkMessages ??= new DingTalkMessages(env.Dispatcher, ReceiveChat, ChatStateChanged, TrackChatTask, _context!.Lifetime);
        else StopDingTalk();

        void UpdateCalls(string appKey, CallWindowWatch.Kind kind)
        {
            if (Enabled && settings.NoticeRule(appKey) is { Enabled: true, ReadContent: true })
            {
                if (!_calls.ContainsKey(appKey)) _calls[appKey] = new CallWindowWatch(kind,
                    input => { if (Enabled && _environment!.Settings().NoticeRule(appKey)?.Calls != false) ReceiveChat(input); },
                    key => { if (Enabled) _hub?.SourceRemoved(key); });
            }
            else if (_calls.Remove(appKey, out var watch)) watch.Dispose();
        }
    }

    private void TrackChatTask(Task work)
    {
        try { _context?.Track(work); }
        catch (ObjectDisposedException) { /* The linked activation token already cancels this work. */ }
    }

    private void StopDingTalk()
    {
        if (_dingTalkMessages is not { } source) return;
        _dingTalkMessages = null;
        source.Dispose();
        _chatCleanup = Task.WhenAll(_chatCleanup, source.Cleanup);
    }

    private event Action? ChatChanged;

    private void ChatStateChanged() => _desktop?.Dispatcher.InvokeAsync(() =>
    {
        if (Enabled) ChatChanged?.Invoke();
    });

    private void ReceiveChat(NoticeInput input)
    {
        if (Enabled) Receive(input);
    }

    public bool CanReply(Notice notice) => Enabled && _wechat is { State: WeChatState.Reading }
        && _environment?.Settings().NoticeRule(WeChatRows.AppKey) is { Enabled: true, ReadContent: true }
        && ReferenceEquals(Hub.Find(notice.Id), notice) && WeChatRows.ChatOf(notice) is not null;

    public async Task<string?> ReplyAsync(Notice notice, string text)
    {
        if (!CanReply(notice) || _wechat is not { } source || WeChatRows.ChatOf(notice) is not { } chat)
            return Loc.T("微信未运行或读不到窗口", "WeChat is not running, or its window cannot be read");
        if (string.IsNullOrWhiteSpace(text)) return Loc.T("请输入回复内容", "Enter a reply");
        var result = await source.SendAsync(chat, text);
        if (result == WeChatSend.NotOpened && Enabled)
        {
            await OpenSourceAsync(notice);
            if (CanReply(notice) && ReferenceEquals(source, _wechat)) result = await source.SendAsync(chat, text, raised: true);
        }
        if (!Enabled || !ReferenceEquals(source, _wechat)) return Loc.T("通知来源已停用", "The notice source is disabled");
        if (result != WeChatSend.Sent) return result switch
        {
            WeChatSend.NoWeChat => Loc.T("微信未运行或读不到窗口", "WeChat is not running, or its window cannot be read"),
            WeChatSend.NoList => Loc.T("微信没有停在聊天页", "WeChat is not showing its chats"),
            WeChatSend.NoChat => Loc.T("微信聊天列表里看不到这个会话", "This chat is not in view in WeChat's chat list"),
            WeChatSend.SameName => Loc.T("微信里有同名的会话，无法分辨", "WeChat has more than one chat of this name"),
            WeChatSend.NotOpened => Loc.T("未能在微信中打开这个会话", "Could not open this chat in WeChat"),
            WeChatSend.Draft => Loc.T("微信输入框里有未发送的内容", "WeChat's input box holds unsent text"),
            _ => Loc.T("未能发送，请在微信中回复", "Could not send; reply in WeChat")
        };
        foreach (var same in Hub.Notices.Where(item => WeChatRows.ChatOf(item) == chat && item.SourcePresent).ToArray())
        {
            if (_presented?.Id == same.Id) WithdrawPresentation();
            Hub.MarkViewed(same.Id);
            Hub.SourceRemoved(same.InstanceKey);
        }
        return null;
    }

    public bool CanAnswer(Notice notice, bool voice = false) => Enabled && notice.Call && notice.SourcePresent &&
        _calls.TryGetValue(notice.AppKey, out var watch) && (voice ? watch.HasVoice(notice.InstanceKey) : watch.Has(notice.InstanceKey));

    public async Task<bool> AnswerAsync(Notice notice, CallAnswer answer)
    {
        if (!CanAnswer(notice) || !_calls.TryGetValue(notice.AppKey, out var watch)) return false;
        try
        {
            if (!await watch.Press(notice.InstanceKey, answer) || !Enabled) return false;
            Hub.MarkViewed(notice.Id);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _environment?.Log(ex); return false; }
    }

    private void StopChats()
    {
        _feishu?.Dispose(); _feishu = null;
        _wechat?.Dispose(); _wechat = null;
        StopDingTalk();
        foreach (var watch in _calls.Values) watch.Dispose();
        _calls.Clear();
    }
}
