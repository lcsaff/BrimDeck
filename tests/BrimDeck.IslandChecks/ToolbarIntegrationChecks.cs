using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

internal static class ToolbarIntegrationChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int _passed;
    internal static int Run(string builtHost, bool navigationOnly = false)
    {
        var temporary = Directory.CreateTempSubdirectory("BrimDeck-toolbar-");
        string data = Path.Combine(temporary.FullName,"data"), install = Path.Combine(temporary.FullName,"install");
        Directory.CreateDirectory(data);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(builtHost,"plugins"),"*",SearchOption.AllDirectories))
        {
            string target = Path.Combine(install,"plugins",Path.GetRelativePath(Path.Combine(builtHost,"plugins"),file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file,target);
        }
        var settings = new DeckSettings { Animations=false, UsageAutoSync=false, AlwaysOnTop=false, Maximized=WindowBehavior.Normal, Borderless=WindowBehavior.Normal, Exclusive=WindowBehavior.Normal, Occupied=WindowBehavior.Normal, CloseDelay=0, Width=520, Height=200 };
        foreach (var id in File.ReadAllLines(Path.Combine(Environment.CurrentDirectory,"plugins/official.txt")).Select(line=>line.Trim()).Where(line=>line.StartsWith("brimdeck.")))
            settings.SetPluginEnabled(id,id is "brimdeck.usage" or "brimdeck.clock" or "brimdeck.shelf");
        settings.UsagePage=true;settings.ClipboardPage=true;settings.ClipboardRecord=false;settings.ShelfArrangement=ShelfArrangement.Stacked;
        settings.ContributionLayout["Views"]=new System.Text.Json.Nodes.JsonObject{["brimdeck.usage.page"]=new System.Text.Json.Nodes.JsonObject{["width"]=520,["height"]=200}};
        settings.Apps=Enum.GetValues<ProviderId>().Where(id=>id is ProviderId.Claude or ProviderId.Codex or ProviderId.Cursor or ProviderId.Antigravity or ProviderId.Kimi or ProviderId.OpenCode)
            .Select(id=>new AppEntry { Id=id,Enabled=true }).ToList();
        settings.RefreshHotkey="Ctrl+Alt+Shift+F24";
        new SettingsStore(data,"1.4.0-alpha.2").Save(settings);
        bool failed=false;
        var app=new App(data,install,Guid.NewGuid().ToString("N")){Offline=true};
        app.InitializeComponent();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var stop=timeout.Token.Register(()=>app.Dispatcher.InvokeAsync(()=>app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async()=>
        {
            try
            {
                while(app.MainWindow is not RegisteredPanelWindow {IsLoaded:true})await Task.Delay(20,timeout.Token);
                var panel=(RegisteredPanelWindow)app.MainWindow;
                Console.WriteLine("Package discovery: "+JsonSerializer.Serialize(app.PackageErrors));
                Console.WriteLine("Package activations: "+JsonSerializer.Serialize(app.Plugins?.Plugins.Select(item=>new {item.Id,item.Status,item.Error})));
                Check("matching isolated runtime activates usage without package errors",app.PackageErrors.Count==0&&app.Plugins!.GetPackageProvider<IDesktopViewFactory>("brimdeck.usage") is not null);
                OpenPinned(panel);panel.RefreshContributions();panel.UpdateLayout();await NextLayout();
                await CheckRegisteredNavigation(panel,app);
                if(navigationOnly){Console.WriteLine($"{_passed} registered navigation and compact checks passed.");app.ExitApplication();return;}
                OpenPinned(panel);panel.RefreshContributions();panel.UpdateLayout();await NextLayout();
                var views=(Dictionary<string,FrameworkElement>)Field(panel,"_viewElements")!;
                var page=views["brimdeck.usage.page"];
                var plugin=app.Plugins!.GetPackageProvider<IDesktopViewFactory>("brimdeck.usage")!;
                var latest=plugin.GetType().GetField("_latest",Private)!;
                var stamp=DateTimeOffset.Now;
                var snapshotType=latest.FieldType.GenericTypeArguments[0];
                var snapshots=new[]{new {Id=ProviderId.Claude,Status="Fixture",StatusLabel="Fixture",UsageAvailable=true,UsageComplete=true,Entries=Enumerable.Range(0,40).Select(index=>new {Key="fixture-"+index,Time=stamp,Model="fixture-model-"+index,Input=1000L,CacheRead=0L,CacheWrite=0L,CacheWriteHour=0L,Output=100L})}};
                latest.SetValue(plugin,JsonSerializer.Deserialize(JsonSerializer.Serialize(snapshots),typeof(List<>).MakeGenericType(snapshotType)));
                ((IDesktopPageLayout)page).ArrangePage(520,200,36);Invoke(page,"RenderUsage");panel.UpdateLayout();await NextLayout();
                var applicationPages=(FrameworkElement)Field(page,"ApplicationPages")!;
                Console.WriteLine($"PAGER visible={applicationPages.IsVisible} visibility={applicationPages.Visibility} parent={applicationPages.Parent?.GetType().Name} children={((Panel)applicationPages).Children.Count} settingsApps={app.Settings.EnabledApps.Count} width={page.ActualWidth} named={string.Join(",",Walk(applicationPages).OfType<Button>().Select(AutomationProperties.GetName))}");
                Check("original usage application pager is mounted in the generic leading slot",applicationPages.IsVisible&&applicationPages.Parent is not null&&Walk(applicationPages).OfType<Button>().Any(button=>AutomationProperties.GetName(button)==Loc.T("下一页应用","Next apps")));
                var next=Walk(applicationPages).OfType<Button>().Single(button=>AutomationProperties.GetName(button)==Loc.T("下一页应用","Next apps"));
                next.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await NextLayout();
                Check("leading pager changes the retained usage page",(int)Field(page,"_applicationPage")!>0&&ReferenceEquals(page,views["brimdeck.usage.page"]));
                Invoke(page,"ShowModelDetails",true);panel.UpdateLayout();await NextLayout();
                var replacement=(FrameworkElement)Field(page,"ReplacementToolbar")!;
                Check("model mode activates its original replacement toolbar",replacement.IsVisible&&replacement.Parent is not null&&applicationPages.Visibility==Visibility.Collapsed);
                var shell=Field(panel,"_shell")!;var toolbar=(Panel)shell.GetType().GetProperty("ToolbarHost",Private)!.GetValue(shell)!;
                Check("replacement model controls hide the generic page switch",Walk(toolbar).OfType<Button>().Where(button=>AutomationProperties.GetAutomationId(button).StartsWith("panel.page.")).All(button=>!button.IsVisible));
                var scroll=Field(page,"_modelScroll") as ScrollViewer;
                Check("model mode supplies the original scrollable model table",scroll is not null);
                scroll!.ScrollToVerticalOffset(48);panel.UpdateLayout();
                var editor=new TextBox{Text="retained editing draft"};var popup=new Window{Content=editor};
                Set(page,"_detailPopup",popup);
                int unloaded=0;page.Unloaded+=(_,_)=>unloaded++;
                panel.RefreshContributions();panel.UpdateLayout();await NextLayout();
                Check("host refresh preserves the usage view and current model scroll instance",ReferenceEquals(page,((Dictionary<string,FrameworkElement>)Field(panel,"_viewElements")!)["brimdeck.usage.page"])&&ReferenceEquals(scroll,Field(page,"_modelScroll"))&&unloaded==0);
                Check("host refresh does not close or recreate an active usage editor",ReferenceEquals(popup,Field(page,"_detailPopup"))&&ReferenceEquals(editor,popup.Content)&&editor.Text=="retained editing draft");
                Set(page,"_detailPopup",null);popup.Close();Invoke(page,"ShowModelDetails",false);((IDesktopPageLayout)page).ArrangePage(520,200,36);panel.UpdateLayout();await NextLayout();
                Check("returning from models restores the original leading pager",!replacement.IsVisible&&applicationPages.IsVisible);
                ((IDesktopPageLayout)page).ArrangePage(page.ActualWidth,200,36);panel.RefreshContributions();panel.UpdateLayout();await NextLayout();
                var anchor=(Button)Field(page,"SyncButton")!;
                var bar=toolbar.Children[0];
                var menu=new ContextMenu();menu.Items.Add(new MenuItem{Header="Fixture item"});
                int fits=0;panel.ShowRegisteredToolbarMenu(anchor,menu,()=>fits++);await NextLayout();PauseMenuWatch(panel);
                Check("common menu callback keeps the original source button and performs fitting",menu.IsOpen&&ReferenceEquals(anchor,Field(panel,"_activeToolbarAnchor"))&&fits>=1);
                var draft=app.Settings.Copy();draft.Width+=10;Set(panel,"_resizeDraft",draft);Invoke(panel,"RequestShellLayout",true);panel.UpdateLayout();await NextLayout();PauseMenuWatch(panel);
                Console.WriteLine($"RESIZE bar={ReferenceEquals(bar,toolbar.Children[0])} button={ReferenceEquals(anchor,Field(page,"SyncButton"))} active={ReferenceEquals(anchor,Field(panel,"_activeToolbarAnchor"))} open={menu.IsOpen}");
                Check("resize within the same toolbar fit keeps button and open menu instances",ReferenceEquals(bar,toolbar.Children[0])&&ReferenceEquals(anchor,Field(page,"SyncButton"))&&ReferenceEquals(anchor,Field(panel,"_activeToolbarAnchor"))&&menu.IsOpen);
                Set(panel,"_resizeDraft",null);Invoke(panel,"RequestShellLayout",true);panel.UpdateLayout();
                Rect menuBounds=(Rect)Field(panel,"_toolbarMenuBounds")!;
                var at=new Rect(anchor.PointToScreen(new()),anchor.PointToScreen(new Point(anchor.ActualWidth,anchor.ActualHeight)));
                var bridge=new Point(Math.Clamp(at.Left+at.Width/2,menuBounds.Left,menuBounds.Right),Math.Min(at.Bottom,menuBounds.Top)+Math.Abs(menuBounds.Top-at.Bottom)/2);
                Set(panel,"_toolbarMenuOutside",DateTimeOffset.UtcNow.AddSeconds(-3));Invoke(panel,"CheckToolbarMenuPointer",bridge,false);
                Check("pointer bridge cancels an expired outside deadline",menu.IsOpen&&Field(panel,"_toolbarMenuOutside") is null);
                long closing=Environment.TickCount64;menu.IsOpen=false;await NextLayout();
                Check("closing a toolbar menu grants the original minimum 250ms return grace",(long)Field(panel,"_pageSwitchUntil")!>=closing+250&&panel.Expanded);
                panel.ShowRegisteredToolbarMenu(anchor,menu,null);await NextLayout();PauseMenuWatch(panel);
                Invoke(panel,"CheckToolbarMenuPointer",new Point(-30000,-30000),true);
                Check("an outside press closes toolbar menu and expanded shell immediately",!menu.IsOpen&&!panel.Expanded);
                OpenPinned(panel);panel.UpdateLayout();await NextLayout();
                page=((Dictionary<string,FrameworkElement>)Field(panel,"_viewElements")!)["brimdeck.usage.page"];anchor=(Button)Field(page,"SyncButton")!;
                panel.ShowRegisteredToolbarMenu(anchor,menu,null);await NextLayout();PauseMenuWatch(panel);
                var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(panel),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};menu.RaiseEvent(escape);
                Check("Escape dismisses both common toolbar menu and expanded shell",escape.Handled&&!menu.IsOpen&&!panel.Expanded);
                var dialog=new Window();new DesktopDialogServices().ApplyAppearance(dialog,SettingsTheme.Dark);
                Check("generic native dialogs resolve their compiled common button resource",dialog.FindResource("ControlDialogButton") is Style{TargetType:var targetType}&&targetType==typeof(Button));
                Check("generic native dialogs retain opaque ClearType and custom chrome",BrimDeck.TextClarity.GetClearType(dialog)&&dialog.WindowStyle==WindowStyle.None&&!dialog.AllowsTransparency&&WindowChrome.GetWindowChrome(dialog) is not null);dialog.Close();
                await CheckShellInteraction(panel,app);
                await CheckTextInput(panel);
                await ShelfHostChecks.Run(panel,app,Check);
                await DropRelayHostChecks.Run(panel,app,Check);
                await CheckPresentationPolicy(panel,app);
                Console.WriteLine($"{_passed} generic toolbar integration checks passed.");app.ExitApplication();
            }
            catch(Exception error){failed=true;Console.Error.WriteLine(error);app.Shutdown(1);}
        },DispatcherPriority.ApplicationIdle);
        int result=app.Run();
        if(temporary.FullName.StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase)&&temporary.Name.StartsWith("BrimDeck-toolbar-",StringComparison.Ordinal))temporary.Delete(true);
        return failed?1:result;
    }
    private static async Task CheckRegisteredNavigation(RegisteredPanelWindow panel,App app)
    {
        var original=app.Settings.Copy();
        try
        {
            async Task Select(string id)
            {
                Invoke(panel,"SelectPage",id);panel.UpdateLayout();await NextLayout();
                var shell=Field(panel,"_shell")!;
                var toolbar=(Panel)shell.GetType().GetProperty("ToolbarHost",Private)!.GetValue(shell)!;
                var selected=Walk(toolbar).OfType<Button>().Single(button=>AutomationProperties.GetAutomationId(button)=="panel.page."+id);
                var capsule=(Border)Field(panel,"_pageCapsule")!;
                var shift=(TranslateTransform)Field(panel,"_capsuleShift")!;
                var at=selected.TranslatePoint(new Point(),(UIElement)capsule.Parent).X;
                Check("registered capsule follows selected page width and header height: "+id,Math.Abs(capsule.Width-selected.Width)<.01&&Math.Abs(capsule.Height-selected.Height)<.01);
                Check("registered capsule uses the current page position without animating layout: "+id,Math.Abs((double)shift.GetAnimationBaseValue(TranslateTransform.XProperty)-at)<.5&&!capsule.HasAnimatedProperties);
            }
            await Select("brimdeck.shelf.page");
            var reordered=app.Settings.Copy();
            reordered.ContributionLayout[nameof(DeckSettings.PageOrder)]=new System.Text.Json.Nodes.JsonArray("brimdeck.shelf.page","brimdeck.usage.page");
            app.UpdateSettings(reordered);await NextLayout();
            Check("registered page order follows contribution IDs",panel.VisiblePageIds.SequenceEqual(new[]{"brimdeck.shelf.page","brimdeck.usage.page"}));
            await Select("brimdeck.usage.page");
            int loaded=0;
            DispatcherHookEventHandler count=(_,e)=>{if(e.Operation.Priority==DispatcherPriority.Loaded&&++loaded>32)throw new InvalidOperationException("Registered navigation repeatedly posts Loaded work.");};
            panel.Dispatcher.Hooks.OperationPosted+=count;
            try
            {
                panel.Hide();for(int i=0;i<20;i++)panel.RefreshContributions();await NextLayout();
                Check("hidden registered navigation yields with a bounded Loaded queue",loaded<=32);
            }
            finally{panel.Dispatcher.Hooks.OperationPosted-=count;panel.Show();}
            Invoke(panel,"SetExpanded",false);panel.RefreshContributions();panel.UpdateLayout();await NextLayout();
            var shell=Field(panel,"_shell")!;
            var compact=(Panel)shell.GetType().GetProperty("CompactHost",Private)!.GetValue(shell)!;
            Check("collapsed registered panel runs its production row compositor",compact.Children.Cast<FrameworkElement>().Any(child=>child.GetType().Name=="CompactRowPanel"&&double.IsFinite(child.ActualWidth)&&child.ActualWidth>0));
            Check("production compact compositor mounts the actual clock package view",Walk(compact).OfType<FrameworkElement>().Any(view=>view.GetType().Name=="ClockFace"&&view.GetType().Assembly!=typeof(App).Assembly));
        }
        finally{app.UpdateSettings(original);await NextLayout();}
    }

    // Actual WPF/native geometry with supplied pointer samples; this does not inject OS input.
    private static async Task CheckShellInteraction(RegisteredPanelWindow panel,App app)
    {
        var shell=Field(panel,"_shell")!;
        var stage=(FrameworkElement)shell.GetType().GetProperty("Stage",Private|BindingFlags.Public)!.GetValue(shell)!;
        foreach(var edge in Enum.GetValues<ScreenEdge>())
        {
            var draft=app.Settings.Copy();draft.Style=CompactStyle.Notch;draft.NotchEdge=edge;draft.GripDoubleClick=GripDoubleClick.AutoWidth;
            Set(panel,"_resizeDraft",draft);Invoke(panel,"SetExpanded",false);Invoke(panel,"RequestShellLayout",true);panel.UpdateLayout();await ShellSettled(shell);
            var box=(DipRect)Invoke(panel,"ResizeIslandBox")!;
            ResizeEdges Hit(double x,double y)=>(ResizeEdges)Invoke(panel,"TrackResize",stage.PointToScreen(new Point(x,y)))!;
            Check($"{edge} collapsed native geometry hits both end grips",Hit(box.X,box.Y+box.Height/2).HasFlag(ResizeEdges.Left)&&Hit(box.Right,box.Y+box.Height/2).HasFlag(ResizeEdges.Right));
            OpenPinned(panel);panel.UpdateLayout();await NextLayout();box=(DipRect)Invoke(panel,"ResizeIslandBox")!;
            double header=(double)panel.GetType().GetProperty("ResizeHeaderHeight",Private)!.GetValue(panel)!;
            double sideY=Math.Min(box.Bottom-30,box.Y+header+20);
            Check($"{edge} expanded native geometry hits sides and bottom",Hit(box.X,sideY).HasFlag(ResizeEdges.Left)&&Hit(box.Right,sideY).HasFlag(ResizeEdges.Right)&&Hit(box.X+box.Width/2,box.Bottom).HasFlag(ResizeEdges.Bottom));
        }
        Check("shell exposes no collapse button",!Walk(panel).OfType<Button>().Any(button=>button.Content is string text&&(text=="收起"||text=="Collapse")||AutomationProperties.GetName(button) is "收起" or "Collapse"));
        Set(panel,"_resizeDraft",null);Invoke(panel,"SetExpanded",false);panel.UpdateLayout();await ShellSettled(shell);
        (Field(panel,"_pointerTimer") as DispatcherTimer)!.Stop();
        var interaction=(PanelInteraction)Field(panel,"_interaction")!;interaction.Reset();
        long now=Environment.TickCount64;var options=new PanelInteractionOptions(OpenDelay:0,CloseDelay:0);
        interaction.Sample(now,new PanelPointerSample(InsideCompact:true),options);
        var hoverAction=interaction.Sample(now+1,new PanelPointerSample(InsideCompact:true),options);Invoke(panel,"ApplyInteraction",hoverAction);panel.UpdateLayout();await NextLayout();
        var expanded=(FrameworkElement)shell.GetType().GetProperty("ExpandedHost",Private)!.GetValue(shell)!;
        Console.WriteLine($"HOVER action={hoverAction} expanded={panel.Expanded} controller={interaction.Expanded} opacity={expanded.Opacity} settingsAnimations={panel.Settings.Animations} timer={((DispatcherTimer)Field(panel,"_pointerTimer")!).IsEnabled}");
        Check("actual shell opens from a compact hover sample",panel.Expanded&&expanded.Opacity>.99);
        Invoke(panel,"ApplyInteraction",interaction.Sample(now+2,new PanelPointerSample(InsideOpen:true),options));
        Invoke(panel,"ApplyInteraction",interaction.Sample(now+3,new PanelPointerSample(),options));
        Invoke(panel,"ApplyInteraction",interaction.Sample(now+4,new PanelPointerSample(),options));panel.UpdateLayout();await NextLayout();
        await ShellSettled(shell);
        var compact=(FrameworkElement)shell.GetType().GetProperty("CompactHost",Private)!.GetValue(shell)!;
        Console.WriteLine($"LEAVE expanded={panel.Expanded} controller={interaction.Expanded} opacity={compact.Opacity} style={panel.RenderStyle}");
        Check("actual shell closes after a genuine pointer leave",!panel.Expanded&&compact.Opacity>.99);
    }
    private static void OpenPinned(RegisteredPanelWindow panel)
    {
        var interaction=(PanelInteraction)Field(panel,"_interaction")!;
        Invoke(panel,"ApplyInteraction",interaction.Open(PanelOpenSource.Hotkey));
    }
    private static async Task CheckTextInput(RegisteredPanelWindow panel)
    {
        Invoke(panel,"SelectPage","brimdeck.usage.page");await NextLayout();
        var host=(Panel)((IDictionary)Field(panel,"_viewElements")!)["brimdeck.usage.page"]!;
        var editor=new TextBox{Text="Pointer typing fixture"};host.Children.Add(editor);
        var keys=Field(panel,"_keyboard")!;
        editor.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});
        await NextLayout();
        Check("normal page typing activates its editor without acquiring a hotkey keyboard lease",!(bool)keys.GetType().GetProperty("Holding")!.GetValue(keys)!);
        Invoke(keys,"Take");
        editor.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent});await NextLayout();
        Check("normal page typing preserves an existing hotkey keyboard lease",(bool)keys.GetType().GetProperty("Holding")!.GetValue(keys)!);
        host.Children.Remove(editor);Invoke(panel,"SetExpanded",false);await NextLayout();
    }
    private static async Task CheckPresentationPolicy(RegisteredPanelWindow panel,App app)
    {
        Invoke(panel,"SelectPage","brimdeck.usage.page");await NextLayout();
        FrameworkElement Current()=>(FrameworkElement)((IDictionary)Field(panel,"_viewElements")!)["brimdeck.usage.page"]!;
        var old=Current();Invoke(old,"ShowModelDetails",true);Set(old,"_days",7);
        var settings=app.Settings.Copy();settings.Animations=!settings.Animations;
        app.UpdateSettings(settings);await NextLayout();
        Check("shared presentation changes invalidate a retained page even when its own settings are unchanged",!ReferenceEquals(old,Current()));
        Check("rebuilding the usage page preserves its model-detail mode and selected period",(bool)Field(Current(),"_details")!&&(int)Field(Current(),"_days")! ==7);
        Invoke(panel,"SetExpanded",false);await NextLayout();
    }
    private static void Check(string label,bool value){if(!value)throw new InvalidOperationException(label);Console.WriteLine("PASS "+label);_passed++;}
    private static object? Field(object target,string name)=>target.GetType().GetField(name,Private)!.GetValue(target);
    private static void Set(object target,string name,object? value)=>target.GetType().GetField(name,Private)!.SetValue(target,value);
    private static object? Invoke(object target,string name,params object[] values)
    {
        var method=target.GetType().GetMethod(name,Private|BindingFlags.Public)!;
        return method.Invoke(target,method.GetParameters().Select((parameter,index)=>index<values.Length?values[index]:parameter.DefaultValue).ToArray());
    }
    private static async Task ShellSettled(object shell)
    {
        long until=Environment.TickCount64+2500;
        while(Field(shell,"_pendingEdge") is not null&&Environment.TickCount64<until)await Task.Delay(10);
        Check("native shell completed its three-frame edge transfer",Field(shell,"_pendingEdge") is null);
        await NextLayout();
    }
    private static Task NextLayout()=>Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle).Task;
    private static void PauseMenuWatch(RegisteredPanelWindow panel){(Field(panel,"_toolbarMenuWatch") as DispatcherTimer)?.Stop();(Field(panel,"_toolbarMenuPress") as IDisposable)?.Dispose();Set(panel,"_toolbarMenuPress",null);}
    private static IEnumerable<DependencyObject> Walk(DependencyObject item){yield return item;foreach(var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>())foreach(var inner in Walk(child))yield return inner;}
}
