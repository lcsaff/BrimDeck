using System.Runtime.CompilerServices;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

// The smooth memory mode prepares the code that builds and draws the pages once the app has started and has nothing else to do
// (MemoryPlan.WarmAtStart), as PowerWarm does for the power rows: code compiled when a page is first built otherwise runs on the UI
// thread as the page opens, which shows as a stall the first time each page is opened. A build without precompiled code (a local
// build) compiles everything on first use; a published build has most of it precompiled and this pass finds little to do. One pass
// on a pool thread, once per run; the compiled code stays for the run.
internal static class PageWarm
{
    private static int _started;

    public static void Start(Dispatcher dispatcher)
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => ThreadPool.QueueUserWorkItem(_ => Run()));
    }

    // The pages' own types (the usage, music, clipboard and devices pages are built by MainWindow), what they draw with, and the
    // layouts they ask for.
    private static readonly Type[] Types =
    [
        typeof(MainWindow), typeof(PageHandover), typeof(UI),
        typeof(MonitorView), typeof(FigureGauge), typeof(ColumnGraph), typeof(BlockGauge), typeof(MemoryBlock), typeof(NetworkBlock), typeof(StorageBlock),
        typeof(FramesBlock), typeof(ProcessListView), typeof(ProcessCard), typeof(MonitorDraw), typeof(PowerBlock),
        typeof(MusicVisuals), typeof(MusicEqualizer), typeof(MusicMarquee), typeof(MusicControlButton), typeof(MusicSeekSlider),
        typeof(ShelfRowList), typeof(DevicesView), typeof(QuotaBar), typeof(OffPeakBar),
        typeof(MusicLayout), typeof(MonitorLayout), typeof(PanelHeader), typeof(DeckPages),
        typeof(NoticeLetter), typeof(FitLine), typeof(FitLineBox), typeof(ViewportStack), typeof(NoticeRowTexts), typeof(NoticeButtons), typeof(NoticeFade),
        typeof(NoticeHead), typeof(BrimDeck.Core.Notices.RowBatches<BrimDeck.Core.Notices.Notice>),
    ];

    // Classes whose own preparing is slow, prepared too. The verification codes' patterns are compiled as the class is first used:
    // about 290 ms on the UI thread the first time the notices page was built (ReadmeMedia page-switch-perf, 2026-11-30).
    private static readonly Type[] Prepared = [typeof(BrimDeck.Core.Notices.VerificationCode)];

    private static void Run()
    {
        DesktopCodePreparation.Prepare(Types, CancellationToken.None);
        foreach (var type in Prepared)
        {
            try { RuntimeHelpers.RunClassConstructor(type.TypeHandle); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex); }
        }

    }
}
