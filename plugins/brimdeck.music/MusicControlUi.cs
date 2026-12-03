using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace BrimDeck.Music;
internal static class MusicControlUi
{
    internal static double PixelsPerDip(Visual visual)=>VisualTreeHelper.GetDpi(visual).PixelsPerDip;
    internal static Brush Brush(string color) { var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));brush.Freeze();return brush; }
    internal static TextBlock Line(string text,double size,string color)=>new(){Text=text,FontSize=size,Foreground=Brush(color),TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap};
}
