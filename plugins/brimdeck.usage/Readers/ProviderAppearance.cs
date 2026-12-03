namespace BrimDeck.Core;

public static class ProviderAppearance
{
    public static string AppKey(ProviderId id) => id switch
    {
        ProviderId.Claude => "claude", ProviderId.Codex => "codex", ProviderId.Antigravity => "antigravity", ProviderId.Cursor => "cursor",
        ProviderId.ZCode => "zcode", ProviderId.Dsh => "dsh", ProviderId.GrokBot => "grokBot", ProviderId.Kimi => "kimi", ProviderId.OpenCode => "opencode", ProviderId.CodeAgent => "codeagent", ProviderId.CommandCode => "commandcode", ProviderId.WorkBuddy or ProviderId.WorkBuddyAi => "workbuddy", ProviderId.MiMo or ProviderId.MiMoLinked => "mimo", ProviderId.Qoder or ProviderId.QoderCn => "qoder", ProviderId.QwenWorkCn or ProviderId.QwenWork => "qwenwork", ProviderId.Trae or ProviderId.TraeCn => "trae", ProviderId.Doubao or ProviderId.Dola => "doubao", ProviderId.VolcengineArk or ProviderId.BytePlusArk => "volcengine",
        ProviderId.GlmChina or ProviderId.GlmGlobal or ProviderId.MiMoApi or ProviderId.MiMoTokenPlan or ProviderId.Qianwen or ProviderId.QwenCloud or ProviderId.DeepSeek or ProviderId.KimiApi or ProviderId.KimiPlatform or ProviderId.OpenCodeGo or ProviderId.CommandCodeApi or ProviderId.OpenRouter or ProviderId.NewApi or ProviderId.Sub2Api or ProviderId.Custom => "manual",
        _ => "other"
    };

    public static string ThemeColor(ProviderId id) => id switch
    { ProviderId.Claude => "#E5A385", ProviderId.Codex => "#98DBB0", ProviderId.Antigravity => "#9CB9FF", ProviderId.ZCode => "#3A538D", ProviderId.Dsh => "#6081DA", ProviderId.Kimi => "#68CDEB", ProviderId.OpenCode => "#8E8E93", ProviderId.CodeAgent => "#22D3C5", ProviderId.CommandCode => "#7A60E3", ProviderId.WorkBuddy or ProviderId.WorkBuddyAi => "#98DBB0", ProviderId.MiMo or ProviderId.MiMoLinked => "#FF6900", ProviderId.Qoder or ProviderId.QoderCn => "#27BD51", ProviderId.QwenWorkCn or ProviderId.QwenWork => "#1DCA63", ProviderId.Trae or ProviderId.TraeCn => "#32F08C", ProviderId.Doubao or ProviderId.Dola => "#5BA4FF", ProviderId.VolcengineArk or ProviderId.BytePlusArk => "#4F8CFF",
      ProviderId.GlmChina or ProviderId.GlmGlobal or ProviderId.MiMoApi or ProviderId.MiMoTokenPlan or ProviderId.Qianwen or ProviderId.QwenCloud or ProviderId.DeepSeek or ProviderId.KimiApi or ProviderId.KimiPlatform or ProviderId.OpenCodeGo or ProviderId.CommandCodeApi or ProviderId.OpenRouter or ProviderId.NewApi or ProviderId.Sub2Api or ProviderId.Custom => ManualColor, _ => "#D4D5DF" };
    // Sources entered by hand share one purple by default.
    public const string ManualColor = "#CC9EED";

    extension(AppEntry entry)
    {
        public string Theme => entry.ThemeColor.Length > 0 ? entry.ThemeColor : ThemeColor(entry.QuotaSource);
    }

    extension(PanelPalette palette)
    {
        public ThemeColor? AppDefault(ProviderId id) => palette.AppDefault(AppKey(id));
        public ThemeColor AppColor(ProviderId id) => palette.Readable(palette.AppDefault(id) ?? BrimDeck.Core.ThemeColor.Parse(ThemeColor(id)));
    }
}
