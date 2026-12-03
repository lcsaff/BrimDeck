using System.Diagnostics;
using System.IO;
using System.Text;
using BrimDeck.Core;

namespace BrimDeck.Usage;

internal static class AntigravityCli
{
    internal static async Task<AntigravityCliResult> ReadAsync(CancellationToken cancellation)
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin");
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Prepend(installed);
        var cli = folders.Select(folder => folder.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, "agy.exe")).FirstOrDefault(File.Exists);
        if (cli is null) return new(AntigravityCliStatus.NotInstalled);

        // Restrict browser launcher lookup and monitor stdout/stderr
        // so any OAuth URL or sign-in prompt aborts immediately instead of hanging or opening Chrome.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var startInfo = new ProcessStartInfo(cli)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-p");
        startInfo.ArgumentList.Add("/usage");
        // The CLI updater can open its own console during an otherwise hidden quota poll.
        startInfo.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        // agy opens OAuth URLs by looking up rundll32 on Windows.
        startInfo.Environment["PATH"] = "";
        startInfo.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";

        using var process = new Process { StartInfo = startInfo };
        bool started = false;
        int authDetected = 0;
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        async Task DrainAsync(StreamReader reader, StringBuilder buffer, CancellationToken ct)
        {
            const int MaxChars = 65_536;
            while (true)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;
                if (buffer.Length < MaxChars)
                {
                    if (buffer.Length > 0) buffer.Append('\n');
                    int take = Math.Min(line.Length, MaxChars - buffer.Length);
                    if (take > 0) buffer.Append(line, 0, take);
                }
                // Startup diagnostics can mention missing auth before silent refresh succeeds.
                if (line.Contains("Authentication required. Please visit the URL", StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Exchange(ref authDetected, 1);
                    try { stop.Cancel(); } catch (ObjectDisposedException) { }
                    break;
                }
            }
        }

        try
        {
            started = process.Start();
            if (!started) return new(AntigravityCliStatus.Failed);
            process.StandardInput.Close();
            using var stdoutReader = process.StandardOutput;
            using var stderrReader = process.StandardError;
            var output = DrainAsync(stdoutReader, stdout, stop.Token);
            var errors = DrainAsync(stderrReader, stderr, stop.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(stop.Token)).ConfigureAwait(false);
            if (Volatile.Read(ref authDetected) != 0) return new(AntigravityCliStatus.AuthRequired);
            return AntigravityUsage.ClassifyCliOutput(process.ExitCode, stdout.ToString(), stderr.ToString());
        }
        catch (OperationCanceledException) when (Volatile.Read(ref authDetected) != 0 && !cancellation.IsCancellationRequested)
        {
            return new(AntigravityCliStatus.AuthRequired);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(AntigravityCliStatus.TimedOut);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return new(AntigravityCliStatus.Failed);
        }
        finally
        {
            try { if (started && !process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        }
    }
}
