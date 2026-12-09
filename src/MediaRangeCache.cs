using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Efur.Desktop;

internal sealed record CachedMediaInfo(long Length,string Type,string? ETag,string? Modified)
{
    internal string Version=>Length+"|"+ETag+"|"+Modified;
}

internal sealed class MediaRangeCache(HttpClient client,DiskAssetCache disk)
{
    internal const int BlockSize=512*1024;
    private readonly SemaphoreSlim network=new(4);
    private static string InfoKey(Uri uri)=>uri.AbsoluteUri+"|info-v1";
    private static string BlockKey(Uri uri,CachedMediaInfo info,long block)=>uri.AbsoluteUri+"|"+info.Version+"|"+block;
    internal async Task<CachedMediaInfo> Info(Uri uri,CancellationToken cancel=default)
    {
        byte[] data=await disk.Get(InfoKey(uri),async()=>
        {
            var (info,_)=await Fetch(uri,0,0,null);
            return JsonSerializer.SerializeToUtf8Bytes(info);
        },cancel);
        try
        {
            var info=JsonSerializer.Deserialize<CachedMediaInfo>(data);
            if(info is null||info.Length<=0||info.Type.Contains('\r')||info.Type.Contains('\n'))throw new InvalidDataException("Invalid media cache metadata");return info;
        }
        catch(Exception ex)when(ex is JsonException or InvalidDataException){await disk.Remove(InfoKey(uri));throw new IOException("Invalid media metadata; retry playback",ex);}
    }
    internal async Task<byte[]> Block(Uri uri,CachedMediaInfo info,long index,CancellationToken cancel=default)
    {
        long start=checked(index*BlockSize);if(start<0||start>=info.Length)throw new IOException("Invalid media range");int size=(int)Math.Min(BlockSize,info.Length-start);
        string key=BlockKey(uri,info,index);
        byte[] data=await disk.Get(key,async()=>
        {
            try {var (_,bytes)=await Fetch(uri,start,start+size-1,info);return bytes;}
            catch(InvalidDataException){await disk.Remove(InfoKey(uri));throw;}
        },cancel);
        if(data.Length!=size){await disk.Remove(key);throw new IOException("Incomplete cached media block; retry playback");}return data;
    }
    private async Task<(CachedMediaInfo Info,byte[] Bytes)> Fetch(Uri uri,long start,long end,CachedMediaInfo? expected)
    {
        if(uri.Scheme!="https")throw new IOException("Invalid media scheme");
        await network.WaitAsync();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);request.Headers.Range=new RangeHeaderValue(start,end);request.Headers.AcceptEncoding.ParseAdd("identity");
            if(disk.Volatile(uri.AbsoluteUri))request.Headers.CacheControl=new(){NoStore=true,NoCache=true};
            if(expected?.ETag is string tag&&EntityTagHeaderValue.TryParse(tag,out var parsed)&&!parsed.IsWeak)request.Headers.IfRange=new RangeConditionHeaderValue(parsed);
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);response.EnsureSuccessStatusCode();
            bool partial=response.StatusCode==HttpStatusCode.PartialContent;long length=partial?response.Content.Headers.ContentRange?.Length??-1:response.Content.Headers.ContentLength??-1;
            if(length<=0||partial&&response.Content.Headers.ContentRange?.From!=start)throw new InvalidDataException("Unsupported media range response");
            string type=response.Content.Headers.ContentType?.MediaType??"application/octet-stream";
            if(!(type.StartsWith("video/")||type.StartsWith("audio/")||type is "application/octet-stream" or "application/mp4"))throw new InvalidDataException("Response is not playable media");
            var info=new CachedMediaInfo(length,type,response.Headers.ETag?.ToString(),response.Content.Headers.LastModified?.ToString("R"));
            if(expected is not null&&(info.Length!=expected.Length||expected.ETag is not null&&expected.ETag!=info.ETag||expected.Modified is not null&&expected.Modified!=info.Modified))throw new InvalidDataException("The media file changed; retry playback");
            using var source=await response.Content.ReadAsStreamAsync(timeout.Token);
            if(!partial&&start>0)
            {
                byte[] skip=new byte[16384];long remaining=start;while(remaining>0){int n=await source.ReadAsync(skip.AsMemory(0,(int)Math.Min(skip.Length,remaining)),timeout.Token);if(n==0)throw new EndOfStreamException();remaining-=n;}
            }
            int size=(int)Math.Min(end-start+1,length-start);var bytes=await CacheStreams.ReadExactly(source,size,timeout.Token);return(info,bytes);
        }
        finally{network.Release();}
    }
}
