using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.PluginContracts;
namespace BrimDeck;
internal sealed partial class SettingsWindow
{
    private event Action? PaletteChanged;
    private int DevBackupFileCount() => _app.OfficialCatalog.Values.SelectMany(package => package.Plugin?.BackupFiles ?? [])
        .Sum(spec => BackupFiles.Read(spec, Path.Combine(_app.Store.DirectoryPath, spec.DataFolder), S).Count);
    private int DevBackupCollectionCount()
    {
        int count=0;
        foreach(var package in _app.OfficialCatalog.Values)
            foreach(var spec in package.Plugin?.BackupCollections ?? [])
            {
                var provider=_app.Plugins?.GetPackageProvider<IPluginBackupCollections>(package.Plugin!.Id);
                if(provider is not null) count+=provider.ExportRows(spec.Entry).Count;
                else
                {
                    string path=Path.Combine(_app.Store.DirectoryPath, spec.DataFile);
                    if(File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonArray rows) count+=rows.Count;
                }
            }
        return count;
    }
    private void About()
    {
        var description=TextLine(Loc.T("Windows 顶部悬浮面板。", "A floating panel at the top of the Windows screen."),13,TextSecondary);description.Margin=new Thickness(0,0,0,30);Target.Children.Add(description);
        SectionTitle(Loc.T("软件更新", "Software update"));
        _aboutUpdateView = CreateUpdateView(true); Group(_aboutUpdateView.Root);
        SectionTitle(Loc.T("项目信息", "Project"));
        // What's new sits beside the version number, where someone looking for this version's changes looks first.
        var version = new StackPanel { Orientation = Orientation.Horizontal };
        var current = TextLine(_app.Updates.CurrentVersion,12,TextSecondary); current.VerticalAlignment = VerticalAlignment.Center; version.Children.Add(current);
        var notes = ActionButton(Loc.T("更新内容", "What's new"), ShowReleaseNotes); notes.Style = (Style)FindResource("SettingsLink"); notes.Margin = new Thickness(14, 0, 0, 0);
        version.Children.Add(notes);
        Group(Row(Loc.T("当前版本", "Current version"),version),
            Row(Loc.T("开源许可证", "License"),TextLine("Apache License 2.0",12,TextSecondary)),
            Row(Loc.T("项目主页", "Homepage"),Link("GitHub ↗","https://github.com/MoFeng2223/BrimDeck")),
            Row(Loc.T("问题与建议", "Issues and suggestions"),Link(Loc.T("提交反馈 ↗", "Send feedback ↗"),"https://github.com/MoFeng2223/BrimDeck/issues")),
            // The README's community section in the interface language, so the ways to reach us can change without a new version.
            Row(Loc.T("交流", "Community"),Link(Loc.T("查看交流方式 ↗", "Join the community ↗"),Loc.T(
                "https://github.com/MoFeng2223/BrimDeck/blob/main/README.zh-CN.md#%E4%BA%A4%E6%B5%81",
                "https://github.com/MoFeng2223/BrimDeck/blob/main/README.md#community"))));
    }


}
