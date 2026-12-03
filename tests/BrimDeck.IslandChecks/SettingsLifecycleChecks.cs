using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

internal static class SettingsLifecycleChecks
{
    internal static async Task Check(App app,SettingsWindow window)
    {
        var runtime=app.Plugins!;
        var ids=System.IO.File.ReadAllLines(System.IO.Path.Combine(Environment.CurrentDirectory,"plugins","official.txt"))
            .Select(line=>line.Trim()).Where(line=>line.StartsWith("brimdeck.",StringComparison.Ordinal)).ToArray();
        Assert(ids.All(id=>runtime.Contributions.Any(item=>item.PluginId==id)),"all thirteen real packages activate in the settings fixture");
        var original=app.Settings.CurrentProfile;
        if(!app.Settings.Profiles.Any(profile=>profile.Id!=original))
        {
            var made=Guid.NewGuid();app.CreateProfile(made,false);await Idle();app.ChooseProfile(original);await Idle();
            app.FlushSettings();
            await (Task)typeof(App).GetField("_writing",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(app)!;
            var persisted=app.Store.Load();
            Assert(persisted.Profiles.Any(profile=>profile.Id==made)&&persisted.Profiles.Any(profile=>profile.Id==original),
                "the real profile action creates and persists the second profile used for isolation checks");
        }
        var other=app.Settings.Profiles.First(profile=>profile.Id!=original).Id;
        foreach(var id in ids)
        {
            Mark(id,null);Mark(id,original);Mark(id,other);
        }
        JsonObject? otherUsageBeforeReset=null;
        for(int page=0;page<25;page++)
        {
            if(page==3)
            {
                var changing=app.Settings.Copy();var defaults=new DeckSettings();
                changing.QuotaRingRemaining=!defaults.QuotaRingRemaining;changing.QuotaRingLetters=!defaults.QuotaRingLetters;
                changing.QuotaAlerts=!defaults.QuotaAlerts;changing.IncludeWsl=!defaults.IncludeWsl;
                changing.Apps=[new AppEntry{QuotaSource=ProviderId.Custom,Enabled=false,Script="function fetchUsage(){return [{title:'fixture',percent:25}];}"}];
                app.UpdateSettings(changing);otherUsageBeforeReset=PluginSettings.Read(app.Settings,"brimdeck.usage",other);
            }
            app.ShowPluginSettings("legacy:"+page,null);window.UpdateLayout();await Idle();
            Assert(!runtime.Plugins.Any(plugin=>plugin.Error is not null),"legacy:"+page+" builds real plugin controls without runtime view errors");
            Assert(app.Windows.OfType<SettingsWindow>().Single()==window
                && !Walk(window).OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button)=="settings.plugins" && Equals(button.Tag,"Selected")),
                "legacy:"+page+" stays on its settings page in the original main window");
            if(Walk(window).OfType<Button>().SingleOrDefault(button=>AutomationProperties.GetAutomationId(button)=="settings.reset") is{} reset)
            {
                var positive=app.Dispatcher.InvokeAsync(()=>
                {
                    var dialog=app.Windows.OfType<Window>().Single(candidate=>candidate!=window&&candidate.Title==Loc.T("恢复默认","Restore defaults"));
                    Walk(dialog).OfType<Button>().Single(button=>button.Content?.ToString()==Loc.T("恢复默认","Restore defaults")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                },DispatcherPriority.ApplicationIdle);
                reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await positive;await Idle();
                Assert(MarkersPresent(),"legacy:"+page+" reset preserves unknown package values and the other profile");
                if(page==3)
                {
                    var defaults=new DeckSettings();
                    Assert(app.Settings.QuotaRingRemaining==defaults.QuotaRingRemaining&&app.Settings.QuotaRingLetters==defaults.QuotaRingLetters
                        &&app.Settings.QuotaAlerts==defaults.QuotaAlerts&&app.Settings.IncludeWsl==defaults.IncludeWsl
                        &&app.Settings.Apps.Select(entry=>entry.QuotaSource).SequenceEqual(defaults.Apps.Select(entry=>entry.QuotaSource))
                        &&JsonNode.DeepEquals(otherUsageBeforeReset,PluginSettings.Read(app.Settings,"brimdeck.usage",other)),
                        "the real usage reset restores source defaults and ring behavior without resetting another profile");
                }
            }
        }
        app.ShowPluginSettings("legacy:3",null);await Idle();
        var originalUsage=PluginSettings.Read(app.Settings,"brimdeck.usage",original);
        app.ChooseProfile(other);await Idle();
        Assert(app.Settings.CurrentProfile==other&&app.Windows.OfType<SettingsWindow>().Single()==window,"normal profile selection retargets the existing settings window");
        var letters=Walk(window).OfType<CheckBox>().Single(box=>AutomationProperties.GetName(box)==Loc.T("环内显示首字母","Letter in the rings"));
        bool nextLetters=letters.IsChecked!=true;letters.IsChecked=nextLetters;await Idle();
        Assert(app.Settings.QuotaRingLetters==nextLetters&&JsonNode.DeepEquals(originalUsage,PluginSettings.Read(app.Settings,"brimdeck.usage",original)),
            "the normally retargeted usage form writes only the newly selected profile");
        app.ChooseProfile(original);await Idle();
        Assert(MarkersPresent(),"switching between real profiles retains both opaque settings scopes");
        foreach(var id in ids)
        {
            var settings=runtime.Contributions.FirstOrDefault(item=>item.PluginId==id&&item.Contribution.Kind==ContributionKind.Settings);
            var activation=runtime.Contributions.First(item=>item.PluginId==id).Activation;
            var descriptors=settings is null?[]:runtime.GetProvider<IDesktopSettingsPages>(settings.Contribution.Id,settings.Activation)?.SettingsPages(settings.Contribution.Id);
            string route=descriptors?.FirstOrDefault()?.Id??settings?.Contribution.Id??"settings.general";
            if(settings is not null&&descriptors is not {Count:0})app.ShowPluginSettings(route,null);
            await Idle();
            await app.SetPluginEnabled(id,false);await Idle();
            Assert(!runtime.Contributions.Any(item=>item.PluginId==id)&&window.IsVisible,"disabling "+id+" withdraws its real settings while retaining the main window");
            await app.SetPluginEnabled(id,true);await Idle();
            Assert(runtime.Contributions.Any(item=>item.PluginId==id&&item.Activation!=activation),"reactivating "+id+" creates a fresh contribution lifetime");
            if(settings is not null&&descriptors is not {Count:0})app.ShowPluginSettings(route,null);
            await Idle();Assert(MarkersPresent()&&app.PackageErrors.Count==0&&!runtime.Plugins.Any(plugin=>plugin.Error is not null),id+" reactivation preserves all plugin and profile state without package errors");
        }
        Console.WriteLine("PASS real package settings/reset/profile/withdrawal lifecycle");
        void Mark(string id,Guid? profile)
        {var value=PluginSettings.Read(app.Settings,id,profile);value["fixture.settings-lifecycle"]=id;PluginSettings.Write(app.Settings,id,profile,value);}
        bool MarkersPresent()=>ids.All(id=>new Guid?[]{null,original,other}.All(profile=>(string?)PluginSettings.Read(app.Settings,id,profile)["fixture.settings-lifecycle"]==id));
    }
    private static void Assert(bool condition,string text){if(!condition)throw new InvalidOperationException(text);Console.WriteLine("PASS "+text);}
    private static async Task Idle(){await Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);await Task.Delay(10);}
    private static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var nested in Walk(child))yield return nested;}
}
