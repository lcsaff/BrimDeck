using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck.Usage;

public sealed partial class UsagePlugin
{
private sealed partial class UsageSourceSettings
{
    private FrameworkElement OnlineQuotaDetails(AppEntry entry)
    {
        bool grokBot = entry.QuotaSource == ProviderId.GrokBot;
        string title = Loc.T("联网获取额度", "Fetch quota online");
        string help = grokBot
            ? Loc.T("开启：使用 Grok Bot 桌面版的登录，联网获取每周额度。\n关闭：不联网，只显示 Grok Bot 桌面版在本机缓存的最新每周额度。",
                "On: fetches the weekly allowance online with the Grok Bot desktop app sign-in.\nOff: no network access; shows the latest weekly allowance the Grok Bot desktop app cached on this PC.")
            : Loc.T("开启：使用 Claude Code 或桌面版的登录，联网获取额度。\n关闭：不联网，只显示 Claude 桌面版在本机记录的最新额度。",
                "On: fetches the quota online with the Claude Code or desktop app sign-in.\nOff: no network access; shows the latest quota the Claude desktop app recorded on this PC.");
        return SwitchDetails(entry, title, help, grokBot ? "grokbot-online-" : "claude-online-", e => e.QuotaOnline, (e, on) => e.QuotaOnline = on);
    }

    // Antigravity: this row's switch for reading the quota from the Antigravity CLI while neither the app nor the IDE runs.
    private FrameworkElement AntigravityCliDetails(AppEntry entry)
    {
        string title = Loc.T("通过 CLI 读取", "Read via CLI");
        string help = Loc.T("开启：Antigravity 应用和 IDE 都未运行时，每次同步运行 agy -p /usage 读取额度。\n关闭：只从应用或 IDE 读取。",
            "On: while neither the Antigravity app nor the IDE runs, runs agy -p /usage on each sync to read the quota.\nOff: reads only from the app or IDE.");
        return SwitchDetails(entry, title, help, "antigravity-cli-", e => e.AntigravityCli, (e, on) => e.AntigravityCli = on);
    }

    // One labeled switch of the row's own.
    private FrameworkElement SwitchDetails(AppEntry entry, string title, string help, string automationPrefix,
        Func<AppEntry, bool> read, Action<AppEntry, bool> write)
    {
        var grid = AppColumns(); grid.Margin = new Thickness(0, 0, 0, 12);
        var line = new Grid();
        // The label column is shared with the off-peak lines below, so the switch starts where their controls start.
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var caption = TextLine(title, 12, TextSecondary);
        var heading = new HelpHeading(caption, SmallHelp(title, () => help)) { Margin = new Thickness(16, 0, 16, 0), MinWidth = 52, VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(heading);
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = read(entry), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title); AutomationProperties.SetHelpText(toggle, help);
        AutomationProperties.SetAutomationId(toggle, automationPrefix + entry.InstanceId.ToString("N"));
        Grid.SetColumn(toggle, 1); line.Children.Add(toggle);
        void Set(bool on)
        {
            if (S.Entry(entry.InstanceId) is not { } current || read(current) == on) return;
            Change(s => write(s.Entry(entry.InstanceId)!, on));
        }
        toggle.Checked += (_, _) => Set(true); toggle.Unchecked += (_, _) => Set(false);
        line.Margin = new Thickness(0, 5, 0, 5);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 6); grid.Children.Add(line);
        return grid;
    }

    // Xiaomi MiMo reads its membership with a Xiaomi account signed in to here (MiMoAccount): the line says whether one is, and
    // signs in on Xiaomi's own page in a browser window of its own, or signs out.
    private CancellationTokenSource? _mimoSignIn {get=>_owner._signInCancellations.GetValueOrDefault(ProviderId.MiMo);set{if(value is null)_owner._signInCancellations.Remove(ProviderId.MiMo);else _owner._signInCancellations[ProviderId.MiMo]=value;}}
    private FrameworkElement MiMoAccountDetails()
    {
        var grid = AppColumns(); grid.Margin = new Thickness(0, 0, 0, 12);
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var caption = TextLine(Loc.T("小米账号", "Xiaomi account"), 12, TextSecondary);
        caption.Margin = new Thickness(16, 0, 16, 0); caption.MinWidth = 52; caption.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(caption);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var state = TextLine("", 12, TextPrimary); state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(0, 0, 12, 0);
        Button Outline(string id)
        {
            var button = ActionButton("", () => { }); button.Style = (Style)FindResource("SettingsOutlineButton");
            button.Height = 30; button.Margin = new Thickness(0, 0, 8, 0);
            AutomationProperties.SetAutomationId(button, id);
            return button;
        }
        var signIn = Outline("mimo-sign-in"); var signOut = Outline("mimo-sign-out");
        signOut.Content = Loc.T("退出登录", "Sign out");
        controls.Children.Add(state); controls.Children.Add(signIn); controls.Children.Add(signOut);
        void Show()
        {
            bool waiting = _mimoSignIn is not null, signedIn = _owner._accounts!.MiMo.SignedIn;
            state.Text = waiting ? Loc.T("请在浏览器窗口中登录", "Sign in in the browser window") : signedIn ? Loc.T("已登录", "Signed in") : Loc.T("未登录", "Not signed in");
            signIn.Content = waiting ? Loc.T("取消", "Cancel") : signedIn ? Loc.T("重新登录", "Sign in again") : Loc.T("登录", "Sign in");
            signOut.Visibility = signedIn && !waiting ? Visibility.Visible : Visibility.Collapsed;
        }
        signIn.Click += async (_, _) =>
        {
            if (_mimoSignIn is { } running) { running.Cancel(); return; }
            using var activity=_owner.BeginSourceOperation();
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_owner.Lifetime); _mimoSignIn = cancellation;
            Show();
            try
            {
                await _owner.TrackSourceTask(Task.Run(() => _owner._accounts!.MiMo.SignInAsync(cancellation.Token)));
                SaveStatus(Loc.T("已登录小米账号", "Signed in to the Xiaomi account"));
                _ = _owner.RefreshSettingsSource();
            }
            catch (OperationCanceledException) { }
            catch (MiMoAccount.SignInException ex) { SaveStatus(ex.Message, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Net.WebSockets.WebSocketException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException)
            { SaveStatus(Loc.T("登录失败，请重试", "Signing in failed. Try again."), true); }
            finally { if (_mimoSignIn == cancellation) _mimoSignIn = null; cancellation.Dispose(); Show(); }
        };
        signOut.Click += (_, _) => { _owner._accounts!.MiMo.SignOut(); Show(); _ = _owner.RefreshSettingsSource(); };
        Show();
        Grid.SetColumn(controls, 1); line.Children.Add(controls);
        line.Margin = new Thickness(0, 5, 0, 5);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 6); grid.Children.Add(line);
        return grid;
    }

    // Doubao (including DoubaoWork) and Dola read subscription quotas with a browser sign-in captured in an isolated profile (DoubaoQuotaAccount).
    private Dictionary<ProviderId, CancellationTokenSource> _doubaoSignIns=>_owner._signInCancellations;
    private FrameworkElement DoubaoQuotaDetails(AppEntry entry)
    {
        var id = entry.QuotaSource;
        var edition = DoubaoQuotaUsage.For(id);
        string name = ProviderCatalog.Name(id);
        string title = Loc.T(name + " 账号", name + " account");
        // Only Doubao has something to add: the account is DoubaoWork's too. Dola's label has no help.
        string? help = edition.China ? Loc.T("豆包与豆包工作共用这个账号。", "Doubao and DoubaoWork share this account.") : null;
        var grid = AppColumns(); grid.Margin = new Thickness(0, 0, 0, 12);
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var caption = TextLine(title, 12, TextSecondary);
        FrameworkElement heading = help is null ? caption : new HelpHeading(caption, SmallHelp(title, () => help));
        heading.Margin = new Thickness(16, 0, 16, 0); heading.MinWidth = 52; heading.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(heading);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var state = TextLine("", 12, TextPrimary); state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(0, 0, 12, 0);
        Button Outline(string aid)
        {
            var button = ActionButton("", () => { }); button.Style = (Style)FindResource("SettingsOutlineButton");
            button.Height = 30; button.Margin = new Thickness(0, 0, 8, 0);
            AutomationProperties.SetAutomationId(button, aid);
            return button;
        }
        string prefix = edition.China ? "doubao" : "dola";
        var signIn = Outline(prefix + "-sign-in-" + entry.InstanceId.ToString("N"));
        var signOut = Outline(prefix + "-sign-out-" + entry.InstanceId.ToString("N"));
        signOut.Content = Loc.T("退出登录", "Sign out");
        controls.Children.Add(state); controls.Children.Add(signIn); controls.Children.Add(signOut);
        var failure = TextLine("", 11.5, Hex("SettingsCaution")); failure.TextWrapping = TextWrapping.Wrap; failure.Visibility = Visibility.Collapsed;
        void Failed(string message) { failure.Text = message; failure.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        void Show()
        {
            bool waiting = _doubaoSignIns.ContainsKey(id), signedIn = _owner._accounts!.Doubao.SignedIn(id);
            // The Dola session is read once its window is closed (DoubaoQuotaAccount.ReadClosedAsync).
            string waitingText = edition.China ? Loc.T("请在浏览器窗口中登录", "Sign in in the browser window") : Loc.T("登录后关闭浏览器窗口", "Sign in, then close the browser window");
            state.Text = waiting ? waitingText : signedIn ? Loc.T("已登录", "Signed in") : Loc.T("未登录", "Not signed in");
            signIn.Content = waiting ? Loc.T("取消", "Cancel") : signedIn ? Loc.T("重新登录", "Sign in again") : Loc.T("在浏览器中登录", "Sign in in the browser");
            signOut.Visibility = signedIn && !waiting ? Visibility.Visible : Visibility.Collapsed;
        }
        signIn.Click += async (_, _) =>
        {
            if (_doubaoSignIns.TryGetValue(id, out var running)) { running.Cancel(); return; }
            using var activity=_owner.BeginSourceOperation();
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_owner.Lifetime);
            _doubaoSignIns[id] = cancellation;
            Failed("");
            Show();
            try
            {
                await _owner.TrackSourceTask(Task.Run(() => _owner._accounts!.Doubao.SignInAsync(id, cancellation.Token)));
                SaveStatus(Loc.T($"已登录 {name} 账号", $"Signed in to {name}"));
                _ = _owner.RefreshSettingsSource();
            }
            catch (OperationCanceledException) { }
            catch (DoubaoQuotaAccount.SignInException ex) { Failed(ex.Message); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Net.WebSockets.WebSocketException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException)
            { Failed(Loc.T("登录失败，请重试", "Signing in failed. Try again.")); }
            finally { if (_doubaoSignIns.TryGetValue(id, out var current) && current == cancellation) _doubaoSignIns.Remove(id); cancellation.Dispose(); Show(); }
        };
        signOut.Click += (_, _) => { _owner._accounts!.Doubao.SignOut(id); Failed(""); Show(); _ = _owner.RefreshSettingsSource(); };
        Show();
        Grid.SetColumn(controls, 1); line.Children.Add(controls);
        line.Margin = new Thickness(0, 5, 0, 5);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 6); grid.Children.Add(line);
        // Why the last sign-in failed stays under the line until the next one starts.
        var noteLine = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        noteLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
        noteLine.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(failure, 1); noteLine.Children.Add(failure);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(noteLine, 1); Grid.SetColumn(noteLine, 1); Grid.SetColumnSpan(noteLine, 6); grid.Children.Add(noteLine);
        return grid;
    }

    // The expanded configuration starts under the quota source: a short label column, then fields that end midway
    // between the warning and critical colors. Labels share one width so every field starts at the same place.
    // Built-in sources without a switch, account or settings of their own open on the off-peak time alone.
    private FrameworkElement? SourceDetails(AppEntry entry)
    {
        if (ProviderCatalog.HasOnlineSwitch(entry.QuotaSource)) return OnlineQuotaDetails(entry);
        if (entry.QuotaSource == ProviderId.Antigravity) return AntigravityCliDetails(entry);
        if (entry.QuotaSource == ProviderId.MiMo) return MiMoAccountDetails();
        if (entry.QuotaSource is ProviderId.WorkBuddy or ProviderId.WorkBuddyAi) return WorkBuddyDetails(entry);
        if (entry.QuotaSource is ProviderId.Qianwen or ProviderId.QwenCloud) return QianwenDetails(entry);
        if (entry.QuotaSource is ProviderId.Doubao or ProviderId.Dola) return DoubaoQuotaDetails(entry);
        if (ProviderCatalog.IsBuiltIn(entry.QuotaSource)) return null;
        var grid = AppColumns();
        var result = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(6, 4, 6, 4) };
        Func<bool> commitSite = () => true;
        Action commitScript = () => { };
        void InvalidateTest() { result.Visibility = Visibility.Collapsed; _sourceTestCancellation?.Cancel(); }
        TextBlock? Line(string label, FrameworkElement control, int span = 5)
        {
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            // A minimum width keeps fields of different sources starting on the same line.
            var caption = TextLine(label, 12, TextSecondary); caption.Margin = new Thickness(16, 0, 16, 0); caption.VerticalAlignment = VerticalAlignment.Center; caption.MinWidth = 52;
            // An unlabeled line still shares the label width but adds no height of its own.
            if (label.Length == 0) caption.Visibility = Visibility.Collapsed;
            line.Children.Add(caption);
            control.Margin = new Thickness(0, 5, 0, 5); Grid.SetColumn(control, 1); line.Children.Add(control);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(line, grid.RowDefinitions.Count - 1); Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, span); grid.Children.Add(line);
            return label.Length > 0 ? caption : null;
        }
        // A field drawn like the display name box; the hint sits inside it until something is typed.
        Border Field(UIElement input, TextBlock hint, UIElement? trailing = null)
        {
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition()); content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // Typed text starts 2 in from the input's edge; the hint starts 5 in, so the caret stands just before it rather than on it.
            hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false; hint.TextTrimming = TextTrimming.CharacterEllipsis; hint.Margin = new Thickness(5, 0, 0, 0);
            content.Children.Add(hint); content.Children.Add(input);
            if (trailing is not null) { Grid.SetColumn(trailing, 1); content.Children.Add(trailing); }
            var field = new Border { Child = content, Height = 34, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 0, 4, 0),
                Background = Brush(_palette.Input), BorderBrush = Brush(_palette.InputBorder), BorderThickness = new Thickness(1) };
            FieldFocus(field, field, () => Brush(_palette.InputBorder));
            return field;
        }
        TextBox Plain(string id, string name)
        {
            var box = new TextBox { Style = (Style)FindResource("SettingsNumber"), TextAlignment = TextAlignment.Left, FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center, MaxLength = 2000, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetAutomationId(box, id + "-" + entry.InstanceId.ToString("N")); AutomationProperties.SetName(box, name);
            return box;
        }

        if (ProviderCatalog.NeedsSite(entry.QuotaSource))
        {
            bool custom = entry.QuotaSource == ProviderId.Custom;
            var site = Plain("site", Loc.T("站点地址", "Site address")); site.Text = entry.Site;
            string usage = custom ? Loc.T("可选，作为 ctx.site 传给脚本", "Optional. Passed to the script as ctx.site")
                : Loc.T("末尾的 /、/v1 和控制台路径会自动去掉", "A trailing /, /v1 or console path is removed automatically");
            var hint = TextLine(usage, 12.5, TextTertiary);
            // An HTTP address the row does not allow (one saved by an earlier version included) is not read; the line under
            // the field says why, apart from the hint inside it.
            var warning = TextLine(ProviderCatalog.HttpsRequired, 12, Hex("SettingsCaution")); warning.TextWrapping = TextWrapping.Wrap;
            bool AllowsHttp() => S.Entry(entry.InstanceId)?.AllowHttp == true;
            void Hint()
            {
                hint.Visibility = site.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                bool insecure = Uri.TryCreate(site.Text.Trim(), UriKind.Absolute, out var typed) && ProviderCatalog.NeedsHttps(typed, AllowsHttp());
                warning.Visibility = insecure ? Visibility.Visible : Visibility.Collapsed;
            }
            bool CommitSite()
            {
                if (S.Entry(entry.InstanceId) is not { } current) return false;
                var normalized = ProviderCatalog.NormalizeSite(site.Text, !custom);
                if (normalized.Length > 0)
                {
                    try
                    {
                        var uri = ProviderCatalog.ValidateUrl(normalized, current.AllowHttp);
                        if (uri.Query.Length > 0) throw new InvalidDataException(Loc.T("站点地址不应包含查询参数。", "The site address must not contain query parameters."));
                    }
                    catch (InvalidDataException ex)
                    {
                        // HTTPS is already explained by the line under the field; other faults still go to the status bar.
                        if (!string.Equals(ex.Message, ProviderCatalog.HttpsRequired, StringComparison.Ordinal)) SaveStatus(ex.Message, true);
                        return false;
                    }
                }
                if (normalized != current.Site) Change(s => s.Entry(entry.InstanceId)!.Site = normalized);
                site.Text = normalized;
                return true;
            }
            commitSite = CommitSite;
            site.TextChanged += (_, _) => { Hint(); InvalidateTest(); };
            site.LostKeyboardFocus += (_, _) => CommitSite();
            site.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitSite(); e.Handled = true; } };
            Line(Loc.T("站点地址", "Site address"), Field(site, hint));
            Line("", warning);

            string allowTitle = Loc.T("允许 HTTP", "Allow HTTP");
            string allowHelp = Loc.T("允许用 HTTP 访问，但 API 密钥会以明文发送。只建议在可信网络中开启，例如局域网。",
                "HTTP is allowed, but the API key is sent in plain text. Turn this on only on a trusted network, such as a LAN.");
            var allow = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = entry.AllowHttp, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(allow, allowTitle); AutomationProperties.SetHelpText(allow, allowHelp);
            AutomationProperties.SetAutomationId(allow, "allow-http-" + entry.InstanceId.ToString("N"));
            var allowLine = new StackPanel { Orientation = Orientation.Horizontal };
            var allowInfo = HelpIcon(allowTitle, () => allowHelp, 14); allowInfo.Margin = new Thickness(8, 0, 0, 0);
            allowLine.Children.Add(allow); allowLine.Children.Add(allowInfo);
            void SetAllowHttp(bool value)
            {
                if (S.Entry(entry.InstanceId) is not { } current || current.AllowHttp == value) return;
                Change(s => s.Entry(entry.InstanceId)!.AllowHttp = value);
                Hint(); InvalidateTest();
                // An HTTP address typed while it was refused is saved now that it is allowed.
                if (value) CommitSite();
            }
            allow.Checked += (_, _) => SetAllowHttp(true); allow.Unchecked += (_, _) => SetAllowHttp(false);
            Line(allowTitle, allowLine);
            Hint();
        }

        // The icon shows the current state: struck through while the key is dots, open while it is plain text.
        const string eye = "M 1,6 C 3.5,0.5 12.5,0.5 15,6 C 12.5,11.5 3.5,11.5 1,6 Z M 8,4 A 2,2 0 1 1 8,8 A 2,2 0 1 1 8,4 Z";
        const string eyeOff = eye + " M 2.5,0.5 L 13.5,11.5";
        Func<bool> commitSecret;

        if (ProviderCatalog.NeedsAkSk(entry.QuotaSource))
        {
            // The browser sign-in comes first; either it or the AccessKey below is enough, and with both the AccessKey is tried first.
            var signIn = VolcengineSignIn(entry);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(signIn, grid.RowDefinitions.Count - 1); Grid.SetColumn(signIn, 1); Grid.SetColumnSpan(signIn, 6); grid.Children.Add(signIn);
            var akBox = Plain("ak", "AccessKey ID"); akBox.MaxLength = 1024;
            var skPassword = new PasswordBox { FontSize = 12.5, MaxLength = 4096, Padding = new Thickness(0), BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Foreground = Brush(TextPrimary), CaretBrush = Brush(_palette.Accent),
                VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetAutomationId(skPassword, "secret-" + entry.InstanceId.ToString("N")); AutomationProperties.SetName(skPassword, "Secret Access Key");
            var skVisible = Plain("secret-text", "Secret Access Key"); skVisible.MaxLength = 4096; skVisible.Visibility = Visibility.Collapsed;
            string emptyAkHint = Loc.T("填写 AccessKey ID，加密保存在本机", "Enter AccessKey ID; stored encrypted on this PC");
            string emptySkHint = Loc.T("填写 Secret Access Key，加密保存在本机", "Enter Secret Access Key; stored encrypted on this PC");
            string savedAkHint = Loc.T("已加密保存在本机，输入新值以更换", "Stored encrypted on this PC. Enter a new value to replace it");
            string savedSkHint = Loc.T("已加密保存在本机，输入新密钥以更换", "Stored encrypted on this PC. Enter a new key to replace it");
            var akHint = TextLine(entry.SecretRevision != Guid.Empty ? savedAkHint : emptyAkHint, 12.5, TextTertiary);
            var skHint = TextLine(entry.SecretRevision != Guid.Empty ? savedSkHint : emptySkHint, 12.5, TextTertiary);
            var skInputs = new Grid(); skInputs.Children.Add(skPassword); skInputs.Children.Add(skVisible);
            bool syncing = false, akDirty = false, skDirty = false, swapping = false;
            Button? reveal = null;
            VolcengineArkUsage.Credentials? ReadSavedPair()
            {
                if (S.Entry(entry.InstanceId)?.SecretRevision is not { } rev || rev == Guid.Empty) return null;
                try { return VolcengineArkUsage.ParseStaticSecret(_environment.Secrets.Read(entry.InstanceId)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException or FormatException) { return null; }
            }
            void EditAk()
            {
                if (syncing) return;
                akDirty = true; akHint.Visibility = akBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; InvalidateTest();
            }
            void EditSk(string value, bool fromPassword)
            {
                if (syncing) return;
                syncing = true; if (fromPassword) skVisible.Text = value; else skPassword.Password = value; syncing = false;
                skDirty = true; skHint.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed; InvalidateTest();
            }
            bool SaveAkSk(bool requireComplete)
            {
                if (!akDirty && !skDirty) return true;
                if (S.Entry(entry.InstanceId) is null) return false;
                try
                {
                    var existing = ReadSavedPair();
                    var ak = akDirty ? akBox.Text.Trim() : (existing?.AccessKeyId ?? "");
                    var sk = skDirty ? skPassword.Password.Trim() : (existing?.SecretAccessKey ?? "");
                    if (ak.Length == 0 && sk.Length == 0)
                    {
                        _environment.Secrets.Write(entry.InstanceId, "");
                        Change(s => s.Entry(entry.InstanceId)!.SecretRevision = Guid.Empty);
                        akDirty = false; skDirty = false;
                        syncing = true; akBox.Clear(); skPassword.Clear(); skVisible.Clear(); syncing = false;
                        akHint.Text = emptyAkHint; akHint.Visibility = Visibility.Visible;
                        skHint.Text = emptySkHint; skHint.Visibility = Visibility.Visible;
                        return true;
                    }
                    if (ak.Length == 0 || sk.Length == 0)
                    {
                        if (requireComplete) SaveStatus(Loc.T("请完整填写 AccessKey ID 和 Secret Access Key。", "Enter both AccessKey ID and Secret Access Key."), true);
                        return false;
                    }
                    _environment.Secrets.Write(entry.InstanceId, VolcengineArkUsage.PackStaticSecret(ak, sk));
                    Change(s => s.Entry(entry.InstanceId)!.SecretRevision = Guid.NewGuid());
                    akDirty = false; skDirty = false;
                    syncing = true; akBox.Clear(); skPassword.Clear(); skVisible.Clear(); syncing = false;
                    akHint.Text = savedAkHint; akHint.Visibility = Visibility.Visible;
                    skHint.Text = savedSkHint; skHint.Visibility = Visibility.Visible;
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException)
                { SaveStatus(Loc.T("密钥保存失败，请检查本机设置目录。", "The key could not be saved. Check the local settings folder."), true); return false; }
            }
            void ToggleReveal()
            {
                bool show = skVisible.Visibility != Visibility.Visible, editing = skPassword.IsKeyboardFocused || skVisible.IsKeyboardFocused;
                swapping = true;
                syncing = true;
                if (!akDirty && !skDirty && show && ReadSavedPair() is { } saved)
                {
                    akBox.Text = saved.AccessKeyId;
                    skPassword.Password = saved.SecretAccessKey;
                    skVisible.Text = saved.SecretAccessKey;
                }
                else if (!akDirty && !skDirty && !show) { akBox.Clear(); skPassword.Clear(); skVisible.Clear(); }
                syncing = false;
                akHint.Visibility = akBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                skHint.Visibility = skPassword.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                skVisible.Visibility = show ? Visibility.Visible : Visibility.Collapsed; skPassword.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
                if (editing)
                {
                    if (show) { skVisible.Focus(); skVisible.CaretIndex = skVisible.Text.Length; }
                    else
                    {
                        int caret = skVisible.CaretIndex;
                        skPassword.Focus();
                        typeof(PasswordBox).GetMethod("Select", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(int), typeof(int)])
                            ?.Invoke(skPassword, [caret, 0]);
                    }
                }
                swapping = false;
                ((Shape)reveal!.Content).SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(show ? eye : eyeOff));
                AutomationProperties.SetName(reveal, show ? Loc.T("隐藏密钥", "Hide key") : Loc.T("显示密钥", "Show key"));
            }
            reveal = GlyphButton(eyeOff, 16, 12, Loc.T("显示密钥", "Show key"), () => ToggleReveal());
            reveal.Width = 28; reveal.Height = 28; reveal.Focusable = false; reveal.ToolTip = null; ((Shape)reveal.Content).StrokeThickness = 1.2;
            akBox.TextChanged += (_, _) => EditAk();
            skPassword.PasswordChanged += (_, _) => EditSk(skPassword.Password, true);
            skVisible.TextChanged += (_, _) => EditSk(skVisible.Text, false);
            akBox.LostKeyboardFocus += (_, _) => SaveAkSk(false);
            skPassword.LostKeyboardFocus += (_, _) => { if (!swapping) SaveAkSk(false); };
            skVisible.LostKeyboardFocus += (_, _) => { if (!swapping) SaveAkSk(false); };
            Line("AccessKey ID", Field(akBox, akHint));
            Line("Secret Access Key", Field(skInputs, skHint, reveal));
            // Where the AccessKey comes from: the console's API access key page, not the API Key that calls models.
            string keyPage = VolcengineArkUsage.For(entry.QuotaSource).China ? "https://console.volcengine.com/iam/keymanage" : "https://console.byteplus.com/iam/keymanage";
            var where = new TextBlock { FontSize = 11.5, Foreground = Brush(TextSecondary), TextWrapping = TextWrapping.Wrap };
            where.Inlines.Add(new System.Windows.Documents.Run(Loc.T("在控制台的“API 访问密钥”页面创建，不是调用模型的 API Key。",
                "Create one on the console's API access key page; it is not the API Key that calls models. ")));
            where.Inlines.Add(InlineLink(Loc.T("打开密钥页面 ↗", "Open the key page ↗"), keyPage));
            Line("", where);
            commitSecret = () => SaveAkSk(true);
        }
        else
        {
            var password = new PasswordBox { FontSize = 12.5, MaxLength = 4096, Padding = new Thickness(0), BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Foreground = Brush(TextPrimary), CaretBrush = Brush(_palette.Accent),
                VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetAutomationId(password, "secret-" + entry.InstanceId.ToString("N")); AutomationProperties.SetName(password, Loc.T("API 密钥", "API key"));
            var visible = Plain("secret-text", Loc.T("API 密钥", "API key")); visible.MaxLength = 4096; visible.Visibility = Visibility.Collapsed;
            string emptyHint = entry.QuotaSource switch
            {
                ProviderId.GlmChina or ProviderId.GlmGlobal => Loc.T("GLM 套餐密钥，加密保存在本机", "GLM plan key, stored encrypted on this PC"),
                ProviderId.DeepSeek => Loc.T("DeepSeek API 密钥，加密保存在本机", "DeepSeek API key, stored encrypted on this PC"),
                ProviderId.KimiApi => Loc.T("Kimi Code API 密钥（sk-kimi-…），加密保存在本机", "Kimi Code API key (sk-kimi-…), stored encrypted on this PC"),
                ProviderId.KimiPlatform => Loc.T("Kimi 开放平台 API 密钥，加密保存在本机", "Kimi Open Platform API key, stored encrypted on this PC"),
                ProviderId.OpenCodeGo => Loc.T("OpenCode Console API 密钥（oc_sk_…），加密保存在本机", "OpenCode Console API key (oc_sk_…), stored encrypted on this PC"),
                ProviderId.CommandCodeApi => Loc.T("Command Code API 密钥，加密保存在本机", "Command Code API key, stored encrypted on this PC"),
                ProviderId.MiMoApi => Loc.T("小米 MiMo 开放平台按量计费 API 密钥（sk-…），加密保存在本机", "Xiaomi MiMo Open Platform pay-as-you-go API key (sk-…), stored encrypted on this PC"),
                ProviderId.MiMoTokenPlan => Loc.T("小米 MiMo Token Plan 密钥（tp-…），加密保存在本机", "Xiaomi MiMo Token Plan key (tp-…), stored encrypted on this PC"),
                ProviderId.OpenRouter => Loc.T("OpenRouter API 密钥（sk-or-v1-…），加密保存在本机", "OpenRouter API key (sk-or-v1-…), stored encrypted on this PC"),
                ProviderId.Custom => Loc.T("可选，加密保存在本机", "Optional, stored encrypted on this PC"),
                _ => Loc.T("填写 API 密钥，加密保存在本机", "Enter the API key; it is stored encrypted on this PC")
            };
            string savedHint = Loc.T("已加密保存在本机，输入新密钥以更换", "Stored encrypted on this PC. Enter a new key to replace it");
            var keyHint = TextLine(entry.SecretRevision != Guid.Empty ? savedHint : emptyHint, 12.5, TextTertiary);
            var inputs = new Grid(); inputs.Children.Add(password); inputs.Children.Add(visible);
            bool syncing = false, dirty = false, swapping = false;
            Button? reveal = null;
            reveal = GlyphButton(eyeOff, 16, 12, Loc.T("显示密钥", "Show key"), () => ToggleReveal());
            reveal.Width = 28; reveal.Height = 28; reveal.Focusable = false; reveal.ToolTip = null; ((Shape)reveal.Content).StrokeThickness = 1.2;
            // Only the other box is updated: writing back into the box being typed in would move its caret to the start.
            void EditSecret(string value, bool fromPassword)
            {
                if (syncing) return;
                syncing = true; if (fromPassword) visible.Text = value; else password.Password = value; syncing = false;
                dirty = true; keyHint.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed; InvalidateTest();
            }
            password.PasswordChanged += (_, _) => EditSecret(password.Password, true); visible.TextChanged += (_, _) => EditSecret(visible.Text, false);
            void SaveSecret()
            {
                if (!dirty || S.Entry(entry.InstanceId) is null) return;
                try
                {
                    var secret = password.Password.Trim();
                    _environment.Secrets.Write(entry.InstanceId, secret);
                    Change(s => s.Entry(entry.InstanceId)!.SecretRevision = secret.Length == 0 ? Guid.Empty : Guid.NewGuid());
                    dirty = false;
                    syncing = true; password.Clear(); visible.Clear(); syncing = false;
                    keyHint.Text = S.Entry(entry.InstanceId)!.SecretRevision == Guid.Empty ? emptyHint : savedHint;
                    keyHint.Visibility = Visibility.Visible;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException)
                { SaveStatus(Loc.T("密钥保存失败，请检查本机设置目录。", "The key could not be saved. Check the local settings folder."), true); }
            }
            // Swapping the dots for plain text hides the box being typed in; that is not leaving the field, so nothing is saved.
            void ToggleReveal()
            {
                bool show = visible.Visibility != Visibility.Visible, editing = password.IsKeyboardFocused || visible.IsKeyboardFocused;
                swapping = true;
                syncing = true;
                // With nothing typed, revealing shows the saved key and hiding puts the saved hint back.
                if (!dirty && show && S.Entry(entry.InstanceId)?.SecretRevision is { } revision && revision != Guid.Empty)
                {
                    string saved = "";
                    try { saved = _environment.Secrets.Read(entry.InstanceId); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException or FormatException) { }
                    password.Password = saved; visible.Text = saved;
                }
                else if (!dirty && !show) { password.Clear(); visible.Clear(); }
                syncing = false;
                keyHint.Visibility = password.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                visible.Visibility = show ? Visibility.Visible : Visibility.Collapsed; password.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
                if (editing)
                {
                    if (show) { visible.Focus(); visible.CaretIndex = visible.Text.Length; }
                    else
                    {
                        // PasswordBox puts the caret at the start when focused and exposes no caret property;
                        // its internal Select(start, length) keeps the caret where it was in the plain-text box.
                        int caret = visible.CaretIndex;
                        password.Focus();
                        typeof(PasswordBox).GetMethod("Select", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(int), typeof(int)])
                            ?.Invoke(password, [caret, 0]);
                    }
                }
                swapping = false;
                ((Shape)reveal!.Content).SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(show ? eye : eyeOff));
                AutomationProperties.SetName(reveal, show ? Loc.T("隐藏密钥", "Hide key") : Loc.T("显示密钥", "Show key"));
            }
            password.LostKeyboardFocus += (_, _) => { if (!swapping) SaveSecret(); };
            visible.LostKeyboardFocus += (_, _) => { if (!swapping) SaveSecret(); };
            Line(entry.QuotaSource == ProviderId.Custom ? Loc.T("API 密钥（可选）", "API key (optional)") : Loc.T("API 密钥", "API key"), Field(inputs, keyHint, reveal));
            commitSecret = () => { SaveSecret(); return !dirty; };
        }

        if (entry.QuotaSource == ProviderId.Custom)
        {
            var (frame, code) = UsageScriptEditor.Create(entry.Script, _palette);
            AutomationProperties.SetAutomationId(code, "script-" + entry.InstanceId.ToString("N")); AutomationProperties.SetName(code, Loc.T("配额脚本", "Quota script"));
            void SaveCode() { if (S.Entry(entry.InstanceId) is { } current && current.Script != code.Text) Change(s => s.Entry(entry.InstanceId)!.Script = code.Text); }
            commitScript = SaveCode;
            code.IsKeyboardFocusWithinChanged += (_, _) => { if (!code.IsKeyboardFocusWithin) SaveCode(); };
            code.TextChanged += (_, _) => InvalidateTest();
            // The code reaches across to the show switch: the switch is 38 wide and centred in its 50-wide column, so the frame stops 6 short of it.
            var codeLabel = Line(Loc.T("代码", "Code"), frame, 7)!; codeLabel.VerticalAlignment = VerticalAlignment.Top; codeLabel.Margin = new Thickness(16, 13, 16, 0);
            frame.Margin = new Thickness(0, 5, 6, 5);
        }

        var test = ActionButton(Loc.T("测试连接", "Test connection"), () => { }); test.Style = (Style)FindResource("SettingsOutlineButton");
        test.Height = 34; test.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(test, "test-source-" + entry.InstanceId.ToString("N"));
        test.Click += async (_, _) =>
        {
            if (!commitSite()) return;
            commitScript();
            if (!commitSecret() || S.Entry(entry.InstanceId) is not { } current) return;
            _sourceTestCancellation?.Cancel();
            using var activity=_owner.BeginSourceOperation();
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_owner.Lifetime); _sourceTestCancellation = cancellation;
            var configuration = current.ConfigurationKey;
            test.IsEnabled = false; test.Content = Loc.T("正在测试…", "Testing…"); result.Visibility = Visibility.Collapsed;
            try
            {
                var response = await _owner.TrackSourceTask(_owner.Reader.TestProviderAsync(current, cancellation.Token));
                if (cancellation.IsCancellationRequested || S.Entry(entry.InstanceId)?.ConfigurationKey != configuration) return;
                result.Children.Clear(); result.Visibility = Visibility.Visible;
                var snapshot = response.Snapshot;
                result.Children.Add(TextLine(snapshot.StatusLabel + Loc.T($" · {response.Seconds:0.0} 秒", $" · {response.Seconds:0.0} s"), 12, TextPrimary, FontWeights.SemiBold));
                // The first line already names the state, so only the extra explanation is shown below it.
                string separator = Loc.T("；", "; ");
                var explanation = snapshot.Status.StartsWith(snapshot.StatusLabel + separator, StringComparison.Ordinal) ? snapshot.Status[(snapshot.StatusLabel.Length + separator.Length)..] : snapshot.Status;
                if (explanation.Length > 0 && explanation != snapshot.StatusLabel)
                { var description = TextLine(explanation, 11.5, TextSecondary); description.TextWrapping = TextWrapping.Wrap; description.Margin = new Thickness(0, 3, 0, 0); result.Children.Add(description); }
                if (snapshot.LiveQuota && snapshot.Details.Count > 0)
                { var details = TextLine(string.Join("\n", snapshot.Details.Select(p => p.Key + Loc.T("：", ": ") + p.Value)), 11.5, TextSecondary); details.TextWrapping = TextWrapping.Wrap; result.Children.Add(details); }
                if (response.Logs.Count > 0) { var logs = TextLine(string.Join("\n", response.Logs), 11.5, TextSecondary); logs.TextWrapping = TextWrapping.Wrap; result.Children.Add(logs); }
            }
            catch (OperationCanceledException) { }
            finally { test.Content = Loc.T("测试连接", "Test connection"); test.IsEnabled = true; if (_sourceTestCancellation == cancellation) _sourceTestCancellation = null; cancellation.Dispose(); }
        };
        Line("", test);
        Line("", result);
        return grid;
    }

}
}
