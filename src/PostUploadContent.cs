using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;

namespace Efur.Desktop;

internal sealed class PostUploadContent(HttpContent source, Action<long, long> report) : HttpContent
{
    protected override bool TryComputeLength(out long length)
    {
        length = source.Headers.ContentLength ?? -1;
        return length >= 0;
    }

    protected override Task SerializeToStreamAsync(Stream destination, TransportContext? context) =>
        SerializeToStreamAsync(destination, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream destination, TransportContext? context, CancellationToken cancel)
    {
        long total = source.Headers.ContentLength ?? -1;
        long sent = 0;
        report(sent, total);
        var timer = Stopwatch.StartNew();
        var input = await source.ReadAsStreamAsync(cancel);
        if (input.CanSeek) input.Position = 0;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            int count;
            while ((count = await input.ReadAsync(buffer.AsMemory(0, 65536), cancel)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, count), cancel);
                sent += count;
                if (sent < total && timer.ElapsedMilliseconds >= 200)
                {
                    report(sent, total);
                    timer.Restart();
                }
            }
            report(sent, total);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) source.Dispose();
        base.Dispose(disposing);
    }
}