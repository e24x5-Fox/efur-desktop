using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    private void ProtectPostMedia(Post post)
    {
        if(!post.Data.B("l"))return;
        var pictures=new List<string>();var videos=new List<string>();
        foreach(var file in post.MediaFiles)
        {
            if(file.S("f") is {Length:>0} name)foreach(string size in new[]{"thumb","preview","full"})pictures.Add(Api.Media(name,size));
            if(file.S("v") is {Length:>0} video)foreach(string size in new[]{"thumb","preview","full"})videos.Add(Api.Media(video,size));
        }
        (assetCachesOverride??AssetCaches.Shared).Protect(pictures,videos);
    }
    private void ReleaseRestrictedPictures(FrameworkElement owner,IEnumerable<Image> pictures, bool keepNearby = false)
    {
        var timer=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(250) };
        bool active=true;
        void Release(Image image)
        {
            if(image.ActualHeight>0)image.MinHeight=Math.Min(image.ActualHeight,image.MaxHeight);
            image.Source=null;image.Tag=null;AnimatedRaster.Release(image);
        }
        void Update()
        {
            bool visible=owner.IsLoaded&&owner.IsVisible&&WindowState!=WindowState.Minimized;
            for(DependencyObject? node=owner.Parent;visible&&node is not null;node=DesktopParent(node))
                if (node is ScrollViewer scroll)
                {
                    var viewport = new Rect(scroll.RenderSize);
                    if (keepNearby)
                        viewport = new Rect(0, -viewport.Height * .75, viewport.Width, viewport.Height * 5.75);
                    visible = owner.TransformToAncestor(scroll).TransformBounds(new Rect(owner.RenderSize)).IntersectsWith(viewport);
                    break;
                }
            if(visible==active)return;active=visible;
            foreach(var image in pictures)
            {
                if(!active)Release(image);
                else if(image.DataContext is RestrictedImageRequest request)_=LoadImage(image,request.Url,request.Width,cacheOnly:keepNearby,warmRestricted:keepNearby);
            }
        }
        timer.Tick+=(_,_)=>Update();
        owner.Loaded+=(_,_)=>{timer.Start();Update();};
        owner.Unloaded+=(_,_)=>{timer.Stop();active=false;foreach(var image in pictures)Release(image);};
        if(owner.IsLoaded)timer.Start();
    }
    private Image PageThumbnail(string url, double height, int width, List<Task>? initialLoads)
    {
        var image = Image(url, height, width, manageRestrictedLifetime: false, deferred: true);
        bool restricted = Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (imageCacheOverride ?? AssetCaches.Shared.Images).Volatile(uri);
        if (restricted) ReleaseRestrictedPictures(image, [image], keepNearby: true);
        var load = LoadImage(image, url, width, cacheOnly: restricted, warmRestricted: restricted);
        initialLoads?.Add(load);
        return image;
    }

    private async Task WaitForPageThumbnails(List<Task> initialLoads)
    {
        if (initialLoads.Count > 0)
            await Task.WhenAny(Task.WhenAll(initialLoads), Task.Delay(TimeSpan.FromMilliseconds(850), lifetime.Token));
    }

    private sealed record RestrictedImageRequest(string Url,int Width);
}
