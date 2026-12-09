using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ImageMagick;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunMediaExperienceTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.Add("PASS "+name);}
        static IEnumerable<T> Visuals<T>(DependencyObject item)where T:DependencyObject {for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++){var c=VisualTreeHelper.GetChild(item,i);if(c is T t)yield return t;foreach(var n in Visuals<T>(c))yield return n;}}
        byte[] Make(MagickFormat format,bool animated)
        {
            using var frames=new MagickImageCollection();
            frames.Add(new MagickImage(MagickColors.Red,80,40){AnimationDelay=10,AnimationIterations=0});
            if(animated)frames.Add(new MagickImage(MagickColors.Blue,80,40){AnimationDelay=25,AnimationIterations=0});
            return frames.ToByteArray(format);
        }
        byte[] gif=Make(MagickFormat.Gif,true),webp=Make(MagickFormat.WebP,true),png=Make(MagickFormat.Png,false);
        var decoded=RasterMedia.Decode(gif,40);Check(decoded.Frames.Count==2&&decoded.Frames.All(f=>f.PixelWidth==40&&f.PixelHeight==20&&f.IsFrozen),"GIF decodes every composed frame at the requested size");
        Check(Math.Abs(decoded.Delays[0].TotalMilliseconds-100)<1&&Math.Abs(decoded.Delays[1].TotalMilliseconds-250)<1,"Animation preserves different frame durations");
        byte[] red=new byte[4],blue=new byte[4];decoded.Frames[0].CopyPixels(new Int32Rect(0,0,1,1),red,4,0);decoded.Frames[1].CopyPixels(new Int32Rect(0,0,1,1),blue,4,0);Check(red[2]>200&&blue[0]>200,"Animation frames retain their distinct pixel content");
        var animatedWebp=RasterMedia.Decode(webp,40);Check(animatedWebp.Frames.Count==2&&RasterMedia.FirstFrame(webp,30).PixelWidth==30,"Animated WebP and static WebP fallback render without Windows image codec installation");
        Check(RasterMedia.FullInFeed("PHOTO.GIF")&&!RasterMedia.FullInFeed("photo.jpg")&&RasterMedia.IsAnimated(gif)&&RasterMedia.IsAnimated(webp)&&!RasterMedia.IsAnimated(png),"GIF full-size routing is case-insensitive and static PNG avoids animation decoding");
        foreach(var format in new[]{MagickFormat.Jpeg,MagickFormat.Png,MagickFormat.Bmp,MagickFormat.Tiff,MagickFormat.Avif}){var data=Make(format,false);Check(RasterMedia.FirstFrame(data,32).PixelWidth==32,"Static decoder supports "+format);}
        bool invalid=false;try{RasterMedia.Decode("<svg><script/></svg>"u8.ToArray(),100);}catch(IOException){invalid=true;}Check(invalid,"Raster decoder rejects non-raster payloads");
        var releaseImages = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested=new ConcurrentDictionary<string,int>();var handler=new TestHandler { Handle=async request=>{string path=request.RequestUri!.AbsolutePath;requested.AddOrUpdate(path,1,(_,n)=>n+1);await releaseImages.Task;return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(path.EndsWith(".gif")?gif:path.EndsWith(".webp")?webp:png)};} };
        using var http=new HttpClient(handler);var cache=new AssetCaches(Path.Combine(directory,"media-fixture-"+Guid.NewGuid().ToString("N")),http);
        var window=new MainWindow(false){imageCacheOverride=cache.Images};
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowActivated=false;window.ShowInTaskbar=false;window.Width=1100;window.Height=850;window.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!window.accountsExpanded&&window.AccountsSection.Visibility==Visibility.Collapsed&&window.AccountsSection.Height==0,"Account picker starts collapsed without hiding the navigation entries");
            window.ToggleAccountsClick(window.AccountButton,new RoutedEventArgs());await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(window.accountsExpanded&&window.AccountsSection.Visibility==Visibility.Visible,"Account picker can still be expanded manually");window.ToggleAccountsClick(window.AccountButton,new RoutedEventArgs());
            var post=new Post(new JsonObject{["objectId"]="fixture",["f"]="Fixture gallery",["d2"]=new JsonArray(new JsonObject{["f"]="one.png",["w"]=160,["h"]=40},new JsonObject{["f"]="two.gif"},new JsonObject{["f"]="three.webp"})},false,0);
            var gallery=window.PostGallery(post);window.FeedPanel.Children.Clear();window.FeedPanel.Children.Add(gallery);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var pendingPreview = Visuals<Image>(gallery).Single();
            var pendingSlot = (Border)VisualTreeHelper.GetParent(pendingPreview);
            double pendingHeight = pendingSlot.ActualHeight;
            double expectedHeight = Math.Min(gallery.ActualWidth / 4, FeedMediaHeightConverter.PreviewLimit(window.FeedScroll.ActualHeight));
            Check(pendingPreview.Source is null && pendingHeight > 0 && Math.Abs(pendingHeight - expectedHeight) < 1,
                $"Gallery reserves the height from feed dimensions before any image arrives (actual {pendingHeight}, expected {expectedHeight})");
            releaseImages.SetResult();
            for(int i=0;i<200&&requested.Count<3;i++)await Task.Delay(20);
            Check(requested.Keys.Any(k=>k.EndsWith("/preview/one.png"))&&requested.Keys.Any(k=>k.EndsWith("/full/two.gif"))&&requested.Keys.Any(k=>k.EndsWith("/full/three.webp")),"All gallery attachments download before the first navigation click, with full GIF/WebP URLs");
            for(int i=0;i<200&&Visuals<Image>(gallery).Single().Source is null;i++)await Task.Delay(20);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(pendingPreview.Source is not null && Math.Abs(pendingSlot.ActualHeight - pendingHeight) < 1,
                "Delayed decoding leaves the gallery height unchanged");
            Check(pendingPreview.ActualHeight > 40 && Math.Abs(pendingPreview.ActualHeight - pendingHeight) < 1 &&
                Math.Abs(pendingPreview.ActualWidth / pendingPreview.ActualHeight - 2) < .02,
                "A low-resolution image scales proportionally to fill the reserved height");
            var before = Visuals<Image>(gallery).Single();
            Check(!Visuals<Button>(gallery).Any(), "Image gallery navigation has no separate arrow buttons");
            int edgeDirection = 0;
            window.GalleryMediaReleased(post, before, 1, 3, direction => edgeDirection = direction,
                () => throw new Exception("Gallery edge opened the image viewer"));
            await Task.Delay((int)GetDoubleClickTime() + 120);
            Check(edgeDirection == -1, "Tapping the left edge dispatches a deferred previous action");

            int network=requested.Values.Sum();
            window.GalleryMediaReleased(post, before, before.ActualWidth - 1, 3, direction =>
            {
                var key = direction > 0 ? Key.Right : Key.Left;
                gallery.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key)
                {
                    RoutedEvent = Keyboard.KeyDownEvent
                });
            }, () => throw new Exception("Gallery edge opened the image viewer"));
            await Task.Delay((int)GetDoubleClickTime() + 120);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!ReferenceEquals(before,Visuals<Image>(gallery).Single())&&Visuals<TextBlock>(gallery).Any(t=>t.Text=="2 / 3"),"Right edge shows the precreated second image and updates the counter");
            await Task.Delay(250);Check(requested.Values.Sum()==network,"Changing gallery attachment reuses prefetched bytes without another HTTP download");
            var selected=Visuals<Image>(gallery).Single();var frame1=selected.Source;for(int i=0;i<100&&ReferenceEquals(frame1,selected.Source);i++)await Task.Delay(30);Check(!ReferenceEquals(frame1,selected.Source),"Mounted visible GIF advances through animation frames");
            var gifSlot = (Border)VisualTreeHelper.GetParent(selected);
            Check(selected.ActualHeight > 40 && Math.Abs(selected.ActualHeight - Math.Min(gifSlot.ActualHeight, gifSlot.ActualWidth / 2)) < 1 &&
                Math.Abs(selected.ActualWidth / selected.ActualHeight - 2) < .02,
                "A low-resolution animated GIF scales to the slot without distorting its frames");
            var menu=window.PostContextMenu(post,"https://fixture.invalid/full/one.png");Check(menu.Placement==PlacementMode.MousePoint&&menu.Items.OfType<MenuItem>().Any(m=>m.Header?.ToString()==T("Сохранить файл…","Save file…")),"Right-click menu opens at the mouse and offers allowed file saving");
            post.Data["l"]=true;menu=window.PostContextMenu(post,"https://fixture.invalid/full/one.png");Check(!DownloadsAllowed(post)&&!menu.Items.OfType<MenuItem>().Any(m=>m.Header?.ToString()==T("Сохранить файл…","Save file…")),"APK download prohibition removes the save action");
            string destination=Path.Combine(directory,"saved-fixture-"+Guid.NewGuid().ToString("N")+".gif");int beforeBlocked=requested.Values.Sum();bool rejected=false;try{await window.SavePostMedia(post,new Uri("https://fixture.invalid/full/two.gif"),destination,http);}catch(IOException){rejected=true;}Check(rejected&&requested.Values.Sum()==beforeBlocked&&!File.Exists(destination),"Download restriction is enforced again before any HTTP request or file write");
            post.Data["l"]=false;await window.SavePostMedia(post,new Uri("https://fixture.invalid/full/two.gif"),destination,http);Check(File.ReadAllBytes(destination).SequenceEqual(gif)&&!Directory.GetFiles(directory,"*.download").Any(),"Saving preserves original animated file bytes and leaves no temporary download");
            int prior=requested.Values.Sum();var hidden=new Post(new JsonObject{["objectId"]="hidden",["cw"]=new JsonArray(98765),["d2"]=new JsonArray(new JsonObject{["f"]="hidden.png"},new JsonObject{["f"]="hidden2.png"})},false,0);window.PostGallery(hidden);await Task.Delay(100);Check(requested.Values.Sum()==prior,"Hidden sensitive galleries do not prefetch before explicit reveal");
            var viewport=new ImageViewport();viewport.Picture.Source=RasterMedia.FirstFrame(png,0);viewport.Measure(new Size(800,400));viewport.Arrange(new Rect(0,0,800,400));viewport.UpdateLayout();
            viewport.ZoomAt(new Point(600,200),2);Check(viewport.Zoom==2&&Math.Abs(viewport.Pan.X+200)<.01,"Wheel zoom keeps the point under the cursor anchored");
            viewport.PanBy(new Vector(100000,-100000));Check(Math.Abs(viewport.Pan.X)<=400&&Math.Abs(viewport.Pan.Y)<=200,"Image panning stays within the zoomed image bounds");viewport.ZoomAt(new Point(400,200),1000);Check(viewport.Zoom==16,"Zoom has a usable upper limit");viewport.Reset();Check(viewport.Zoom==1&&viewport.Pan.Length==0,"Fit resets both zoom and image position");
            var viewing=window.OpenMedia("https://fixture.invalid/full/one.png",false,post:post);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(window.activeDialog is not null&&Visuals<ImageViewport>(window.activeDialog).Any(),"Expanded image uses the zoomable viewport inside the same app window");window.Back();await viewing;Check(window.activeDialog is null,"Back closes the enhanced viewer normally");
            window.Width=470;window.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);var bitmap=new RenderTargetBitmap((int)window.MobileRoot.ActualWidth,(int)window.MobileRoot.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window.MobileRoot);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(Path.Combine(directory,"gallery-narrow.png"));encoder.Save(output);
        }
        finally{releaseImages.TrySetResult();window.Close();}
    }
}
