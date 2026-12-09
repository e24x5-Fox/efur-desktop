using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

internal sealed class ImageAssetCache(HttpClient client,DiskAssetCache disk,long memoryLimit=64*1024*1024)
{
    private sealed record MemoryEntry(BitmapSource Bitmap,long Bytes,long Age);
    private readonly Dictionary<string,MemoryEntry> memory=[];
    private readonly ConcurrentDictionary<string,Lazy<Task<BitmapSource>>> pending=new();
    private readonly object sync=new();
    private long clock,generation,memoryHits;
    internal long MemoryHits=>Interlocked.Read(ref memoryHits);
    private long budget=memoryLimit;
    internal long MemoryLimit {get{lock(sync)return budget;}}
    internal void SetMemoryLimit(long value){lock(sync){budget=Math.Max(0,value);long used=memory.Values.Sum(x=>x.Bytes);foreach(var old in memory.OrderBy(x=>x.Value.Age).ToArray()){if(used<=budget)break;used-=old.Value.Bytes;memory.Remove(old.Key);}}}
    private static string MemoryKey(Uri uri, int width) => uri.AbsoluteUri + "|" + width;

    internal bool TryGetMemory(Uri uri, int width, out BitmapSource? bitmap)
    {
        string key = MemoryKey(uri, width);
        lock (sync)
        {
            if (!disk.Volatile(uri.AbsoluteUri) && memory.TryGetValue(key, out var hit))
            {
                memory[key] = hit with { Age = ++clock };
                Interlocked.Increment(ref memoryHits);
                bitmap = hit.Bitmap;
                return true;
            }
        }
        bitmap = null;
        return false;
    }

    internal async Task<BitmapSource?> GetCached(Uri uri, int width, CancellationToken cancel)
    {
        if (uri.Scheme != "https") return null;
        if (TryGetMemory(uri, width, out var ready)) return ready;
        long epoch;
        lock (sync) epoch = generation;
        byte[]? data = await disk.ReadCached(uri.AbsoluteUri, cancel);
        if (data is null) return null;
        try
        {
            var bitmap = await Task.Run(() => RasterMedia.FirstFrame(data, width), cancel);
            cancel.ThrowIfCancellationRequested();
            Remember(uri, MemoryKey(uri, width), bitmap, epoch);
            return bitmap;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            // A visible load can recover a damaged cache entry through the normal path.
            return null;
        }
    }

    private void Remember(Uri uri, string key, BitmapSource bitmap, long epoch)
    {
        lock (sync)
        {
            long size = (long)bitmap.PixelWidth * bitmap.PixelHeight * 4;
            if (epoch != generation || size > budget || disk.Volatile(uri.AbsoluteUri)) return;
            memory[key] = new(bitmap, size, ++clock);
            long used = memory.Values.Sum(x => x.Bytes);
            if (used <= budget) return;
            foreach (var old in memory.OrderBy(x => x.Value.Age).ToArray())
            {
                if (used <= budget) break;
                used -= old.Value.Bytes;
                memory.Remove(old.Key);
            }
        }
    }

    internal async Task<BitmapSource> Get(Uri uri,int width,CancellationToken cancel=default)
    {
        if(uri.Scheme!="https")throw new IOException("Invalid image scheme");
        string key = MemoryKey(uri, width);
        long epoch;
        if (TryGetMemory(uri, width, out var ready)) return ready!;
        lock (sync) epoch = generation;
        string operation=epoch+":"+key;
        var lazy=pending.GetOrAdd(operation,ignored=>new Lazy<Task<BitmapSource>>(async()=>
        {
            try
            {
                BitmapSource? bitmap=null;
                for(int attempt=0;attempt<2;attempt++)
                {
                    var data=await disk.Get(uri.AbsoluteUri,()=>Download(uri));
                    try
                    {
                        bitmap=await Task.Run<BitmapSource>(()=>RasterMedia.FirstFrame(data,width));break;
                    }
                    catch(Exception ex)when(ex is not OutOfMemoryException and not OperationCanceledException)
                    {await disk.Remove(uri.AbsoluteUri);if(attempt==1)throw;}
                }
                if(bitmap is null)throw new IOException("Invalid image");
                Remember(uri, key, bitmap, epoch);
                return bitmap;
            }
            finally{pending.TryRemove(operation,out _);}
        }));
        return await lazy.Value.WaitAsync(cancel);
    }
    internal Task<byte[]> Data(Uri uri,CancellationToken cancel=default)=>disk.Get(uri.AbsoluteUri,()=>Download(uri),cancel);
    internal bool Volatile(Uri uri)=>disk.Volatile(uri.AbsoluteUri);

    internal async Task<BitmapSource> GetPreviewInMemory(Uri uri, int width, CancellationToken cancel)
    {
        if (uri.Scheme != "https" || !Volatile(uri)) throw new IOException("Invalid protected image");
        var data = await Download(uri, cancel);
        return await Task.Run(() => RasterMedia.FirstFrame(data, width), cancel);
    }
    private async Task<byte[]> Download(Uri uri, CancellationToken cancel = default)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);timeout.CancelAfter(TimeSpan.FromSeconds(60));using var request=new HttpRequestMessage(HttpMethod.Get,uri);if(disk.Volatile(uri.AbsoluteUri))request.Headers.CacheControl=new(){NoStore=true,NoCache=true};using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength>30_000_000)throw new IOException("Image is too large");
        using var source=await response.Content.ReadAsStreamAsync(timeout.Token);return await CacheStreams.ReadBounded(source,30_000_000,timeout.Token);
    }
    internal void ClearMemory(){lock(sync){generation++;memory.Clear();}}
    internal long MemoryBytes{get{lock(sync)return memory.Values.Sum(x=>x.Bytes);}}
}

internal static class CacheStreams
{
    internal static async Task<byte[]> ReadBounded(Stream source,int limit,CancellationToken cancel=default)
    {
        using var output=new MemoryStream();byte[] buffer=new byte[16384];int count;
        while((count=await source.ReadAsync(buffer,cancel))>0){if(output.Length+count>limit)throw new IOException("Response exceeds the size limit");await output.WriteAsync(buffer.AsMemory(0,count),cancel);}return output.ToArray();
    }
    internal static async Task<byte[]> ReadExactly(Stream source,int length,CancellationToken cancel=default)
    {
        var result=new byte[length];await source.ReadExactlyAsync(result,cancel);return result;
    }
}
