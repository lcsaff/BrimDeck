using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private sealed partial class MusicSettingsForm
    {
        private StackPanel ColorSwatches(string group, string label, ClockColor selected, string custom, Brush theme, Action<ClockColor,string> save)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            ClockColor[] order = [ClockColor.White,ClockColor.Amber,ClockColor.Cyan,ClockColor.Pink,ClockColor.Lime,ClockColor.Custom,ClockColor.Cover];
            var cover = Color.FromRgb(0xE0,0xA4,0x8C);
            foreach (var choice in order)
            {
                string name = choice switch { ClockColor.Amber => Loc.T("琥珀","Amber"),ClockColor.Cyan=>Loc.T("青色","Cyan"),
                    ClockColor.Pink=>Loc.T("粉色","Pink"),ClockColor.Lime=>Loc.T("柠檬绿","Lime"),ClockColor.Custom=>Loc.T("自定义颜色","Custom color"),
                    ClockColor.Cover=>Loc.T("跟随封面","Cover color"),_=>Loc.T("主题默认色","Theme default") };
                Color ColorOf(ClockColor value)
                {
                    if(value==ClockColor.Cover)return cover;
                    try { return (Color)ColorConverter.ConvertFromString(value==ClockColor.Custom?custom:ClockColors.Preset(value)); }
                    catch(FormatException){ return (Color)ColorConverter.ConvertFromString(ClockColors.DefaultCustom); }
                }
                var button = new RadioButton { Style = Controls.Style("SettingsClockSwatch"), GroupName=group,
                    IsChecked=selected==choice, ToolTip=name, Margin=new Thickness(row.Children.Count==0?0:6,0,0,0),
                    Background=choice==ClockColor.White?theme:new SolidColorBrush(choice is ClockColor.Custom or ClockColor.Cover ? ColorOf(choice) : request.Readable(ColorOf(choice),PanelThemes.TextContrast)) };
                AutomationProperties.SetName(button,label+name);
                button.Checked+=(_,_)=>save(choice,custom);
                if(choice==ClockColor.Cover) button.Content=Controls.ColorGlyph(cover,false);
                if(choice==ClockColor.Custom)
                {
                    button.Content=Controls.ColorGlyph(ColorOf(choice),true);
                    Controls.AttachColorPicker(button,()=>custom,ClockColors.DefaultCustom,value=>
                    {
                        custom=value; save(ClockColor.Custom,value);
                        button.Background=new SolidColorBrush(ColorOf(ClockColor.Custom));
                        button.Content=Controls.ColorGlyph(ColorOf(ClockColor.Custom),true);
                    });
                }
                row.Children.Add(button);
            }
            return row;
        }
    }
}
