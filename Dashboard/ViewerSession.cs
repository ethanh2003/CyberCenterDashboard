using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CyberCenterDashboard;

internal static class ViewerSession
{
    internal static async Task<SessionResult> Run(Workstation workstation, bool live,
        Func<BitmapSource, Task> receive, CancellationToken token, RemoteInput? input = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, input?.Failure ?? default);
        using var stopWriting = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var deadline = timeout.Token;
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "CyberCenterVnc.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add(workstation.Hostname);
        process.StartInfo.ArgumentList.Add(workstation.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        process.StartInfo.ArgumentList.Add(live ? "live" : "preview");
        process.StartInfo.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var started = false;
        Task? writer = null;
        try
        {
            deadline.ThrowIfCancellationRequested();
            started = process.Start();
            if (!started)
                return SessionResult.Unavailable;
            if (input is not null)
                writer = input.WriteTo(process.StandardInput.BaseStream, stopWriting.Token);
            var discardErrors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            var output = process.StandardOutput.BaseStream;
            var header = new byte[8];
            do
            {
                if (await output.ReadAsync(header.AsMemory(0, 1), deadline) == 0)
                {
                    await process.WaitForExitAsync(deadline);
                    await discardErrors;
                    return process.ExitCode switch
                    {
                        21 => SessionResult.Unsupported,
                        _ => SessionResult.Unavailable
                    };
                }

                await output.ReadExactlyAsync(header.AsMemory(1), deadline);
                var width = BinaryPrimitives.ReadInt32LittleEndian(header);
                var height = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
                if (width is < 1 or > 8192 || height is < 1 or > 8192 || (long)width * height > 18_000_000)
                    return SessionResult.Unavailable;

                var stride = width * 4;
                var pixels = new byte[stride * height];
                await output.ReadExactlyAsync(pixels, deadline);
                var frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
                frame.Freeze();
                if (!live)
                {
                    await process.WaitForExitAsync(deadline);
                    await discardErrors;
                    if (process.ExitCode != 0)
                        return SessionResult.Unavailable;
                }

                deadline.ThrowIfCancellationRequested();
                if (live)
                    timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                await receive(frame);
            } while (live);

            return SessionResult.Success;
        }
        catch (OperationCanceledException)
        {
            if (token.IsCancellationRequested)
                return SessionResult.Cancelled;
            return input?.Failure.IsCancellationRequested == true ? SessionResult.Unavailable : SessionResult.Timeout;
        }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception)
        {
            return token.IsCancellationRequested ? SessionResult.Cancelled : SessionResult.Unavailable;
        }
        finally
        {
            stopWriting.Cancel();
            if (started)
            {
                if (live && !process.HasExited)
                {
                    try { process.StandardInput.Close(); }
                    catch (IOException) { }

                    // Give the helper a chance to release any held keys and buttons.
                    using var grace = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
                    try { await process.WaitForExitAsync(grace.Token); }
                    catch (OperationCanceledException) { }
                }
                if (!process.HasExited)
                {
                    try { process.Kill(); }
                    catch (InvalidOperationException) { }
                }
                await process.WaitForExitAsync();
                if (writer is not null)
                    await writer;
            }
        }
    }
}
