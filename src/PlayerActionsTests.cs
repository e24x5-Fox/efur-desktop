using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

internal static class PlayerActionsTests
{
    internal static async Task Run(List<string> log,string directory)
    {
        void Check(bool value,string name) { if(!value)throw new Exception(name);log.Add("PASS "+name); }
        static IEnumerable<T> Visuals<T>(DependencyObject parent) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) { var child=VisualTreeHelper.GetChild(parent,i);if(child is T match)yield return match;foreach(var item in Visuals<T>(child))yield return item; }
        }
        int deletes=0;
        var handler=new TestHandler();
        handler.Handle=async request=>
        {
            string path=request.RequestUri!.AbsolutePath;string response;
            if(path.EndsWith("/login"))response="{\"objectId\":\"owner-test\",\"username\":\"test\",\"sessionToken\":\"synthetic-action-token\"}";
            else if(path=="/translate")
            {
                var body=JsonNode.Parse(await request.Content!.ReadAsStringAsync());
                Check(body.S("q")=="Hello" && body.S("source")=="auto" && body.S("target")=="ru" && !request.Headers.Contains("X-Parse-Session-Token"),"Translation matches the mobile endpoint and sends no account session");
                response="{\"translatedText\":\"Привет\"}";
            }
            else if(path.EndsWith("/functions/deletePost"))
            {
                var body=JsonNode.Parse(await request.Content!.ReadAsStringAsync());
                Check(body.S("p")=="own-post" && body.L("z")==204 && request.Headers.Contains("X-Parse-Session-Token"),"Post deletion uses the selected post and authenticated mobile protocol on a mock server");deletes++;response="{\"result\":true}";
            }
            else throw new Exception("Unexpected action test request");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(response) };
        };
        using var api=new EfurApi(handler,false);await api.Login("test@example.invalid","fake",false);
        Check(await api.Translate("Hello","ru-RU")=="Привет","Translation response is parsed");
        Check(api.PostLink("own-post")=="https://efurry.net/posts/own-post","Share uses the original canonical post link");
        var window=new MainWindow(false,false,api);await window.SmokeActions(log,directory,()=>deletes);
        Check(VideoPlayerControl.SeekTarget(3,-5,8)==0 && VideoPlayerControl.SeekTarget(3,15,8)==8 && VideoPlayerControl.TimeLabel(224)=="03:44","Player skip boundaries and time labels");
        string folder=Path.Combine(Path.GetTempPath(),"efur-player-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);string file=Path.Combine(folder,"silence.wav");
        using(var writer=new BinaryWriter(File.Create(file),Encoding.ASCII))
        {
            int length=8000*2*8;writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+length);writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(8000);writer.Write(16000);writer.Write((short)2);writer.Write((short)16);writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(length);writer.Write(new byte[length]);
        }
        var player=new VideoPlayerControl(new Uri(file),new VideoPlaybackState(Muted:true));
        using(var loading=new VideoPlayerControl(new Uri(file),new VideoPlaybackState(Muted:true))) { loading.Player.Source=new Uri(file);loading.Toggle();Check(!loading.State.Playing,"Pause during media loading does not restart playback"); }
        var host=new Window { Content=player,Width=640,Height=400,Left=-20000,Top=-20000,ShowActivated=false,ShowInTaskbar=false,WindowStyle=WindowStyle.None };
        try
        {
            host.Show();
            for(int i=0;i<200&&!player.Ready;i++)await Task.Delay(50);
            Check(player.Ready && player.Duration>7.5,"Windows media engine opens a generated local silent audio fixture");
            await Task.Delay(450);Check(player.State.Position>0,"Player playback clock advances");
            player.Pause();await Task.Delay(150);double position=player.State.Position;await Task.Delay(250);
            Check(Math.Abs(player.State.Position-position)<.15,"Pause stops the playback clock");
            player.SeekBy(15);Check(player.State.Position>player.Duration-.25,"Forward skip clamps to the media duration");
            player.Apply(new VideoPlaybackState(2,1.5,.35,true,false));
            Check(Math.Abs(player.State.Position-2)<.25 && player.Player.SpeedRatio==1.5 && player.Player.Volume==.35 && player.Player.IsMuted,"Player applies seek, speed, volume and mute settings");
            player.UpdateLayout();await Task.Delay(250);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bitmap=new RenderTargetBitmap(640,400,96,96,PixelFormats.Pbgra32);bitmap.Render(player);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var output=File.Create(Path.Combine(directory,"player-controls.png")))png.Save(output);
            var key=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(player)!,Environment.TickCount,System.Windows.Input.Key.Space) { RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            Check(player.HandleViewerKey(key) && player.State.Playing,"Space controls playback inside the expanded viewer");player.Pause();
            var gear=Visuals<Button>(player).First(button=>button.ToolTip?.ToString()==(Locale.Language=="ru"?"Настройки плеера":"Player settings"));gear.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            host.Width=440;host.Height=300;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);player.UpdateLayout();
            var volumeControl=Visuals<Slider>(player).Single(slider=>slider.ToolTip?.ToString()==(Locale.Language=="ru"?"Громкость":"Volume"));
            Check(Math.Abs(volumeControl.Value-.35)<.001,"Player settings display the current volume after state transfer");
            var popup=Visuals<Border>(player).First(border=>border.Child is ScrollViewer);
            var bounds=popup.TransformToAncestor(player).TransformBounds(new Rect(popup.RenderSize));
            Check(bounds.Left>=-1 && bounds.Top>=-1 && bounds.Right<=player.ActualWidth+1 && bounds.Bottom<=player.ActualHeight+1,"Player speed and audio settings fit a small viewport");
            bitmap=new RenderTargetBitmap(440,300,96,96,PixelFormats.Pbgra32);bitmap.Render(player);png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var output=File.Create(Path.Combine(directory,"player-settings.png")))png.Save(output);
            key=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(player)!,Environment.TickCount,System.Windows.Input.Key.Escape) { RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            Check(player.HandleViewerKey(key) && popup.Visibility==Visibility.Collapsed,"Escape closes player settings before the viewer");
            player.Dispose();Check(player.Released,"Closing the player releases its source and timer");
        }
        finally
        {
            player.Dispose();host.Content=null;host.Close();
            for(int i=0;i<10&&File.Exists(file);i++)try { File.Delete(file); }catch(IOException) { await Task.Delay(100); }
            if(!File.Exists(file))Directory.Delete(folder);
        }
    }
}

public partial class MainWindow
{
    internal async Task SmokeActions(List<string> log,string directory,Func<int> deletes)
    {
        void Check(bool value,string name) { if(!value)throw new Exception(name);log.Add("PASS "+name); }
        static IEnumerable<Button> Buttons(DependencyObject parent)
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) { var child=VisualTreeHelper.GetChild(parent,i);if(child is Button button)yield return button;foreach(var item in Buttons(child))yield return item; }
        }
        var own=Post.From(JsonNode.Parse("""{"p":{"objectId":"own-post","f":"Test post","i":"Hello","u":{"objectId":"owner-test","dn":"Test author"}}}""")!)!;
        var other=Post.From(JsonNode.Parse("""{"p":{"objectId":"other-post","f":"Other post","u":{"objectId":"other-test"}}}""")!)!;
        int windows=Application.Current.Windows.Count;
        FeedPanel.Children.Add(PostCard(own));
        var menu=ShowPostMenu(own);await Dispatcher.Yield(DispatcherPriority.Loaded);DesktopSnapshot(Path.Combine(directory,"post-actions.png"),900,640);
        Check(Buttons(activeDialog!).Count()==3 && Application.Current.Windows.Count==windows,"Own post menu has share, translation and deletion inside the app");Back();await menu.WaitAsync(TimeSpan.FromSeconds(5));
        menu=ShowPostMenu(other);await Dispatcher.Yield(DispatcherPriority.Loaded);MobileRoot.UpdateLayout();Check(Buttons(activeDialog!).Count()==2,"Other authors' posts expose no delete action");Back();await menu.WaitAsync(TimeSpan.FromSeconds(5));
        var cancel=ConfirmDeletePost(own);await Dispatcher.Yield(DispatcherPriority.Loaded);Back();await cancel.WaitAsync(TimeSpan.FromSeconds(5));Check(deletes()==0,"Cancelling delete sends no request");
        var confirm=ConfirmDeletePost(own);await Dispatcher.Yield(DispatcherPriority.Loaded);MobileRoot.UpdateLayout();Buttons(activeDialog!).First().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await confirm.WaitAsync(TimeSpan.FromSeconds(5));Check(deletes()==1,"Explicit delete confirmation calls only the mock server once");
    }
}
