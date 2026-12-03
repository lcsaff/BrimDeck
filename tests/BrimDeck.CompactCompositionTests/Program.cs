using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
class Program
{
 static int passed;static void Check(string name,bool yes){if(!yes)throw new Exception(name);Console.WriteLine("PASS "+name);passed++;}
 [STAThread]static int Main(){try{new Application();CompactRegionTests.Run(Check);Run();Console.WriteLine($"{passed} compact composition checks passed.");return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
 static void Run(){var type=typeof(BrimDeck.Music.MusicPlugin).GetNestedType("MusicCompactPanel",BindingFlags.NonPublic)!;StackPanel Create(double scale=1)=> (StackPanel)Activator.CreateInstance(type,BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance,null,[new DeckSettings(),scale],null)!;BitmapSource Picture(byte channel){var pixels=Enumerable.Repeat(channel,20*20*4).ToArray();var picture=BitmapSource.Create(20,20,96,96,PixelFormats.Bgra32,null,pixels,80);picture.Freeze();return picture;}
 var panel=Create();var first=Picture(255);var art=new Image{Width=20,Height=20,Source=first,Margin=new Thickness(0,0,8,0)};panel.Children.Add(art);var title=(FrameworkElement)Activator.CreateInstance(typeof(BrimDeck.Music.MusicPlugin).Assembly.GetType("BrimDeck.Music.MusicMarquee",true)!)!;title.GetType().GetProperty("Text")!.SetValue(title,"Real song");panel.Children.Add(title);type.GetMethod("ConfigureTitle",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(panel,[title,false]);var composition=(IDesktopCompactLeadingView)panel;var body=(IDesktopCompactView)panel;var cover=(Image)composition.LeadingCompactView!;Pump();
 Check("Music exposes one independent leading cover without detaching its source",ReferenceEquals(art.Parent,panel)&&art.Width==0&&art.Height==0&&art.Margin==new Thickness(0));Check("Main music region gives fixed-prefix room back to text layout",body.CompactMetrics.PreferredWidth==160&&body.CompactMetrics.MinimumWidth==18);Check("Leading cover retains original fixed dimensions and image source",composition.LeadingCompactMetrics.PreferredWidth==20&&cover.Width==20&&cover.Height==20&&ReferenceEquals(cover.Source,first));
 var second=Picture(128);art.Source=second;Pump();Check("Leading cover follows later source frames through the original business root",ReferenceEquals(cover.Source,second));art.Visibility=Visibility.Collapsed;Pump();Check("Hidden cover has no leading width and no independent stale image",composition.LeadingCompactMetrics.PreferredWidth==0&&cover.Visibility==Visibility.Collapsed);art.Visibility=Visibility.Visible;((IDesktopCompactView)panel).ArrangeCompactColumn(48,(view,metrics)=>view);panel.Measure(new(48,double.PositiveInfinity));Check("Upright music column does not insert a second source-cover row",art.Width==0&&art.Height==0&&art.Margin==new Thickness(0));
 var only=Create();only.Children.Add(new Image{Width=20,Height=20,Source=first});var leading=(IDesktopCompactLeadingView)only;_ = leading.LeadingCompactView;Check("Cover-only playback keeps mounted business root with zero text region",((IDesktopCompactView)only).CompactMetrics.PreferredWidth==0&&leading.LeadingCompactMetrics.PreferredWidth==20);
 var noCover=Create();noCover.Children.Add(new TextBlock{Text="Only text"});Check("A cover disabled by settings creates no leading region",((IDesktopCompactLeadingView)noCover).LeadingCompactView is null);
 foreach(double scale in new[]{1d,1.25,1.5,2,3}){var scaled=Create(scale);scaled.Children.Add(new Image{Width=20*scale,Height=20*scale,Source=first});var parts=(IDesktopCompactLeadingView)scaled;_ =parts.LeadingCompactView;Check($"Leading cover is scaled exactly once at {scale}",parts.LeadingCompactMetrics.PreferredWidth==CompactGeometry.Whole(20*scale));}
 }
 static void Pump(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}
}
