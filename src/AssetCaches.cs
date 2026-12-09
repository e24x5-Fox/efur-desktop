using System.IO;
using System.Net.Http;

namespace Efur.Desktop;

internal sealed class AssetCaches : IDisposable
{
    internal const long ImageLimit=2L*1024*1024*1024,MediaLimit=4L*1024*1024*1024;
    private static readonly Lazy<AssetCaches> shared=new(()=>new(Path.Combine(SessionStore.DirectoryPath,"cache"),new HttpClient { Timeout=TimeSpan.FromSeconds(60) },CacheBudget.From(ClientPreferences.Load()),encryptRestricted:true));
    internal static AssetCaches Shared=>shared.Value;
    internal static void Shutdown(){if(shared.IsValueCreated)shared.Value.server?.Dispose();}
    public void Dispose(){lock(sync){server?.Dispose();server=null;}}
    internal readonly DiskAssetCache ImageDisk,MediaDisk;
    internal readonly ImageAssetCache Images;
    internal readonly MediaRangeCache Media;
    internal readonly RestrictedAssetPolicy Policy;
    internal readonly Task Ready;
    private Task cleanup=Task.CompletedTask;
    internal Task Cleanup {get{lock(sync)return Task.WhenAll(Ready,cleanup);}}
    private readonly object sync=new();
    private MediaCacheServer? server;
    internal AssetCaches(string directory,HttpClient client,CacheBudget? budget=null,bool encryptRestricted=false)
    {
        var limits=(budget??new()).Normalize();
        Policy=new(directory);
        Func<string,bool> bypass=encryptRestricted?_=>Policy.MigrationPending:Policy.Bypass;
        Func<string,bool>? encrypt=encryptRestricted?Policy.IsRestricted:null;
        ImageDisk=new(Path.Combine(directory,"images"),limits.ImageBytes,bypass:bypass,encrypt:encrypt);
        MediaDisk=new(Path.Combine(directory,"media"),limits.VideoBytes,MediaRangeCache.BlockSize+65536,bypass,encrypt);
        Images=new(client,ImageDisk,limits.MemoryBytes);Media=new(client,MediaDisk);_=ImageDisk.Trim();_=MediaDisk.Trim();
        Ready=Policy.Initialize(ImageDisk,MediaDisk);
        ImageDisk.Initialization=MediaDisk.Initialization=Ready;
    }
    internal void Protect(IEnumerable<string> imageUrls,IEnumerable<string> videoUrls)
    {
        var pictures=imageUrls.Distinct().ToArray();var videos=videoUrls.Distinct().ToArray();
        bool changed=Policy.Block(pictures.Concat(videos));
        if(changed)Images.ClearMemory();
        var tasks=pictures.Select(url=>ImageDisk.Remove(url,plaintextOnly:true)).ToList();
        // Old video block filenames contain a validator that cannot be recovered from
        // their hash. Clear this store on a newly restricted video, never account data.
        if(changed&&videos.Length>0)tasks.Add(MediaDisk.Clear(plaintextOnly:true));
        lock(sync)cleanup=Task.WhenAll(cleanup,Task.WhenAll(tasks));
    }
    internal Uri Playback(Uri source)
    {
        if(source.Scheme!="https")return source;
        lock(sync){server??=new(Media);return server.Register(source);}
    }
    internal async Task Clear(){Images.ClearMemory();await Task.WhenAll(ImageDisk.Clear(),MediaDisk.Clear());await Policy.Initialize(ImageDisk,MediaDisk);}
    internal async Task Resize(CacheBudget budget){var limits=budget.Normalize();Images.SetMemoryLimit(limits.MemoryBytes);await Task.WhenAll(ImageDisk.SetLimit(limits.ImageBytes),MediaDisk.SetLimit(limits.VideoBytes));}
    internal async Task ClearImages(){Images.ClearMemory();await ImageDisk.Clear();}
    internal Task ClearVideo()=>MediaDisk.Clear();
}
