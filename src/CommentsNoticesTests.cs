using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    private static IEnumerable<T> CommentTestVisuals<T>(DependencyObject node)where T:DependencyObject
    {for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){var child=VisualTreeHelper.GetChild(node,i);if(child is T value)yield return value;foreach(var nested in CommentTestVisuals<T>(child))yield return nested;}}
    internal static async Task RunCommentsTests(List<string> log,string directory,bool skipDpapi=false)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.Add("PASS "+name);}
        static JsonObject User(string id)=>new(){["objectId"]=id,["username"]=id,["dn"]=id=="owner"?"Автор ответа":"Тестовый пользователь"};
        static JsonObject Row(string id,string? parent=null,string? reply=null,long stamp=300)=>new(){["objectId"]=id,["p"]=new JsonObject{["objectId"]="post"},["u"]=User(id=="root-a"?"other":"owner"),["createdAt"]=DateTimeOffset.FromUnixTimeMilliseconds(stamp).ToString("O"),["t"]=id=="root-a"?"Что это за ссылка?":"Ответ со ссылкой https://example.org/docs",["s"]=2,["q"]=id=="root-a"?1:0,["c"]=parent is null?null:new JsonObject{["objectId"]=parent},["r"]=reply is null?null:new JsonObject{["objectId"]=reply,["u"]=User("other")}};
        var mapped=CommentItem.Page(new JsonObject{["c"]=new JsonArray(Row("child","root-a","root-a")),["f"]=new JsonArray("child")},"post").Single();
        Check(mapped.Favorite&&mapped.Likes==2&&mapped.ParentId=="root-a"&&mapped.ReplyId=="root-a"&&mapped.ReplyAuthor.S("username")=="other","Comment mapping preserves APK likes, favorite ID list, parent and reply target");
        var requests=new List<(string Name,JsonObject Body)>();bool failLike=false,failCreate=false;int creations=0;TaskCompletionSource<HttpResponseMessage>? createPending=null;
        static HttpResponseMessage Reply(JsonNode? value)=>new(HttpStatusCode.OK){Content=new StringContent(new JsonObject{["result"]=value}.ToJsonString())};
        var handler=new TestHandler();handler.Handle=async request=>
        {
            string name=request.RequestUri!.Segments.Last();var body=JsonNode.Parse(await request.Content!.ReadAsStringAsync())!.AsObject();requests.Add((name,body));
            if(name=="login")return new(HttpStatusCode.OK){Content=new StringContent(new JsonObject{["objectId"]=body.S("username"),["username"]=body.S("username"),["sessionToken"]="synthetic"}.ToJsonString())};
            if(name=="getComments")
            {
                var rows=new JsonArray();if(body.S("c").Length>0)rows.Add(Row("child-a","root-a","root-a",400));else if(body.L("d")>1000){rows.Add(Row("root-a"));rows.Add(Row("root-b",stamp:200));}else if(body.L("d")==200)rows.Add(Row("root-c",stamp:100));
                return Reply(new JsonObject{["c"]=rows,["f"]=new JsonArray("root-b")});
            }
            if(name=="favComment"){if(failLike)return new(HttpStatusCode.BadRequest){Content=new StringContent("{\"code\":142,\"error\":\"fixture rejection\"}")};return Reply(new JsonObject{["g"]=body.B("a"),["s"]=body.B("a")?3:2});}
            if(name=="createComment"){creations++;if(createPending is not null)return await createPending.Task;if(failCreate)throw new HttpRequestException("fixture timeout");return Reply(JsonValue.Create("created-"+creations));}
            if(name=="getNotificationCommentData")return Reply(new JsonObject{["c"]=Row("root-a")});
            if(name is "editComment" or "deleteComment")return Reply(JsonValue.Create(true));throw new Exception("Unexpected comment endpoint "+name);
        };
        using var api=new EfurApi(handler,false);await api.Login("owner","fake",false);var window=new MainWindow(false,false,api);
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowActivated=false;window.ShowInTaskbar=false;window.Width=1280;window.Height=900;window.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var post=Post.From(new JsonObject{["p"]=new JsonObject{["objectId"]="post",["v"]=1,["f"]="Публикация для проверки комментариев",["g"]="Тестовая публикация",["u"]=User("owner"),["j"]=2},["d"]=100})!;
            await window.ShowComments(post);var root=window.CurrentCommentView()!;Check(requests[^1].Name=="getComments"&&requests[^1].Body.S("p")=="post"&&!requests[^1].Body.ContainsKey("c")&&requests[^1].Body.L("d")>1000&&requests[^1].Body.L("z")==204,"Root comments use the APK post/current-time cursor without a thread ID");
            Check(root.Items.Count==2&&root.Cursor==200&&root.Items.Single(c=>c.Id=="root-b").Favorite,"Initial comment page renders favorites and advances to the oldest creation timestamp");
            root.Input.Text="Несохранённый текст основного комментария";await window.LoadCommentPage(root);Check(root.Items.Count==3&&requests[^1].Body.L("d")==200&&root.Cursor==100,"Older comments append with the prior timestamp cursor");await window.LoadCommentPage(root);Check(!root.HasMore,"An empty comment page ends pagination");
            var parent=root.Items.Single(c=>c.Id=="root-a");await window.ReplyToComment(root,parent);var thread=window.CurrentCommentView()!;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateLayout();
            Check(window.mode=="comment-replies"&&thread.Parent==parent&&requests[^1].Body.S("c")==parent.Id,"Reply action opens a separate page with the source comment and getComments c=parent");Check(thread.Target==parent&&thread.ReplyChip.Children.Count==1,"Replying selects the author chip independently of the thread parent");
            var child=thread.Items.Single();window.SelectCommentTarget(thread,child);thread.Input.Text="Мой новый ответ";Check(thread.Target==child&&thread.Parent==parent,"Selecting a reply changes its target without changing the thread parent");
            createPending=new(TaskCreationOptions.RunContinuationsAsynchronously);var sending=window.SendComment(thread);await window.SendComment(thread);Check(creations==1&&!thread.Input.IsEnabled&&!thread.Send.IsEnabled,"Double submission is blocked while the comment request is pending");Check(requests[^1].Body.S("c")==parent.Id&&requests[^1].Body.S("r")==child.Id&&requests[^1].Body.S("t")=="Мой новый ответ"&&requests[^1].Body.S("p")==post.Id,"Reply submission sends distinct p, c, r and text fields from the APK");createPending.SetResult(Reply(JsonValue.Create("created-1")));await sending;createPending=null;
            Check(thread.Input.Text.Length==0&&thread.Target is null&&thread.Items.Any(c=>c.Id=="created-1")&&parent.Replies==2&&post.Comments==3,"Successful submission clears only this draft, inserts the returned ID and updates counts");
            await window.ToggleCommentFavorite(child);Check(child.Favorite&&child.Likes==3&&requests[^1].Name=="favComment"&&requests[^1].Body.S("c")==child.Id&&requests[^1].Body.B("a"),"Comment likes use favComment c/a and authoritative s/g fields");failLike=true;try{await window.ToggleCommentFavorite(child);}catch(ApiException){}Check(child.Favorite&&child.Likes==3&&!window.commentLikesPending.Contains(child.Id),"A failed comment reaction rolls back and unlocks retry");failLike=false;
            thread.Input.Text="Несохранённый ответ";window.Back();Check(ReferenceEquals(window.CurrentCommentView(),root)&&root.Input.Text=="Несохранённый текст основного комментария","Back from replies restores the comment list and its independent input draft");await window.OpenComments(post,true,parent);var reopened=window.CurrentCommentView()!;Check(reopened.Input.Text=="Несохранённый ответ","Reopening the same thread restores its draft");
            reopened.Input.Text="Проверка неопределённой отправки";failCreate=true;await window.SendComment(reopened);int attempts=creations;await window.SendComment(reopened);Check(reopened.Uncertain&&reopened.Input.Text.Length>0&&creations==attempts,"A lost submission response keeps text and blocks an immediate duplicate send");failCreate=false;
            var blockedPost=Post.From(new JsonObject{["p"]=new JsonObject{["objectId"]="post",["v"]=1,["u"]=User("owner"),["dc"]=true}})!;await window.ShowComments(blockedPost);var blocked=window.CurrentCommentView()!;await window.SendComment(blocked);Check(creations==attempts,"Comments disabled by the post cannot be submitted");
            parent.Deleted=true;await window.OpenComments(post,true,parent);var deleted=window.CurrentCommentView()!;await window.SendComment(deleted);Check(creations==attempts&&deleted.Input.Parent is null,"A deleted parent remains readable while reply composition is unavailable");parent.Deleted=false;
            await window.ShowComments(post);root=window.CurrentCommentView()!;window.UpdateLayout();Check(CommentTestVisuals<Hyperlink>(root.Rows).Any()||CommentTestVisuals<TextBlock>(root.Rows).Any(t=>t.Inlines.OfType<Hyperlink>().Any()),"HTTP links in comment text are represented as clickable hyperlinks");
            window.CurrentAccount.HiddenComments.Add("root-b");window.RefreshCommentViews();Check(!root.Rows.Children.OfType<FrameworkElement>().Any(e=>e.Tag is CommentItem c&&c.Id=="root-b"),"Local hidden comments are omitted from the list without changing server data");
            async Task Capture(string filename,double width)
            {window.Width=width;window.Height=900;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateResponsiveLayout();window.UpdateLayout();var bitmap=new RenderTargetBitmap((int)window.MobileRoot.ActualWidth,(int)window.MobileRoot.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window.MobileRoot);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(directory,filename));encoder.Save(file);}
            await Capture("comments-wide.png",1280);await window.OpenComments(post,true,parent,true);thread=window.CurrentCommentView()!;thread.Input.Text="Текст тестового ответа";await Capture("comment-replies-narrow.png",470);Check(window.FeedPanel.ActualWidth<=window.FeedScroll.ActualWidth&&thread.Input.ActualHeight>=48,"Comment pages and reply input fit a narrow desktop window");
            var edit=window.EditCommentText(thread.Items[0]);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);var input=CommentTestVisuals<TextBox>(window.activeDialog!).Single();input.Text="Изменённый текст";CommentTestVisuals<Button>(window.activeDialog!).Single(b=>b.Content?.ToString()==S("save","Сохранить")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await edit;Check(requests[^1].Name=="editComment"&&thread.Items[0].Text=="Изменённый текст","The inline edit dialog saves through editComment without nested busy-state deadlock");
            await window.DeleteCommentItem(thread,thread.Items[0]);Check(thread.Items[0].Deleted&&requests[^1].Name=="deleteComment"&&requests[^1].Body.S("c")==thread.Items[0].Id,"Deleting an allowed comment uses the APK ID and updates the local tombstone and counters");
            var notificationRow=new JsonObject{["objectId"]="reply-notice",["t"]=3,["c"]=new JsonObject{["objectId"]="child-a",["c"]=new JsonObject{["objectId"]="root-a"}}};await window.OpenCommentNotification(post,NotificationItem.From(notificationRow)!);Check(window.CurrentCommentView()?.Parent?.Id=="root-a"&&requests.Any(r=>r.Name=="getNotificationCommentData"&&r.Body.S("p")==post.Id&&r.Body.S("c")=="root-a"),"A reply notification resolves the parent through the APK endpoint and opens the matching thread");
            if(!skipDpapi)
            {
            string draftPath=Path.Combine(directory,"comment-draft-test.bin");var store=new CommentDraftStore(draftPath);store.Save(new(){["owner:post:root"]="Секретный тестовый черновик",["other:post:root"]="Другой аккаунт"});var loaded=store.Load();Check(loaded["owner:post:root"]=="Секретный тестовый черновик"&&loaded["other:post:root"]=="Другой аккаунт"&&!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(draftPath)).Contains("Секретный"),"Comment drafts survive DPAPI storage and remain separated by account and thread");
            }
            else log.Add("SKIP DPAPI roundtrip requires the interactive user profile; verified on FOX");
            Check(!requests.Any(r=>r.Name is "sendMessage" or "favPost"),"Comment verification does not mutate chat messages or post favorites");
        }
        finally{window.Close();}
    }
    internal static async Task RunDesktopNoticeTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.Add("PASS "+name);}
        var requests=new List<string>();long unread=1,events=0;string message="old",notification="old-event";var handler=new TestHandler();
        static HttpResponseMessage Reply(JsonNode? data)=>new(HttpStatusCode.OK){Content=new StringContent(new JsonObject{["result"]=data}.ToJsonString())};
        handler.Handle=async request=>
        {
            string name=request.RequestUri!.Segments.Last();requests.Add(name);var body=JsonNode.Parse(await request.Content!.ReadAsStringAsync());
            if(name=="login")return new(HttpStatusCode.OK){Content=new StringContent(new JsonObject{["objectId"]=body.S("username"),["username"]=body.S("username"),["sessionToken"]="synthetic"}.ToJsonString())};
            if(name=="countUnread")return Reply(new JsonObject{["c"]=unread,["n"]=events,["f"]=0});
            if(name=="getChats")return Reply(new JsonArray(new JsonObject{["c"]=new JsonObject{["c"]=new JsonObject{["objectId"]="chat",["className"]="Chat",["t"]=0},["updatedAt"]=DateTimeOffset.UtcNow.ToString("O")},["u"]=new JsonObject{["objectId"]="sender",["dn"]="Alice"},["m"]=new JsonObject{["objectId"]=message,["t"]=0,["b"]="Private preview text",["u"]=new JsonObject{["objectId"]="sender"}},["n"]=unread}));
            if(name=="getNotifications")return Reply(new JsonArray(new JsonObject{["objectId"]=notification,["t"]=1,["a"]=true,["updatedAt"]=DateTimeOffset.UtcNow.ToString("O"),["f"]=new JsonObject{["objectId"]="sender",["dn"]="Alice"}}));
            if(name=="getChat")return Reply(new JsonObject{["c"]=new JsonObject{["objectId"]="chat"},["r"]=-3});if(name=="getMessages")return Reply(new JsonObject{["m"]=new JsonArray()});throw new Exception("Unexpected notification endpoint "+name);
        };
        using var api=new EfurApi(handler,false);await api.Login("owner","fake",false);var window=new MainWindow(false,false,api);var notices=new List<DesktopNotice>();window.desktopNoticeSink=n=>{notices.Add(n);return true;};
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Show();window.WindowState=WindowState.Minimized;
            await window.PollActivity(force:true);Check(window.desktopNotices.Initialized&&notices.Count==0,"Background notification polling establishes a baseline without alerting about old unread messages");
            unread=2;message="new-1";await window.PollActivity(force:true);Check(notices.Count==1&&requests.Count(r=>r=="countUnread")==2,"Polling continues in a minimized window and emits a new-message desktop notice");Check(!notices[0].Body.Contains("Private")&&!notices[0].Title.Contains("Alice"),"Notification previews are private by default");await window.PollActivity(force:true);Check(notices.Count==1,"Repeated counts do not repeat an existing notification");
            window.preferences.NotificationPreview=true;unread=3;message="new-2";await window.PollActivity(force:true);Check(notices.Count==2&&notices[^1].Title=="Alice"&&notices[^1].Body.Contains("Private preview"),"Enabling previews includes the sender and latest message text");
            var chatNotice=notices[^1];chatNotice.Open();for(int i=0;i<100&&window.busy;i++)await Task.Delay(10);Check(window.mode=="chat"&&window.activeChat?.Id=="chat"&&window.WindowState!=WindowState.Minimized,"Clicking a desktop chat notice restores the window and opens its conversation");
            window.WindowState=WindowState.Minimized;events=1;notification="new-event";await window.PollActivity(force:true);Check(notices.Count==3&&notices[^1].Title.Contains("eFur"),"Account events produce a desktop notification independently of chat messages");
            window.preferences.WindowsNotifications=false;int old=notices.Count;unread=4;message="disabled";await window.PollActivity(force:true);Check(notices.Count==old,"Disabling system notifications suppresses desktop emission");window.preferences.WindowsNotifications=true;window.desktopNotices.Reset("owner");await window.PollActivity(force:true);Check(notices.Count==old,"Re-enabling notifications establishes a fresh baseline without an old-message burst");
            window.preferences.NotifyChats=false;unread=5;message="chat-disabled";await window.PollActivity(force:true);Check(notices.Count==old,"Chat notifications can be disabled separately from account events");window.preferences.NotifyChats=true;window.desktopNotices.NextScan=DateTime.MinValue;message="same-count-new";await window.PollActivity(force:true);Check(notices.Count==old+1,"Message ID checks detect a new message even when the unread count is unchanged");
            await api.Login("second-owner","fake",false);window.UpdateAccount();int before=requests.Count;chatNotice.Open();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(requests.Count==before&&api.User.S("objectId")=="second-owner","An old desktop notice cannot open a conversation under a different account");
            Check(NativeTray.NotificationText(new string('x',62)+"🦊",63).Length==62&&NativeTray.NotificationText("a\0b",255)=="ab","Windows notification strings fit native buffers without broken surrogate pairs or embedded nulls");
            var state=new DesktopNoticeState();state.Reset("owner");for(int i=0;i<1100;i++)state.Mark("event-"+i);Check(!state.Seen("event-0")&&state.Seen("event-1099"),"Desktop notification deduplication has a bounded history");
            await window.ShowWindowsSettings();window.UpdateLayout();Check(CommentTestVisuals<Button>(window.FeedPanel).Any(b=>b.Content?.ToString()==T("Проверить уведомление","Test notification"))||CommentTestVisuals<TextBlock>(window.FeedPanel).Any(t=>t.Text==T("Проверить уведомление","Test notification")),"Windows settings expose notification controls and an explicit test action");
            var prefs=new ClientPreferences{NotificationPreview=true,NotifyWhileActive=true,NotifyChats=false};string path=Path.Combine(directory,"notice-preferences-test.json");prefs.Save(path);var saved=ClientPreferences.Load(path);Check(saved.NotificationPreview&&saved.NotifyWhileActive&&!saved.NotifyChats&&saved.WindowsNotifications,"Notification preferences persist without changing startup or tray settings");
            Check(!requests.Any(r=>r is "sendMessage" or "startChat" or "createComment"),"Notification verification uses a fake desktop sink and read-only API calls");
        }
        finally{window.Close();}
    }
}
