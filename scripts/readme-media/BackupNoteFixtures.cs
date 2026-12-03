using BrimDeck.Core;

internal static class BackupNoteFixtures
{
    public static List<ImportNote> Notes(IReadOnlyList<string> unmatchedDisplays, IReadOnlyList<string> absentDevices, IReadOnlyList<string> signIns,
        IReadOnlyList<string> keys, IReadOnlyList<string> mailboxes, IReadOnlyList<string> sync, IReadOnlyList<string> agents,
        IReadOnlyList<string> readContent, IReadOnlyList<string> sounds)
    {
        var notes = new List<ImportNote>();
        if (unmatchedDisplays.Count > 0)
            notes.Add(new(Loc.T("这些显示器没有对应，它们的设置会保留，在“显示器与配置”中可以删除：",
                "These displays were given no counterpart. Their settings are kept and can be removed in Displays and profiles:"), unmatchedDisplays));
        if (absentDevices.Count > 0)
            notes.Add(new(Loc.T("这些设备现在没有连接，连接后按导入的名称和颜色显示：",
                "These devices are not connected now. Once connected, they show with the imported names and colors:"), absentDevices));
        if (signIns.Count > 0) notes.Add(new(Loc.T("这些来源需要在“配额与统计”中重新登录：", "Sign in again in Quotas and usage for:"), signIns));
        if (keys.Count > 0) notes.Add(new(Loc.T("这些来源需要在“配额与统计”中重新填写 API 密钥：", "Enter the API key again in Quotas and usage for:"), keys));
        if (mailboxes.Count > 0)
            notes.Add(new(Loc.T("这些邮箱需要在“邮箱”中重新填写授权码或重新登录：", "Enter the code again, or sign in again, in Mailboxes for:"), mailboxes));
        if (sync.Count > 0) notes.Add(new(Loc.T("剪贴板同步需要在“剪贴板同步”中重新连接：", "Connect the clipboard sync again in Clipboard sync:"), sync));
        if (agents.Count > 0) notes.Add(new(Loc.T("这些工具需要在“Agent”中开启：", "Turn these tools on in Agents:"), agents));
        if (readContent.Count > 0)
            notes.Add(new(Loc.T("这些应用需要在“应用”中开启“读取消息内容”：", "Turn on Read message content in Apps for:"), readContent));
        if (sounds.Count > 0)
            notes.Add(new(Loc.T("这些提示音文件没有导入，提示时改用默认提示音：", "These sound files were not imported; the default sounds play instead:"), sounds));
        return notes;
    }
}
