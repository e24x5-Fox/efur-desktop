using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunCacheTests(List<string> log,string directory,bool interactiveMedia=true)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);lock(log)log.Add("PASS "+name);}
        string root=Path.Combine(directory,"cache-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var disk=new DiskAssetCache(Path.Combine(root,"store"),16,64);int downloads=0;
        Task<byte[]> Fetch(){downloads++;return Task.FromResult(new byte[]{1,2,3,4});}
        await disk.Get("https://fixture.invalid/avatar?size=small",Fetch);await disk.Get("https://fixture.invalid/avatar?size=small",Fetch);Check(downloads==1,"A repeated asset reads disk without another network request");
        var reopened=new DiskAssetCache(disk.DirectoryPath,16,64);var restored=await reopened.Get("https://fixture.invalid/avatar?size=small",()=>throw new IOException("offline"));Check(restored.SequenceEqual(new byte[]{1,2,3,4}),"Disk cache survives reopening the cache service and works offline");
        await disk.Get("../../session.json",Fetch);Check(Directory.GetFiles(disk.DirectoryPath).All(p=>Path.GetFileName(p).Length==70)&&!File.Exists(Path.Combine(root,"session.json")),"URLs and traversal-shaped keys become fixed SHA256 filenames inside the cache");
        var tiny=new DiskAssetCache(Path.Combine(root,"lru"),12,64);await tiny.Get("a",()=>Task.FromResult(new byte[4]));await tiny.Get("b",()=>Task.FromResult(new byte[4]));await tiny.Get("c",()=>Task.FromResult(new byte[4]));
        foreach(var file in Directory.GetFiles(tiny.DirectoryPath))File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddMinutes(-5));File.SetLastWriteTimeUtc(Path.Combine(tiny.DirectoryPath,DiskAssetCache.Key("b")+".entry"),DateTime.UtcNow.AddMinutes(-10));await tiny.Read("a");await tiny.Get("d",()=>Task.FromResult(new byte[4]));Check(await tiny.Read("b") is null&&await tiny.Read("a") is not null&&(await tiny.Usage()).Bytes<=12,"LRU eviction removes the least recently used entry and respects the byte limit");
        var gate=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);int concurrent=0;var pending=Enumerable.Range(0,8).Select(_=>disk.Get("shared",()=>{Interlocked.Increment(ref concurrent);return gate.Task;})).ToArray();for(int i=0;i<100&&concurrent==0;i++)await Task.Delay(5);gate.SetResult([9,8]);await Task.WhenAll(pending);Check(concurrent==1,"Concurrent asset requests share one download");
        gate=new(TaskCreationOptions.RunContinuationsAsynchronously);int clearFetch=0;var clearing=disk.Get("clear-race",()=>{clearFetch++;return gate.Task;});for(int i=0;i<100&&clearFetch==0;i++)await Task.Delay(5);await disk.Clear();gate.SetResult([7,7]);await clearing;Check((await disk.Usage()).Bytes==0,"Clearing cache prevents a previously started download from repopulating it");
        int failures=0;for(int i=0;i<2;i++)try{await disk.Get("failed",()=>{failures++;throw new HttpRequestException("fixture");});}catch(HttpRequestException){}Check(failures==2&&await disk.Read("failed") is null,"Failed downloads are not cached and can retry");
        bool oversized=false;try{await disk.Get("oversized",()=>Task.FromResult(new byte[65]));}catch(IOException){oversized=true;}Check(oversized&&await disk.Read("oversized") is null,"Oversized cache entries are rejected before writing");
        string blocked=Path.Combine(root,"not-a-directory");File.WriteAllText(blocked,"fixture");var unavailable=new DiskAssetCache(blocked,100);Check((await unavailable.Get("asset",Fetch)).Length==4,"An unavailable cache directory does not prevent viewing a downloaded asset");

        var bitmap=BitmapSource.Create(16,12,96,96,PixelFormats.Bgra32,null,Enumerable.Repeat((byte)220,16*12*4).ToArray(),16*4);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var pngStream=new MemoryStream();encoder.Save(pngStream);byte[] png=pngStream.ToArray();
        using var waveStream=new MemoryStream();using(var writer=new BinaryWriter(waveStream,Encoding.ASCII,true)){int length=48000*2*8;writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+length);writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(48000);writer.Write(96000);writer.Write((short)2);writer.Write((short)16);writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(length);writer.Write(new byte[length]);}byte[] wave=waveStream.ToArray();
        var handler=new TestHandler();int imageRequests=0,mediaRequests=0;bool offline=false,brokenImage=false,ignoreRanges=false,shortMedia=false;string mediaTag="\"fixture-v1\"";int slowImage=0;TaskCompletionSource<bool>? imageGate=null;
        handler.Handle=async request=>
        {
            if(offline)throw new HttpRequestException("fixture offline");Check(!request.Headers.Contains("X-Parse-Session-Token"),"Asset downloads do not send the account session token");
            if(request.RequestUri!.AbsolutePath.EndsWith(".png"))
            {
                Interlocked.Increment(ref imageRequests);if(imageGate is not null){Interlocked.Increment(ref slowImage);await imageGate.Task;}
                return new(HttpStatusCode.OK){Content=new ByteArrayContent(brokenImage?[1,2,3]:png)};
            }
            Interlocked.Increment(ref mediaRequests);var range=request.Headers.Range?.Ranges.Single();Check(range?.From is not null&&range.To-range.From<MediaRangeCache.BlockSize,"Video requests fetch bounded ranges instead of downloading the entire file");
            long start=range!.From!.Value,end=Math.Min(range.To??wave.Length-1,wave.Length-1);byte[] bytes=ignoreRanges?wave:wave.AsSpan((int)start,(int)(end-start+1)).ToArray();
            var response=new HttpResponseMessage(ignoreRanges?HttpStatusCode.OK:HttpStatusCode.PartialContent){Content=new ByteArrayContent(shortMedia&&bytes.Length>1?bytes[..1]:bytes)};response.Content.Headers.ContentType=new("audio/wav");response.Headers.ETag=new EntityTagHeaderValue(mediaTag);if(!ignoreRanges)response.Content.Headers.ContentRange=new(start,end,wave.Length);return response;
        };
        using var http=new HttpClient(handler);var service=new AssetCaches(Path.Combine(root,"assets"),http);var imageUri=new Uri("https://fixture.invalid/avatar.png");var mediaUri=new Uri("https://fixture.invalid/silence.wav");
        var first=await service.Images.Get(imageUri,32);var again=await service.Images.Get(imageUri,32);Check(ReferenceEquals(first,again)&&first.IsFrozen&&imageRequests==1,"Decoded images are reused from a bounded memory cache and are frozen for WPF");
        offline=true;service.Images.ClearMemory();var fromDisk=await service.Images.Get(imageUri,6);Check(fromDisk.PixelWidth==6&&imageRequests==1,"A different decode size reuses encoded disk data while offline");offline=false;
        var smallMemory=new ImageAssetCache(http,service.ImageDisk,1);await smallMemory.Get(imageUri,32);Check(smallMemory.MemoryBytes==0,"Images exceeding the memory budget are displayed without retaining a memory cache reference");
        brokenImage=true;var corruptUri=new Uri("https://fixture.invalid/bad.png");bool bad=false;try{await service.Images.Get(corruptUri,32);}catch(Exception){bad=true;}Check(bad&&await service.ImageDisk.Read(corruptUri.AbsoluteUri) is null,"Undecodable image responses are removed rather than poisoning disk cache");brokenImage=false;
        imageGate=new(TaskCreationOptions.RunContinuationsAsynchronously);var cancelUri=new Uri("https://fixture.invalid/cancel.png");using var cancellation=new CancellationTokenSource();var canceled=service.Images.Get(cancelUri,30,cancellation.Token);for(int i=0;i<100&&slowImage==0;i++)await Task.Delay(5);var survivor=service.Images.Get(cancelUri,30);cancellation.Cancel();bool canceledOnly=false;try{await canceled;}catch(OperationCanceledException){canceledOnly=true;}imageGate.SetResult(true);await survivor;imageGate=null;Check(canceledOnly,"Cancelling one image view does not cancel another view's shared download");

        var media=service.Media;var info=await media.Info(mediaUri);var block0=await media.Block(mediaUri,info,0);var block1=await media.Block(mediaUri,info,1);Check(block0.Length==MediaRangeCache.BlockSize&&block1.Length==wave.Length-MediaRangeCache.BlockSize&&mediaRequests==3,"Media metadata and two streamed blocks are cached independently");
        offline=true;var restarted=new MediaRangeCache(http,new DiskAssetCache(service.MediaDisk.DirectoryPath,AssetCaches.MediaLimit,MediaRangeCache.BlockSize+65536));var restoredInfo=await restarted.Info(mediaUri);Check((await restarted.Block(mediaUri,restoredInfo,1)).SequenceEqual(block1)&&mediaRequests==3,"Cached video blocks survive a service restart and play without network access");
        Check(MediaCacheServer.ParseRange("bytes=10-19",100)==(10L,19L)&&MediaCacheServer.ParseRange("bytes=-20",100)==(80L,99L)&&MediaCacheServer.ParseRange("bytes=90-",100)==(90L,99L)&&MediaCacheServer.ParseRange("bytes=100-",100) is null&&MediaCacheServer.ParseRange("bytes=1-2,5-6",100) is null,"Media range parsing supports seeking and suffixes and rejects invalid/multipart ranges");
        using var server=new MediaCacheServer(restarted);Uri playback=server.Register(mediaUri);using var loopback=new HttpClient(new HttpClientHandler{UseProxy=false});loopback.Timeout=TimeSpan.FromSeconds(15);
        using(var request=new HttpRequestMessage(HttpMethod.Get,playback)){request.Headers.Range=new RangeHeaderValue(500000,600000);using var response=await loopback.SendAsync(request);byte[] bytes=await response.Content.ReadAsByteArrayAsync();Check(response.StatusCode==HttpStatusCode.PartialContent&&response.Content.Headers.ContentRange?.Length==wave.Length&&bytes.SequenceEqual(wave.AsSpan(500000,100001).ToArray()),"Loopback playback serves an exact HTTP seek range across cached block boundaries");}
        using(var response=await loopback.GetAsync(new Uri($"http://127.0.0.1:{server.Port}/unregistered")))Check(response.StatusCode==HttpStatusCode.NotFound,"The loopback adapter does not expose unregistered URLs or a general forward proxy");
        using(var request=new HttpRequestMessage(HttpMethod.Head,playback)){using var response=await loopback.SendAsync(request);Check(response.Content.Headers.ContentLength==wave.Length&&response.IsSuccessStatusCode,"Native media HEAD probes report the complete source length");}
        using(var request=new HttpRequestMessage(HttpMethod.Get,playback)){request.Headers.Range=new RangeHeaderValue(wave.Length+1,null);using var response=await loopback.SendAsync(request);Check(response.StatusCode==HttpStatusCode.RequestedRangeNotSatisfiable,"Out-of-bounds native seeks return HTTP 416");}
        if(interactiveMedia)
        {
        var player=new VideoPlayerControl(playback,new VideoPlaybackState(Muted:true));var host=new Window{Content=player,Width=640,Height=400,Left=-20000,Top=-20000,ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None};
        try
        {
            host.Show();for(int i=0;i<160&&!player.Ready;i++)await Task.Delay(50);Check(player.Ready&&player.Duration>7.5,"The Windows media engine plays through the range cache while the upstream is offline");player.Apply(new VideoPlaybackState(5,1.5,.3,true,false));await Task.Delay(150);Check(Math.Abs(player.State.Position-5)<.4&&player.Player.SpeedRatio==1.5,"Seeking and player settings still work through cached playback");
        }
        finally{player.Dispose();host.Content=null;host.Close();}Check(player.Released,"Closing cached playback releases the native media source");
        }
        else log.Add("SKIP Native media playback requires an interactive desktop; range streaming was verified over HTTP");
        offline=false;ignoreRanges=true;
        var noRangeUri=new Uri("https://fixture.invalid/no-range.wav");var noRangeInfo=await media.Info(noRangeUri);Check((await media.Block(noRangeUri,noRangeInfo,1)).SequenceEqual(block1),"Origins that ignore Range are read with bounded memory and still support cached seeking");ignoreRanges=false;

        shortMedia=true;var shortUri=new Uri("https://fixture.invalid/truncated.wav");var shortInfo=await media.Info(shortUri);long beforeShort=(await service.MediaDisk.Usage()).Bytes;bool shortRejected=false;try{await media.Block(shortUri,shortInfo,0);}catch(EndOfStreamException){shortRejected=true;}Check(shortRejected&&(await service.MediaDisk.Usage()).Bytes==beforeShort,"A truncated video range is rejected and never stored as a complete block");shortMedia=false;Check((await media.Block(shortUri,shortInfo,0)).Length==MediaRangeCache.BlockSize,"Playback can retry a previously truncated video block");
        var changingUri=new Uri("https://fixture.invalid/changing.wav");var oldInfo=await media.Info(changingUri);mediaTag="\"fixture-v2\"";bool staleRejected=false;try{await media.Block(changingUri,oldInfo,0);}catch(InvalidDataException){staleRejected=true;}var changedInfo=await media.Info(changingUri);Check(staleRejected&&changedInfo.ETag==mediaTag,"Changed upstream validators invalidate metadata before different media versions can be mixed");
        offline=true;var missingPlayback=server.Register(new Uri("https://fixture.invalid/missing.wav"));using(var response=await loopback.GetAsync(missingPlayback))Check(response.StatusCode==HttpStatusCode.BadGateway,"An uncached offline video returns a recoverable playback error rather than a false cache hit");offline=false;
        var window=new MainWindow(false){imageCacheOverride=service.Images,assetCachesOverride=service};
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Show();var view=new Image();await window.LoadImage(view,imageUri.AbsoluteUri,10);Check(view.Source is BitmapSource {PixelWidth:10},"Feed image loading uses the same cache service as avatars and expanded images");
            await window.ShowWindowsSettings();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateLayout();
            static IEnumerable<T> Visuals<T>(DependencyObject item)where T:DependencyObject {for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++){var child=VisualTreeHelper.GetChild(item,i);if(child is T match)yield return match;foreach(var nested in Visuals<T>(child))yield return nested;}}
            var clear=Visuals<Button>(window.FeedPanel).Single(b=>b.Content?.ToString()==T("Очистить кеш","Clear cache"));clear.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));for(int i=0;i<100&&window.busy;i++)await Task.Delay(10);Check((await service.ImageDisk.Usage()).Bytes==0&&(await service.MediaDisk.Usage()).Bytes==0&&service.Images.MemoryBytes==0,"Windows settings clear image/video disk caches and decoded memory together");
        }
        finally{window.Close();}
        string accountSentinel=Path.Combine(root,"account-session.fixture");File.WriteAllText(accountSentinel,"synthetic session outside cache");await service.Clear();Check(File.Exists(accountSentinel),"Clearing owned cache files preserves account and draft data outside cache folders");
        Check(AssetCaches.ImageLimit==2147483648L&&AssetCaches.MediaLimit==4294967296L,"Desktop image and video cache defaults provide larger bounded disk budgets");
        // Keep this generated fixture directory under work/artifacts for review; no user data.
    }
}
