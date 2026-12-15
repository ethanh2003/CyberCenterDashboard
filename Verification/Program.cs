using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using CyberCenterDashboard;

using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
var token = limit.Token;
await Task.WhenAll(CheckPreview(), CheckLive(), CheckUnsupported(), CheckTimeout(), CheckRecovery());
Console.WriteLine("Controlled VNC verification passed.");

async Task CheckPreview()
{
    await RunFixture(async stream =>
    {
        await StartFrames(stream);
        await SendFrame(stream, 255, split: true);
        Check(await stream.ReadAsync(new byte[1], token) == 0, "Preview closes after one complete framebuffer");
    }, async station =>
    {
        var frames = 0;
        var result = await ViewerSession.Run(station, false, frame =>
        {
            frames++;
            Check(frame.PixelWidth == 480 && frame.PixelHeight == 270, "Preview dimensions preserve 16:9");
            var pixel = new byte[4];
            frame.CopyPixels(new System.Windows.Int32Rect(0, 0, 1, 1), pixel, 4, 0);
            Check(pixel[0] == 0 && pixel[1] == 0 && pixel[2] == 255, "First frame is red in WPF");
            return Task.CompletedTask;
        }, token);
        Check(result == SessionResult.Success && frames == 1, "One preview delivered");
    });
    Console.WriteLine("PASS full preview, scaling, color and preview cleanup");
}

async Task CheckLive()
{
    await RunFixture(async stream =>
    {
        await StartFrames(stream);
        await SendFrame(stream, 255);
        await Request(stream, true);
        await SendFrame(stream, 0);
        await Request(stream, true);
        // Send clipboard text in the server-to-client direction. The client must remain silent.
        await stream.WriteAsync(new byte[] { 3, 0, 0, 0, 0, 0, 0, 4, 116, 101, 115, 116 }, token);
        var next = new byte[1];
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(token);
        quiet.CancelAfter(250);
        try
        {
            await stream.ReadExactlyAsync(next, quiet.Token);
            throw new InvalidDataException("Unexpected client message");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
    }, async station =>
    {
        var colors = new List<byte>();
        var result = await ViewerSession.Run(station, true, frame =>
        {
            var pixel = new byte[4];
            frame.CopyPixels(new System.Windows.Int32Rect(0, 0, 1, 1), pixel, 4, 0);
            colors.Add(pixel[2]);
            return Task.CompletedTask;
        }, token);
        Check(result == SessionResult.Unavailable && colors.SequenceEqual(new byte[] { 255, 0 }),
            "Live updates and interrupted connection");
    });
    Console.WriteLine("PASS live updates, shared flag, incoming clipboard ignored and connection drop");
}

async Task CheckUnsupported()
{
    foreach (var scheme in new byte[] { 2, 19 })
    {
        await RunFixture(async stream =>
        {
            await Version(stream);
            await stream.WriteAsync(new byte[] { 1, scheme }, token);
            Check(await stream.ReadAsync(new byte[1], token) == 0, "Unsupported scheme was declined");
        }, station => Expect(station, SessionResult.Unsupported));
    }
    await RunFixture(async stream =>
    {
        var version = "RFB 003.003\n"u8.ToArray();
        await stream.WriteAsync(version, token);
        Check((await Read(stream, version.Length)).SequenceEqual(version), "RFB 3.3 protocol version");
        await stream.WriteAsync(new byte[] { 0, 0, 0, 2 }, token);
        Check(await stream.ReadAsync(new byte[1], token) == 0, "Older RFB password scheme was declined");
    }, station => Expect(station, SessionResult.Unsupported));
    Console.WriteLine("PASS password and other unsupported security modes declined");
}
async Task CheckTimeout()
{
    var time = Stopwatch.StartNew();
    await RunFixture(async stream =>
    {
        try
        {
            Check(await stream.ReadAsync(new byte[1], token) == 0, "Timed-out helper released its socket");
        }
        catch (IOException error) when (error.InnerException is SocketException
            { SocketErrorCode: SocketError.ConnectionReset }) { }
    }, station => Expect(station, SessionResult.Timeout));
    Check(time.Elapsed.TotalSeconds is >= 9 and < 13, "Ten-second deadline");
    Console.WriteLine("PASS timeout and helper cleanup");
}

async Task CheckRecovery()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    await Expect(new Workstation("FIXTURE", "127.0.0.1", port), SessionResult.Unavailable);
    using var recovered = new TcpListener(IPAddress.Loopback, port);
    recovered.Start();
    var client = ViewerSession.Run(new Workstation("FIXTURE", "127.0.0.1", port),
        false, _ => Task.CompletedTask, token);
    using var connection = await recovered.AcceptTcpClientAsync(token);
    using var stream = connection.GetStream();
    await StartFrames(stream);
    await SendFrame(stream, 255);
    Check(await client == SessionResult.Success, "Connection recovers when the workstation comes online");
    Console.WriteLine("PASS unavailable to available recovery");
}

async Task Expect(Workstation station, SessionResult expected)
{
    var result = await ViewerSession.Run(station, false, _ => Task.CompletedTask, token);
    Check(result == expected, $"Expected {expected}, got {result}");
}

async Task RunFixture(Func<NetworkStream, Task> serve, Func<Workstation, Task> run)
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var address = (IPEndPoint)listener.LocalEndpoint;
    var viewer = run(new Workstation("FIXTURE", "127.0.0.1", address.Port));
    using var connection = await listener.AcceptTcpClientAsync(token);
    using var stream = connection.GetStream();
    await serve(stream);
    await stream.DisposeAsync();
    await viewer;
}

async Task Version(Stream stream)
{
    var version = "RFB 003.008\n"u8.ToArray();
    await stream.WriteAsync(version, token);
    Check((await Read(stream, 12)).SequenceEqual(version), "RFB protocol version");
}

async Task SelectSecurity(Stream stream, byte scheme)
{
    await Version(stream);
    await stream.WriteAsync(new byte[] { 1, scheme }, token);
    Check((await Read(stream, 1))[0] == scheme, "VNC security choice");
}

async Task StartFrames(Stream stream)
{
    await SelectSecurity(stream, 1);
    await stream.WriteAsync(new byte[4], token);
    Check((await Read(stream, 1))[0] == 1, "Shared VNC session flag");
    var init = new byte[24];
    BinaryPrimitives.WriteUInt16BigEndian(init, 640);
    BinaryPrimitives.WriteUInt16BigEndian(init.AsSpan(2), 360);
    byte[] format = [32, 24, 0, 1, 0, 255, 0, 255, 0, 255, 16, 8, 0, 0, 0, 0];
    format.CopyTo(init, 4);
    await stream.WriteAsync(init, token);
    var pixelFormat = await Read(stream, 20);
    Check(pixelFormat[0] == 0 && pixelFormat.AsSpan(4, 13).SequenceEqual(format.AsSpan(0, 13)),
        "Client pixel format");
    var encodings = await Read(stream, 4);
    Check(encodings[0] == 2, "Client encoding message");
    _ = await Read(stream, 4 * BinaryPrimitives.ReadUInt16BigEndian(encodings.AsSpan(2)));
    await Request(stream, false);
}

async Task Request(Stream stream, bool incremental)
{
    var message = await Read(stream, 10);
    Check(message[0] == 3 && message[1] == (incremental ? 1 : 0), "Only expected framebuffer request");
    Check(BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(6)) == 640 &&
          BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(8)) == 360, "Full desktop dimensions requested");
}

async Task SendFrame(Stream stream, byte red, bool split = false)
{
    await stream.WriteAsync(new byte[] { 0, 0, 0, split ? (byte)2 : (byte)1 }, token);
    var height = split ? 180 : 360;
    var pixels = new byte[640 * height * 4];
    for (var index = 2; index < pixels.Length; index += 4)
        pixels[index] = red;
    for (var y = 0; y < 360; y += height)
    {
        var rect = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(rect.AsSpan(2), (ushort)y);
        BinaryPrimitives.WriteUInt16BigEndian(rect.AsSpan(4), 640);
        BinaryPrimitives.WriteUInt16BigEndian(rect.AsSpan(6), (ushort)height);
        await stream.WriteAsync(rect, token);
        await stream.WriteAsync(pixels, token);
    }
}

async Task<byte[]> Read(Stream stream, int length)
{
    var bytes = new byte[length];
    await stream.ReadExactlyAsync(bytes, token);
    return bytes;
}

static void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidDataException(description);
}
