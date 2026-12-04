using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BrimDeck;
using BrimDeck.PluginHost;
using BrimDeck.PluginSdk;
using static RendererDesktopHarness;

internal static partial class ExternalPluginPresentationChecks
{
    internal static int Run(string output)=>RendererDesktopHarness.Run(output,async(app,panel,token)=>
    {
        foreach(string id in new[]{"example.editor","sample.studio"})
        {
            string payload=Path.Combine(output,id+"-payload");Directory.CreateDirectory(payload);
            foreach(string file in Directory.GetFiles(Path.GetFullPath("tests/ExternalWorkerFixture/bin/Release/net10.0")))File.Copy(file,Path.Combine(payload,Path.GetFileName(file)),true);
            File.WriteAllText(Path.Combine(payload,"fixture-mode.txt"),"renderer");
            var manifest=Manifest(id) with {Entry="ExternalWorkerFixture.exe"};
            string archive=Path.Combine(output,id+".brimplugin");PackageArchive.Pack(manifest,payload,archive);
            var preview=app.PreviewExternalPackage(archive);await app.ImportExternalPackageAsync(archive,preview.Digest);
            app.ShowExternalPage(id+".page","source");
            HoldExpandedPanel(panel);
            await Until(()=>Walk(panel).OfType<ExternalPluginPage>().Any(p=>p.Ready),token);
            await AcquireKeyboard(panel,token);
            var page=Walk(panel).OfType<ExternalPluginPage>().Single();
            var source=Find<TextBox>(page,"source");var target=Find<TextBox>(page,"target");
            panel.Deactivated+=(_,_)=>Console.WriteLine("Native test deactivated; foreground="+BrimDeck.Native.PasteInput.Foreground);
            source.LostKeyboardFocus+=(_,args)=>Console.WriteLine("Native input focus moved to "+args.NewFocus+"; foreground="+BrimDeck.Native.PasteInput.Foreground);
            Activate(panel,source);await Until(()=>panel.IsActive&&source.IsKeyboardFocused,token);
            Check(target.IsReadOnly&&Math.Abs(source.ActualWidth-target.ActualWidth)<1,"actual host has equal independently scrollable native editors");
            Check(source.TranslatePoint(new Point(0,source.ActualHeight),page).Y<=page.ActualHeight+1,"native editor viewport fits the host content region without clipped rows");
            string instance=Field<string>(page,"_instance");var session=app.Plugins!.GetPackageProvider<ExternalPluginSession>(id)!;
            int changes=0;session.StateReceived+=message=>{if(message.PageInstanceId==instance)changes++;};
            source.Text="Native input 中文 retained selection";
            await Until(()=>target.Text=="Stream: Native input 中文 retained selection",token);
            await page.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            // Foreground ownership is an explicit precondition of the appearance test.
            // Restore it after asynchronous fixture startup, then observe the refresh itself.
            panel.TakeHotkeyKeyboard();source.Focus();System.Windows.Input.Keyboard.Focus(source);
            await Until(()=>panel.IsActive&&source.IsKeyboardFocused,token);
            await page.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Console.WriteLine($"Native settled state: expanded={panel.Expanded}, timer={Field<System.Windows.Threading.DispatcherTimer>(panel,"_pointerTimer").IsEnabled}, keyboard={panel.KeyboardHeld}, cursor={BrimDeck.Native.WindowsHost.Cursor()}");
            Check(panel.IsActive&&source.IsKeyboardFocused,"native source owns settled foreground keyboard focus before theme change");
            OwnForeground(panel);
            source.Select(3,7);target.ScrollToHome();int selection=source.SelectionStart;
            app.Settings.PanelTheme="light";panel.Refresh();await Task.Delay(150,token);
            Console.WriteLine($"Theme focus diagnostic: same={ReferenceEquals(page,Walk(panel).OfType<ExternalPluginPage>().Single())}, focus={source.IsKeyboardFocused}, selection={source.SelectionStart}/{source.SelectionLength}, active={panel.IsActive}, focused={System.Windows.Input.Keyboard.FocusedElement}");
            Check(ReferenceEquals(page,Walk(panel).OfType<ExternalPluginPage>().Single())&&source.IsKeyboardFocused&&source.SelectionStart==selection&&source.SelectionLength==7,"theme retains actual focused editor and selection");
            Check(changes>=3,"actual native page consumes multiple stream increments");
            source.Text=string.Join('\n',Enumerable.Range(0,60).Select(i=>"Long streaming paragraph "+i));
            await Until(()=>target.Text=="Stream: "+source.Text,token);
            panel.TakeHotkeyKeyboard();source.Focus();System.Windows.Input.Keyboard.Focus(source);
            await page.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            source.Select(4,8);target.Select(10,7);target.ScrollToVerticalOffset(70);source.ScrollToVerticalOffset(50);
            await page.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            double sourceOffset=source.VerticalOffset,targetOffset=target.VerticalOffset;
            Check(sourceOffset>0&&targetOffset>0,"native editor scroll preservation starts from nonzero independent offsets");
            await session.PageMessageAsync(new(id+".page",instance,"click","fixture-append",Generation:Field<long>(page,"_generation")),token);
            await Until(()=>target.Text.EndsWith("Additional streamed line"),token);
            Check(source.IsKeyboardFocused&&source.SelectionStart==4&&source.SelectionLength==8&&target.SelectionStart==10&&target.SelectionLength==7&&Math.Abs(source.VerticalOffset-sourceOffset)<1&&Math.Abs(target.VerticalOffset-targetOffset)<1,"stream append retains foreground focus selection and both scroll offsets");
            await session.PageMessageAsync(new(id+".page",instance,"click","fixture-reset",Generation:Field<long>(page,"_generation")),token);
            await Until(()=>source.Text.StartsWith("Good design"),token);source.ScrollToHome();target.ScrollToHome();
            foreach(var (name,width) in new[]{("standard-light",700d),("compact-light",530d),("narrow-light",360d),("wide-light",840d)})
            {
                RegistrationViews.Layout(app.Settings,id+".page",true)!["width"]=width;panel.Refresh();await Task.Delay(150,token);
                Activate(panel,source);await Task.Delay(100,token);Capture(panel,Path.Combine(output,id+"-"+name+".png"));
                Check(Math.Abs(source.ActualWidth-target.ActualWidth)<1,"actual native two-column layout at "+width);
            }
            app.Settings.PanelTheme="dark";
            foreach(var (name,width) in new[]{("standard-dark",700d),("compact-dark",530d)})
            {RegistrationViews.Layout(app.Settings,id+".page",true)!["width"]=width;panel.Refresh();await Task.Delay(150,token);Capture(panel,Path.Combine(output,id+"-"+name+".png"));}
            var pending=new List<PluginMessage>();
            void Collect(PluginMessage message){if(message.PageInstanceId==instance)pending.Add(message);}
            typeof(ExternalPluginPage).GetMethod("Unsubscribe",Private)!.Invoke(page,null);session.StateReceived+=Collect;
            long generation=Field<long>(page,"_generation");
            await session.PageMessageAsync(new(id+".page",instance,"edit","source","Recovered snapshot",generation),token);
            await session.PageMessageAsync(new(id+".page",instance,"click","capture",Generation:generation),token);
            session.StateReceived-=Collect;typeof(ExternalPluginPage).GetMethod("Subscribe",Private)!.Invoke(page,null);
            await (Task)typeof(ExternalPluginPage).GetMethod("ReceiveStateAsync",Private)!.Invoke(page,[pending.Last()])!;
            Check(target.Text.StartsWith("Service unavailable")&&Find<Button>(page,"capture").Visibility==Visibility.Collapsed,"sequence gap recovers text tone and visibility from authoritative snapshot");
            RegistrationViews.Layout(app.Settings,id+".page",true)!["width"]=700d;
            foreach(string theme in new[]{"light","dark"})
            {app.Settings.PanelTheme=theme;panel.Refresh();await Task.Delay(200,token);Capture(panel,Path.Combine(output,id+"-error-"+theme+".png"));}
            panel.SetExpanded(false);app.ShowExternalPage(id+".page","source");await Until(()=>page.Ready,token);
            Check(ReferenceEquals(page,Walk(panel).OfType<ExternalPluginPage>().Single())&&target.Text.StartsWith("Service unavailable"),"hide and reattach retain native state");
            Find<Button>(page,"settings").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await Until(()=>app.Windows.OfType<SettingsWindow>().Any(),token);
            var settings=app.Windows.OfType<SettingsWindow>().Single();
            foreach(var theme in new[]{BrimDeck.Core.SettingsTheme.Light,BrimDeck.Core.SettingsTheme.Dark})
            {app.Settings.Theme=theme;settings.Refresh(false);await Task.Delay(150,token);Activate(settings);await Task.Delay(100,token);Capture(settings,Path.Combine(output,id+"-settings-"+theme+".png"));}
            settings.Close();
            File.WriteAllText(Path.Combine(output,"native-dpi.txt"),Dpi(panel).ToString());
            await app.SetPluginEnabled(id,false);
        }
    });
}
