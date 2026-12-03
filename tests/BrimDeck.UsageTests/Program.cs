using System.IO;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
using BrimDeck.Usage;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var directory = Directory.CreateTempSubdirectory("BrimDeck-price-settings-");
        using var lifetime = new CancellationTokenSource();
        var plugin = new UsagePlugin();
        try
        {
            if (args is ["--native-trae"]) { NativeTraeChecks.Run(directory.FullName); return 0; }
            var opaqueSource=new DeckSettings();
            var opaqueBag=PluginSettings.Read(opaqueSource,"brimdeck.usage",null);
            var opaqueApps=JsonSerializer.SerializeToNode(opaqueSource.Apps)!.AsArray();opaqueApps[0]!["futureSourceField"]=17;opaqueBag[nameof(DeckSettings.Apps)]=opaqueApps;
            PluginSettings.Write(opaqueSource,"brimdeck.usage",null,opaqueBag);
            var typedName=opaqueSource.Apps[0].Name;
            Check((int?)PluginSettings.Read(opaqueSource,"brimdeck.usage",null)[nameof(DeckSettings.Apps)]?[0]?["futureSourceField"]==17,"normal typed source access retains nested opaque entry fields");
            DesktopAccountChecks.Run(directory.FullName);
            var preferences = ((IThemePreferencesProvider)plugin).ThemePreferences;
            var themeSettings = new DeckSettings();
            themeSettings.Apps[0].ThemeColor = "#123456";
            var choices = new ThemeChoices();
            preferences.Capture(themeSettings, choices);
            themeSettings.Apps[0].ThemeColor = "";
            Check(preferences.GetType().Assembly == typeof(UsagePlugin).Assembly && typeof(DeckSettings).Assembly.GetType(preferences.GetType().FullName!) == null &&
                preferences.Restore(themeSettings, choices) &&
                themeSettings.Apps[0].ThemeColor == "#123456" && !choices.Contains(nameof(ThemeChoices.ClockStyle)) &&
                !themeSettings.PluginValues.ContainsKey("brimdeck.clock"), "the usage package restores app colors independently of the clock");
            Check(new[] { typeof(Pricing), typeof(UsageLastSeen), typeof(ProviderCatalog), typeof(MetricParser), typeof(IUsageReader), typeof(ProviderSnapshot) }
                .All(type => type.Assembly.GetName().Name == "BrimDeck.Usage.Readers"),
                "provider catalog, metrics, snapshots, reader, prices and persistence ship only in the usage package");
            Check(typeof(ConfiguredProviders).Assembly.GetName().Name == "BrimDeck.Usage.Readers"
                && !typeof(DeckSettings).Assembly.GetReferencedAssemblies().Any(reference => reference.Name == "Jint"),
                "the provider script engine belongs to the private reader assembly");
            using (var scripts = new ConfiguredProviders())
            {
                var result = scripts.TestAsync(ScriptEntry()).GetAwaiter().GetResult();
                Check(result.Snapshot.Metrics.SingleOrDefault()?.UsedPercent == 25, "the custom quota script runs offline");
            }
            if (args is [var stage]) CheckPackageScript(stage, directory.FullName);
            using (var legacy = new Pricing(directory.FullName))
                Check(legacy.TrySetManual("legacy-priced-fixture", new TokenPrices(.000001m, .000002m, .000003m, .000004m, .000005m),
                    replaceExisting: false, out _), "fixture saves in the legacy file format");
            var context = new TestContext(lifetime.Token);
            plugin.Activate(context);
            Check((object)plugin is IDesktopSettingsPages,
                "usage declares the original quota and model-price navigation pages");
            var navigation = (IDesktopSettingsPages)(object)plugin;
            var quotaPage = navigation.SettingsPages("brimdeck.usage.settings").Single();
            var pricesPage = navigation.SettingsPages("brimdeck.usage.prices").Single();
            Check(quotaPage.Group == "usage" && quotaPage.LegacyAliases.Contains("legacy:3")
                && pricesPage.Group == "prices" && pricesPage.LegacyAliases.Contains("legacy:4"),
                "usage navigation keeps distinct old routes without changing settings ownership");
            Check(context.Contributions.Any(entry => entry.Id == "brimdeck.usage.prices" && entry.Kind == ContributionKind.Settings),
                "model prices register a standalone settings contribution");
            var usageSettings=new DeckSettings();
            context.Written=(profile,value)=>
            {
                if(profile is not null)return;
                if(value?[nameof(DeckSettings.UsageAutoSync)] is System.Text.Json.Nodes.JsonValue enabled&&enabled.TryGetValue<bool>(out var flag))usageSettings.UsageAutoSync=flag;
                if(value?[nameof(DeckSettings.Apps)] is JsonArray apps)usageSettings.Apps=apps.Deserialize<List<AppEntry>>()!;
            };
            context.WriteSettings(null,new JsonObject {[nameof(DeckSettings.Apps)]=JsonSerializer.SerializeToNode(usageSettings.Apps)});
            var quotaNotices=new List<BrimDeck.Core.Notices.NoticeInput>();
            var sourceSecrets=new MemorySecrets();
            plugin.Bind(new UsageEnvironment(directory.FullName, Dispatcher.CurrentDispatcher, sourceSecrets,
                () => usageSettings, () => false, input => quotaNotices.Add(input)));
            var palette = PanelThemes.Build(PanelThemes.Dark, new PanelThemeFile());
            var font = new FontFamily("Segoe UI");
            var controls = new TestControls();
            var request = new DesktopViewRequest([], 1, palette, false, null, (color, _) => color, font, _ => font)
            { Controls = controls };
            var usagePage = plugin.CreateView("brimdeck.usage.page",request)!;
            Check(usagePage is Grid && usagePage is IDesktopPageLayout,
                "the expanded usage page uses the original fitted column presenter");
            CheckUsagePage(plugin,usagePage,request,usageSettings);
            CheckSourceSettings(plugin,request,context,usageSettings,controls,sourceSecrets);
            CheckOriginalSourceForms(plugin,request,context,usageSettings,sourceSecrets);
            CheckQuotaNoticeMarks(plugin,usageSettings,palette,quotaNotices);
            var view = plugin.CreateView("brimdeck.usage.prices", request)!;
            var previewWindow = new Window { Content=view,Width=760,Height=780,Left=-10000,Top=-10000,ShowActivated=false,ShowInTaskbar=false };
            previewWindow.Show(); previewWindow.UpdateLayout();
            T Control<T>(string id) where T : FrameworkElement => Descendants(view).Concat(controls.Dialog is null ? [] : Descendants(controls.Dialog.Content as DependencyObject ?? controls.Dialog)).OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);
            void Click(string id) => Control<Button>(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var search = Control<TextBox>("usage.prices.search");
            var models = Control<DataGrid>("usage.prices.catalog");
            Check(models.RowHeight == 50 && models.Height >= 220 && !Descendants(view).OfType<TextBox>().Any(field => AutomationProperties.GetAutomationId(field) == "usage.prices.model"),
                "model prices keep the original fifty-DIP rows and move editing out of the page");
            search.Text = "legacy-priced";
            Check(models.Items.Count == 1, "the catalog search finds the price saved before migration");
            models.SelectedIndex = 0;
            models.Measure(new Size(690, 422)); models.Arrange(new Rect(0, 0, 690, 422)); models.UpdateLayout();
            var rendered = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => rendered.Continue=false); Dispatcher.PushFrame(rendered);
            models.UpdateLayout();
            Visuals(models).OfType<Button>().Single(button => AutomationProperties.GetName(button) == Loc.T("编辑模型价格", "Edit model price"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var model = Control<TextBox>("usage.prices.model");
            var input = Control<TextBox>("usage.prices.input");
            var output = Control<TextBox>("usage.prices.output");
            var read = Control<TextBox>("usage.prices.cache-read");
            var write = Control<TextBox>("usage.prices.cache-write");
            var hour = Control<TextBox>("usage.prices.cache-write-hour");
            Check(model.IsReadOnly && model.Text == "legacy-priced-fixture" && input.Text == "1" && hour.Text == "5",
                "existing rows use the original model ID and display USD per million tokens");
            input.Text = "4.125";
            read.Text = "";
            Click("usage.prices.save");
            Check(plugin.Prices.Find(model.Text)?.Prices == new TokenPrices(.000004125m, .000002m, null, .000004m, .000005m),
                "existing prices edit in place and blank cache prices stay unset");

            Click("usage.prices.add");
            model = Control<TextBox>("usage.prices.model"); input = Control<TextBox>("usage.prices.input"); output = Control<TextBox>("usage.prices.output");
            read = Control<TextBox>("usage.prices.cache-read"); write = Control<TextBox>("usage.prices.cache-write"); hour = Control<TextBox>("usage.prices.cache-write-hour");
            Check(!model.IsReadOnly, "the add action enables editing the model ID");
            model.Text = "fixture/new-model";
            input.Text = "not-a-price";
            output.Text = "8";
            Click("usage.prices.save");
            Check(plugin.Prices.Find(model.Text) is null && Control<TextBlock>("usage.prices.status").Text.Length > 0,
                "invalid prices are reported without saving a model");
            input.Text = "0";
            write.Text = "2.5";
            Click("usage.prices.save");
            using var reopened = new Pricing(directory.FullName);
            Check(reopened.Find("fixture/new-model")?.Prices == new TokenPrices(0, .000008m, null, .0000025m, null),
                "the new model survives reopening the original pricing store");
            Check(reopened.Find("legacy-priced-fixture")?.Prices.Input == .000004125m,
                "editing a legacy price preserves the rest of the store");
            previewWindow.Close();
            return 0;
        }
        finally
        {
            lifetime.Cancel();
            plugin.DisposeAsync().AsTask().GetAwaiter().GetResult();
            directory.Delete(recursive: true);
        }
    }

    private static AppEntry ScriptEntry() => new() { QuotaSource = ProviderId.Custom,
        Script = "function fetchUsage() { return [{ title: 'fixture reading', percent: 25 }]; }" };

    private static void CheckUsagePage(UsagePlugin plugin,FrameworkElement page,DesktopViewRequest request,DeckSettings settings)
    {
        var app=Application.Current??new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources["PanelKeyboardFocus"]=new Style();app.Resources["PanelOutsetKeyboardFocus"]=new Style();
        foreach(string key in new[]{"SegmentButton","ToolbarActionButton","PanelGlyphButton","PanelOutlineButton"})app.Resources[key]=new Style(typeof(Button));
        var replacement=plugin.CreateView("brimdeck.usage.page",request with {Group="toolbar.replacement",RelatedView=page})!;
        var right=plugin.CreateView("brimdeck.usage.page",request with {Group="toolbar.right",RelatedView=page})!;
        var frame=new Grid();frame.Children.Add(page);frame.Children.Add(replacement);frame.Children.Add(right);
        var window=new Window {Content=frame,Width=760,Height=240,Left=-10000,Top=-10000,ShowActivated=false,ShowInTaskbar=false};
        try
        {
            ((IDesktopPageLayout)page).ArrangePage(760,240,42);window.Show();window.UpdateLayout();
            var titles=Visuals(page).OfType<TextBlock>().Where(text=>AutomationProperties.GetAutomationId(text).StartsWith("quota-title-",StringComparison.Ordinal)).ToArray();
            Check(titles.Length==2&&titles.All(text=>text.FontSize==17)&&!Visuals(page).OfType<Expander>().Any(),
                "wide usage fits two original columns with default-tier typography rather than expanders");
            var sync=Visuals(right).OfType<Button>().Single(button=>AutomationProperties.GetName(button)==Loc.T("关闭自动同步","Turn off automatic sync"));
            sync.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!settings.UsageAutoSync&&AutomationProperties.GetName(sync)==Loc.T("开启自动同步","Turn on automatic sync"),
                "the quota toolbar sync action turns automatic collection off through package settings");
            sync.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(settings.UsageAutoSync,"the same paused sync action enables automatic collection again");
            var link=Visuals(page).OfType<Button>().First(button=>AutomationProperties.GetAutomationId(button).StartsWith("usage-1-",StringComparison.Ordinal));
            link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
            Check(replacement.Visibility==Visibility.Visible&&Visuals(page).OfType<TextBlock>().Any(text=>text.Text==Loc.T("所选时段暂无用量记录","No usage records in the selected period")||text.Text==Loc.T("所选应用的用量明细暂不可用","Usage details for the selected apps are not available yet")),
                "a real totals-row action opens original model details and replaces the common toolbar");
            Check(((IDesktopPageInteraction)page).Escape()&&replacement.Visibility==Visibility.Collapsed,
                "Escape returns from model details to the retained quota columns");
            ((IDesktopPageLayout)page).ArrangePage(280,140,36);window.UpdateLayout();
            Check(Visuals(page).OfType<TextBlock>().Where(text=>AutomationProperties.GetAutomationId(text).StartsWith("quota-title-",StringComparison.Ordinal)).All(text=>text.FontSize==14)
                &&!Visuals(page).OfType<Button>().Any(button=>AutomationProperties.GetAutomationId(button).StartsWith("usage-1-",StringComparison.Ordinal)),
                "a short narrow panel uses the original tiny tier and removes the totals footer");
        }
        finally{window.Close();}
    }
    private static void CheckSourceSettings(UsagePlugin plugin,DesktopViewRequest request,TestContext context,DeckSettings settings,TestControls controls,MemorySecrets secrets)
    {
        var global=context.ReadSettings(null)!.AsObject();var apps=global[nameof(DeckSettings.Apps)]!.AsArray();apps[0]!["futureUiState"]=17;context.WriteSettings(null,global);
        var view=plugin.CreateView("brimdeck.usage.settings",request)!;
        Guid id=settings.Apps[0].InstanceId;
        var picker=Descendants(view).OfType<Button>().Single(button=>AutomationProperties.GetAutomationId(button)=="quota-"+id.ToString("N"));
        Check(picker.Height==34&&picker.Tag is Popup,"quota sources use the original accessible button and grouped popup");
        var popup=(Popup)picker.Tag;
        Descendants(popup.Child).OfType<Button>().Single(button=>AutomationProperties.GetName(button)==Loc.T("选择 ","Select ")+ProviderCatalog.Name(ProviderId.OpenRouter))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(settings.Entry(id)?.QuotaSource==ProviderId.OpenRouter&&(int?)context.ReadSettings(null)?[nameof(DeckSettings.Apps)]?[0]?["futureUiState"]==17,
            "choosing a quota source updates its real entry and preserves unknown fields");
        var secret=Descendants(view).OfType<PasswordBox>().Single(field=>AutomationProperties.GetAutomationId(field)=="secret-"+id.ToString("N"));
        Check(secret.Parent is Grid&&Descendants(view).OfType<Button>().Any(button=>AutomationProperties.GetName(button)==Loc.T("显示密钥","Show key")),"provider credentials use the original masked field and reveal action");
        secret.Password="fixture-source-key";secret.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,secret,null){RoutedEvent=System.Windows.Input.Keyboard.LostKeyboardFocusEvent});
        Check(secrets.Read(id)=="fixture-source-key"&&settings.Entry(id)!.SecretRevision!=Guid.Empty&&(int?)context.ReadSettings(null)?[nameof(DeckSettings.Apps)]?[0]?["futureUiState"]==17,"leaving the original credential field encrypts its key and preserves opaque entry state");
        var target=Descendants(view).OfType<TextBox>().Single(field=>AutomationProperties.GetName(field).Contains(Loc.T("目标余额","target balance"),StringComparison.Ordinal));
        target.Text="125.345";target.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,target,null){RoutedEvent=System.Windows.Input.Keyboard.LostKeyboardFocusEvent});
        Check(settings.Entry(id)?.BalanceTarget==125.35m,"the restored target field saves rounded currency through the package store");
        target.Text="-7";target.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,target,null){RoutedEvent=System.Windows.Input.Keyboard.LostKeyboardFocusEvent});
        Check(settings.Entry(id)?.BalanceTarget==125.35m&&controls.StatusMessage.Length>0,"invalid quota targets retain the saved amount and report the original validation message");
        Descendants(view).OfType<Button>().Single(button=>AutomationProperties.GetAutomationId(button)=="offpeak-add-"+id.ToString("N"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(settings.Entry(id)?.OffPeak.Count==1,"the original off-peak add action persists a time period");
        var window=new Window {Content=view,Width=760,Height=780,Left=-10000,Top=-10000,ShowActivated=false,ShowInTaskbar=false};
        try
        {
            window.Show();window.UpdateLayout();
            var bar=Descendants(view).OfType<FrameworkElement>().Single(item=>AutomationProperties.GetAutomationId(item)=="offpeak-bar-0-"+id.ToString("N"));
            int start=settings.Entry(id)!.OffPeak[0].Start;
            bar.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(window)!,0,System.Windows.Input.Key.Right){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});
            Check(settings.Entry(id)!.OffPeak[0].Start!=start&&(int?)context.ReadSettings(null)?[nameof(DeckSettings.Apps)]?[0]?["futureUiState"]==17,
                "the original off-peak bar keyboard path commits its time without losing future entry data");
        }
        finally{window.Close();}
    }

    private static void CheckOriginalSourceForms(UsagePlugin plugin,DesktopViewRequest request,TestContext context,DeckSettings settings,MemorySecrets secrets)
    {
        var view=plugin.CreateView("brimdeck.usage.settings",request)!;Guid id=settings.Apps[0].InstanceId;
        void Select(ProviderId source)
        {
            var picker=Descendants(view).OfType<Button>().Single(button=>AutomationProperties.GetAutomationId(button)=="quota-"+id.ToString("N"));
            var popup=(Popup)picker.Tag;
            Descendants(popup.Child).OfType<Button>().Single(button=>AutomationProperties.GetName(button)==Loc.T("选择 ","Select ")+ProviderCatalog.Name(source)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        foreach(var source in new[]{ProviderId.Claude,ProviderId.GrokBot,ProviderId.Antigravity,ProviderId.MiMo,ProviderId.Doubao,ProviderId.Dola,ProviderId.WorkBuddy,ProviderId.WorkBuddyAi,ProviderId.Qianwen,ProviderId.QwenCloud,ProviderId.VolcengineArk,ProviderId.BytePlusArk})
        {
            Select(source);
            Check(settings.Entry(id)!.QuotaSource==source&&Descendants(view).OfType<FrameworkElement>().Any(element=>
                AutomationProperties.GetAutomationId(element).Contains("sign-in",StringComparison.Ordinal)||element is CheckBox box&&AutomationProperties.GetAutomationId(box).EndsWith(id.ToString("N"))),
                "original source-specific controls mount for "+source);
        }
        Select(ProviderId.VolcengineArk);
        var ak=Descendants(view).OfType<TextBox>().Single(field=>AutomationProperties.GetAutomationId(field)=="ak-"+id.ToString("N"));
        var sk=Descendants(view).OfType<PasswordBox>().Single(field=>AutomationProperties.GetAutomationId(field)=="secret-"+id.ToString("N"));
        secrets.Delete(id);ak.Text="fixture-access-key";sk.Password="fixture-secret-key";
        sk.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,sk,null){RoutedEvent=System.Windows.Input.Keyboard.LostKeyboardFocusEvent});
        var pair=VolcengineArkUsage.ParseStaticSecret(secrets.Read(id));
        Check(pair?.AccessKeyId=="fixture-access-key"&&pair.SecretAccessKey=="fixture-secret-key"&&settings.Entry(id)!.SecretRevision!=Guid.Empty,"original AK/SK fields store the actual provider's paired credential format");
        Select(ProviderId.Custom);
        var code=Descendants(view).OfType<FrameworkElement>().Single(element=>AutomationProperties.GetAutomationId(element)=="script-"+id.ToString("N"));
        Check(code.GetType().FullName=="ICSharpCode.AvalonEdit.TextEditor"&&code.Parent is Border {Height:210},"custom quotas use the original 210-DIP JavaScript editor");
        string script=ScriptEntry().Script;code.GetType().GetProperty("Text")!.SetValue(code,script);
        var test=Descendants(view).OfType<Button>().Single(button=>AutomationProperties.GetAutomationId(button)=="test-source-"+id.ToString("N"));
        var priorContext=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var wait=System.Diagnostics.Stopwatch.StartNew();
        while(!test.IsEnabled&&wait.Elapsed<TimeSpan.FromSeconds(8))
        {
            var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>frame.Continue=false);Dispatcher.PushFrame(frame);Thread.Sleep(5);
        }
        SynchronizationContext.SetSynchronizationContext(priorContext);
        Check(test.IsEnabled&&settings.Entry(id)!.Script==script&&Descendants(view).OfType<TextBlock>().Any(text=>text.Text.Contains(Loc.T(" 秒"," s"),StringComparison.Ordinal)),"the original test action commits edited code and displays its offline provider result");
        using(var server=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0))
        {
            server.Start();string origin="http://127.0.0.1:"+((System.Net.IPEndPoint)server.LocalEndpoint).Port;
            var site=Descendants(view).OfType<TextBox>().Single(field=>AutomationProperties.GetAutomationId(field)=="site-"+id.ToString("N"));
            var allow=Descendants(view).OfType<CheckBox>().Single(field=>AutomationProperties.GetAutomationId(field)=="allow-http-"+id.ToString("N"));
            allow.IsChecked=true;site.Text=origin;
            site.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,site,null){RoutedEvent=System.Windows.Input.Keyboard.LostKeyboardFocusEvent});
            string protocolScript="async function fetchUsage(ctx) { const r=await ctx.http.get(ctx.site+'/quota'); if(r.status!==200) throw new Error('fixture protocol denied'); return [{title:'fixture protocol quota',percent:r.json().percent}]; }";
            code.GetType().GetProperty("Text")!.SetValue(code,protocolScript);
            Task Serve(int status)=>Task.Run(async()=>
            {
                using var client=await server.AcceptTcpClientAsync();using var stream=client.GetStream();
                var buffer=new byte[4096];var requestText=new System.Text.StringBuilder();
                while(!requestText.ToString().Contains("\r\n\r\n",StringComparison.Ordinal))
                {int read=await stream.ReadAsync(buffer);if(read==0)throw new IOException("Fixture request ended early");requestText.Append(System.Text.Encoding.ASCII.GetString(buffer,0,read));}
                if(!requestText.ToString().StartsWith("GET /quota HTTP/",StringComparison.Ordinal))throw new InvalidOperationException("Unexpected fixture route");
                string body="{\"percent\":25}";var response=System.Text.Encoding.UTF8.GetBytes($"HTTP/1.1 {status} Fixture\r\nContent-Type: application/json\r\nContent-Length: {System.Text.Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}");await stream.WriteAsync(response);
            });
            void TestProtocol(int status)
            {
                var served=Serve(status);var previousContext=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                try
                {
                    test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));var timer=System.Diagnostics.Stopwatch.StartNew();
                    while((!test.IsEnabled||!served.IsCompleted)&&timer.Elapsed<TimeSpan.FromSeconds(10))
                    {var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>frame.Continue=false);Dispatcher.PushFrame(frame);Thread.Sleep(5);}
                    Check(test.IsEnabled&&served.IsCompletedSuccessfully,"original source test completes against isolated HTTP "+status+" fixture");
                }
                finally{SynchronizationContext.SetSynchronizationContext(previousContext);}
            }
            TestProtocol(200);
            Check(settings.Entry(id) is {AllowHttp:true} configured&&configured.Site==origin&&configured.Script==protocolScript,"original site and HTTP controls commit the actual source configuration before testing");
            TestProtocol(401);
            Check(Descendants(view).OfType<TextBlock>().Any(text=>text.Text.Contains("fixture protocol denied",StringComparison.Ordinal)),"provider refusal appears in the original failure state without dropping the configured source");
        }
        foreach(var source in new[]{ProviderId.Qoder,ProviderId.QoderCn})
        {
            string variable=QoderUsage.TokenSwitch(QoderUsage.For(source));string? previous=Environment.GetEnvironmentVariable(variable,EnvironmentVariableTarget.User);
            var picker=Descendants(view).OfType<Button>().Single(button=>AutomationProperties.GetAutomationId(button)=="usage-"+id.ToString("N"));
            var popup=(Popup)picker.Tag;
            Descendants(popup.Child).OfType<Button>().Single(button=>AutomationProperties.GetName(button)==Loc.T("选择 ","Select ")+ProviderCatalog.UsageName(source)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Descendants(view).OfType<Button>().Any(button=>AutomationProperties.GetAutomationId(button)=="qoder-tokens-"+(source==ProviderId.QoderCn?"cn":"global"))
                &&Environment.GetEnvironmentVariable(variable,EnvironmentVariableTarget.User)==previous,"Qoder statistics restore the original token-status action without changing user environment: "+source);
        }
        Check((int?)context.ReadSettings(null)?[nameof(DeckSettings.Apps)]?[0]?["futureUiState"]==17,"all original source forms retain future entry values");
    }

    private static void CheckQuotaNoticeMarks(UsagePlugin plugin,DeckSettings current,PanelPalette palette,List<BrimDeck.Core.Notices.NoticeInput> published)
    {
        var settings=current.Copy();var entry=settings.Apps[0];entry.ThemeColor="#AABBCC";settings.QuotaRingRemaining=false;
        var rise=new QuotaLevels.Rise(entry,new UsageMetric(MetricKind.Percent,"5-hour"){Id="five-hour"},42);
        plugin.GetType().GetMethod("PostQuotaNotice",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(plugin,[rise,settings]);
        var input=published.Last();
        Check(input.IconRef==$"quota:{entry.InstanceId:N}:42"&&input.Origin==BrimDeck.Core.Notices.NoticeOrigin.Internal,
            "quota notices publish the original persisted source/share icon reference");
        var notice=new BrimDeck.Core.Notices.Notice{Origin=input.Origin,AppKey=input.AppKey,IconRef=input.IconRef};
        var controls=System.Reflection.DispatchProxy.Create<IPanelControls,QuotaNoticeControls>();((QuotaNoticeControls)controls).Palette=palette;
        var source=(IDesktopNoticeMarkSource)plugin;
        var island=(Grid)source.CreateNoticeMark(notice,settings,controls,20,DesktopNoticeMarkSlot.Island)!;
        var ring=island.Children.OfType<Grid>().Single();var arc=Descendants(ring).OfType<System.Windows.Shapes.Path>().Single();
        Check(island.Width==20&&ring.Width==14&&Math.Abs(arc.StrokeThickness-2.198)<.001&&arc.Stroke.ToString()=="#FFAABBCC"
            &&((ArcSegment)((PathGeometry)arc.Data).Figures[0].Segments[0]).IsLargeArc==false,"the original island quota mark keeps its fourteen-DIP used-share ring and application color");
        settings.QuotaRingRemaining=true;
        var left=source.CreateNoticeMark(notice,settings,controls,20,DesktopNoticeMarkSlot.Island)!;
        Check(((ArcSegment)((PathGeometry)Descendants(left).OfType<System.Windows.Shapes.Path>().Single().Data).Figures[0].Segments[0]).IsLargeArc,
            "the persisted quota mark follows the current remaining-share preference");
        var compact=(Grid)source.CreateNoticeMark(notice,settings,controls,20,DesktopNoticeMarkSlot.Compact)!;
        Check(compact.Children[0] is System.Windows.Shapes.Ellipse disc&&disc.Fill is SolidColorBrush discColor&&discColor.Color==(Color)ColorConverter.ConvertFromString(palette["surface"].ToString())&&!compact.IsHitTestVisible,
            "the original compact quota mark includes its overlapping-icon surface disc");
        var page=(Grid)source.CreateNoticeMark(notice,settings,controls,40,DesktopNoticeMarkSlot.Page)!;
        Check(page.Children[0] is Border plate&&plate.CornerRadius.TopLeft==11&&plate.BorderThickness.Left==1
            &&page.Children.OfType<Grid>().Single().Width==24,"the original history mark keeps its tinted plate and twenty-four-DIP quota ring");
        settings.Apps=[];
        var removed=source.CreateNoticeMark(notice,settings,controls,20,DesktopNoticeMarkSlot.Island)!;
        Check(Descendants(removed).OfType<System.Windows.Shapes.Path>().Single().Stroke is SolidColorBrush removedColor&&removedColor.Color==(Color)ColorConverter.ConvertFromString(palette["accent"].ToString()),
            "history for a removed source uses the original accent fallback");
        notice.Origin=BrimDeck.Core.Notices.NoticeOrigin.Windows;
        Check(source.CreateNoticeMark(notice,settings,controls,20,DesktopNoticeMarkSlot.Island) is null,
            "the usage producer leaves another origin's notification visual untouched");
    }

    private static void CheckPackageScript(string stage, string testDirectory)
    {
        const string id = "brimdeck.usage";
        using var index = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(stage, "official.json")));
        var official = index.RootElement.GetProperty(id).Deserialize<OfficialPackage>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var store = new PluginPackageStore(Path.Combine(testDirectory, "active"), Path.Combine(stage, "plugins"),
            new Dictionary<string, OfficialPackage> { [id] = official });
        var discovered = store.Initialize(_ => throw new InvalidOperationException("Unexpected data cleanup"));
        Check(discovered.Errors.Count == 0 && discovered.Plugins.Single().Manifest.Id == id, "the staged usage package verifies and installs");
        using var runtime = new PluginRuntime(new Version(1, 4), new UnusedSettings());
        runtime.Load(discovered.Plugins);
        var usage = runtime.GetPackageProvider<IOfficialPlugin>(id)!;
        // Its reader interfaces and result records belong to the collectible package too.
        var owner = usage.GetType();
        var bind = owner.GetMethod("Bind")!;
        var packageSettings=new DeckSettings {Apps=[ScriptEntry()],UsageAutoSync=false};
        var environment = Activator.CreateInstance(bind.GetParameters().Single().ParameterType, testDirectory,
            Dispatcher.CurrentDispatcher, new UnusedSecrets(), (Func<DeckSettings>)(() => packageSettings),
            (Func<bool>)(() => false), (Action<BrimDeck.Core.Notices.NoticeInput>)(_ => { }));
        bind.Invoke(usage, [environment]);
        var reader = owner.GetProperty("Reader")!.GetValue(usage)!;
        var call = (Task)reader.GetType().GetMethod("TestProviderAsync")!.Invoke(reader, [ScriptEntry(), CancellationToken.None])!;
        call.GetAwaiter().GetResult();
        var result = JsonSerializer.SerializeToNode(call.GetType().GetProperty("Result")!.GetValue(call));
        Check((double?)result?["Snapshot"]?["Metrics"]?[0]?["UsedPercent"] == 25, "the installed usage package runs the custom quota script offline");
        var context = AssemblyLoadContext.GetLoadContext(reader.GetType().Assembly)!;
        var packagePalette=PanelThemes.Build(PanelThemes.Dark,new PanelThemeFile());var font=new FontFamily(UiFonts.PanelChain);
        var sourceView=((IDesktopViewFactory)usage).CreateView(id+".settings",new DesktopViewRequest([],1,packagePalette,false,null,(color,_)=>color,font,_=>font){Controls=new TestControls()})!;
        var sourceEditor=Descendants(sourceView).OfType<FrameworkElement>().Single(element=>element.GetType().FullName=="ICSharpCode.AvalonEdit.TextEditor");
        Check(AssemblyLoadContext.GetLoadContext(sourceEditor.GetType().Assembly)==context,"the installed original script editor resolves AvalonEdit inside the collectible usage package");
        var assemblies = context.Assemblies.Select(assembly => assembly.GetName().Name).ToHashSet();
        Check(context.IsCollectible && assemblies.Contains("Jint") && assemblies.Contains("Acornima"),
            "the script dependencies resolve inside the collectible usage package");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var nested in Descendants(child)) yield return nested;
    }
    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        yield return root;
        for(int index=0;index<VisualTreeHelper.GetChildrenCount(root);index++)
            foreach(var child in Visuals(VisualTreeHelper.GetChild(root,index))) yield return child;
    }

    private static void Check(bool pass, string description)
    {
        if (!pass) throw new InvalidOperationException(description);
        Console.WriteLine("PASS: " + description);
    }

    private sealed class TestContext(CancellationToken lifetime) : IPluginContext
    {
        private readonly Dictionary<string,JsonNode?> _settings=[];
        public Action<string?,JsonNode?>? Written;
        public List<PluginContribution> Contributions { get; } = [];
        public string PluginId => "brimdeck.usage";
        public CancellationToken Lifetime => lifetime;
        public void Register(PluginContribution contribution) => Contributions.Add(contribution);
        public void Own(IDisposable resource) => throw new NotSupportedException();
        public void Publish(string contributionId, JsonNode? state) => throw new NotSupportedException();
        public byte[] ReadResource(string relativePath) => throw new NotSupportedException();
        public JsonNode? ReadSettings(string? profileId) => _settings.GetValueOrDefault(profileId??"")?.DeepClone();
        public void WriteSettings(string? profileId, JsonNode? value) { _settings[profileId??""]=value?.DeepClone();Written?.Invoke(profileId,value); }
    }

    private sealed class MemorySecrets:IProviderSecrets
    {private readonly Dictionary<Guid,string> _keys=[];public string Read(Guid id)=>_keys.GetValueOrDefault(id)??"";public void Write(Guid id,string value)=>_keys[id]=value;public void Delete(Guid id)=>_keys.Remove(id);}

    private sealed class UnusedSecrets : IProviderSecrets
    {
        public string Read(Guid instanceId) => "";
        public void Write(Guid instanceId, string secret) => throw new NotSupportedException();
        public void Delete(Guid instanceId) { }
    }

    private sealed class UnusedSettings : IPluginSettingsStore
    {
        public JsonNode? Read(string pluginId, string? profileId) => null;
        public void Write(string pluginId, string? profileId, JsonNode? value) => throw new NotSupportedException();
    }

    private sealed class TestControls : IDesktopSettingsControls
    {
        public Window? Dialog;
        public string StatusMessage="";
        public void Status(string message,bool error=false)=>StatusMessage=message;
        public void ShowDialog(Window dialog) { Dialog=dialog; }
        public Style Style(string key)
        {
            if(key=="SettingsPriceTable") { var style=new Style(typeof(DataGrid));style.Setters.Add(new Setter(DataGrid.RowHeightProperty,50d));style.Setters.Add(new Setter(DataGrid.AutoGenerateColumnsProperty,false));style.Setters.Add(new Setter(DataGrid.CanUserAddRowsProperty,false));return style; }
            return new Style(key switch {"SettingsField" or "SettingsNumber"=>typeof(TextBox),"SettingsCombo"=>typeof(ComboBox),"SettingsToggle"=>typeof(CheckBox),"SettingsScrollViewer"=>typeof(ScrollViewer),_=>typeof(Button)});
        }
        public FrameworkElement Label(string text) => new TextBlock { Text = text };
        public Brush Divider => Brushes.Gray;
        public FrameworkElement Row(string title, FrameworkElement content) => new DockPanel { Children = { Label(title), content } };
        public FrameworkElement Toggle(string title, bool value, Action<bool> change)
        {var box=new CheckBox {Content=title,IsChecked=value};box.Click+=(_,_)=>change(box.IsChecked==true);return box;}
        public FrameworkElement Choice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull
        {var combo=new ComboBox {ItemsSource=choices.Select(choice=>choice.Label).ToArray(),SelectedIndex=Array.FindIndex(choices,choice=>EqualityComparer<T>.Default.Equals(choice.Value,value))};combo.SelectionChanged+=(_,_)=> {if(combo.SelectedIndex>=0)change(choices[combo.SelectedIndex].Value);};return combo;}
        public void StylePopup(ComboBox combo) { }
        public FrameworkElement ColorGlyph(Color color, bool edit) => throw new NotSupportedException();
        public void AttachColorPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply) { }
    }
}

public class QuotaNoticeControls:System.Reflection.DispatchProxy
{
    internal PanelPalette Palette=null!;
    protected override object? Invoke(System.Reflection.MethodInfo? method,object?[]? args)=>method!.Name switch
    {
        "get_Current"=>Palette,"get_HighContrast"=>false,
        "Hex"=>Palette[(string)args![0]!].ToString(),
        "Readable"=>Palette.Readable(ThemeColor.Parse((string)args![0]!),(double)args[1]!).ToString(),
        _=>throw new NotSupportedException(method.Name)
    };
}
