using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private sealed partial class MusicSettingsForm(MusicPlugin owner, DesktopViewRequest request, DeckSettings initial)
    {
        private DeckSettings _settings = initial;
        private DeckSettings S => _settings;
        private readonly StackPanel _content = new();
        private const int _page = 5;
        private IDesktopSettingsControls Controls => request.Controls!;
        private MusicSettingsPalette _palette => new(Controls.IsDark, Controls.Font(UiFontRole.Panel));
        internal StackPanel Build() { S.MusicPage = request.Options["page.visible"]?.GetValue<bool>() ?? S.MusicPage; BuildContent(); return _content; }
        private void BuildContent() { if (request.Group == "gestures") MusicGesturesSettings(); else if (request.Group == "players") Players(); else MusicStyle(); }
        private void SectionTitle(string title, Func<string>? help = null)
        {
            var section = Controls.Section(title, help?.Invoke());
            _content.Children.Add(section);
        }
        private void Group(params FrameworkElement[] rows) => _content.Children.Add(Controls.Group(rows));
        private FrameworkElement Row(string title, FrameworkElement editor) => Controls.Row(title,editor);
        private FrameworkElement SettingLabel(string title) => Controls.Label(title);
        private Brush ThemeBrush(string key) { var color=request.Palette[key];return new SolidColorBrush(Color.FromArgb(color.A,color.R,color.G,color.B)); }
        private void ShowPage(int _) { _content.Children.Clear(); BuildContent(); }
        private void Change(Action<DeckSettings> change)
        {
            if (owner._disposed || owner._context.Lifetime.IsCancellationRequested) return;
            var before=Snapshot(S);
            var next=S.Copy(); change(next);
            var after=Snapshot(next);
            var target=request.Group == "players" ? null : request.ProfileId;
            var data=owner._context.ReadSettings(target)?.AsObject()??new JsonObject();
            foreach(var pair in after) if(!JsonNode.DeepEquals(before[pair.Key],pair.Value)) data[pair.Key]=pair.Value?.DeepClone();
            _settings=next;owner._context.WriteSettings(target,data);
        }
        private JsonObject Snapshot(DeckSettings settings) => ((request.Group == "players" ? settings.PluginGlobals : settings.PluginValues)["brimdeck.music"] as JsonObject)?.DeepClone().AsObject() ?? new JsonObject();
        private FrameworkElement MusicChoice<T>(string title,T selected,(T Value,string Label)[] options,Action<T> change,
            bool enabled=true,bool keepPreview=false,string? help=null,double width=292,string? group=null,bool onCard=false) where T:notnull
        {
            var row=Controls.Segments(title,selected,options,change,group??title,width,help);
            EnableEditor(row, enabled);
            return row;
        }
        private FrameworkElement SliderRow(string title,double value,double min,double max,double step,string unit,Action<double> change)
            => Controls.SliderRow(title,value,min,max,step,unit,change);
        private FrameworkElement Toggle(string title,bool value,Action<bool> change,bool enabled=true,string? help=null)
        {
            var row=help is null?Controls.Toggle(title,value,change):Controls.Toggle(title,value,change,help);
            EnableEditor(row, enabled);
            return row;
        }
        private static void EnableEditor(FrameworkElement row,bool enabled)
        {
            if (enabled) return;
            if (row is Grid grid && grid.Children.OfType<FrameworkElement>().FirstOrDefault(child=>Grid.GetColumn(child)==1) is { } editor) editor.IsEnabled=false;
            else row.IsEnabled=false;
        }
    private void MusicStyle()
    {
        // The equalizer's way and color serve the collapsed and the expanded equalizer alike; each keeps its own length, and the
        // collapsed one's switch stays with the collapsed content (PartRow).
        SectionTitle(Loc.T("通用", "General"));
        var pageBars = SliderRow(Loc.T("展开时律动条长度", "Expanded equalizer length"), S.MusicEqualizerBars, EqualizerOptions.MinimumBars, EqualizerOptions.MaximumBars, 1, Loc.T("根", "bars"),
            v => Change(s => s.MusicEqualizerBars = (int)v));
        pageBars.IsEnabled = S.MusicPage;
        Group(MusicChoice(Loc.T("律动方式", "Equalizer mode"), S.EqualizerMode, [(EqualizerMode.Flow, Loc.T("流动", "Flow")), (EqualizerMode.Spectrum, Loc.T("频谱", "Spectrum"))],
                v => Change(s => s.EqualizerMode = v), help: Loc.T("流动：声音的起伏从左流到右。频谱：每根条显示一段音高，左低右高。",
                    "Flow: the rise and fall of the sound runs from left to right. Spectrum: each bar shows a range of pitch, low on the left."), group: nameof(DeckSettings.EqualizerMode)),
            Row(Loc.T("律动条颜色", "Equalizer color"), ColorSwatches("EqualizerColor", Loc.T("律动条颜色 ", "Equalizer color "), S.EqualizerColor, S.EqualizerCustomColor,
                ThemeBrush("equalizer"), (chosen, custom) => Change(s => { s.EqualizerColor = chosen; s.EqualizerCustomColor = custom; }))),
            SliderRow(Loc.T("收起时律动条长度", "Collapsed equalizer length"), S.EqualizerBars, EqualizerOptions.MinimumBars, EqualizerOptions.MaximumBars, 1, Loc.T("根", "bars"),
                v => Change(s => s.EqualizerBars = (int)v)),
            pageBars,
            MusicChoice(Loc.T("收起时律动条显示时机", "Collapsed equalizer shown"), S.EqualizerAlways, [(false, Loc.T("播放音乐时", "While music plays")), (true, Loc.T("始终显示", "Always"))],
                v => Change(s => s.EqualizerAlways = v), help: Loc.T("在收起形态中打开律动条后生效。始终显示时，没有音乐播放也会显示，读取系统的全部声音。",
                    "Applies once the equalizer is switched on in the collapsed content. When always shown, it also shows while no music plays, reading all system sound.")),
            Toggle(Loc.T("模拟逐字高亮", "Simulate word highlighting"), S.MusicSimulatedKaraoke,
                v => Change(s => s.MusicSimulatedKaraoke = v),
                help: Loc.T("歌词没有逐字时间时，估算进度让歌词逐字亮起。可能与演唱不同步，展开和收起时都适用。", "Lights up lyrics without word timings word by word, from an estimate. It may not match the vocals. Applies when expanded and collapsed.")),
            MusicChoice(Loc.T("歌名与歌手顺序", "Title and artist order"), S.MusicCaptionOrder,
                [(MusicCaptionOrder.TitleArtist, Loc.T("歌名 · 歌手", "Title · Artist")), (MusicCaptionOrder.ArtistTitle, Loc.T("歌手 · 歌名", "Artist · Title"))],
                v => Change(s => s.MusicCaptionOrder = v),
                help: Loc.T("收起中间文字、切歌提示、纯音乐回退，以及展开页合并的歌名行中，歌名与歌手的先后顺序。",
                    "Order of the song name and artist in the collapsed middle text, track-change notice, instrumental fallback, and the expanded page's merged title line.")));
        SectionTitle(Loc.T("收起时", "When collapsed"));
        // The instrumental choice belongs to the lyric, so it shows only while the middle text is the lyric.
        var text = new List<FrameworkElement> { MusicChoice(Loc.T("中间文字", "Middle text"), S.MusicText, new[] { (CompactMusicText.None, Loc.T("无", "None")), (CompactMusicText.Title, Loc.T("歌名", "Title")), (CompactMusicText.Lyrics, Loc.T("歌词", "Lyrics")) },
            v => { Change(s => s.MusicText = v); ShowPage(_page); }) };
        if (S.MusicText == CompactMusicText.Lyrics)
            text.Add(Toggle(Loc.T("纯音乐时显示歌名", "Show the title for instrumentals"), S.MusicInstrumentalTitle, v => Change(s => s.MusicInstrumentalTitle = v),
                help: Loc.T("歌曲本身没有可靠的纯音乐标识，只能根据歌词内容推断，因此可能判断错误。",
                    "Songs carry no reliable instrumental mark, so this is inferred from the lyrics and can be wrong.")));
        // The two length choices are separate; each shows with its own middle text.
        if (S.MusicText == CompactMusicText.Lyrics)
            text.Add(Toggle(Loc.T("歌词区域随歌词长度变化", "Lyric area follows the line length"), S.MusicLyricAutoWidth, v => Change(s => s.MusicLyricAutoWidth = v),
                help: Loc.T("需要为刘海或胶囊开启“自适应宽度”。", "Needs \"Fit width to content\" for the notch or capsule.")));
        else if (S.MusicText == CompactMusicText.Title)
            text.Add(Toggle(Loc.T("歌名区域随歌名长度变化", "Title area follows the title length"), S.MusicTitleAutoWidth, v => Change(s => s.MusicTitleAutoWidth = v),
                help: Loc.T("需要为刘海或胶囊开启“自适应宽度”。", "Needs \"Fit width to content\" for the notch or capsule.")));
        Group([.. text,
            MusicChoice(Loc.T("暂停时隐藏", "Hide while paused"), S.MusicPausedHide, new[] { (PausedMusicHide.None, Loc.T("不隐藏", "Nothing")), (PausedMusicHide.Text, Loc.T("文字", "Text")),
                (PausedMusicHide.Cover, Loc.T("封面", "Cover")), (PausedMusicHide.Both, Loc.T("全部", "Both")) }, v => Change(s => s.MusicPausedHide = v),
                help: Loc.T("音乐暂停时，收起状态下隐藏所选内容，恢复播放后重新显示。“文字”指按“中间文字”显示的歌名或歌词；“全部”指文字和封面，不包括律动条。",
                    "While music is paused, the chosen part is hidden when collapsed and comes back when playback resumes. \"Text\" is the title or lyric shown by \"Middle text\"; \"Both\" is the text and the cover, not the equalizer.")),
            Toggle(Loc.T("切歌时短暂显示歌名", "Briefly show the title on a track change"), S.MusicTrackNotice, v => { Change(s => s.MusicTrackNotice = v); ShowPage(_page); },
                help: Loc.T("切歌时，歌名和歌手像通知一样显示在岛上。指示条形态不显示文字。",
                    "On a track change the title and artist show on the island, as a notice does. The indicator shows no words.")),
            .. TrackNoticePlace(),
            Toggle(Loc.T("显示封面", "Show cover"), S.MusicCompactCover, v => Change(s => s.MusicCompactCover = v)),
            MusicChoice(Loc.T("背景", "Backdrop"), S.MusicCompactBackdrop,
                [(MusicBackdrop.None, Loc.T("无", "None")), (MusicBackdrop.Cover, Loc.T("模糊封面", "Blurred cover")), (MusicBackdrop.Glow, Loc.T("封面色晕", "Cover glow"))],
                v => Change(s => s.MusicCompactBackdrop = v),
                width: 320, group: nameof(DeckSettings.MusicCompactBackdrop))]);
        SectionTitle(Loc.T("展开时", "When expanded"));
        var lyricColor = Row(Loc.T("当前歌词颜色", "Current lyric color"), ColorSwatches("MusicLyricColor", Loc.T("当前歌词颜色 ", "Current lyric color "),
            S.MusicLyricColor, S.MusicLyricCustomColor, ThemeBrush("textPrimary"),
            (chosen, custom) => Change(s => { s.MusicLyricColor = chosen; s.MusicLyricCustomColor = custom; })));
        lyricColor.IsEnabled = S.MusicPage;
        var showLyrics = Toggle(Loc.T("显示歌词", "Show lyrics"), S.LyricsEnabled,
            v => { Change(s => s.LyricsEnabled = v); ShowPage(_page); }, S.MusicPage);
        AutomationProperties.SetAutomationId(showLyrics, nameof(DeckSettings.LyricsEnabled));
        var rows = new List<FrameworkElement>
        {
            Toggle(Loc.T("显示封面", "Show cover"), S.MusicPageCover, v => { Change(s => s.MusicPageCover = v); ShowPage(_page); }, S.MusicPage),
            showLyrics, lyricColor,
            MusicChoice(Loc.T("背景", "Backdrop"), S.MusicBackdrop,
                [(MusicBackdrop.None, Loc.T("无", "None")), (MusicBackdrop.Cover, Loc.T("模糊封面", "Blurred cover")), (MusicBackdrop.Glow, Loc.T("封面色晕", "Cover glow"))],
                v => Change(s => s.MusicBackdrop = v),
                enabled: S.MusicPage, width: 320, group: nameof(DeckSettings.MusicBackdrop)),
        };
        if (PageLayoutCards() is { } layout) rows.Add(layout);
        Group([.. rows]);
    }

    // The open page's layout, the last setting of "展开时": its name and, under it, the cards to choose from. The cards follow what
    // the page shows: with the cover and the lyrics both, the two layouts; with the lyrics alone, the columns card without a
    // record and the stacked one at the page's left or in the middle (MusicLyricsAlign); with the cover alone, the columns card
    // without its divider and lyrics and the stacked one without the lyrics. With neither the page has only the titles, centred
    // whatever was chosen, and there is nothing to choose. Each card draws its own diagram (MusicLyricsPreview).
    private FrameworkElement? PageLayoutCards()
    {
        bool cover = S.MusicPageCover, lyrics = S.LyricsEnabled;
        if (!cover && !lyrics) return null;
        var choices = new List<(string Name, bool Selected, Func<FrameworkElement> Preview, Action Choose)>();
        void AddCard(string name, bool selected, Func<FrameworkElement> preview, MusicLyricsLayout layout, MusicLyricsAlign? align = null) => choices.Add((name, selected, preview, () =>
        {
            if (S.MusicLyricsLayout == layout && (align is null || S.MusicLyricsAlign == align)) return;
            Change(s => { s.MusicLyricsLayout = layout; if (align is { } value) s.MusicLyricsAlign = value; });
        }));
        if (lyrics && cover)
        {
            AddCard(Loc.T("堆叠", "Stacked"), S.MusicLyricsLayout == MusicLyricsLayout.Stacked,
                () => MusicLyricsPreview.StackedWithCover(_palette), MusicLyricsLayout.Stacked);
            AddCard(Loc.T("分栏", "Separate columns"), S.MusicLyricsLayout == MusicLyricsLayout.Columns,
            () => MusicLyricsPreview.ColumnsWithCover(_palette), MusicLyricsLayout.Columns);
        }
        else if (lyrics)
        {
            AddCard(Loc.T("居左", "Left"), S.MusicLyricsLayout == MusicLyricsLayout.Stacked && S.MusicLyricsAlign == MusicLyricsAlign.Left,
                () => MusicLyricsPreview.StackedWithoutCover(_palette, MusicLyricsAlign.Left), MusicLyricsLayout.Stacked, MusicLyricsAlign.Left);
            AddCard(Loc.T("居中", "Center"), S.MusicLyricsLayout == MusicLyricsLayout.Stacked && S.MusicLyricsAlign == MusicLyricsAlign.Center,
                () => MusicLyricsPreview.StackedWithoutCover(_palette, MusicLyricsAlign.Center), MusicLyricsLayout.Stacked, MusicLyricsAlign.Center);
            AddCard(Loc.T("分栏", "Separate columns"), S.MusicLyricsLayout == MusicLyricsLayout.Columns,
            () => MusicLyricsPreview.ColumnsWithoutCover(_palette), MusicLyricsLayout.Columns);
        }
        else
        {
            AddCard(Loc.T("堆叠", "Stacked"), S.MusicLyricsLayout == MusicLyricsLayout.Stacked,
                () => MusicLyricsPreview.StackedWithoutLyrics(_palette), MusicLyricsLayout.Stacked);
            AddCard(Loc.T("分栏", "Separate columns"), S.MusicLyricsLayout == MusicLyricsLayout.Columns,
            () => MusicLyricsPreview.ColumnsWithoutLyrics(_palette), MusicLyricsLayout.Columns);
        }
        var cards = new UniformGrid { Columns = choices.Count, Margin = new Thickness(-6, 6, -6, 0), IsEnabled = S.MusicPage };
        foreach (var (name, selected, preview, choose) in choices)
        {
            var card = new RadioButton { Style = Controls.Style("SettingsChoice"), Content = preview(), Margin = new Thickness(6, 3, 6, 0), Tag = name, GroupName = "MusicLyricsLayout", IsChecked = selected };
            AutomationProperties.SetName(card, name);
            card.Checked += (_, _) => choose();
            cards.Children.Add(card);
        }
        var title = SettingLabel(Loc.T("布局", "Layout")); title.Margin = new Thickness(0, 12, 0, 0);
        var panel = new StackPanel();
        panel.Children.Add(title); panel.Children.Add(cards);
        return panel;
    }
    private FrameworkElement[] TrackNoticePlace() => !S.MusicTrackNotice ? [] :
    [
        MusicChoice(Loc.T("切歌提示位置", "Track change shows in"), S.MusicTrackNoticeInPart, [(false, Loc.T("整个岛", "Whole island")), (true, Loc.T("音乐区域", "Music area"))],
            v => Change(s => s.MusicTrackNoticeInPart = v),
            help: Loc.T("选择“音乐区域”时，歌名和歌手在音乐区域的文字位置显示几秒，代替歌词，之后恢复。“中间文字”为“无”时仍显示在整个岛上。",
                "With Music area, the title and artist show for a few seconds where the music part's words are, in place of the lyric, which then comes back. With Middle text set to None, they still show across the whole island."), width: 200)
    ];
    }
}
