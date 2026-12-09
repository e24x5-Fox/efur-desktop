using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

internal sealed class AnimatedRaster
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image,AnimatedRaster> attached=new();
    internal static void Release(Image image)
    {
        if(!attached.TryGetValue(image,out var old))return;
        old.OnUnloaded(image,new RoutedEventArgs());image.Loaded-=old.OnLoaded;image.Unloaded-=old.OnUnloaded;attached.Remove(image);
    }
    internal static void Attach(Image image,ImageAssetCache cache,Uri uri,int width,CancellationToken lifetime)
    {Release(image);attached.Add(image,new AnimatedRaster(image,cache,uri,width,lifetime));}
    private static readonly SemaphoreSlim decoders=new(2);
    private readonly Image image;
    private readonly ImageAssetCache cache;
    private readonly Uri uri;
    private readonly int width;
    private readonly CancellationToken lifetime;
    private readonly DispatcherTimer timer=new(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(30) };
    private readonly Stopwatch elapsed=new();
    private RasterFrames? frames;
    private CancellationTokenSource? loading;
    private int index,loops;
    internal AnimatedRaster(Image image,ImageAssetCache cache,Uri uri,int width,CancellationToken lifetime)
    {
        this.image=image;this.cache=cache;this.uri=uri;this.width=width;this.lifetime=lifetime;
        image.Loaded+=OnLoaded;image.Unloaded+=OnUnloaded;timer.Tick+=Tick;
        if(image.IsLoaded)timer.Start();
    }
    private void OnLoaded(object sender,RoutedEventArgs e)=>timer.Start();
    private void OnUnloaded(object sender,RoutedEventArgs e){loading?.Cancel();loading?.Dispose();loading=null;timer.Stop();elapsed.Reset();frames=null;}
    private async Task Load()
    {
        if(loading is not null)return;
        var pending=CancellationTokenSource.CreateLinkedTokenSource(lifetime);loading=pending;
        var cancel=pending.Token;
        try
        {
            var bytes=await cache.Data(uri,cancel);
            if(!RasterMedia.IsAnimated(bytes)){timer.Stop();return;}
            await decoders.WaitAsync(cancel);
            RasterFrames decoded;
            try{decoded=await Task.Run(()=>RasterMedia.Decode(bytes,width),cancel);}finally{decoders.Release();}
            if(pending.IsCancellationRequested||!image.IsLoaded||!Equals(image.Tag,uri.AbsoluteUri))return;
            frames=decoded;index=loops=0;image.Source=decoded.Frames[0];
            if(decoded.Frames.Count>1){elapsed.Restart();timer.Start();}
        }
        catch(OperationCanceledException){}
        catch{if(ReferenceEquals(loading,pending)){timer.Stop();image.ToolTip="Не удалось воспроизвести анимацию. Показан первый кадр.";}}
    }
    private bool InViewport()
    {
        if(!image.IsVisible||Window.GetWindow(image)?.WindowState==WindowState.Minimized)return false;
        for(DependencyObject? node=VisualTreeHelper.GetParent(image);node is not null;node=VisualTreeHelper.GetParent(node))
            if(node is ScrollViewer scroll){var bounds=image.TransformToAncestor(scroll).TransformBounds(new Rect(image.RenderSize));return bounds.IntersectsWith(new Rect(scroll.RenderSize));}
        return true;
    }
    private void Tick(object? sender,EventArgs e)
    {
        if(!InViewport())
        {
            if(frames is not null){if(!cache.Volatile(uri))image.Source=frames.Frames[0];frames=null;loading?.Dispose();loading=null;}
            elapsed.Restart();return;
        }
        if(frames is null){_=Load();return;}
        if(elapsed.Elapsed<frames.Delays[index])return;
        if(index+1==frames.Frames.Count){loops++;if(frames.Loops>0&&loops>=frames.Loops){timer.Stop();return;}}
        index=(index+1)%frames.Frames.Count;image.Source=frames.Frames[index];elapsed.Restart();
    }
}
