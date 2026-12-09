using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunFeedMechanicsTests(List<string> log,string directory)
    {
        void Check(bool value,string name) { if(!value)throw new Exception(name);log.Add("PASS "+name); }
        static IEnumerable<T> Visuals<T>(DependencyObject parent) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) { var child=VisualTreeHelper.GetChild(parent,i);if(child is T item)yield return item;foreach(var descendant in Visuals<T>(child))yield return descendant; }
        }
        static JsonObject Row(string id,long cursor,double rank=0)=>new()
        {
            ["p"]=new JsonObject { ["objectId"]=id,["v"]=1,["f"]=id,["g"]=string.Join(" ",Enumerable.Repeat("Post content",18)),["rank"]=rank,["k"]=1,["u"]=new JsonObject { ["objectId"]="author",["dn"]="Test author" } },["d"]=cursor,["f"]=false
        };
        var requests=new List<(string Function,double Cursor)>();int resets=0;int profileRating=-1;bool failRead=false;bool failFavorite=false;string user="user-a";
        TaskCompletionSource<HttpResponseMessage>? favoritePending=null;
        static HttpResponseMessage Reply(JsonNode? data)=>new(HttpStatusCode.OK) { Content=new StringContent(data?.ToJsonString()??"{}") };
        var handler=new TestHandler();
        handler.Handle=async request=>
        {
            string function=request.RequestUri!.Segments.Last();var input=request.Content is null?null:JsonNode.Parse(await request.Content.ReadAsStringAsync());
            if(function=="login") { user=input.S("username");return Reply(new JsonObject { ["objectId"]=user,["username"]=user,["sessionToken"]="synthetic-"+user }); }
            if(function=="favPost")
            {
                Check(input.S("p")=="reaction-post" && input.L("z")==204,"Favorite request keeps the Android post ID, action and cloud version");
                if(favoritePending is not null)return await favoritePending.Task;
                if(failFavorite)return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content=new StringContent("{\"code\":142,\"error\":\"mock failure\"}") };
                return Reply(new JsonObject { ["result"]=new JsonObject { ["f"]=42,["g"]=true } });
            }
            if(function=="resetFollowingPostCount") { resets++;return Reply(new JsonObject { ["result"]=true }); }
            if(function=="countUnread")return Reply(new JsonObject { ["result"]=new JsonObject { ["c"]=0,["n"]=0,["f"]=17 } });
            if(function=="getUserProfile3") { profileRating=(int)input.L("r");return Reply(new JsonObject { ["result"]=new JsonObject { ["u"]=new JsonObject { ["objectId"]=input.S("u"),["dn"]="Test profile" },["p"]=new JsonArray() } }); }
            if(function=="getComments")return Reply(new JsonObject { ["result"]=new JsonObject { ["c"]=new JsonArray() } });
            double cursor=(double)(input?["d"]??-1);requests.Add((function,cursor));var rows=new JsonArray();
            if(function=="getNewPosts3")
            {
                if(failRead)throw new HttpRequestException("Synthetic offline state");
                if(cursor<0) { long[] values=[300,290,280,100,270,260,250,240,230,220,210,200];for(int i=0;i<values.Length;i++)rows.Add(Row("new-"+i,values[i])); }
                else if(cursor==100) { rows.Add(Row("new-0",95));rows.Add(Row("new-next",90)); }
            }
            else if(function=="getTrendingPosts")
            {
                if(cursor<0) { rows.Add(Row("trend-a",900,5));rows.Add(Row("trend-b",800,3));rows.Add(Row("trend-zero",700,0)); }
                else if(cursor==3)rows.Add(Row("trend-next",600,2));
            }
            else if(function=="getFollowingPosts2")rows.Add(Row("following-"+user,500));
            else if(function=="getNewsPosts2")rows.Add(Row("news",400));
            else throw new Exception("Unexpected feed test request: "+function);
            return Reply(new JsonObject { ["result"]=rows });
        };
        using var api=new EfurApi(handler,false);await api.Login("user-a","fake",false);var window=new MainWindow(false,false,api);
        try
        {
            await window.NavigateFeed("getNewPosts3","Новое");window.DesktopSnapshot(System.IO.Path.Combine(directory,"mechanics-feed.png"));
            Check(window.cursor==100 && window.FeedPanel.Children.OfType<FrameworkElement>().Select(view=>(view.Tag as Post)?.Id).First()=="new-0","Feed preserves server order and uses the minimum cursor rather than the final row");
            Check(!window.NeedsNextFeedPage(),"Feed does not prefetch while more than five posts remain below the viewport");
            window.FeedScroll.ScrollToBottom();window.MobileRoot.UpdateLayout();Check(window.NeedsNextFeedPage(),"Feed prefetch starts within five remaining posts like Android");
            await window.LoadFeed(false);Check(requests.Last().Cursor==100 && window.cursor==90 && window.seen.Count==13,"Pagination uses the server cursor and suppresses duplicate post IDs");
            await window.LoadFeed(false);Check(requests.Last().Cursor==90 && window.MoreButton.Visibility==Visibility.Collapsed && !window.NeedsNextFeedPage(),"An empty page ends pagination without removing loaded posts");
            window.FeedScroll.ScrollToVerticalOffset(250);window.MobileRoot.UpdateLayout();double offset=window.FeedScroll.VerticalOffset;var first=window.FeedPanel.Children[0];int newRequests=requests.Count(x=>x.Function=="getNewPosts3");
            await window.NavigateFeed("getTrendingPosts","Тренды");Check(window.cursor==3,"Trending pagination keeps the last positive rank when a later row has rank zero");
            await window.NavigateFeed("getNewPosts3","Новое");await Dispatcher.Yield(DispatcherPriority.Loaded);window.MobileRoot.UpdateLayout();
            Check(ReferenceEquals(first,window.FeedPanel.Children[0]) && Math.Abs(window.FeedScroll.VerticalOffset-offset)<1 && requests.Count(x=>x.Function=="getNewPosts3")==newRequests,"Changing sections restores the existing feed and scroll position without a network reload");
            await window.NavigateFeed("getTrendingPosts","Тренды");await window.LoadFeed(false);Check(requests.Last().Cursor==3 && window.cursor==2,"Trending continuation sends rank instead of a date cursor");
            int before=requests.Count;await window.NavigateFeed("getTrendingPosts","Тренды");Check(requests.Count==before+1 && requests.Last().Cursor==-1,"Reselecting the active section starts a fresh feed as Android does");
            before=requests.Count;await window.Refresh();await window.Refresh();Check(requests.Count==before+1,"Manual refresh has the Android three-second cooldown");
            await window.NavigateFeed("getNewPosts3","Новое");var preserved=window.FeedPanel.Children[0];double preservedCursor=window.cursor;failRead=true;
            try { await window.LoadFeed(true);throw new Exception("Expected failed refresh"); }catch(HttpRequestException) { }
            Check(ReferenceEquals(preserved,window.FeedPanel.Children[0]) && window.cursor==preservedCursor,"A failed refresh retains the previous page and cursor");failRead=false;
            var prior=(Post)((FrameworkElement)window.FeedPanel.Children[0]).Tag;prior.Data["t"]=new JsonArray("offline-filter");
            await window.ShowSettings();window.CurrentAccount.BlockedTags="offline-filter";window.SavePreferences();failRead=true;window.Back();await Dispatcher.Yield(DispatcherPriority.Loaded);window.MobileRoot.UpdateLayout();
            Check(window.filtersDirty && !Visuals<TextBlock>(window.FeedPanel.Children[0]).Any(text=>text.Text.Contains("Post content")),"Changed filters apply immediately on return even if refreshing the feed fails");
            failRead=false;window.CurrentAccount.BlockedTags="";window.SavePreferences();await window.LoadFeed(true);
            var blocked=Post.From(Row("blocked",50))!;blocked.Data["t"]=new JsonArray("blocked-tag");window.CurrentAccount.BlockedTags="blocked-tag";
            window.FeedPanel.Children.Clear();window.FeedPanel.Children.Add(window.PostCard(blocked));window.MobileRoot.UpdateLayout();
            Check(!Visuals<TextBlock>(window.FeedPanel).Any(text=>text.Text.Contains("Post content")),"Blocked tags create a placeholder without rendering the post body");
            Visuals<Button>(window.FeedPanel).Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));window.MobileRoot.UpdateLayout();
            Check(blocked.Revealed && Visuals<TextBlock>(window.FeedPanel).Any(text=>text.Text.Contains("Post content")),"Explicit reveal opens only the selected blocked post");window.CurrentAccount.BlockedTags="";
            var rating=Post.From(Row("rating",40))!;rating.Data["r"]=8;Check(window.FilteredPost(rating) is null,"A selected server rating alone does not add an extra content warning");
            rating.Data["cw"]=new JsonArray(7);Check(window.FilteredPost(rating) is not null,"Disabled sensitive flags still hide the whole post behind a warning");window.CurrentAccount.EnabledSensitiveFlags.Add(7);Check(window.FilteredPost(rating) is null,"Enabled sensitive flags are honored");
            var reactionPost=Post.From(Row("reaction-post",30))!;window.FeedPanel.Children.Clear();window.FeedPanel.Children.Add(window.PostCard(reactionPost));window.FeedPanel.Children.Add(window.PostCard(reactionPost));window.MobileRoot.UpdateLayout();
            favoritePending=new(TaskCreationOptions.RunContinuationsAsynchronously);var pending=window.TogglePostFavorite(reactionPost);
            Check(window.Reaction(reactionPost).Favorite && window.Reaction(reactionPost).Count==2,"Favorite reacts immediately before the server responds");
            favoritePending.SetResult(Reply(new JsonObject { ["result"]=new JsonObject { ["f"]=42,["g"]=true } }));await pending;favoritePending=null;window.MobileRoot.UpdateLayout();
            Check(window.Reaction(reactionPost).Count==42 && Visuals<TextBlock>(window.FeedPanel).Count(text=>text.Text=="42")==2,"Authoritative favorite count updates every displayed instance of a post");failFavorite=true;
            try { await window.TogglePostFavorite(reactionPost);throw new Exception("Expected failed favorite"); }catch(ApiException) { }
            Check(window.Reaction(reactionPost).Favorite && window.Reaction(reactionPost).Count==42,"Failed favorite restores both the heart and count");failFavorite=false;
            await window.NavigateFeed("getNewPosts3","Новое");await window.RefreshUnread();Check(window.unreadFollowing==17,"Following badge uses countUnread.f from the APK");
            await window.NavigateFeed("getFollowingPosts2","Отслеживаемое");Check(resets==1 && window.unreadFollowing==0,"Loading following resets its unread count through the original cloud function on a mock server");
            await api.Login("user-b","fake",false);window.UpdateAccount();await window.NavigateFeed("getNewPosts3","Новое");
            Check(!window.mainFeedPages.ContainsKey(window.FeedKey("getFollowingPosts2")),"Account switching cannot cache the previous account's feed under the new account");
            await window.NavigateFeed("getFollowingPosts2","Отслеживаемое");Check(window.seen.Contains("following-user-b") && !window.seen.Contains("following-user-a"),"Following feed is isolated between accounts");
            api.RatingMask=8;window.CurrentAccount.Rating=8;await window.ShowProfile("profile-test");Check(profileRating==8,"Profile preview requests the selected rating instead of always forcing safe");
            var closed=Post.From(Row("closed-comments",20))!;closed.Data["dc"]=true;await window.ShowComments(closed);window.MobileRoot.UpdateLayout();
            Check(window.Composer.Content is Border && !Visuals<TextBox>(window.Composer).Any(),"Posts with dc disable comment submission while allowing existing comments to be read");
        }
        finally { window.Close(); }
    }
}
