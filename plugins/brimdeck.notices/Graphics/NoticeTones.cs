namespace BrimDeck.Core.Notices;

// The backlight of a notice that stays until handled, when the notice itself says or implies one: the sender's own color, else
// one for a warning, an error or a success. Null leaves it to the level's style (NoticeStyle.Color).
public static class NoticeTones
{
    // The swatches of the settings (NoticeStyle.Swatches) that read as a warning, an error and a success.
    public const string Warning = "#EDA067", Error = "#EC7B7B", Success = "#6CC892";

    public static string? Glow(Notice notice) => notice.Glow ?? notice.Category switch
    {
        NoticeCategory.Warning => Warning, NoticeCategory.Error => Error, NoticeCategory.Success => Success, _ => null
    };
}
