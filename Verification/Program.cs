using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using CyberCenterDashboard;

using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
var token = limit.Token;
await Task.WhenAll(CheckPreview(), CheckLive(), CheckControl(), CheckUnsupported(), CheckTimeout(), CheckRecovery());
Console.WriteLine("Controlled VNC verification passed.");
CheckPatronLoginTransitions();

static void CheckPatronLoginTransitions()
{
    var source = new PatronIssueSource("frontend.accdb", "backend.accdb", "LAB");
    var tile = new Tile(new Workstation("CHECK", "127.0.0.1", 5900), true, 0);
    var first = new WorkstationInfo { ConsoleKnown = true, Username = @"LAB\sample", SessionId = "1", SignIn = "08:30" };
    tile.UpdateInfo(first, source);
    var firstLogin = tile.UncheckedPatron ?? throw new InvalidDataException("New login must be checked");
    tile.SetPriorIssue(firstLogin, true);
    Check(tile.HasPriorIssue && tile.HoverText.Contains("Prior issue on file"), "Matched status reaches the tile");

    tile.UpdateInfo(first with { SessionId = null, SignIn = null }, source);
    Check(tile.HasPriorIssue && tile.UncheckedPatron is null, "Same login with partial data keeps its result");

    tile.UpdateInfo(first with { SignIn = "10:15" }, source);
    Check(!tile.HasPriorIssue && tile.UncheckedPatron != firstLogin, "A new sign-in for the same account is checked again");
    tile.SetPriorIssue(firstLogin, true);
    Check(!tile.HasPriorIssue, "A delayed result cannot flag a different login");

    var nextLogin = tile.UncheckedPatron ?? throw new InvalidDataException("Later sign-in must be checked");
    tile.SetPriorIssue(nextLogin, false);
    Check(!tile.HasPriorIssue && tile.UncheckedPatron is null, "A negative result is final for the active login");

    tile.UpdateInfo(first with { Username = @"LOCAL\sample" }, source);
    Check(!tile.HasPriorIssue && tile.UncheckedPatron is null, "An unrelated domain is not matched");
    tile.UpdateInfo(first with { Username = null }, source);
    Check(!tile.HasPriorIssue && tile.UncheckedPatron is null, "Signing out clears the issue status");
    Console.WriteLine("PASS prior-issue status follows the console login and clears on change");
}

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
        await StartFrames(stream, live: true);
        await SendFrame(stream, 255, live: true);
        await Request(stream, true);
        await SendFrame(stream, 0, live: true);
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

async Task CheckControl()
{
    using var input = new RemoteInput();
    using var disconnect = CancellationTokenSource.CreateLinkedTokenSource(token);
    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var beforeConfirm = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    await RunFixture(async stream =>
    {
        await StartFrames(stream, live: true);
        await SendFrame(stream, 255, live: true);
        await Request(stream, true);
        await ready.Task.WaitAsync(token);
        await AssertQuiet(stream);
        beforeConfirm.SetResult();
        await KeyMessage(stream, 'a', true);
        await PointerMessage(stream, 12, 20, 1);
        await PointerMessage(stream, 12, 20, 9);
        await PointerMessage(stream, 12, 20, 1);
        await KeyMessage(stream, 'a', false);
        await PointerMessage(stream, 12, 20, 0);
        await KeyMessage(stream, 'b', true);
        await PointerMessage(stream, 40, 55, 1);
        disconnect.Cancel();
        await KeyMessage(stream, 'b', false);
        await PointerMessage(stream, 40, 55, 0);
        Check(await stream.ReadAsync(new byte[1], token) == 0, "Disconnect closed the connection");
    }, async station =>
    {
        var result = await ViewerSession.Run(station, true, async _ =>
        {
            input.Send(RemoteCommand.Key, 'z', 1);
            input.Send(RemoteCommand.Pointer, 1, 1, 1);
            ready.SetResult();
            await beforeConfirm.Task.WaitAsync(token);
            input.Send(RemoteCommand.Enable);
            input.Send(RemoteCommand.Key, 'a', 1);
            input.Send(RemoteCommand.Pointer, 12, 20, 1);
            input.Send(RemoteCommand.Wheel, 12, 20, 1);
            input.Send(RemoteCommand.Disable);
            input.Send(RemoteCommand.Key, 'z', 1);
            input.Send(RemoteCommand.Pointer, 1, 1, 1);
            input.Send(RemoteCommand.Enable);
            input.Send(RemoteCommand.Key, 'b', 1);
            input.Send(RemoteCommand.Pointer, 40, 55, 1);
        }, disconnect.Token, input);
        Check(result == SessionResult.Cancelled, "Live input session disconnected cleanly");
    });
    Console.WriteLine("PASS view-only input gating, mouse and keyboard forwarding, and release on stop and disconnect");
}

async Task AssertQuiet(Stream stream)
{
    using var quiet = CancellationTokenSource.CreateLinkedTokenSource(token);
    quiet.CancelAfter(200);
    try
    {
        await stream.ReadExactlyAsync(new byte[1], quiet.Token);
        throw new InvalidDataException("Input was sent before control was enabled");
    }
    catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
}

async Task KeyMessage(Stream stream, int key, bool down)
{
    var message = await Read(stream, 8);
    Check(message[0] == 4 && message[1] == (down ? 1 : 0) &&
        BinaryPrimitives.ReadInt32BigEndian(message.AsSpan(4)) == key, "Expected remote key event");
}

async Task PointerMessage(Stream stream, int x, int y, int mask)
{
    var message = await Read(stream, 6);
    Check(message[0] == 5 && message[1] == mask &&
        BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(2)) == x &&
        BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(4)) == y, "Expected remote pointer event");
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

async Task StartFrames(Stream stream, bool live = false)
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
    byte[] previewFormat = [16, 16, 0, 1, 0, 31, 0, 63, 0, 31, 11, 5, 0];
    var expected = live ? format.AsSpan(0, 13) : previewFormat.AsSpan();
    Check(pixelFormat[0] == 0 && pixelFormat.AsSpan(4, 13).SequenceEqual(expected),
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

async Task SendFrame(Stream stream, byte red, bool split = false, bool live = false)
{
    await stream.WriteAsync(new byte[] { 0, 0, 0, split ? (byte)2 : (byte)1 }, token);
    var height = split ? 180 : 360;
    var bytesPerPixel = live ? 4 : 2;
    var pixels = new byte[640 * height * bytesPerPixel];
    for (var index = 0; index < pixels.Length; index += bytesPerPixel)
        pixels[index + (live ? 2 : 1)] = live ? red : (byte)(red & 0xf8);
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
