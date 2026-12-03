namespace BrimDeck;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // The uninstaller gives back the Windows banners BrimDeck turned off (NoticeBanners) and exits: no window, no instance.
        // The installer passes its data folder, so an isolated test install never touches the real ledger.
        if (Array.IndexOf(args, "--restore-banners") is var restore && restore >= 0)
        {
            var data = restore + 1 < args.Length && System.IO.Path.IsPathFullyQualified(args[restore + 1]) ? args[restore + 1]
                : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BrimDeck");
            Environment.ExitCode = RestoreBanners(data);
            return;
        }
        // A newer portable version started to replace this folder's files; it does that and exits without opening the app.
        if (Core.PortableUpdate.TryRun(args, out var exitCode)) { Environment.ExitCode = exitCode; return; }
        // The helper started as administrator to paste into windows run as administrator (PasteHelper), and the helper started with
        // the shell's rights to take files dragged in while BrimDeck runs as administrator (DropHelper); each runs until BrimDeck ends.
        if (args is [Native.PasteHelper.Switch, var pastePipe, var pasteParent]) { Environment.ExitCode = Native.PasteHelper.Run(pastePipe, pasteParent); return; }
        if (args is [Native.DropHelper.Switch, var dropPipe, var dropParent]) { Environment.ExitCode = Native.DropHelper.Run(dropPipe, dropParent); return; }
        // Explicit profiles let acceptance and local development use a new directory
        // without touching personal settings or machine startup registration.
        var profile = Array.IndexOf(args, "--data-directory");
        App app;
        if (profile >= 0)
        {
            if (profile + 1 >= args.Length || !System.IO.Path.IsPathFullyQualified(args[profile + 1])) throw new ArgumentException("--data-directory requires an absolute path.");
            var data = System.IO.Path.GetFullPath(args[profile + 1]);
            var suffix = "profile." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToUpperInvariant())))[..24];
            app = new App(data, AppContext.BaseDirectory, suffix);
        }
        else app = new App();
        app.InitializeComponent();
        app.Run();
    }

    private static int RestoreBanners(string dataFolder)
    {
        var tool = System.IO.Path.Combine(AppContext.BaseDirectory, "BrimDeck.RestoreBanners.exe");
        var start = new System.Diagnostics.ProcessStartInfo(tool) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(dataFolder);
        try
        {
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null) return 1;
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException)
        {
            return 1;
        }
    }
}
