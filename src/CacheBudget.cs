namespace Efur.Desktop;

internal sealed record CacheBudget(int ImagesMiB=2048,int VideoMiB=4096,int MemoryMiB=512)
{
    internal long ImageBytes=>(long)ImagesMiB*1024*1024;
    internal long VideoBytes=>(long)VideoMiB*1024*1024;
    internal long MemoryBytes=>(long)MemoryMiB*1024*1024;
    internal CacheBudget Normalize()=>new(Math.Clamp(ImagesMiB,128,8192),Math.Clamp(VideoMiB,256,32768),Math.Clamp(MemoryMiB,64,2048));
    internal static CacheBudget From(ClientPreferences p)=>new CacheBudget(p.ImageCacheMiB,p.VideoCacheMiB,p.MemoryCacheMiB).Normalize();
}
