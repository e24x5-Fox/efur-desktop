using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Efur.Desktop;

public partial class MainWindow
{
    private readonly HashSet<VideoPlayerControl> visibleInlinePlayers = [];
    private void StartInlineVideo(Grid media,string url)
    {
        var gallery=media.Children.OfType<DockPanel>().FirstOrDefault();
        media.Children.Clear();media.RowDefinitions.Clear();
        var player=new VideoPlayerControl(new Uri(url),caches:assetCachesOverride) { FitInFeed=true };
        player.Loaded += (_, _) => visibleInlinePlayers.Add(player);
        player.Unloaded += (_, _) => visibleInlinePlayers.Remove(player);
        player.SetBinding(MaxHeightProperty,new System.Windows.Data.Binding("ActualHeight") { Source=FeedScroll,Converter=new FeedMediaHeightConverter() });
        player.FullscreenRequested+=async(_,_)=>await Run(async()=>
        {
            var state=player.State;player.Pause();
            try { var result=await ShowVideo(player.SourceUri,state);player.Apply(result);PauseOffscreenVideos(); }
            catch { player.Apply(state);throw; }
        });
        media.RowDefinitions.Add(new RowDefinition());media.Children.Add(player);
        if(gallery is not null) { media.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });Grid.SetRow(gallery,1);media.Children.Add(gallery); }
    }
    private async Task<VideoPlaybackState> ShowVideo(Uri uri,VideoPlaybackState? initial=null)
    {
        var viewer=new InlineDialog { Owner=this,FullScreen=true };
        var root=new Grid { Background=Brushes.Black };root.RowDefinitions.Add(new RowDefinition { Height=new GridLength(56) });root.RowDefinitions.Add(new RowDefinition());
        var toolbar=new DockPanel { Background=Brush("#1E2227") };
        var back=new Button { Content="‹  "+T("Назад","Back"),MinWidth=100 };back.Click+=(_,_)=>viewer.DialogResult=false;DockPanel.SetDock(back,Dock.Left);toolbar.Children.Add(back);
        toolbar.Children.Add(new TextBlock { Text=T("Видео","Video"),FontSize=20,VerticalAlignment=VerticalAlignment.Center });root.Children.Add(toolbar);
        var player=new VideoPlayerControl(uri,initial,assetCachesOverride);Grid.SetRow(player,1);root.Children.Add(player);
        viewer.KeyHandler=player.HandleViewerKey;
        player.FullscreenRequested+=(_,_)=>ToggleFullscreen();
        VideoPlaybackState result=initial??new();viewer.Closing+=(_,_)=>result=player.State;viewer.Closed+=(_,_)=>player.Dispose();
        viewer.Content=root;await viewer.ShowDialog();return result;
    }
    private void PauseOffscreenVideos()
    {
        if (mode != "feed" || visibleInlinePlayers.Count == 0) return;
        foreach (var video in visibleInlinePlayers)
        {
            if (!video.IsLoaded || !video.IsDescendantOf(FeedScroll)) continue;
            var bounds = video.TransformToAncestor(FeedScroll).TransformBounds(new Rect(video.RenderSize));
            if (bounds.Bottom >= 0 && bounds.Top <= FeedScroll.ViewportHeight) continue;
            if (video.Restricted) video.Suspend();
            else if (video.State.Playing) video.Pause();
        }
    }
}
