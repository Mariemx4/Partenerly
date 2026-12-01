using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Partnerly.Application;

namespace Partnerly.Infrastructure;

/// <summary>
/// clamd over TCP with the INSTREAM command: "zINSTREAM\0", then chunks of [4-byte big-endian length][bytes], then a zero
/// length. The reply is "stream: OK", "stream: &lt;signature&gt; FOUND" or an error (size limit, overload), which is
/// reported as <see cref="ScanVerdict.Unavailable"/> so the file stays pending and is retried — never served.
/// </summary>
public sealed class ClamAvScanner(string host, int port, TimeSpan timeout) : IMalwareScanner
{
    private const int Chunk = 64 * 1024;

    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, limit.Token);
            await using var stream = client.GetStream();
            await stream.WriteAsync("zINSTREAM\0"u8.ToArray(), limit.Token);
            var buffer = new byte[Chunk];
            var size = new byte[4];
            int read;
            while ((read = await content.ReadAsync(buffer, limit.Token)) > 0)
            {
                BinaryPrimitives.WriteUInt32BigEndian(size, (uint)read);
                await stream.WriteAsync(size, limit.Token);
                await stream.WriteAsync(buffer.AsMemory(0, read), limit.Token);
            }
            BinaryPrimitives.WriteUInt32BigEndian(size, 0);
            await stream.WriteAsync(size, limit.Token);
            var reply = new MemoryStream();
            while ((read = await stream.ReadAsync(buffer, limit.Token)) > 0)
            {
                reply.Write(buffer, 0, read);
                if (buffer.AsSpan(0, read).Contains((byte)0)) break;
            }
            return Parse(Encoding.ASCII.GetString(reply.ToArray()));
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new ScanResult(ScanVerdict.Unavailable);
        }
    }

    public static ScanResult Parse(string reply)
    {
        var text = reply.TrimEnd('\0', '\n', '\r', ' ');
        if (text.EndsWith(": OK", StringComparison.Ordinal)) return new ScanResult(ScanVerdict.Clean);
        if (text.EndsWith(" FOUND", StringComparison.Ordinal))
        {
            var start = text.IndexOf(": ", StringComparison.Ordinal);
            var name = start >= 0 ? text[(start + 2)..^" FOUND".Length] : "unknown";
            return new ScanResult(ScanVerdict.Infected, name);
        }
        return new ScanResult(ScanVerdict.Unavailable);
    }
}

/// <summary>Development only (startup refuses it elsewhere): treats every upload as clean when no ClamAV runs locally.</summary>
public sealed class DevelopmentAllowScanner : IMalwareScanner
{
    public Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken = default) => Task.FromResult(new ScanResult(ScanVerdict.Clean));
}
