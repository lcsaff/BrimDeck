extern alias DesktopHost;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

internal static class ShadowLifetimeTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Type ShellType = typeof(DesktopHost::BrimDeck.App).Assembly.GetType("BrimDeck.RegisteredPanelShell", true)!;

    internal static void Run(Action<string, bool> check)
    {
        var references = CreateAndClose(check);
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        check("closed registered shell, window and shadow elements can be collected", references.All(reference => !reference.IsAlive));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CreateAndClose(Action<string, bool> check)
    {
        // The real shell needs only a Window; no production App or user data is loaded.
        var window = new Window { ShowInTaskbar = false };
        var shell = Activator.CreateInstance(ShellType, Private | BindingFlags.Public, null, [window], null)!;
        T Field<T>(string name) => (T)ShellType.GetField(name, Private)!.GetValue(shell)!;
        var stage = (Grid)ShellType.GetProperty("Stage", Private)!.GetValue(shell)!;
        var island = (Border)ShellType.GetProperty("Surface", Private)!.GetValue(shell)!;
        var shadow = Field<Grid>("_shadowHost");
        var settle = Field<DispatcherTimer>("_shadowSettle");
        window.Content = stage;
        try
        {
            new WindowInteropHelper(window).EnsureHandle();
            shadow.Opacity = 1;
            check("registered visible shadow enables its cache", shadow.CacheMode is not null);
            shadow.Opacity = 0;
            check("registered hidden shadow releases its cache", shadow.CacheMode is null);
            shadow.Opacity = 1;
            island.CornerRadius = new CornerRadius(8);
            check("registered corner changes suspend the shadow cache", shadow.CacheMode is null && settle.IsEnabled);
            settle.Stop(); shadow.CacheMode = Field<BitmapCache>("_shadowCache");
            island.GetType().GetProperty("ShoulderRadius")!.SetValue(island, 10d);
            check("registered shoulder changes suspend the shadow cache", shadow.CacheMode is null && settle.IsEnabled);
        }
        finally { window.Close(); }
        check("closing registered shell stops its shadow timer", !settle.IsEnabled);
        var sentinel = new BitmapCache(); shadow.CacheMode = sentinel; shadow.Opacity = 0;
        island.CornerRadius = new CornerRadius(3);
        island.GetType().GetProperty("ShoulderRadius")!.SetValue(island, 2d);
        check("closed registered shell no longer observes shadow properties", ReferenceEquals(shadow.CacheMode, sentinel));
        return [new(window), new(shell), new(island), new(shadow)];
    }
}
