using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
namespace BrimDeck.Usage;
internal sealed class PanelLook
{
    private static readonly DependencyProperty LookProperty=DependencyProperty.RegisterAttached("Look",typeof(PanelLook),typeof(PanelLook),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.Inherits));
    internal PanelPalette Current=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
    internal bool HighContrast;
    internal int Generation=>Current.GetHashCode();
    internal static PanelLook Of(DependencyObject element)=>element.GetValue(LookProperty) as PanelLook??PanelTheme.Main;
    internal static void Set(DependencyObject element,PanelLook look)=>element.SetValue(LookProperty,look);
    internal string Hex(string key)=>Current[key].ToString();
    internal string Primary=>Hex("textPrimary");internal string Secondary=>Hex("textSecondary");internal string Tertiary=>Hex("textTertiary");
    internal string Accent=>Hex("accent");internal string Fill=>Hex("fill");internal string FillSelected=>Hex("fillSelected");internal string Hairline=>Hex("hairline");internal string Track=>Hex("track");internal string Outline=>Hex("outline");
    internal double Corner(double value)=>Current.Effects.Pixel>0?0:value;
    internal string Readable(string color,double minimum=PanelThemes.GraphicContrast)=>Current.Readable(ThemeColor.Parse(color),minimum).ToString();
    internal string AppTheme(AppEntry entry)=>entry.ThemeColor.Length>0&&!HighContrast?Readable(entry.ThemeColor):DefaultAppColor(entry.QuotaSource);
    internal string DefaultAppColor(ProviderId provider)=>Current.AppColor(provider).ToString();
    internal string QuotaTheme(AppEntry entry)=>entry.OffPeakColor.Length>0&&!HighContrast&&entry.IsOffPeak(DateTime.Now)?Readable(entry.OffPeakColor):AppTheme(entry);
    internal string QuotaColor(AppEntry entry,double used)
    {
        if(used<AppPresets.WarningPercent)return QuotaTheme(entry);
        bool critical=used>=AppPresets.CriticalPercent;
        string offPeak=critical?entry.OffPeakCriticalColor:entry.OffPeakWarningColor;
        if(offPeak.Length>0&&!HighContrast&&entry.IsOffPeak(DateTime.Now))return Readable(offPeak,PanelThemes.LevelContrast);
        return critical?Readable(entry.CriticalColor.Length>0&&!HighContrast?entry.CriticalColor:(Current.CriticalDefault??ThemeColor.Parse(AppPresets.CriticalColor)).ToString(),PanelThemes.LevelContrast)
            :Readable(entry.WarningColor.Length>0&&!HighContrast?entry.WarningColor:(Current.WarningDefault??ThemeColor.Parse(AppPresets.WarningColor)).ToString(),PanelThemes.LevelContrast);
    }
    internal TextBlock Text(string text,double size=13,string? color=null,FontWeight? weight=null)=>UI.Text(text,size,color??Primary,weight);
    internal void Text(FrameworkElement element) { element.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty,"FontPanel"); }
    internal void PublishTo(ResourceDictionary resources,bool onlyOwn=false)
    {
        foreach(var key in Current.Colors.Keys)resources["Panel"+char.ToUpperInvariant(key[0])+key[1..]]=UI.Brush(Hex(key));
        resources["PanelPrimary"]=UI.Brush(Primary);resources["PanelSecondary"]=UI.Brush(Secondary);resources["PanelTertiary"]=UI.Brush(Tertiary);
        resources["PanelToolTip"]=UI.Brush(Hex("tooltip"));resources["PanelToolTipBorder"]=UI.Brush(Hex("tooltipBorder"));
        for(int radius=1;radius<=16;radius++)resources["PanelR"+radius]=new CornerRadius(Corner(radius));
        resources["SegmentCorner"]=new CornerRadius(Corner(5));resources["PanelScrollThumbRest"]=Current.ThumbRestOpacity;resources["FontPanel"]=Fonts.Panel;
    }
}
internal static class PanelTheme
{
    internal static PanelLook Main=new();
    internal static string Hex(string key)=>Main.Hex(key);
    internal static string DefaultAppColor(ProviderId provider)=>Main.DefaultAppColor(provider);
}
internal static class Fonts
{
    internal static FontFamily Panel=new(UiFonts.PanelChain),Text=new(UiFonts.TextChain),Display=new(UiFonts.DisplayChain);
    internal static readonly FontFamily IconMdl2=new(UiFonts.IconMdl2Chain);
}
