using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Efur.Desktop;
public partial class MainWindow
{
    internal static async Task RunDoubleLikeSidebarTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.Add("PASS "+name);}
        Check(SidebarSizing.Clamp(100)==240&&SidebarSizing.Clamp(900)==400&&SidebarSizing.Clamp(double.NaN)==272,"Sidebar width enforces both limits and handles invalid values");
        var handler=new TestHandler();int likes=0;bool fail=false;TaskCompletionSource<HttpResponseMessage>? pending=null;
        static HttpResponseMessage Reply(string body)=>new(HttpStatusCode.OK){Content=new StringContent(body)};
        handler.Handle=async request=>{
            if(request.RequestUri!.Segments.Last()=="login")return Reply("{\"objectId\":\"fixture\",\"username\":\"fixture\",\"sessionToken\":\"synthetic\"}");
            var body=JsonNode.Parse(await request.Content!.ReadAsStringAsync());likes++;Check(body.S("p")=="double-test"&&body?["a"]?.GetValue<bool>()==true&&body.L("z")==204,"Double tap sends Android favorite action true with post ID and cloud version");
            if(pending is not null)return await pending.Task;
            return fail?new(HttpStatusCode.BadRequest){Content=new StringContent("{\"code\":142,\"error\":\"fixture\"}")}:Reply("{\"result\":{\"g\":true,\"f\":9}}");
        };
        using var api=new EfurApi(handler,false);await api.Login("fixture","fake",false);var window=new MainWindow(false,false,api);
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Width=1400;window.Height=820;window.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateResponsiveLayout();window.UpdateLayout();
            Check(window.NavigationColumn.Width.Value==272,"Existing sidebar default remains 272 px");
            window.ChangeSidebarWidth(900);Check(window.NavigationColumn.Width.Value==400&&window.DrawerSurface.Width==400&&window.DrawerResize.IsVisible,"Wide sidebar reaches its maximum and exposes the resize handle");
            window.DrawerResize.RaiseEvent(new DragDeltaEventArgs(-500,0){RoutedEvent=Thumb.DragDeltaEvent});Check(window.preferences.SidebarWidth==240&&window.NavigationColumn.Width.Value==240,"Dragging the sidebar edge clamps at its minimum");
            string path=System.IO.Path.Combine(directory,"sidebar-preferences-test.json");window.preferences.Save(path);Check(ClientPreferences.Load(path).SidebarWidth==240,"Sidebar width persists through preferences serialization");
            window.Width=600;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateResponsiveLayout();Check(window.NavigationColumn.Width.Value==0&&window.DrawerResize.Visibility==Visibility.Collapsed&&window.DrawerSurface.Width<=window.MobileRoot.ActualWidth-30,"Narrow windows retain an overlay drawer that fits the viewport");
            await window.ShowWindowsSettings();Check(window.sidebarWidthControl is {Minimum:240,Maximum:400},"Windows settings expose the bounded sidebar slider");window.sidebarWidthControl!.Value=321;Check(window.preferences.SidebarWidth==321,"Sidebar settings slider changes the same persisted width");
            window.FeedPanel.Children.Clear();var card=new Border();var bodyPanel=new StackPanel();card.Child=bodyPanel;var image=new Image{Width=50,Height=50};bodyPanel.Children.Add(image);var button=new Button();bodyPanel.Children.Add(button);var header=new Border{Tag="post-author-header"};bodyPanel.Children.Add(header);window.FeedPanel.Children.Add(card);window.UpdateLayout();
            Check(CanDoubleLike(image,card)&&!CanDoubleLike(button,card)&&!CanDoubleLike(header,card),"Double tap accepts post media and excludes action buttons and author header");
            var post=Post.From(JsonNode.Parse("{\"p\":{\"objectId\":\"double-test\",\"k\":1,\"u\":{\"objectId\":\"author\"}},\"f\":false}")!)!;
            window.WirePostDoubleTap(card,post);
            int slides = 0;
            window.GalleryMediaReleased(post,image,image.ActualWidth-1,2,_=>slides++,()=>Task.CompletedTask);
            Check(window.postMediaClick is not null,"The first edge tap queues a slide");
            var doubleDown=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent,Source=image};typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount")!.SetValue(doubleDown,2);card.RaiseEvent(doubleDown);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(doubleDown.Handled&&window.suppressPostMediaOpen,"The routed double-click gesture consumes the second press");window.GalleryMediaReleased(post,image,image.ActualWidth-1,2,_=>slides++,()=>Task.CompletedTask);
            await Task.Delay((int)GetDoubleClickTime()+120);
            Check(window.postMediaClick is null && slides==0 && window.Reaction(post).Favorite,
                "Double tapping an image edge likes the post and cancels the queued slide");window.suppressPostMediaOpen=false;window.postReactions.Clear();likes=0;
            int opens=0;window.DeferPostMediaOpen(post,image,()=>{opens++;return Task.CompletedTask;});pending=new(TaskCreationOptions.RunContinuationsAsynchronously);var first=window.LikePostFromDoubleTap(post);await window.LikePostFromDoubleTap(post);Check(likes==1&&window.Reaction(post).Favorite&&window.postMediaClick is null,"Double tap cancels media opening and deduplicates an in-flight favorite");pending.SetResult(Reply("{\"result\":{\"g\":true,\"f\":9}}"));await first;pending=null;await window.LikePostFromDoubleTap(post);Check(likes==1&&window.Reaction(post).Count==9,"Repeated double tap preserves an existing like without toggling it off");
            window.postReactions.Clear();fail=true;try{await window.LikePostFromDoubleTap(post);}catch(Exception){}Check(!window.Reaction(post).Favorite&&!window.pendingPostFavorites.Contains(post.Id),"Failed favorite restores the previous reaction and unlocks retries");fail=false;await window.LikePostFromDoubleTap(post);Check(window.Reaction(post).Favorite,"Double tap can retry after an API failure");
            window.DeferPostMediaOpen(post,image,()=>{opens++;return Task.CompletedTask;});await Task.Delay((int)GetDoubleClickTime()+180);Check(opens==1,"Single media click opens once after the system double-click interval");
            window.DeferPostMediaOpen(post,image,()=>{opens++;return Task.CompletedTask;});window.PushPage("fixture");await Task.Delay((int)GetDoubleClickTime()+100);Check(opens==1&&window.postMediaClick is null,"Page navigation cancels pending media opening");
        }
        finally{window.Close();}
    }
}
