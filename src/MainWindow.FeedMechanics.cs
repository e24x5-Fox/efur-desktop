using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

internal static class FeedCursor
{
    internal static double Advance(string function,double current,IReadOnlyList<Post> posts)
    {
        if(function=="getTrendingPosts")
        {
            foreach(var post in posts)
                if(double.TryParse(post.Data.S("rank"),NumberStyles.Float,CultureInfo.InvariantCulture,out double rank) && double.IsFinite(rank) && (current<0 || rank>0))current=rank;
            return current;
        }
        foreach(var post in posts)if(post.Cursor>=0)current=current<0?post.Cursor:Math.Min(current,post.Cursor);
        return current;
    }
}

public partial class MainWindow
{
    private readonly Dictionary<string,PageState> mainFeedPages=[];
    private readonly Dictionary<string,PostReaction> postReactions=[];
    private readonly HashSet<string> pendingPostFavorites=[];
    private readonly DispatcherTimer feedPrefetch=new() { Interval=TimeSpan.FromSeconds(1) };
    private string feedIdentity="";
    private CancellationTokenSource? automaticFeedLoad;
    private bool StopAutomaticFeedLoad()
    {
        if (automaticFeedLoad is null) return false;
        automaticFeedLoad.Cancel();
        return true;
    }
    private DateTime nextFeedRefresh;
    private sealed record PostReaction(bool Favorite,long Count);
    private sealed record ReactionView(Action Update);
    private static bool IsMainFeed(string function)=>function is "getNewPosts3" or "getTrendingPosts" or "getFollowingPosts2" or "getNewsPosts2";
    private string FeedKey(string function)=>Api.User.S("objectId")+":"+CurrentAccount.Rating+":"+function;
    private PageState CapturePage()=>new(PageTitle.Text,FeedPanel.Children.Cast<UIElement>().ToList(),Composer.Content,FeedScroll.VerticalOffset,MoreButton.Visibility,cursor,feed,mode,query,profileId,commentPost,peopleMode,new(seen),SearchRow.Visibility);
    private void CacheMainFeed()
    {
        if(feedIdentity==Api.User.S("objectId") && mode=="feed" && IsMainFeed(feed) && query is null && profileId is null && seen.Count>0)mainFeedPages[FeedKey(feed)]=CapturePage();
    }
    private void RestoreMainFeed(PageState state)
    {
        StopDesktopScroll();
        CancelPostMediaOpen();
        FeedPanel.Children.Clear();Composer.Content=null;
        foreach(var element in state.Elements)FeedPanel.Children.Add(element);
        cursor=state.Cursor;feed=state.Feed;mode="feed";query=profileId=null;commentPost=null;peopleMode=false;seen=new(state.Seen);
        feedIdentity=Api.User.S("objectId");
        PageTitle.Text=Locale.Label(state.Title);MoreButton.Visibility=state.More;SearchRow.Visibility=Visibility.Collapsed;
        MoreButton.Content=T("Загрузить ещё","Load more");SyncNavigation();UpdateDrawerSelection();
        if(feed=="getFollowingPosts2") { unreadFollowing=0;UpdateUnreadBadges(); }
        Dispatcher.BeginInvoke(()=>FeedScroll.ScrollToVerticalOffset(state.Offset),DispatcherPriority.Loaded);RefreshReactionViews();
    }
    private void SetupFeedPrefetch()
    {
        feedPrefetch.Tick += async (_, _) =>
        {
            feedPrefetch.Stop();
            if (busy) { feedPrefetch.Start(); return; }
            if (!IsActive || activeDialog is not null || automaticFeedLoad is not null) return;
            Func<CancellationToken, Task>? next = null;
            if (mode is "comments" or "comment-replies" && NeedsNextCommentPage() && CurrentCommentView() is {} comments)
                next = cancel => LoadCommentPage(comments, cancel: cancel);
            else if (mode == "discovery-list" && NeedsNextDiscoveryPage() && CurrentDiscoveryView() is {} view)
                next = cancel => LoadDiscoveryList(view, false, cancel: cancel);
            else if (mode == "feed" && NeedsNextFeedPage())
                next = cancel => LoadFeed(false, cancel);
            if (next is null) return;

            using var load = new CancellationTokenSource();
            automaticFeedLoad = load;
            try { await next(load.Token); }
            catch (OperationCanceledException) when (load.IsCancellationRequested) { }
            catch (Exception ex) when (ex is ApiException or System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                if (!load.IsCancellationRequested) Notify(T("Не удалось подгрузить страницу. Повторите вручную.",
                    "Could not load the next page. Try loading it manually."), false);
            }
            finally { automaticFeedLoad = null; }
        };
    }
    private void ScheduleFeedPrefetch() { if(preferences.AutoLoadFeed&&!preferences.Transient && (mode=="feed" && MoreButton.Visibility==Visibility.Visible||mode=="discovery-list"&&NeedsNextDiscoveryPage()||mode is "comments" or "comment-replies"&&NeedsNextCommentPage()))feedPrefetch.Start(); }
    private bool NeedsNextFeedPage()
    {
        if(mode!="feed" || MoreButton.Visibility!=Visibility.Visible)return false;
        if (FeedScroll.ScrollableHeight < 1) return true;
        int visibleCards = 0;
        for (int i = FeedPanel.Children.Count - 1; i >= 0; i--)
        {
            if (FeedPanel.Children[i] is not FrameworkElement { Visibility: Visibility.Visible, Tag: Post } card) continue;
            var bounds = card.TransformToAncestor(FeedScroll).TransformBounds(new Rect(card.RenderSize));
            if (bounds.Top <= FeedScroll.ViewportHeight && bounds.Bottom >= 0) return true;
            if (++visibleCards >= 6) return false;
        }
        return visibleCards == 0;
    }
    private PostReaction Reaction(Post post)
    {
        if(!postReactions.TryGetValue(post.Id,out var reaction))postReactions[post.Id]=reaction=new(post.Favorite,Math.Max(0,post.Likes));
        return reaction;
    }
    private Task TogglePostFavorite(Post post)=>SetPostFavorite(post,!Reaction(post).Favorite);
    private async Task SetPostFavorite(Post post,bool desired)
    {
        Api.RequireLogin();var before=Reaction(post);if(before.Favorite==desired||!pendingPostFavorites.Add(post.Id))return;
        var optimistic=new PostReaction(desired,Math.Max(0,before.Count+(desired?1:-1)));postReactions[post.Id]=optimistic;RefreshReactionViews();
        try
        {
            var result=await Api.Cloud("favPost",new() { ["p"]=post.Id,["a"]=desired });
            bool favorite=result?["g"] is JsonValue value && value.TryGetValue<bool>(out var serverFavorite)?serverFavorite:desired;
            postReactions[post.Id]=new(favorite,Math.Max(0,result.L("f",optimistic.Count)));RefreshReactionViews();
        }
        catch { postReactions[post.Id]=before;RefreshReactionViews();throw; }
        finally { pendingPostFavorites.Remove(post.Id); }
    }
    private void RefreshReactionViews()
    {
        var visited=new HashSet<DependencyObject>();
        void Visit(DependencyObject element)
        {
            if(!visited.Add(element))return;
            if(element is Button { Tag:ReactionView reaction })reaction.Update();
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)Visit(VisualTreeHelper.GetChild(element,i));
        }
        Visit(FeedPanel);
        foreach(var page in history.Concat(mainFeedPages.Values))foreach(var element in page.Elements)Visit(element);
    }
    private UIElement? FilteredPost(Post post)
    {
        if(post.LocallyDeleted)return Card(Text(T("Публикация удалена","Post deleted")));
        if(CurrentAccount.HiddenPosts.Contains(post.Id))return Card(Text(T("Публикация скрыта на этом устройстве","Post hidden on this device")));
        if(post.Revealed)return null;
        var blockedTags=AccountPreferences.NormalizeTags(CurrentAccount.BlockedTags);
        var tags=post.Data["t"].Items().Select(value=>value.ToString().TrimStart('#')).Where(blockedTags.Contains).ToList();
        var flags=post.Data["cf"].Items().Where(value=>long.TryParse(value.ToString(),out var id)&&CurrentAccount.HiddenFlags.Contains(id)).ToList();
        bool sensitive=CurrentAccount.RequiresWarning(post);
        if(tags.Count==0 && flags.Count==0 && !sensitive)return null;
        var panel=new StackPanel { Margin=new Thickness(20,18,20,18) };
        panel.Children.Add(Text(T("Публикация скрыта фильтром","Post hidden by filter"),16));
        string reason=tags.Count>0?T("Заблокированные теги: ","Blocked tags: ")+string.Join(", ",tags):flags.Count>0?T("Заблокированная тема публикации","Blocked post content"):T("Предупреждение о содержании","Content warning");
        var message=Text(reason,13,"#DFCEA6");message.Margin=new Thickness(0,8,0,12);panel.Children.Add(message);
        var card=Card(panel);card.Tag=post;StyleFeedCard(card);
        panel.Children.Add(Button(T("Показать эту публикацию","Show this post"),()=>
        {
            post.Revealed=true;
            if(card.Parent is Panel parent) { int index=parent.Children.IndexOf(card);parent.Children.RemoveAt(index);parent.Children.Insert(index,PostCard(post)); }
            return Task.CompletedTask;
        },"Outlined"));return card;
    }
}
