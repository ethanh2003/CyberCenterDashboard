using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CyberCenterDashboard;

internal static class ManagementWorker
{
    internal static async Task Read<T>(string script, object request, Func<T, Task> receive,
        TimeSpan timeout, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
                "WindowsPowerShell", "v1.0", "powershell.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8
            }
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File",
            Path.Combine(AppContext.BaseDirectory, script) })
            process.StartInfo.ArgumentList.Add(argument);

        var started = false;
        try
        {
            deadline.Token.ThrowIfCancellationRequested();
            started = process.Start();
            if (!started)
                return;

            var discard = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(), deadline.Token);
            process.StandardInput.Close();
            while (await process.StandardOutput.ReadLineAsync(deadline.Token) is { } line)
            {
                T? result;
                try { result = JsonSerializer.Deserialize<T>(line); }
                catch (JsonException) { continue; }

                if (result is not null)
                    await receive(result);
            }

            await process.WaitForExitAsync(deadline.Token);
            await discard;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception) { }
        finally
        {
            if (started && !process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
            }
        }
    }
}
