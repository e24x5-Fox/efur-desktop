using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

public partial class MainWindow
{
    private sealed class CommentView(Post post,string owner,CommentItem? parent)
    {
        internal readonly Post Post=post;
        internal readonly string Owner=owner;
        internal readonly CommentItem? Parent=parent;
        internal readonly List<CommentItem> Items=[];
        internal readonly StackPanel Root=new(),Rows=new(),ParentHeader=new(),ReplyChip=new();
        internal readonly TextBox Input=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=48,MaxHeight=150,MaxLength=10000,Padding=new(10),Margin=new(8)};
        internal readonly TextBlock Error=new(){TextWrapping=TextWrapping.Wrap,Margin=new(12,0,12,6)};
        internal Button Send=new(),More=new(),Verify=new();
        internal CommentItem? Target;
        internal long Cursor=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),UncertainSince;
        internal bool HasMore,Loading,Sending,Uncertain;
        internal string DraftKey=>Owner+":"+Post.Id+":"+(Parent?.Id??"root");
    }
    private sealed record CommentCountView(string Post);
    private readonly List<WeakReference<CommentView>> commentViews=[];
    private readonly Dictionary<string,CommentItem> commentItems=[];
    private readonly Dictionary<string,long> commentCounts=[];
    private readonly HashSet<string> commentLikesPending=[];
    private Dictionary<string,string> commentDrafts=[];
    private readonly DispatcherTimer commentDraftTimer=new(){Interval=TimeSpan.FromMilliseconds(400)};
    private CommentDraftStore? commentDraftStore;
    private void SetupCommentDrafts(bool persistent)
    {
        if(persistent){commentDraftStore=new(Path.Combine(SessionStore.DirectoryPath,"comment-drafts.bin"));commentDrafts=commentDraftStore.Load();}
        commentDraftTimer.Tick+=(_,_)=>SaveCommentDrafts();
    }
    private void SaveCommentDrafts()
    {
        commentDraftTimer.Stop();try{commentDraftStore?.Save(commentDrafts);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){}
    }
    private CommentView? CurrentCommentView()=>FeedPanel.Children.OfType<FrameworkElement>().Select(e=>e.Tag).OfType<CommentView>().FirstOrDefault();
    private CommentItem TrackComment(CommentItem incoming)
    {
        if(!commentItems.TryGetValue(incoming.Id,out var item)){commentItems[incoming.Id]=incoming;return incoming;}
        item.Author=incoming.Author;item.ReplyAuthor=incoming.ReplyAuthor;item.Text=incoming.Text;item.DeletedText=incoming.DeletedText;item.Deleted=incoming.Deleted;item.Replies=incoming.Replies;
        if(!commentLikesPending.Contains(item.Id)){item.Likes=incoming.Likes;item.Favorite=incoming.Favorite;}return item;
    }
    private async Task OpenComments(Post post,bool push=true,CommentItem? parent=null,bool reply=false)
    {
        string owner=Api.User.S("objectId");long before=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();var result=await Api.Comments(post.Id,before,parent?.Id);var entries=CommentItem.Page(result,post.Id);
        if(owner!=Api.User.S("objectId"))return;
        var view=new CommentView(post,owner,parent);Proofread(view.Input);PushPage(parent is null?T("Комментарии","Comments"):T("Ответы","Replies"),push);mode=parent is null?"comments":"comment-replies";commentPost=post;peopleMode=false;
        view.Root.Tag=view;view.Root.Margin=new(12,8,12,12);FeedPanel.Children.Add(view.Root);commentViews.Add(new(view));
        if(parent is null)view.Root.Children.Add(CommentPostHeader(post));else{view.Root.Children.Add(view.ParentHeader);view.ParentHeader.Children.Add(CommentCard(view,parent,true));}
        view.Root.Children.Add(view.Rows);view.More=Button(T("Загрузить ещё","Load more"),()=>LoadCommentPage(view));view.More.Margin=new(8);view.Root.Children.Add(view.More);
        AppendCommentPage(view,entries,before);BuildCommentComposer(view);if(reply&&parent is not null)SelectCommentTarget(view,parent);UpdateResponsiveLayout();StatusBar.Visibility=Visibility.Collapsed;ScheduleFeedPrefetch();
    }
    private UIElement CommentPostHeader(Post post)
    {
        ProtectPostMedia(post);
        var panel=new StackPanel();
        if((post.Revealed||!CurrentAccount.RequiresWarning(post))&&post.ImageFile.Length>0)
        {var preview=Image(Api.Media(post.ImageFile),680,260);preview.Stretch=Stretch.Uniform;preview.Cursor=Cursors.Hand;preview.MouseLeftButtonUp+=async(_,_)=>await Run(()=>OpenMedia(Api.Media(post.ImageFile,"full"),false,post:post));panel.Children.Add(preview);}
        var author=new DockPanel { Margin=new(10) };var avatar=Avatar(post.Author,40);avatar.Margin=new(0,0,10,0);author.Children.Add(avatar);var labels=new StackPanel();labels.Children.Add(Text(post.Author.Name(),16));var title=PostText(post,"f",14);title.MaxHeight=54;title.TextTrimming=TextTrimming.CharacterEllipsis;labels.Children.Add(title);var details=Text(Api.Categories(post.Data),11,"#B6A680");details.MaxHeight=32;labels.Children.Add(details);author.Children.Add(labels);
        var profile=Button("",()=>ShowProfile(post.Author.S("objectId")));profile.Content=author;profile.HorizontalContentAlignment=HorizontalAlignment.Stretch;profile.Padding=new(0);panel.Children.Add(profile);
        return new Border{Child=panel,CornerRadius=new(14),Background=Brush("#282D31"),Margin=new(0,0,0,16),ClipToBounds=true};
    }
    private bool NeedsNextCommentPage()
    {
        var view=CurrentCommentView();return mode is "comments" or "comment-replies"&&view is not null&&view.HasMore&&!view.Loading&&view.More.IsDescendantOf(FeedScroll)&&view.More.TransformToAncestor(FeedScroll).Transform(new Point(0,0)).Y<=FeedScroll.ViewportHeight+220;
    }
    private async Task LoadCommentPage(CommentView view,bool reset=false,CancellationToken cancel=default)
    {
        if(view.Loading||view.Owner!=Api.User.S("objectId"))return;if(!cancel.CanBeCanceled)view.Loading=true;
        try
        {
            long before=reset?DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():view.Cursor;var result=await Api.Comments(view.Post.Id,before,view.Parent?.Id,cancel);
            if(cancel.CanBeCanceled)await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            cancel.ThrowIfCancellationRequested();
            var entries=CommentItem.Page(result,view.Post.Id);
            if(view.Owner!=Api.User.S("objectId"))return;
            if(reset){view.Items.Clear();view.Cursor=before;}AppendCommentPage(view,entries,before,!reset);
            if(view.Uncertain)
            {
                var found=view.Items.FirstOrDefault(c=>c.Author.S("objectId")==view.Owner&&c.Text.Trim()==view.Input.Text.Trim()&&c.Created>=view.UncertainSince-5000);
                if(found is not null){view.Uncertain=false;view.Verify.Visibility=Visibility.Collapsed;view.Input.Clear();view.Target=null;RenderCommentTarget(view);view.Error.Text=T("Отправленный комментарий найден.","The submitted comment was found.");}else view.Error.Text=T("Отправка пока не подтверждена. Текст сохранён; проверьте список позже.","Submission is not confirmed yet. Your text is kept; check the list again later.");
            }
        }
        finally{if(!cancel.CanBeCanceled)view.Loading=false;if(!cancel.IsCancellationRequested)ScheduleFeedPrefetch();}
    }
    private void AppendCommentPage(CommentView view, IReadOnlyList<CommentItem> entries, long before, bool append = false)
    {
        var ids = view.Items.Select(c => c.Id).ToHashSet();
        var added = new List<CommentItem>();
        long oldest = view.Items.Select(c => c.Created).DefaultIfEmpty(long.MaxValue).Min();
        foreach (var incoming in entries)
        {
            var item = TrackComment(incoming);
            if (!ids.Add(item.Id)) continue;
            view.Items.Add(item);
            added.Add(item);
        }
        long next = entries.Where(c => c.Created > 0).Select(c => c.Created).DefaultIfEmpty(before).Min();
        view.Cursor = Math.Min(before, next);
        view.HasMore = entries.Count > 0 && added.Count > 0 && view.Cursor < before;
        view.More.Visibility = view.HasMore ? Visibility.Visible : Visibility.Collapsed;
        if (append && view.Rows.Children.Count > 0 && view.Rows.Children[0] is FrameworkElement { Tag: CommentItem } &&
            added.All(item => item.Created <= oldest))
        {
            foreach (var item in added.Where(c => !CurrentAccount.HiddenComments.Contains(c.Id)).OrderByDescending(c => c.Created))
                view.Rows.Children.Add(CommentCard(view, item));
        }
        else RenderCommentRows(view);
        ScheduleFeedPrefetch();
    }
    private void RenderCommentRows(CommentView view)
    {
        view.Rows.Children.Clear();foreach(var item in view.Items.Where(c=>!CurrentAccount.HiddenComments.Contains(c.Id)).OrderByDescending(c=>c.Created))view.Rows.Children.Add(CommentCard(view,item));
        if(view.Rows.Children.Count==0)view.Rows.Children.Add(Empty(view.Parent is null?T("Комментариев пока нет","No comments yet"):T("Ответов пока нет","No replies yet")));
    }
    private TextBlock CommentBody(string content)
    {
        var text=Text("",15);text.LineHeight=22;int offset=0;
        foreach(Match match in Regex.Matches(content,@"https?://[^\s<>]+"))
        {if(match.Index>offset)text.Inlines.Add(new Run(content[offset..match.Index]));if(Uri.TryCreate(match.Value,UriKind.Absolute,out var uri)&&uri.Scheme is "http" or "https"){var link=new Hyperlink(new Run(match.Value)){NavigateUri=uri,Foreground=Brush("#CEB641")};link.RequestNavigate+=(_,e)=>{try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri){UseShellExecute=true});}catch(Exception ex){Notify(ex.Message);}e.Handled=true;};text.Inlines.Add(link);}else text.Inlines.Add(new Run(match.Value));offset=match.Index+match.Length;}
        if(offset<content.Length)text.Inlines.Add(new Run(content[offset..]));return text;
    }
    private Border CommentCard(CommentView view,CommentItem item,bool parent=false)
    {
        var panel=new StackPanel{Margin=new(10)};var header=new DockPanel();var name=Button(item.Author.Name(),()=>ShowProfile(item.Author.S("objectId")));name.FontFamily=Muli;name.FontSize=15;name.FontWeight=FontWeights.Bold;name.Padding=new(6,2,6,2);name.HorizontalContentAlignment=HorizontalAlignment.Left;var avatar=Avatar(item.Author,32);avatar.Margin=new(0,0,4,0);avatar.Cursor=Cursors.Hand;avatar.MouseLeftButtonUp+=async(_,e)=>{e.Handled=true;await Run(()=>ShowProfile(item.Author.S("objectId")));};header.Children.Add(avatar);
        if(!parent){var options=IconAction("more",T("Действия с комментарием","Comment actions"),()=>Task.CompletedTask);options.Click+=(_,_)=>CommentMenu(options,view,item);DockPanel.SetDock(options,Dock.Right);header.Children.Add(options);}var time=Text(RelativeTimestamp(item.Created),11,"#B6A680");time.VerticalAlignment=VerticalAlignment.Center;time.Margin=new(8,0,0,0);DockPanel.SetDock(time,Dock.Right);header.Children.Add(time);header.Children.Add(name);panel.Children.Add(header);
        if(item.ReplyId is {Length:>0}&&item.ReplyAuthor is not null){var target=Button("@"+item.ReplyAuthor.S("username",item.ReplyAuthor.Name()),()=>JumpToComment(view,item.ReplyId));target.FontSize=12;target.Padding=new(0);target.HorizontalAlignment=HorizontalAlignment.Left;target.Foreground=Brush("#8BCEFF");panel.Children.Add(target);}
        string body=item.Deleted?(item.DeletedText.Length>0?item.DeletedText:T("Комментарий удалён","Comment deleted")):item.Text;var content=CommentBody(body);content.Margin=new(parent?0:36,6,4,6);if(item.Deleted){content.FontStyle=FontStyles.Italic;content.Foreground=Brush("#B6A680");}panel.Children.Add(content);
        if(!parent)
        {
            var actions=new DockPanel{LastChildFill=false};var like=Button("",()=>ToggleCommentFavorite(item));var likeContent=new StackPanel{Orientation=Orientation.Horizontal};likeContent.Children.Add(Glyph("thumbUp",20,item.Favorite?"#CEB641":"#DFCEA6"));var likeCount=Text(item.Likes.ToString(),13);likeCount.Margin=new(6,0,0,0);likeCount.VerticalAlignment=VerticalAlignment.Center;likeContent.Children.Add(likeCount);like.Content=likeContent;like.Foreground=Brush(item.Favorite?"#CEB641":"#DFCEA6");like.Padding=new(4,4,12,4);like.FontSize=13;like.IsEnabled=!item.Deleted;actions.Children.Add(like);
            var reply=IconAction("reply",T("Ответить","Reply"),()=>ReplyToComment(view,item));reply.IsEnabled=!item.Deleted&&(view.Parent is null||!view.Parent.Deleted);DockPanel.SetDock(reply,Dock.Right);actions.Children.Add(reply);
            if(view.Parent is null&&item.Replies>0){var count=Button(T(item.Replies==1?"1 ответ":$"{item.Replies} ответов",item.Replies==1?"1 reply":$"{item.Replies} replies"),()=>OpenComments(view.Post,true,item));count.Padding=new(8,4,8,4);count.HorizontalAlignment=HorizontalAlignment.Right;DockPanel.SetDock(count,Dock.Right);actions.Children.Add(count);}panel.Children.Add(actions);
        }
        return new(){Tag=item,Child=panel,Background=parent?Brush("#282D31"):Brushes.Transparent,CornerRadius=new(12),Margin=new(0,0,0,parent?12:8)};
    }
    private Task ReplyToComment(CommentView view,CommentItem item)
    {if(view.Parent is null)return OpenComments(view.Post,true,item,true);SelectCommentTarget(view,item);return Task.CompletedTask;}
    private void SelectCommentTarget(CommentView view,CommentItem item){view.Target=item;RenderCommentTarget(view);view.Input.Focus();Dispatcher.BeginInvoke(()=>{if(ReferenceEquals(CurrentCommentView(),view))view.Input.Focus();},DispatcherPriority.Loaded);}
    private void RenderCommentTarget(CommentView view)
    {
        view.ReplyChip.Children.Clear();if(view.Target is null)return;
        var remove=new Button{Content="×  @"+view.Target.Author.S("username",view.Target.Author.Name()),Foreground=Brush("#8BCEFF"),Padding=new(8,2,8,2),HorizontalAlignment=HorizontalAlignment.Left};remove.Click+=(_,_)=>{view.Target=null;RenderCommentTarget(view);};view.ReplyChip.Children.Add(remove);
    }
    private async Task JumpToComment(CommentView view,string id)
    {
        for(int page=0;page<10&&view.HasMore&&!view.Items.Any(c=>c.Id==id)&&view.Parent?.Id!=id;page++)await LoadCommentPage(view);
        FrameworkElement? target=view.Parent?.Id==id?view.ParentHeader:view.Rows.Children.OfType<FrameworkElement>().FirstOrDefault(e=>e.Tag is CommentItem c&&c.Id==id);if(target is null){Notify(T("Этот комментарий недоступен.","This comment is unavailable."));return;}target.BringIntoView();
    }
    private void BuildCommentComposer(CommentView view)
    {
        var panel=new StackPanel{Background=Brush("#1E2227")};panel.Children.Add(view.ReplyChip);view.Error.Foreground=Brush("#DFCEA6");panel.Children.Add(view.Error);
        bool disabled=view.Post.Data.B("dc")||view.Parent?.Deleted==true;
        if(disabled){Composer.Content=new Border{Padding=new Thickness(16),Background=Brush("#1E2227"),Child=Text(view.Post.Data.B("dc")?T("Комментарии отключены автором","Comments disabled by the author"):T("Исходный комментарий удалён. Отправка ответов недоступна.","The parent comment was deleted. Replies are unavailable."),13)};return;}
        if(!Api.SignedIn||Api.SessionPending){panel.Children.Add(Button(T("Войдите, чтобы написать комментарий","Sign in to comment"),Api.SessionPending?RetrySession:ShowLogin));Composer.Content=panel;return;}
        view.Input.ToolTip=view.Parent is null?T("Написать комментарий · Ctrl+Enter — отправить","Write a comment · Ctrl+Enter to send"):T("Написать ответ · Ctrl+Enter — отправить","Write a reply · Ctrl+Enter to send");view.Input.Text=commentDrafts.GetValueOrDefault(view.DraftKey,"");
        view.Input.TextChanged+=(_,_)=>{if(view.Input.Text.Length==0)commentDrafts.Remove(view.DraftKey);else commentDrafts[view.DraftKey]=view.Input.Text;commentDraftTimer.Stop();if(!preferences.Transient)commentDraftTimer.Start();};
        var hint=Text(view.Parent is null?T("Написать комментарий","Write a comment"):T("Написать ответ","Write a reply"),12,"#B6A680");hint.Margin=new(12,4,0,0);panel.Children.Add(hint);view.Input.GotKeyboardFocus+=(_,_)=>view.Input.BorderBrush=Brush("#CEB641");view.Input.LostKeyboardFocus+=(_,_)=>view.Input.BorderBrush=Brush("#969080");
        view.Send=Button(T("Отправить","Send"),()=>SendComment(view));view.Send.Padding=new(12,8,12,8);view.Send.Foreground=Brush("#CEB641");var row=new DockPanel();DockPanel.SetDock(view.Send,Dock.Right);row.Children.Add(view.Send);var avatar=Avatar(Api.User,32);avatar.Margin=new(10,8,0,8);row.Children.Add(avatar);row.Children.Add(view.Input);panel.Children.Add(row);
        var check=view.Verify=Button(T("Проверить отправку","Check submission"),()=>LoadCommentPage(view,true));check.Visibility=view.Uncertain?Visibility.Visible:Visibility.Collapsed;check.FontSize=11;check.Padding=new(8,2,8,2);check.HorizontalAlignment=HorizontalAlignment.Left;panel.Children.Add(check);
        view.Input.PreviewKeyDown+=async(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){e.Handled=true;await Run(()=>SendComment(view));}};Composer.Content=panel;
    }
    private async Task SendComment(CommentView view)
    {
        Api.RequireLogin();if(Api.SessionPending)throw new ApiException(T("Повторите проверку входа перед отправкой.","Verify your sign-in before submitting."),209);if(view.Owner!=Api.User.S("objectId")||view.Sending||view.Post.Data.B("dc")||view.Parent?.Deleted==true)return;
        if(view.Uncertain){view.Error.Text=T("Сначала проверьте список: предыдущий комментарий мог отправиться.","Check the list first: your previous comment may have been submitted.");return;}
        string text=view.Input.Text.Trim();if(text.Length==0)return;view.Sending=true;view.Send.IsEnabled=view.Input.IsEnabled=false;view.Error.Text="";long created=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            var result=await Api.CreateComment(view.Post.Id,text,view.Parent?.Id,view.Target?.Id);if(view.Owner!=Api.User.S("objectId"))return;
            if(result is JsonValue value&&value.TryGetValue<string>(out var id)&&id.Length>0)
            {var item=TrackComment(new(){Id=id,PostId=view.Post.Id,ParentId=view.Parent?.Id,ReplyId=view.Target?.Id,ReplyAuthor=view.Target?.Author?.DeepClone(),Author=Api.User?.DeepClone(),Text=text,Created=created});if(!view.Items.Any(c=>c.Id==id))view.Items.Insert(0,item);}
            else {view.Error.Text=T("Комментарий принят. Обновите список, чтобы увидеть его.","Comment accepted. Refresh to see it.");}
            if(view.Parent is not null)view.Parent.Replies++;commentCounts[view.Post.Id]=commentCounts.GetValueOrDefault(view.Post.Id,view.Post.Comments)+1;view.Post.Data["j"]=commentCounts[view.Post.Id];view.Input.Clear();view.Target=null;RenderCommentTarget(view);SaveCommentDrafts();RefreshCommentViews();FeedScroll.ScrollToTop();Notify(T("Комментарий отправлен","Comment submitted"));
        }
        catch(Exception ex)when(ex is HttpRequestException or OperationCanceledException)
        {view.Uncertain=true;view.Verify.Visibility=Visibility.Visible;view.UncertainSince=created;view.Error.Text=T("Ответ сервера не получен. Комментарий мог отправиться. Проверьте список перед повтором.","No server response. The comment may have been submitted. Check the list before retrying.");}
        finally{view.Sending=false;view.Send.IsEnabled=view.Input.IsEnabled=true;}
    }
    private async Task ToggleCommentFavorite(CommentItem item)
    {
        Api.RequireLogin();if(item.Deleted||!commentLikesPending.Add(item.Id))return;bool old=item.Favorite;long count=item.Likes;item.Favorite=!old;item.Likes=Math.Max(0,count+(old?-1:1));RefreshCommentViews();
        try{var result=await Api.FavoriteComment(item.Id,!old);item.Likes=Math.Max(0,result.L("s",item.Likes));item.Favorite=result is JsonObject obj&&obj.ContainsKey("g")?result.B("g"):!old;RefreshCommentViews();}
        catch{item.Favorite=old;item.Likes=count;RefreshCommentViews();throw;}finally{commentLikesPending.Remove(item.Id);}
    }
    private void RefreshCommentViews()
    {
        foreach(var weak in commentViews.ToArray())if(weak.TryGetTarget(out var view)){if(view.Target?.Deleted==true){view.Target=null;RenderCommentTarget(view);}RenderCommentRows(view);if(view.Parent is not null){view.ParentHeader.Children.Clear();view.ParentHeader.Children.Add(CommentCard(view,view.Parent,true));if(view.Parent.Deleted)view.Input.IsEnabled=view.Send.IsEnabled=false;}}else commentViews.Remove(weak);
        void Visit(DependencyObject node){if(node is TextBlock{Tag:CommentCountView counter} label&&commentCounts.TryGetValue(counter.Post,out long count))label.Text=count.ToString();for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)Visit(VisualTreeHelper.GetChild(node,i));}
        Visit(FeedPanel);foreach(var state in history.Concat(mainFeedPages.Values))foreach(var element in state.Elements)Visit(element);
    }
    private void CommentMenu(Button anchor,CommentView view,CommentItem item)
    {
        var menu=new ContextMenu{PlacementTarget=anchor};void Action(string title,Func<Task> action){var option=new MenuItem{Header=title};option.Click+=async(_,_)=>await Run(action);menu.Items.Add(option);}
        Action(T("Скопировать текст","Copy text"),()=>{Clipboard.SetText(item.Text);return Task.CompletedTask;});
        if(!item.Deleted&&item.Author.S("objectId")==Api.User.S("objectId"))Action(T("Редактировать","Edit"),()=>EditCommentText(item));
        if(!item.Deleted&&Api.SignedIn&&(item.Author.S("objectId")==Api.User.S("objectId")||view.Post.Author.S("objectId")==Api.User.S("objectId")))Action(T("Удалить","Delete"),async()=>{if(await Choice(T("Удалить комментарий?","Delete comment?"),new[]{("delete",T("Удалить","Delete"))},"")!="delete")return;await DeleteCommentItem(view,item);});
        Action(T("Скрыть на этом компьютере","Hide on this computer"),()=>{CurrentAccount.HiddenComments.Add(item.Id);preferences.Save();RefreshCommentViews();return Task.CompletedTask;});menu.IsOpen=true;
    }
    private async Task DeleteCommentItem(CommentView view,CommentItem item)
    {
        Api.RequireLogin();if(item.Deleted)return;
        if(item.Author.S("objectId")!=Api.User.S("objectId")&&view.Post.Author.S("objectId")!=Api.User.S("objectId"))throw new ApiException(T("Удаление этого комментария недоступно.","You cannot delete this comment."),206);
        await Api.DeleteComment(item.Id);long removed=1+(view.Parent is null?item.Replies:0);item.Deleted=true;item.Text="";
        commentCounts[view.Post.Id]=Math.Max(0,commentCounts.GetValueOrDefault(view.Post.Id,view.Post.Comments)-removed);view.Post.Data["j"]=commentCounts[view.Post.Id];if(view.Parent is not null)view.Parent.Replies=Math.Max(0,view.Parent.Replies-1);RefreshCommentViews();
    }
    private async Task OpenCommentNotification(Post post,NotificationItem notification)
    {
        var data=notification.Raw["c"] as JsonObject;string parent=data is null?"":CommentItem.Reference(data["c"]);string target=data.S("objectId");
        if(parent.Length>0)
        {
            var result=await Api.Cloud("getNotificationCommentData",new(){["p"]=post.Id,["c"]=parent});var source=result?["c"] is JsonObject row?CommentItem.From(row,post.Id):null;
            if(source is not null){await OpenComments(post,true,TrackComment(source));if(target.Length>0)await JumpToComment(CurrentCommentView()!,target);return;}
        }
        await ShowComments(post);if(target.Length>0)await JumpToComment(CurrentCommentView()!,target);
    }
    private async Task EditCommentText(CommentItem item)
    {
        var dialog=MaterialDialog(T("Редактировать комментарий","Edit comment"),out var panel);var input=new TextBox{Text=item.Text,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxLength=10000,MinHeight=100,MaxHeight=260};Proofread(input);panel.Children.Add(input);var error=Text("",12);panel.Children.Add(error);var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var cancel=new Button{Content=S("cancel","Отмена")};cancel.Click+=(_,_)=>{if(dialog.CanDismiss)dialog.DialogResult=false;};actions.Children.Add(cancel);var save=new Button{Content=S("save","Сохранить")};save.Click+=async(_,_)=>{if(string.IsNullOrWhiteSpace(input.Text))return;save.IsEnabled=cancel.IsEnabled=false;dialog.CanDismiss=false;try{await Api.EditComment(item.Id,input.Text.Trim());item.Text=input.Text.Trim();RefreshCommentViews();dialog.DialogResult=true;}catch(Exception ex){error.Text=ex.Message;}finally{dialog.CanDismiss=true;save.IsEnabled=cancel.IsEnabled=true;}};actions.Children.Add(save);panel.Children.Add(actions);await dialog.ShowDialog();
    }
}
