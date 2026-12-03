using System.Diagnostics;
using System.Text.Json;
using System.Windows.Automation;

internal static partial class Program
{
    private sealed class DesktopUnavailableException(string message) : Exception(message);
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["steps", var stepPid, var steps, var evidence]) return RunSteps(int.Parse(stepPid), steps, evidence);
            if (args is ["service", var port]) { Serve(int.Parse(port)).GetAwaiter().GetResult(); return 0; }
            if (args is ["ocr-target"]) return ShowOcrTarget();
            if (args is not ["probe", var processId] || !int.TryParse(processId, out var pid))
                throw new ArgumentException("Usage: BrimDeck.AcceptanceDriver probe <pid>");
            using var process = Process.GetProcessById(pid);
            var windows = AutomationElement.RootElement.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id));
            if (windows.Count == 0) throw new InvalidOperationException("No interactive host window is available.");
            AutomationElement? import = null;
            var controls = new List<object>();
            foreach (AutomationElement window in windows)
            {
                foreach (AutomationElement control in window.FindAll(TreeScope.Descendants, Condition.TrueCondition))
                {
                    var current = control.Current;
                    controls.Add(new { id = current.AutomationId, name = current.Name });
                    if (current.AutomationId == "settings.plugins.import") import = control;
                }
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                outcome = import is null ? "missing-install-path" : "install-path-present",
                pid, controls
            }));
            return import is null ? 2 : 0;
        }
        catch (Exception error)
        {
            bool assertion = args.FirstOrDefault() == "steps" && error is not DesktopUnavailableException;
            Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = assertion ? "assertion-failed" : "environment-failure", error = error.Message }));
            return assertion ? 1 : 3;
        }
    }
}
