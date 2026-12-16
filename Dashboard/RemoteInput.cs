using System.Buffers.Binary;
using System.IO;
using System.Threading.Channels;

namespace CyberCenterDashboard;

internal enum RemoteCommand { Enable = 1, Disable, Key, Pointer, Reset, Wheel }

internal sealed class RemoteInput : IDisposable
{
    private readonly CancellationTokenSource failure = new();
    private readonly Channel<(RemoteCommand Command, int A, int B, int C)> commands =
        Channel.CreateBounded<(RemoteCommand, int, int, int)>(256);

    internal CancellationToken Failure => failure.Token;

    internal bool Send(RemoteCommand command, int a = 0, int b = 0, int c = 0)
    {
        if (!failure.IsCancellationRequested && commands.Writer.TryWrite((command, a, b, c)))
            return true;

        failure.Cancel();
        return false;
    }

    internal async Task WriteTo(Stream pipe, CancellationToken token)
    {
        var packet = new byte[16];
        try
        {
            await foreach (var (command, a, b, c) in commands.Reader.ReadAllAsync(token))
            {
                BinaryPrimitives.WriteInt32LittleEndian(packet, (int)command);
                BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), a);
                BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8), b);
                BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(12), c);
                await pipe.WriteAsync(packet, token);
                await pipe.FlushAsync(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
        catch (IOException)
        {
            if (!token.IsCancellationRequested)
                failure.Cancel();
        }
    }

    public void Dispose() => failure.Dispose();
}
