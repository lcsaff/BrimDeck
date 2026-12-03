using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Transfer;
public sealed partial class ShelfPlugin : IDesktopCompactSettings
{
    public string? Help(string contributionId)=>contributionId=="brimdeck.shelf.compact"
        ?Loc.T("显示文件中转里的文件数量，没有文件时不显示。单击直接展开到剪贴板与文件中转页。","Shows how many files the file transfer holds, and nothing while it is empty. Clicking it opens the clipboard and file transfer page."):null;
}
