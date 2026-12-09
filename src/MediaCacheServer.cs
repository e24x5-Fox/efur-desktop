using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;

namespace Efur.Desktop;

// MediaElement's native network stack does not use HttpClient. This loopback-only
// range adapter streams through the same external proxy environment as the app.
internal sealed class MediaCacheServer : IDisposable
{
    private readonly TcpListener listener=new(IPAddress.Loopback,0);
    private readonly CancellationTokenSource stopping=new();
    private readonly MediaRangeCache cache;
    private readonly ConcurrentDictionary<string,Uri> sources=new();
    private readonly string token=Guid.NewGuid().ToString("N");
    private readonly SemaphoreSlim clients=new(12);
    internal readonly int Port;
    internal MediaCacheServer(MediaRangeCache cache)
    {
        this.cache=cache;listener.Start();Port=((IPEndPoint)listener.LocalEndpoint).Port;_=Accept();
    }
    internal Uri Register(Uri uri)
    {
        if(uri.Scheme!="https")return uri;
        string extension=Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();if(extension is not (".mp4" or ".webm" or ".m4v" or ".mov" or ".wmv" or ".mp3" or ".wav" or ".ogg"))extension=".mp4";
        string path="/"+token+"/"+DiskAssetCache.Key(uri.AbsoluteUri)+extension;sources[path]=uri;return new Uri($"http://127.0.0.1:{Port}{path}");
    }
    private async Task Accept()
    {
        try{while(!stopping.IsCancellationRequested){var client=await listener.AcceptTcpClientAsync(stopping.Token);_=Serve(client);}}
        catch(Exception ex)when(ex is OperationCanceledException or SocketException or ObjectDisposedException){}
    }
    internal static (long Start,long End)? ParseRange(string? range,long length)
    {
        if(range is null)return(0,length-1);
        if(!range.StartsWith("bytes=",StringComparison.OrdinalIgnoreCase)||range.Contains(','))return null;
        var parts=range[6..].Split('-');if(parts.Length!=2)return null;
        if(parts[0].Length==0){if(!long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out long suffix)||suffix<=0)return null;return(Math.Max(0,length-suffix),length-1);}
        if(!long.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out long start)||start>=length)return null;
        long end=length-1;if(parts[1].Length>0&&!long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out end))return null;
        if(start<0||end<start)return null;return(start,Math.Min(end,length-1));
    }
    private async Task Serve(TcpClient client)
    {
        bool entered=false,headersSent=false;
        using(client)
        {
            try
            {
                await clients.WaitAsync(stopping.Token);entered=true;client.NoDelay=true;var stream=client.GetStream();
                using var headerTimeout=CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);headerTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                using var reader=new StreamReader(stream,Encoding.ASCII,false,1024,true);string? line=await reader.ReadLineAsync(headerTimeout.Token);if(line is null)return;
                int total=line.Length;var request=line.Split(' ');if(request.Length!=3||request[0] is not ("GET" or "HEAD")){await Header(stream,405,0);return;}
                string? range=null,host=null;
                while(!string.IsNullOrEmpty(line=await reader.ReadLineAsync(headerTimeout.Token)))
                {
                    total+=line.Length;if(total>16384){await Header(stream,431,0);return;}int colon=line.IndexOf(':');if(colon<=0)continue;string name=line[..colon];string value=line[(colon+1)..].Trim();
                    if(name.Equals("Range",StringComparison.OrdinalIgnoreCase))range=value;if(name.Equals("Host",StringComparison.OrdinalIgnoreCase))host=value;
                }
                if(host!=$"127.0.0.1:{Port}"||!sources.TryGetValue(request[1],out var uri)){await Header(stream,404,0);return;}
                var info=await cache.Info(uri,stopping.Token);var bounds=ParseRange(range,info.Length);
                if(bounds is null){await Header(stream,416,0,"application/octet-stream",$"Content-Range: bytes */{info.Length}\r\n");return;}
                var(start,end)=bounds.Value;long count=end-start+1;
                // Fetch the first block before committing success headers, so a network
                // failure is an HTTP error rather than a falsely complete cache hit.
                byte[]? first=request[0]=="HEAD"?null:await cache.Block(uri,info,start/MediaRangeCache.BlockSize,stopping.Token);
                await Header(stream,range is null?200:206,count,info.Type,range is null?"":$"Content-Range: bytes {start}-{end}/{info.Length}\r\n");headersSent=true;
                if(request[0]=="HEAD")return;
                for(long position=start;position<=end;)
                {
                    long index=position/MediaRangeCache.BlockSize;byte[] data=first??await cache.Block(uri,info,index,stopping.Token);first=null;int offset=(int)(position%MediaRangeCache.BlockSize);int n=(int)Math.Min(data.Length-offset,end-position+1);if(n<=0)throw new IOException("Invalid media block");
                    await stream.WriteAsync(data.AsMemory(offset,n),stopping.Token);position+=n;
                }
            }
            catch(Exception ex)when(ex is IOException or SocketException or HttpRequestException or OperationCanceledException or ObjectDisposedException)
            {
                if(!headersSent&&client.Connected)try{await Header(client.GetStream(),502,0);}catch(Exception failure)when(failure is IOException or SocketException or ObjectDisposedException){}
            }
            finally{if(entered)clients.Release();}
        }
    }
    private static Task Header(Stream stream,int status,long length,string type="application/octet-stream",string extra="")
    {
        string reason=status switch {200=>"OK",206=>"Partial Content",404=>"Not Found",405=>"Method Not Allowed",416=>"Range Not Satisfiable",431=>"Request Header Fields Too Large",_=>"Bad Gateway"};
        return stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {reason}\r\nContent-Length: {length}\r\nContent-Type: {type}\r\nAccept-Ranges: bytes\r\nConnection: close\r\nCache-Control: no-store\r\n{extra}\r\n")).AsTask();
    }
    public void Dispose(){stopping.Cancel();listener.Stop();}
}
