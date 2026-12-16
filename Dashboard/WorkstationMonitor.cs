using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CyberCenterDashboard;

internal static class WorkstationMonitor
{
    internal static async Task Read(string[] hosts, Func<WorkstationInfo, Task> receive,
        CancellationToken token)
    {
        var remaining = hosts.ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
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
            Path.Combine(AppContext.BaseDirectory, "Read-WorkstationInfo.ps1") })
            process.StartInfo.ArgumentList.Add(argument);

        var started = false;
        try
        {
            deadline.Token.ThrowIfCancellationRequested();
            started = process.Start();
            if (started)
            {
                var discard = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(hosts).AsMemory(), deadline.Token);
                process.StandardInput.Close();
                while (await process.StandardOutput.ReadLineAsync(deadline.Token) is { } line)
                {
                    WorkstationInfo? info;
                    try { info = JsonSerializer.Deserialize<WorkstationInfo>(line); }
                    catch (JsonException) { continue; }

                    if (info is not null && remaining.Remove(info.Hostname))
                        await receive(info);
                }
                await process.WaitForExitAsync(deadline.Token);
                await discard;
            }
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

        foreach (var host in remaining)
        {
            if (token.IsCancellationRequested)
                break;
            await receive(new WorkstationInfo { Hostname = host });
        }
    }
}
