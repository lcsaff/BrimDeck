using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
internal static class NoticeFocusVisualChecks
{
    internal static int Run(string host,string output)
    {
        var temp=Directory.CreateTempSubdirectory("BrimDeck-notice-focus-");string data=Path.Combine(temp.FullName,"data"),install=Path.Combine(temp.FullName,"install");
        foreach(string source in Directory.EnumerateFiles(Path.Combine(host,"plugins"),"*",SearchOption.AllDirectories))
        {string target=Path.Combine(install,"plugins",Path.GetRelativePath(Path.Combine(host,"plugins"),source));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target);}
        var settings=new DeckSettings();foreach(var id in File.ReadAllLines("plugins/official.txt").Where(id=>id.StartsWith("brimdeck.")))settings.SetPluginEnabled(id,id=="brimdeck.notices");
        settings.NoticeIsland=false;new SettingsStore(data,"1.4.0-alpha.2").Save(settings);Directory.CreateDirectory(output);
        var app=new App(data,install,Guid.NewGuid().ToString("N")){Offline=true};app.InitializeComponent();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35));using var stop=timeout.Token.Register(()=>app.Dispatcher.InvokeAsync(()=>app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async()=>
        {
            try
            {
                var owner=app.Plugins!.GetProvider<INoticesDesktop>()!;owner.WindowsSource.Stop();
                var platform=(IDesktopPlatform)owner.GetType().GetField("_desktop",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(owner)!;
                var palette=platform.Controls(null).Current;var request=new DesktopViewRequest([],1,palette,false,null,(color,contrast)=>color,new(UiFonts.PanelChain),_=>new(UiFonts.PanelChain));
                var type=owner.GetType().GetNestedType("NoticePageView",BindingFlags.NonPublic)!;
                var page=(FrameworkElement)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,[owner,platform,request],null)!;
                var window=new Window{Width=500,Height=430,Left=-10000,Top=-10000,ShowActivated=false,ShowInTaskbar=false,Background=platform.Controls(null).Brush(platform.Controls(null).Hex("surface")),Content=page};window.Show();
                var now=DateTimeOffset.Now;var newest=new Notice{Id="focus-main",Origin=NoticeOrigin.Windows,AppKey="wechat",AppName="WeChat",Title="Release Room",Context="Project Orbit",Body="Newest selectable message\nSecond line",ReceivedAt=now,CreatedAt=now,Progress=.42,SourcePresent=true};
                var conversation=new[]{newest}.Concat(Enumerable.Range(1,24).Select(i=>new Notice{Id="old-"+i,Origin=NoticeOrigin.Windows,AppKey="wechat",AppName="WeChat",Title=newest.Title,Body="Earlier message "+i,ReceivedAt=now.AddMinutes(-i),CreatedAt=now.AddMinutes(-i)})).ToArray();
                var render=type.GetMethod("Focus",BindingFlags.Instance|BindingFlags.NonPublic)!;
                var focus=(FrameworkElement)render.Invoke(page,[newest,conversation,now,settings,null])!;
                ((Grid)page).Children.Clear();((Grid)page).Children.Add(focus);window.UpdateLayout();
                Check(Walk(focus).OfType<TextBox>().Any(box=>box.Text==newest.Body&&box.IsReadOnly&&box.FontSize==14),"conversation newest body is original selectable primary text at fourteen DIP");
                Check(Walk(focus).OfType<TextBox>().Any(box=>box.Text=="Release Room"&&box.FontSize==19)&&Walk(focus).OfType<TextBox>().Any(box=>box.Text.Contains("Project Orbit")),"original title and source/context lines preserve selectable hero text");
                var words=Walk(focus).OfType<Panel>().Single(panel=>panel.GetType().Name=="ViewportStack");
                Check(Walk(words).OfType<TextBox>().Count(box=>box.Text.StartsWith("Earlier message "))==4,"only four earlier messages are built in the synchronous first pass");
                Check(Walk(focus).OfType<Border>().Any(border=>border.Background is RadialGradientBrush gradient&&gradient.GradientStops.Count==4&&border.Height==300),"the original four-stop avatar/application glow fills the focus column");
                Check(!Walk(focus).OfType<ProgressBar>().Any()&&Walk(focus).OfType<DockPanel>().Any(row=>AutomationProperties.GetName(row)==Loc.T("进度 42%","Progress 42%")),"progress uses the original accent track and percentage instead of a native progress bar");
                for(int i=0;i<10;i++)await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateLayout();
                Check(Walk(words).OfType<TextBox>().Count(box=>box.Text.StartsWith("Earlier message "))==20,"three-per-pass lazy work stops at the original twenty-message history bound");
                var scroll=Walk(focus).OfType<ScrollViewer>().Single(viewer=>ReferenceEquals(viewer.Content,words));
                Check(scroll.Margin.Top==14&&words.Margin.Bottom==18&&scroll.OpacityMask is LinearGradientBrush,"long messages use the original eighteen-DIP conditional foot fade");
                scroll.ScrollToEnd();window.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateLayout();
                Check(scroll.OpacityMask is null,"the foot fade clears at the end so the last message retains normal text rendering");
                var first=Walk(focus).OfType<TextBox>().First(box=>box.Text==newest.Body);first.Select(0,6);var before=focus;
                Check(first.SelectedText=="Newest"&&ReferenceEquals(focus,before),"the actual body preserves native selectable text without rebuilding the focus");
                scroll.ScrollToHome();window.UpdateLayout();Save(focus,Path.Combine(output,"notice-focus-conversation.png"));
                window.Close();app.ExitApplication();
            }
            catch(Exception error){Console.Error.WriteLine(error);app.Shutdown(1);}
        },DispatcherPriority.ApplicationIdle);
        int result=app.Run();temp.Delete(true);return result;
    }
    private static void Check(bool condition,string name){if(!condition)throw new InvalidOperationException(name);Console.WriteLine("PASS "+name);}
    private static IEnumerable<DependencyObject> Walk(DependencyObject root){yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var nested in Walk(child))yield return nested;}
    private static void Save(FrameworkElement element,string path){var bitmap=new RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(element.ActualWidth)),Math.Max(1,(int)Math.Ceiling(element.ActualHeight)),96,96,PixelFormats.Pbgra32);bitmap.Render(element);using var stream=File.Create(path);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));png.Save(stream);}
}
