using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ImageMagick;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunRestrictedMediaTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);lock(log)log.Add("PASS "+name);}
        static IEnumerable<T> Visuals<T>(DependencyObject node)where T:DependencyObject {for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){var child=VisualTreeHelper.GetChild(node,i);if(child is T match)yield return match;foreach(var nested in Visuals<T>(child))yield return nested;}}
        string root=Path.Combine(directory,"restricted-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        string sentinel=Path.Combine(root,"account-session.fixture");File.WriteAllText(sentinel,"synthetic account outside cache");
        var bitmap=BitmapSource.Create(80,40,96,96,PixelFormats.Bgra32,null,Enumerable.Repeat((byte)200,80*40*4).ToArray(),80*4);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var encoded=new MemoryStream();encoder.Save(encoded);byte[] png=encoded.ToArray();
        using var wav=new MemoryStream();using(var writer=new BinaryWriter(wav,Encoding.ASCII,true)){int length=48000*2*2;writer.Write("RIFF"u8);writer.Write(length+36);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(48000);writer.Write(96000);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(length);writer.Write(new byte[length]);}byte[] wave=wav.ToArray();
        using var gifFrames=new MagickImageCollection();gifFrames.Add(new MagickImage(MagickColors.Red,40,20){AnimationDelay=10});gifFrames.Add(new MagickImage(MagickColors.Blue,40,20){AnimationDelay=20});byte[] gif=gifFrames.ToByteArray(MagickFormat.Gif);
        var requests=new ConcurrentDictionary<string,int>();int noStore=0;TaskCompletionSource<bool>? slow=null;bool slowEntered=false;
        var handler=new TestHandler {Handle=async request=>
        {
            string path=request.RequestUri!.AbsolutePath;requests.AddOrUpdate(path,1,(_,n)=>n+1);if(request.Headers.CacheControl?.NoStore==true)Interlocked.Increment(ref noStore);
            Check(!request.Headers.Contains("X-Parse-Session-Token"),"Restricted asset request carries no account session token");
            if(path.Contains("slow")){slowEntered=true;if(slow is not null)await slow.Task;}
            if(path.EndsWith(".wav"))
            {
                var range=request.Headers.Range!.Ranges.Single();long from=range.From??0,to=Math.Min(range.To??wave.Length-1,wave.Length-1);
                var response=new HttpResponseMessage(HttpStatusCode.PartialContent){Content=new ByteArrayContent(wave.AsSpan((int)from,(int)(to-from+1)).ToArray())};response.Content.Headers.ContentType=new("audio/wav");response.Content.Headers.ContentRange=new(from,to,wave.Length);response.Headers.ETag=new EntityTagHeaderValue("\"fixture\"");return response;
            }
            return new(HttpStatusCode.OK){Content=new ByteArrayContent(path.EndsWith(".gif")?gif:png)};
        }};
        using var http=new HttpClient(handler);string cacheRoot=Path.Combine(root,"cache");
        var legacyImages=new DiskAssetCache(Path.Combine(cacheRoot,"images"),AssetCaches.ImageLimit);var legacyMedia=new DiskAssetCache(Path.Combine(cacheRoot,"media"),AssetCaches.MediaLimit);
        await legacyImages.Get("unknown-legacy-image",()=>Task.FromResult(png));await legacyMedia.Get("unknown-legacy-video",()=>Task.FromResult(wave));
        string partial=Path.Combine(legacyImages.DirectoryPath,DiskAssetCache.Key("interrupted")+".entry."+Guid.NewGuid().ToString("N")+".part");File.WriteAllBytes(partial,png);
        using var assets=new AssetCaches(cacheRoot,http);await assets.Ready;
        Check((await assets.ImageDisk.Usage()).Files==0&&(await assets.MediaDisk.Usage()).Files==0&&File.Exists(sentinel),"First migration clears unclassified legacy media but preserves account files outside cache");
        Check(!File.Exists(partial),"Migration also removes owned incomplete media temporary files");
        var allowed=new Uri("https://fixture.invalid/allowed.png");await assets.Images.Get(allowed,40);await assets.Images.Get(allowed,40);Check(requests[allowed.AbsolutePath]==1&&(await assets.ImageDisk.Usage()).Files==1,"Allowed images still use disk and decoded memory caches");
        assets.Protect([allowed.AbsoluteUri],[]);await assets.Cleanup;Check((await assets.ImageDisk.Usage()).Files==0&&assets.Images.MemoryBytes==0,"A newly forbidden image loses its old disk and shared memory cache copies");
        await assets.Images.Get(allowed,40);await assets.Images.Get(allowed,40);Check(requests[allowed.AbsolutePath]==3&&(await assets.ImageDisk.Usage()).Files==0&&assets.Images.MemoryBytes==0&&noStore>=2,"Forbidden images reload from the network with no disk or reusable memory-cache entry");
        slow=new(TaskCreationOptions.RunContinuationsAsynchronously);var slowUri=new Uri("https://fixture.invalid/slow.png");var pending=assets.Images.Get(slowUri,30);for(int i=0;i<100&&!slowEntered;i++)await Task.Delay(10);assets.Protect([slowUri.AbsoluteUri],[]);slow.SetResult(true);await pending;await assets.Cleanup;slow=null;
        Check((await assets.ImageDisk.Usage()).Files==0&&assets.Images.MemoryBytes==0,"Changing a policy during an in-flight download prevents late cache writes");
        var videoUri=new Uri("https://fixture.invalid/private.wav");var info=await assets.Media.Info(videoUri);await assets.Media.Block(videoUri,info,0);Check((await assets.MediaDisk.Usage()).Files>0,"Allowed video metadata and blocks are cached before restriction");
        assets.Protect([], [videoUri.AbsoluteUri]);await assets.Cleanup;info=await assets.Media.Info(videoUri);await assets.Media.Block(videoUri,info,0);Check((await assets.MediaDisk.Usage()).Files==0,"Restricted video metadata and playback blocks are never written to disk");
        using(var server=new MediaCacheServer(assets.Media))using(var local=new HttpClient(new SocketsHttpHandler {UseProxy=false}))
        {var uri=server.Register(videoUri);using var request=new HttpRequestMessage(HttpMethod.Get,uri);request.Headers.Range=new RangeHeaderValue(10,90);using var response=await local.SendAsync(request);var body=await response.Content.ReadAsByteArrayAsync();Check(response.StatusCode==HttpStatusCode.PartialContent&&response.Headers.CacheControl?.NoStore==true&&body.SequenceEqual(wave.AsSpan(10,81).ToArray())&&(await assets.MediaDisk.Usage()).Files==0,"Loopback player stream supplies accurate ranges with no-store and no disk cache");}
        using var reopened=new AssetCaches(cacheRoot,http);await reopened.Ready;Check(reopened.Policy.IsRestricted(allowed.AbsoluteUri)&&reopened.Policy.IsRestricted(videoUri.AbsoluteUri+"|info-v1"),"Restriction hashes survive reopening for image and video keys");
        await reopened.Images.Get(allowed,40);Check((await reopened.ImageDisk.Usage()).Files==0&&!File.ReadAllText(Path.Combine(cacheRoot,"restricted-assets-v1.json")).Contains("fixture.invalid"),"Persisted policy blocks cache writes without storing plaintext media URLs");
        var gifUri=new Uri("https://fixture.invalid/private.gif");assets.Protect([gifUri.AbsoluteUri],[]);await assets.Cleanup;var animation=RasterMedia.Decode(await assets.Images.Data(gifUri),40);Check(animation.Frames.Count==2&&(await assets.ImageDisk.Usage()).Files==0,"Restricted animated GIF decodes multiple frames without persisting encoded bytes");
        var window=new MainWindow(false){imageCacheOverride=assets.Images,assetCachesOverride=assets};
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowActivated=false;window.ShowInTaskbar=false;window.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var post=new Post(new JsonObject{["objectId"]="private-post",["l"]=true,["f"]="Fixture",["d2"]=new JsonArray(new JsonObject{["f"]="private-a.png"},new JsonObject{["f"]="private-b.png"})},false,0);
            var gallery=window.PostGallery(post);window.FeedPanel.Children.Add(gallery);for(int i=0;i<150&&(Visuals<Image>(gallery).FirstOrDefault()?.Source is null);i++)await Task.Delay(20);var image=Visuals<Image>(gallery).Single();Check(image.Source is not null,"Restricted gallery renders from memory normally");await assets.Cleanup;
            Check(new[]{"thumb","preview","full"}.All(size=>assets.Policy.IsRestricted(window.Api.Media("private-a.png",size)))&&(await assets.ImageDisk.Usage()).Files==0,"Post policy covers thumbnails, previews and originals before gallery loading");
            window.UpdateLayout();var imageSlot=(Border)VisualTreeHelper.GetParent(image);double imageHeight=imageSlot.Height;window.FeedPanel.Children.Clear();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(image.Source is null&&image.Tag is null,"Leaving a restricted gallery releases image references even while the page is retained");Check(imageHeight>0&&imageSlot.Height==imageHeight,"Releasing a protected image preserves its layout height to avoid feed jumps");
            window.FeedPanel.Children.Add(gallery);for(int i=0;i<150&&image.Source is null;i++)await Task.Delay(20);Check(image.Source is not null&&(await assets.ImageDisk.Usage()).Files==0,"Returning to a restricted gallery reloads it without rebuilding a disk cache");
            window.FeedPanel.Children.Clear();var thumbnail=window.CommentPostHeader(post);window.FeedPanel.Children.Add(thumbnail);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);await assets.Cleanup;Check((await assets.ImageDisk.Usage()).Files==0,"Restricted comment-header previews obey the same cache policy");
            var viewing=window.OpenMedia(window.Api.Media("private-a.png","full"),false,post:post);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);var expanded=Visuals<Image>(window.activeDialog!).Single();for(int i=0;i<150&&expanded.Source is null;i++)await Task.Delay(20);Check(expanded.Source is not null&&(await assets.ImageDisk.Usage()).Files==0,"Expanded protected image uses the same memory-only loading path");window.Back();await viewing;Check(expanded.Source is null,"Closing the protected viewer releases its displayed bitmap");
            window.FeedPanel.Children.Clear();
            using (var warm = new AssetCaches(Path.Combine(root, "preload-encrypted"), http, encryptRestricted: true))
            {
                await warm.Ready;
                window.imageCacheOverride = warm.Images;
                window.assetCachesOverride = warm;
                var warmedPost = new Post(new JsonObject { ["objectId"] = "warm-post", ["l"] = true,
                    ["d2"] = new JsonArray(new JsonObject { ["f"] = "warm-a.png" }) }, false, 0);
                var coldPost = new Post(new JsonObject { ["objectId"] = "cold-post", ["l"] = true,
                    ["d2"] = new JsonArray(new JsonObject { ["f"] = "cold-a.png" }) }, false, 0);
                var warmUri = new Uri(window.Api.Media("warm-a.png", "preview"));
                var coldUri = new Uri(window.Api.Media("cold-a.png", "preview"));
                window.ProtectPostMedia(warmedPost);
                await warm.Cleanup;
                await warm.Images.Get(warmUri, 1000);
                Check(Directory.GetFiles(warm.ImageDisk.DirectoryPath, "*.protected.entry").Length == 1,
                    "The preload fixture exists as an encrypted disk entry");
                window.FeedScroll.ScrollToTop();
                window.UpdateLayout();
                double viewport = window.FeedScroll.ViewportHeight;
                window.FeedPanel.Children.Add(new Border { Height = viewport * 3.25 });
                var ahead = window.PostGallery(warmedPost);
                var uncached = window.PostGallery(coldPost);
                window.FeedPanel.Children.Add(ahead);
                window.FeedPanel.Children.Add(uncached);
                window.FeedPanel.Children.Add(new Border { Height = viewport * 6 });
                window.UpdateLayout();
                Check(ahead.TransformToAncestor(window.FeedScroll).Transform(new Point()).Y > viewport * 2.5,
                    "The protected gallery starts beyond the previous preload range");
                var readyImage = Visuals<Image>(ahead).Single();
                for (int i = 0; i < 150 && readyImage.Source is null; i++) await Task.Delay(20);
                Check(readyImage.Source is not null && requests[warmUri.AbsolutePath] == 1,
                    "Offscreen warming reuses an existing encrypted cache entry");
                var coldImage = Visuals<Image>(uncached).Single();
                for (int i = 0; i < 150 && coldImage.Source is null; i++) await Task.Delay(20);
                Check(coldImage.Source is not null && requests.GetValueOrDefault(coldUri.AbsolutePath) == 1 &&
                    warm.Images.MemoryBytes == 0 &&
                    Directory.GetFiles(warm.ImageDisk.DirectoryPath, "*.entry").Length == 1,
                    "An uncached protected preview downloads ahead without creating a disk or shared bitmap cache entry");
                window.FeedScroll.ScrollToBottom();
                window.UpdateLayout();
                for (int i = 0; i < 100 && (readyImage.Source is not null || coldImage.Source is not null); i++) await Task.Delay(20);
                Check(readyImage.Source is null && coldImage.Source is null, "Protected previews are released outside the nearby preload range");
                window.FeedPanel.Children.Clear();
                window.imageCacheOverride = assets.Images;
                window.assetCachesOverride = assets;
            }
            window.FeedPanel.Children.Clear();var player=new VideoPlayerControl(videoUri,caches:assets);window.FeedPanel.Children.Add(player);for(int i=0;i<200&&!player.Ready;i++)await Task.Delay(30);Check(player.Ready&&player.Restricted&&(await assets.MediaDisk.Usage()).Files==0,"Native player can play a memory-only protected stream without application cache files");player.Suspend();Check(player.Released,"Suspending restricted playback closes the native source and releases its buffers");player.Dispose();
        }
        finally{window.Close();}
        RasterMedia.FirstFrame(png,20);Check(ResourceLimits.Disk==0,"Image decoder disallows disk-backed pixel caches");
        await assets.Clear();Check(reopened.Policy.IsRestricted(allowed.AbsoluteUri)&&File.Exists(sentinel),"Clearing media cache does not erase restriction policy or account data");
        string failureRoot=Path.Combine(root,"blocked-policy-write");Directory.CreateDirectory(Path.Combine(failureRoot,"restricted-assets-v1.json"));using var failure=new AssetCaches(failureRoot,http);await failure.Ready;await failure.Images.Get(new Uri("https://fixture.invalid/fail-closed.png"),20);Check(failure.Policy.CleanupError is not null&&(await failure.ImageDisk.Usage()).Files==0,"A policy persistence failure disables disk caching instead of allowing unprotected writes");
    }
}
