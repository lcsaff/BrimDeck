using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;

internal static class SettingsImeChecks
{
    // Opt-in because this check needs foreground keyboard access and an installed Chinese IME.
    internal static async Task Check(SettingsWindow window)
    {
        window.OpenSettingsRoute("settings.about", null);
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var search = Find<TextBox>(window, "settings.search")!;
        var language = InputLanguageManager.Current;
        var originalLanguage = language.CurrentInputLanguage;
        var ime = InputMethod.Current;
        var handle = new WindowInteropHelper(window).Handle;
        bool composed = false;
        TextCompositionEventHandler composition = (_, _) => composed = true;
        window.Activate();
        search.Focus();
        TextCompositionManager.AddPreviewTextInputStartHandler(search, composition);
        try
        {
            language.CurrentInputLanguage = CultureInfo.GetCultureInfo("zh-CN");
            await Task.Delay(200);
            var previousIme = ime.ImeState;
            var previousMode = ime.ImeConversionMode;
            try
            {
                ime.ImeState = InputMethodState.On;
                ime.ImeConversionMode = ImeConversionModeValues.Native;
                await Type("KAIJI");
                await KeyPress(0x0D); // Pinyin Enter commits the syllables.
                if (!composed || !search.IsKeyboardFocused || search.Text.Length == 0)
                    throw new InvalidOperationException($"IME Enter did not complete composition in search (composition={composed}, query={search.Text}).");
                // A user's IME scheme and dictionary determine the candidate for these keys.
                // Compose after a known query so deleting the candidate restores a searchable label.
                const string query = "开机";
                search.Text = query;
                search.CaretIndex = search.Text.Length;
                await Type("KAIJI");
                await KeyPress(0x20); // Choose the first candidate.
                string candidate = search.Text.StartsWith(query, StringComparison.Ordinal) ? search.Text[query.Length..] : "";
                if (!candidate.Any(c => c is >= '\u3400' and <= '\u9fff') || !search.IsKeyboardFocused)
                    throw new InvalidOperationException($"Chinese IME did not commit a candidate in settings search: '{search.Text}'.");
                Console.WriteLine($"PASS Windows Chinese IME committed '{candidate}' in the search field");
                for (int i = 0; i < candidate.Length && search.Text != query; i++) await KeyPress(0x08);
                if (search.Text != query) throw new InvalidOperationException("Editing the committed candidate did not restore the search term.");
                await KeyPress(0x0D);
                if (Find<CheckBox>(window, nameof(DeckSettings.LaunchAtStartup))?.IsKeyboardFocused != true)
                    throw new InvalidOperationException("Enter after IME commit did not focus the startup switch.");
                Console.WriteLine("PASS Windows Chinese IME composition, candidate commit and native Enter focus the startup switch");
            }
            finally
            {
                ime.ImeConversionMode = previousMode;
                ime.ImeState = previousIme;
            }
        }
        finally
        {
            TextCompositionManager.RemovePreviewTextInputStartHandler(search, composition);
            language.CurrentInputLanguage = originalLanguage;
        }

        async Task Type(string keys)
        {
            foreach (char key in keys) await KeyPress((byte)key);
        }

        async Task KeyPress(byte key)
        {
            if (GetForegroundWindow() != handle || !search.IsKeyboardFocused)
                throw new InvalidOperationException($"Sending VK {key:X2} requires the test search field to own foreground input (focused={search.IsKeyboardFocused}, foreground={GetForegroundWindow() == handle}).");
            keybd_event(key, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, 2, UIntPtr.Zero);
            await Task.Delay(100);
        }
    }

    private static T? Find<T>(DependencyObject element, string id) where T : FrameworkElement
    {
        if (element is T control && AutomationProperties.GetAutomationId(control) == id) return control;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            if (Find<T>(VisualTreeHelper.GetChild(element, index), id) is { } found) return found;
        return null;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
