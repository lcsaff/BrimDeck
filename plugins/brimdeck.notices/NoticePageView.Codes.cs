using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private const double CompactCodeWidth = 300;
        private const string KeyIcon = "M 2.586,17.414 A 2,2 0 0 0 2,18.828 V 21 A 1,1 0 0 0 3,22 H 6 A 1,1 0 0 0 7,21 V 20 A 1,1 0 0 1 8,19 H 9 A 1,1 0 0 0 10,18 V 17 A 1,1 0 0 1 11,16 H 11.172 A 2,2 0 0 0 12.586,15.414 L 13.4,14.6 A 6.5,6.5 0 1 0 9.4,10.6 Z";

        private FrameworkElement CodeStrip(Notice notice, VerificationCodeHit code, bool masked)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var accent = _ui.Brush(_ui.Accent);
            var glyph = new Grid { Width = 24, Height = 24, LayoutTransform = new ScaleTransform(16d / 24, 16d / 24),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            glyph.Children.Add(new Path { Data = Geometry.Parse(KeyIcon), Stroke = accent, StrokeThickness = 1.65,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.None });
            glyph.Children.Add(new Path { Data = new EllipseGeometry(new Point(16.5, 7.5), .6, .6), Fill = accent, Stroke = accent, StrokeThickness = 1.65 });
            grid.Children.Add(glyph);
            var line = Words("", 12.5, 18, _ui.Primary, FontWeights.SemiBold);
            line.VerticalAlignment = VerticalAlignment.Center;
            string name = Loc.T("验证码", "Code");
            string visible = " " + (masked ? new string('•', Math.Clamp(code.Code.Count(char.IsLetterOrDigit), 4, 8)) : code.CopyText);
            var label = new Run(name);
            var value = new Run(visible) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontWeight = masked ? FontWeights.Normal : FontWeights.SemiBold };
            line.Inlines.Add(label);
            line.Inlines.Add(value);
            if (masked) AutomationProperties.SetName(line, Loc.T("验证码（已隐藏）", "Verification code (hidden)"));
            SetColumn(line, 1);
            grid.Children.Add(line);
            var frame = new Border { Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(10, 7, 6, 7),
                CornerRadius = new CornerRadius(_ui.Corner(8)), Background = _ui.Brush(_ui.Fill), Child = grid };
            AutomationProperties.SetAutomationId(frame, "notices.code.strip");

            string full = Loc.T("复制验证码", "Copy code"), shortText = Loc.T("复制", "Copy");
            var text = Words(full, 12, 24, _ui.Primary, FontWeights.SemiBold);
            var face = new Border { Height = 24, Child = text, Padding = new Thickness(12, 0, 12, 0),
                CornerRadius = new CornerRadius(_ui.Corner(12)), Background = _ui.Brush(_ui.FillSelected) };
            Button? copy = null;
            bool compact = false;
            void Say(string words)
            {
                text.Text = words;
                AutomationProperties.SetName(copy!, words);
            }
            var restore = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
            restore.Tick += (_, _) => { restore.Stop(); Say(compact ? shortText : full); };
            copy = _ui.Bare(face, full, () =>
            {
                bool done = _owner.CopyCode(code.CopyText, notice);
                Say(done ? Loc.T("已复制", "Copied") : Loc.T("复制失败，请再点一次", "Copy failed; click again"));
                restore.Stop();
                restore.Start();
            }, (over, down) => face.Background = _ui.Brush(down ? _ui.Hex("pressed") : over ? _ui.Hex("hover") : _ui.FillSelected));
            AutomationProperties.SetAutomationId(copy, "notices.code.copy");
            copy.Margin = new Thickness(10, 0, 0, 0);
            copy.VerticalAlignment = VerticalAlignment.Center;
            SetColumn(copy, 2);
            grid.Children.Add(copy);
            frame.Unloaded += (_, _) => restore.Stop();
            frame.SizeChanged += (_, args) =>
            {
                bool narrow = args.NewSize.Width < CompactCodeWidth;
                if (compact == narrow) return;
                compact = narrow;
                value.Text = narrow ? masked ? "" : code.CopyText : visible;
                label.Text = narrow && !masked ? "" : name;
                face.Padding = new Thickness(narrow ? 10 : 12, 0, narrow ? 10 : 12, 0);
                if (!restore.IsEnabled) Say(narrow ? shortText : full);
            };
            return frame;
        }
    }
}
