using System.IO;
using System.Text;
using System.Text.Json;
using ScreenSelector;

internal static class ApprovalChecks
{
    internal static async Task RunAsync()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("{}")!;
        Require(!settings.ShowEDevletApprovals && settings.ApprovalMinutes == 3, "Unexpected defaults");
        settings.ApprovalMinutes = 999;
        Require(settings.ApprovalMinutes == 3, "Exceeded 3 minutes");
        settings.ApprovalMinutes = 0;
        settings.DismissAfterApproval = false;
        settings.ShowEDevletApprovals = true;
        Require(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings)) is
            { ShowEDevletApprovals: true, DismissAfterApproval: false, ApprovalMinutes: 1 }, "Settings round trip");
        long start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var session = new ApprovalSession(start, 3, false);
        Require(session.Elapsed(start - 1) == -1 && session.Elapsed(start) == 0 &&
                session.Elapsed(start + 179999) == 179999 && session.Elapsed(start + 180000) == -1, "Time window");
        Require(ApprovalSession.ReadState("Broadcasting: Intent { test }\r\nBroadcast completed: result=0, data=\"ready\"\r\n") == "ready",
            "Android status");
        Require(ApprovalSession.ReadState("Broadcast completed: result=0") == "" &&
                ApprovalSession.ReadState("Permission Denial: ready") == "", "Unknown Android response");
        var window = ApprovalSession.WindowOptions("path to adb", "selected-phone", 42);
        Require(!window.UseShellExecute && window.ArgumentList.Contains("selected-phone") &&
                window.ArgumentList.Contains("--no-clipboard-autosync") && window.ArgumentList.Contains("--no-audio") &&
                window.ArgumentList.Contains("--time-limit=42") &&
                window.ArgumentList.Any(a => a.StartsWith("--new-display=")), "Window isolation");

        string name = "test-" + Guid.NewGuid();
        using var cancel = new CancellationTokenSource(5000);
        var signal = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listen = LoginExtension.ListenAsync(value => signal.TrySetResult(value), cancel.Token, name);
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(start);
        input.Write(BitConverter.GetBytes(payload.Length));
        input.Write(payload);
        input.Position = 0;
        LoginExtension.Forward(input, output, name);
        Require(await signal.Task.WaitAsync(cancel.Token) == start, "Native message forwarding");
        Require(Encoding.ASCII.GetString(output.ToArray(), 4, 4) == "true", "Native message reply");
        cancel.Cancel();
        try { await listen; }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        Console.WriteLine("PASS: approval settings, deadlines, status, display isolation and browser IPC");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
