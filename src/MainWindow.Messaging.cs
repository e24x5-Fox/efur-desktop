using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    private readonly DispatcherTimer activityTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool polling, sending,chatCanSend;
    private string messagingIdentity = "";
    private List<ChatItem> chatItems = [];
    private Grid? chatRoot;
    private ColumnDefinition? chatListColumn, chatDetailColumn;
    private Border? chatListBorder, chatDetailBorder;
    private StackPanel? chatListPanel, messagePanel;
    private ScrollViewer? messageScroll;
    private Grid? detailGrid;
    private ChatItem? activeChat;
    private readonly Dictionary<string, ChatMessage> messages = [];
    private readonly Dictionary<string, string> chatDrafts = [];
    private string? replyId;
    private TextBlock? replyLabel, chatConnection;
    private TextBox? messageInput;
    private Button? sendButton, olderMessages;
    private long chatsCursor = -1, notificationsCursor = -1;
    private readonly HashSet<string> notificationIds = [];
    private long unreadChats, unreadNotifications, unreadFollowing;

    private void ResetMessagingIdentity()
    {
        string identity = Api.User.S("objectId");
        if (identity == messagingIdentity) return;
        nextUnreadRefresh=DateTime.MinValue;activityFailures=0;
        mainFeedPages.Clear();postReactions.Clear();postTranslations.Clear();commentViews.Clear();commentItems.Clear();commentCounts.Clear();commentLikesPending.Clear();desktopNotices.Reset(identity);messagingIdentity = identity; chatItems.Clear(); messages.Clear(); chatDrafts.Clear(); activeChat = null; chatRoot = null;
        notificationIds.Clear(); unreadChats = unreadNotifications = unreadFollowing = 0; UpdateUnreadBadges();
    }
    private void SetupActivityPolling()
    {
        Activated+=(_,_)=>UpdateActivityInterval();Deactivated+=(_,_)=>UpdateActivityInterval();StateChanged+=(_,_)=>UpdateActivityInterval();IsVisibleChanged+=(_,_)=>UpdateActivityInterval();UpdateActivityInterval();
        activityTimer.Tick += async (_, _) => await PollActivity();
        activityTimer.Start();
    }
    private async Task PollActivity(bool force=false)
    {
        if (polling || busy || !Api.SignedIn || Api.SessionPending) return;
        polling = true;
        try
        {
            bool didWork=false;
            if(force||activityClock()>=nextUnreadRefresh)
            {
                await RefreshUnread();didWork=true;bool foreground=IsActive&&IsVisible&&WindowState!=WindowState.Minimized;
                nextUnreadRefresh=activityClock().AddSeconds(foreground&&mode=="chat"?60:foreground?preferences.IdlePollSeconds:preferences.BackgroundPollSeconds);
            }
            if (IsActive && IsVisible && WindowState!=WindowState.Minimized && mode == "chat" && activeChat is not null){await LoadMessages();didWork=true;}
            if(didWork)activityFailures=0;
        }
        catch (ApiException ex) when (ex.Code == 209) { UpdateAccount(); Notify(ex.Message, false); }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or ApiException)
        { activityFailures++;nextUnreadRefresh=activityClock()+ActivityPolling.Interval(preferences,IsActive&&IsVisible,mode=="chat",activityFailures);if (chatConnection is not null) chatConnection.Text = T("Не удалось обновить. Черновик сохранён в окне.", "Could not refresh. Your draft is kept in the window."); }
        finally { polling = false;UpdateActivityInterval(); }
    }
    private async Task RefreshUnread()
    {
        if (!Api.SignedIn || Api.SessionPending) return;
        string identity=Api.User.S("objectId");var result = await Api.UnreadCounts();if(identity!=Api.User.S("objectId"))return; long chats = result.L("c"), notifications = result.L("n");
        if (chats != unreadChats) Api.InvalidateFunctionCache("getChats");
        if (notifications != unreadNotifications) Api.InvalidateFunctionCache("getNotifications");
        unreadChats = chats; unreadNotifications = notifications; unreadFollowing = feed=="getFollowingPosts2" && mode=="feed"?0:result.L("f"); UpdateUnreadBadges();await CheckDesktopNotices(identity,unreadChats,unreadNotifications);
    }
    private void UpdateUnreadBadges()
    {
        foreach (var button in DrawerItems.Children.OfType<Button>())
        {
            long count = button.Tag?.ToString() switch { "Чаты" => unreadChats, "Уведомления" => unreadNotifications, "Отслеживаемое" => unreadFollowing, _ => 0 };
            if (button.Content is not StackPanel panel) continue;
            var label = panel.Children.OfType<TextBlock>().FirstOrDefault(x => x.Tag?.ToString() == "unread");
            if (label is null && count > 0) { label = Text("", 12, "#CEB641"); label.Tag = "unread"; label.Margin = new(14, 0, 0, 0); label.FontWeight = FontWeights.Bold; label.VerticalAlignment = VerticalAlignment.Center; panel.Children.Add(label); }
            if (label is not null) { label.Text = count > 999 ? "999+" : count.ToString(); label.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed; }
        }
    }
    private async Task ShowChats(bool push = true,bool force=false)
    {
        if(force)Api.InvalidateFunctionCache("getChats");
        Api.RequireLogin();
        if (Api.SessionPending) { await Api.Restore(); UpdateAccount(); }
        var result = await Api.Chats();
        chatItems = result.Items().Select(ChatItem.From).OfType<ChatItem>().GroupBy(x => x.Id).Select(g => g.First()).OrderByDescending(x => x.Updated).ToList();
        chatsCursor = chatItems.Count > 0 ? chatItems.Min(x => x.Updated) : -1;
        PushPage(S("chats", "Чаты"), push); mode = "chats"; activeChat = null; BuildChatWorkspace(); UpdateResponsiveLayout();

    }
    private void BuildChatWorkspace()
    {
        chatRoot = new Grid { Height = 600, MinHeight = 330 };
        chatListColumn = new() { Width = new(300) }; chatDetailColumn = new() { Width = new(1, GridUnitType.Star) }; chatRoot.ColumnDefinitions.Add(chatListColumn); chatRoot.ColumnDefinitions.Add(chatDetailColumn);
        var listRoot = new DockPanel();
        var actions = new DockPanel { Margin = new(8) }; var newChat = Button(T("Новый чат", "New chat"), NewChat); newChat.Foreground = Brush("#CEB641"); actions.Children.Add(newChat);
        actions.Children.Add(IconAction("refresh", T("Обновить чаты", "Refresh chats"), () => ShowChats(false,force:true))); DockPanel.SetDock(actions, Dock.Top); listRoot.Children.Add(actions);
        chatListPanel = new(); listRoot.Children.Add(new ScrollViewer { Style = (Style)FindResource("MobileScroll"), Content = chatListPanel });
        chatListBorder = new() { BorderBrush = Brush("#334B4739"), BorderThickness = new(0,0,1,0), Child = listRoot }; chatRoot.Children.Add(chatListBorder);
        detailGrid = new(); detailGrid.RowDefinitions.Add(new() { Height = GridLength.Auto }); detailGrid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) }); detailGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        chatDetailBorder = new() { Child = detailGrid }; Grid.SetColumn(chatDetailBorder, 1); chatRoot.Children.Add(chatDetailBorder);
        var empty = Empty(T("Выберите диалог слева или начните новый чат.", "Choose a conversation on the left or start a new chat.")); Grid.SetRow(empty, 1); detailGrid.Children.Add(empty);
        RenderChatList(); FeedPanel.Children.Add(chatRoot);
    }
    private void RenderChatList()
    {
        if (chatListPanel is null) return;
        chatListPanel.Children.Clear();
        foreach (var item in chatItems)
        {
            var row = new DockPanel { Margin = new(10, 12, 10, 12) }; var avatar = Avatar(item.User, 42); avatar.Margin = new(0,0,10,0);
            if (item.User is null && item.Image.Length > 0) avatar = Image(Api.Media(item.Image,"thumb"),42,120);
            row.Children.Add(avatar);
            var texts = new StackPanel(); var name = Text(item.Name,16); name.FontFamily = Muli; name.FontWeight = item.Unread > 0 ? FontWeights.Bold : FontWeights.Normal; texts.Children.Add(name);
            var preview = Text(item.Preview.Length == 0 ? S("chats_no_messages", "Пока нет сообщений") : item.Preview,13,"#DFCEA6"); preview.MaxHeight=38; preview.TextTrimming=TextTrimming.CharacterEllipsis; texts.Children.Add(preview);
            if (item.Unread > 0) texts.Children.Add(Text($"{item.Unread} · " + T("непрочитанных", "unread"),11,"#CEB641")); row.Children.Add(texts);
            var button = Button("", () => OpenChat(item)); button.Content=row; button.Padding=new(0); button.HorizontalContentAlignment=HorizontalAlignment.Stretch; button.Background=item.Id==activeChat?.Id ? Brush("#22534600") : Brushes.Transparent; chatListPanel.Children.Add(button);
        }
        if (chatItems.Count==0) chatListPanel.Children.Add(Empty(S("chats_no_chats", "Пока нет чатов")));
        if (chatsCursor > 0) chatListPanel.Children.Add(Button(T("Ещё диалоги", "More conversations"), async () =>
        {
            long previous=chatsCursor; var result=await Api.Chats(previous); var extra=result.Items().Select(ChatItem.From).OfType<ChatItem>().ToList();
            chatItems=chatItems.Concat(extra).GroupBy(x=>x.Id).Select(g=>g.First()).OrderByDescending(x=>x.Updated).ToList(); chatsCursor=extra.Count>0 ? extra.Min(x=>x.Updated) : -1; if(chatsCursor==previous)chatsCursor=-1; RenderChatList();
        }));
    }
    private async Task OpenChat(ChatItem item)
    {
        var detail = await Api.Chat(item.Id);
        if(detail?["c"].S("objectId")!=item.Id)throw new ApiException(T("Сервер вернул другой чат. Отправка отключена.", "The server returned a different chat. Sending is disabled."),0);
        chatCanSend=detail.L("r")>=0;
        if (chatRoot is null || !FeedPanel.Children.Contains(chatRoot)) { PushPage(S("chats", "Чаты")); mode="chats"; BuildChatWorkspace(); }
        activeChat=item; mode="chat"; messages.Clear(); replyId=null; detailGrid!.Children.Clear();
        var header = new DockPanel { Background=Brush("#1E2227"), Margin=new(0) }; header.Children.Add(IconAction("back",T("К списку чатов", "Back to chats"),()=>{ BackFromChat();return Task.CompletedTask; }));
        var refresh = IconAction("refresh",T("Обновить сообщения", "Refresh messages"),()=>LoadMessages()); DockPanel.SetDock(refresh,Dock.Right); header.Children.Add(refresh);
        var heading = Text(item.Name,18); heading.VerticalAlignment=VerticalAlignment.Center; heading.Margin=new(8); header.Children.Add(heading); detailGrid.Children.Add(header);
        messagePanel=new StackPanel { Margin=new(16,6,16,6) }; messageScroll=new ScrollViewer { Style=(Style)FindResource("MobileScroll"),Content=messagePanel }; Grid.SetRow(messageScroll,1);detailGrid.Children.Add(messageScroll);
        var compose=new StackPanel { Background=Brush("#1E2227") }; chatConnection=Text(T("Загрузка…", "Loading…"),11,"#B6A680");chatConnection.Margin=new(12,6,12,0);compose.Children.Add(chatConnection);
        replyLabel=Text("",12,"#8BCEFF");replyLabel.Margin=new(12,5,12,0);replyLabel.Visibility=Visibility.Collapsed;replyLabel.Cursor=Cursors.Hand;replyLabel.ToolTip=T("Нажмите, чтобы отменить ответ", "Click to cancel reply"); replyLabel.MouseLeftButtonUp+=(_,_)=>{replyId=null;replyLabel.Visibility=Visibility.Collapsed;};compose.Children.Add(replyLabel);
        var inputRow=new DockPanel();sendButton=Button(T("Отправить", "Send"),SendCurrentMessage);sendButton.Foreground=Brush("#CEB641");DockPanel.SetDock(sendButton,Dock.Right);inputRow.Children.Add(sendButton);
        messageInput=new TextBox { AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=52,MaxHeight=180,Margin=new(10),Padding=new(12),ToolTip=T("Ctrl+Enter — отправить, Enter — новая строка", "Ctrl+Enter to send; Enter for a new line"),Text=chatDrafts.GetValueOrDefault(item.Id,"") };Proofread(messageInput);
        messageInput.TextChanged+=(_,_)=>{if(activeChat?.Id==item.Id)chatDrafts[item.Id]=messageInput.Text;};
        messageInput.PreviewKeyDown+=async(_,args)=>{if(args.Key==Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){args.Handled=true;await Run(SendCurrentMessage);}};inputRow.Children.Add(messageInput);compose.Children.Add(inputRow);Grid.SetRow(compose,2);detailGrid.Children.Add(compose);
        messageInput.IsEnabled=chatCanSend;sendButton.IsEnabled=chatCanSend;
        UpdateResponsiveLayout();RenderChatList();await LoadMessages(initial:true);
    }
    private async Task LoadMessages(bool initial=false, bool older=false)
    {
        if(activeChat is null)return; string id=activeChat.Id;long? before=messages.Count>0?(older?messages.Values.Min(x=>x.Created):messages.Values.Max(x=>x.Created)):null;
        JsonNode? result;try{result=await Api.Messages(id,before,!older);}catch{if(activeChat?.Id==id&&chatConnection is not null)chatConnection.Text=T("Не удалось загрузить сообщения. Нажмите обновление в заголовке чата.","Could not load messages. Use Refresh in the chat header.");throw;}
        if(activeChat?.Id!=id || mode!="chat")return;
        if(result is not JsonObject || result["m"] is not JsonArray)throw new ApiException(T("Неожиданный ответ списка сообщений.", "Unexpected message list response."),0);
        var received=result["m"].Items().Select(ChatMessage.From).OfType<ChatMessage>().Where(x=>x.Type>=0&&(x.ChatId.Length==0||x.ChatId==id)).ToList();
        bool atBottom=initial || messageScroll!.ScrollableHeight-messageScroll.VerticalOffset<90;
        double previousOffset=messageScroll!.VerticalOffset, previousHeight=messageScroll.ExtentHeight;
        foreach(var message in received)messages[message.Id]=message;
        RenderMessages();chatRoot!.UpdateLayout();
        if(older)messageScroll.ScrollToVerticalOffset(previousOffset+Math.Max(0,messageScroll.ExtentHeight-previousHeight));else if(atBottom)messageScroll.ScrollToBottom();else messageScroll.ScrollToVerticalOffset(previousOffset);
        if(older && received.Count==0 && olderMessages is not null)olderMessages.Visibility=Visibility.Collapsed;
        if(chatConnection is not null)chatConnection.Text=chatCanSend?T("Обновляется, пока окно активно · Ctrl+Enter — отправить", "Updates while the window is active · Ctrl+Enter to send"):T("История чата · сервер ограничил отправку сообщений.","Chat history · sending is restricted by the server.");
    }
    private void RenderMessages()
    {
        messagePanel!.Children.Clear();olderMessages=Button(T("Более ранние сообщения", "Earlier messages"),()=>LoadMessages(older:true));olderMessages.Foreground=Brush("#CEB641");messagePanel.Children.Add(olderMessages);
        foreach(var message in messages.Values.OrderBy(x=>x.Created).ThenBy(x=>x.Id))
        {
            bool mine=message.Author.S("objectId")==Api.User.S("objectId");var content=new StackPanel();
            var author=Text(message.Author.Name(),12,"#8BCEFF");author.FontWeight=FontWeights.Medium;content.Children.Add(author);
            if(message.ReplyText.Length>0){var reply=Text("↩ "+message.ReplyText,12,"#B6A680");reply.MaxHeight=48;reply.Margin=new(0,5,0,6);content.Children.Add(reply);}
            if(!message.Deleted && message.File.Length>0)
            {
                var image=Image(Api.Media(message.File),320,800);image.Margin=new(0,8,0,8);image.Cursor=Cursors.Hand;image.MouseLeftButtonUp+=async(_,_)=>await Run(()=>OpenMedia(Api.Media(message.Video.Length>0 ? message.Video : message.File,"full"),message.Video.Length>0));content.Children.Add(image);
                if(message.Video.Length>0)content.Children.Add(Button("▶ "+T("Видео", "Video"),()=>OpenMedia(Api.Media(message.Video,"full"),true)));
            }
            content.Children.Add(Text(message.Preview,14,message.Deleted ? "#B6A680" : "#E3DCCC"));
            var stamp=Text(DateTimeOffset.FromUnixTimeMilliseconds(Math.Max(0,message.Created)).ToLocalTime().ToString("dd.MM HH:mm"),10,"#B6A680");stamp.HorizontalAlignment=HorizontalAlignment.Right;stamp.Margin=new(0,6,0,0);content.Children.Add(stamp);
            var bubble=new Border { Child=content,Background=Brush(mine ? "#094251" : "#1E2227"),CornerRadius=new(12),Padding=new(12),Margin=new(mine ? 60 : 0,5,mine ? 0 : 60,5),HorizontalAlignment=mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,MaxWidth=680 };
            var menu=new ContextMenu();var copy=new MenuItem { Header=T("Копировать", "Copy") };copy.Click+=(_,_)=>Clipboard.SetText(message.Preview);menu.Items.Add(copy);
            if(!message.Deleted && message.Type==0){var reply=new MenuItem { Header=T("Ответить", "Reply") };reply.Click+=(_,_)=>{replyId=message.Id;replyLabel!.Text="↩ "+message.Author.Name()+": "+message.Preview;replyLabel.Visibility=Visibility.Visible;messageInput!.Focus();};menu.Items.Add(reply);}bubble.ContextMenu=menu;messagePanel.Children.Add(bubble);
        }
        if(messages.Count==0)messagePanel.Children.Add(Empty(S("chats_no_messages", "Пока нет сообщений")));
    }
    private async Task SendCurrentMessage()
    {
        if(sending || !chatCanSend || activeChat is null || messageInput is null)return;
        string text=messageInput.Text;if(string.IsNullOrWhiteSpace(text))return;if(text.Length>10000)throw new ApiException(T("Сообщение слишком длинное.", "Message is too long."),0);
        string id=activeChat.Id;string? reply=replyId;sending=true;sendButton!.IsEnabled=false;
        try
        {
            JsonNode? result;
            try{result=await Api.SendMessage(id,text,reply);}catch(OperationCanceledException){throw new ApiException(T("Сервер не подтвердил отправку. Обновите переписку перед повтором: сообщение могло дойти.", "The server did not confirm delivery. Refresh before retrying: the message may have been delivered."),0);}
            var message=ChatMessage.From(result);if(message is null)throw new ApiException(T("Сервер не подтвердил сообщение. Обновите чат перед повтором.", "Message confirmation was missing. Refresh the chat before retrying."),0);
            if(activeChat?.Id==id){messages[message.Id]=message;if(messageInput.Text==text){messageInput.Clear();chatDrafts[id]="";}replyId=null;replyLabel!.Visibility=Visibility.Collapsed;RenderMessages();chatRoot!.UpdateLayout();messageScroll!.ScrollToBottom();chatConnection!.Text=T("Сообщение отправлено", "Message sent");}
        }
        finally{sending=false;if(sendButton is not null)sendButton.IsEnabled=true;}
    }
    private bool BackFromChat()
    {
        if(mode!="chat")return false;if(history.TryPeek(out var previous)&&previous.Mode=="discovery-list"){activeChat=null;messages.Clear();mode="chats";Back();return true;}activeChat=null;mode="chats";messages.Clear();detailGrid!.Children.Clear();var empty=Empty(T("Выберите диалог слева.", "Choose a conversation on the left."));Grid.SetRow(empty,1);detailGrid.Children.Add(empty);RenderChatList();UpdateResponsiveLayout();return true;
    }
    private async Task NewChat()
    {
        Api.RequireLogin();var dialog=MaterialDialog(T("Новый чат", "New chat"),out var panel);var input=new TextBox { ToolTip=T("Имя пользователя", "Username"),MinHeight=48 };panel.Children.Add(input);
        var go=new Button { Content=S("search", "Поиск"),Foreground=Brush("#CEB641") };go.Click+=(_,_)=>dialog.DialogResult=true;panel.Children.Add(go);var cancel=new Button { Content=S("cancel","Отмена"),Foreground=Brush("#CEB641") };cancel.Click+=(_,_)=>dialog.DialogResult=false;panel.Children.Add(cancel);if(await dialog.ShowDialog()!=true || string.IsNullOrWhiteSpace(input.Text))return;
        var result=await Api.Cloud("searchUsers",new(){["n"]=input.Text.Trim().TrimStart('@'),["d"]=-1});var users=result.Items().Select(x=>x["u"]??x).Where(x=>x.S("objectId").Length>0 && x.S("objectId")!=Api.User.S("objectId")).ToList();
        if(users.Count==0){Notify(T("Пользователь не найден.", "User not found."));return;}
        var selected=await Choice(T("Кому написать?", "Who would you like to message?"),users.Select(u=>(u.S("objectId"),u.Name()+"  @"+u.S("username"))),"");if(selected is null)return;await StartConversation(selected);
    }
    private async Task StartConversation(string userId)
    {
        var result=await Api.StartChat(userId);var chat=result?["c"];if(chat is null || chat.S("objectId").Length==0)throw new ApiException(T("Сервер не открыл чат.", "The server did not open the chat."),0);
        var item=new ChatItem(chat.S("objectId"),result?["u"].Name()??"Чат",result?["u"]?.DeepClone(),result?["u"].S("is")??"","",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),0,result!.DeepClone());
        chatItems.RemoveAll(x=>x.Id==item.Id);chatItems.Insert(0,item);await OpenChat(item);
    }
    private async Task ShowNotifications(bool push=true,bool force=false)
    {
        Api.RequireLogin();if(Api.SessionPending){await Api.Restore();UpdateAccount();}if(force)Api.InvalidateFunctionCache("getNotifications");var result=await Api.Notifications();PushPage(S("notifications", "Уведомления"),push);mode="notifications";notificationIds.Clear();notificationsCursor=-1;
        var actions=new WrapPanel { Margin=new(12) };actions.Children.Add(Button(T("Обновить", "Refresh"),()=>ShowNotifications(false,force:true)));
        actions.Children.Add(Button(T("Отметить просмотренными", "Mark as seen"),async()=>{await Api.MarkNotificationsSeen();await RefreshUnread();Notify(T("Счётчик уведомлений сброшен.", "Notification count reset."));}));FeedPanel.Children.Add(actions);
        await AppendNotifications(result, prepareFirstPage:true);if(notificationIds.Count==0)FeedPanel.Children.Add(Empty(T("Уведомлений пока нет", "No notifications yet")));UpdateResponsiveLayout();

    }
    private async Task AppendNotifications(JsonNode? result,bool prepareFirstPage=false)
    {
        if(result is not JsonArray)throw new ApiException(T("Неожиданный ответ уведомлений.", "Unexpected notifications response."),0);
        var items=result.Items().Select(NotificationItem.From).OfType<NotificationItem>().ToList();
        var rows = new List<UIElement>();
        var initialLoads = prepareFirstPage ? new List<Task>() : null;
        foreach(var item in items)
        {
            if(!notificationIds.Add(item.Id))continue;
            var row=new Grid { Margin=new(12,14,12,14) };row.ColumnDefinitions.Add(new(){Width=new(48)});row.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=new(100)});row.Children.Add(Avatar(item.Actor,42));
            var labels=new StackPanel { Margin=new(10,0,10,0),VerticalAlignment=VerticalAlignment.Center };var name=Text(item.Actor.Name(),16);name.FontFamily=Muli;labels.Children.Add(name);labels.Children.Add(Text(item.Label,14));labels.Children.Add(Text(DateTimeOffset.FromUnixTimeMilliseconds(Math.Max(0,item.Timestamp)).ToLocalTime().ToString("dd.MM.yyyy HH:mm"),11,"#B6A680"));Grid.SetColumn(labels,1);row.Children.Add(labels);
            var file=item.PostData?["d1"].S("f")??"";if(file.Length==0)file=item.PostData?["d2"].Items().FirstOrDefault().S("f")??"";
            if (item.PostData is JsonObject postData && postData.B("l"))
                ProtectPostMedia(new Post(postData, false, 0));
            if(file.Length>0){var thumb=PageThumbnail(Api.Media(file,"thumb"),68,200,initialLoads is {Count:<6} ? initialLoads : null);thumb.Width=96;thumb.Height=68;thumb.Stretch=Stretch.UniformToFill;Grid.SetColumn(thumb,2);row.Children.Add(thumb);}
            var button=Button("",()=>OpenNotification(item));button.Content=row;button.Padding=new(0);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;rows.Add(Card(button));
        }
        if (initialLoads is not null) await WaitForPageThumbnails(initialLoads);
        foreach (var row in rows) FeedPanel.Children.Add(row);
        long previous=notificationsCursor;notificationsCursor=items.Count>0 ? items.Min(x=>x.Cursor) : -1;if(notificationsCursor==previous)notificationsCursor=-1;
        MoreButton.Visibility=notificationsCursor>0 ? Visibility.Visible : Visibility.Collapsed;MoreButton.Content=T("Ещё уведомления", "More notifications");
    }
    private async Task OpenNotification(NotificationItem item)
    {
        if(item.Type==1 && item.Actor.S("objectId").Length>0){await ShowProfile(item.Actor.S("objectId"));return;}
        string id=item.PostData.S("objectId");
        if(id.Length>0)
        {
            var result=await Api.Cloud("getSinglePost2",new(){["p"]=id,["r"]=Api.RatingMask,["d"]=-1});var post=result.Items().Select(Post.From).OfType<Post>().FirstOrDefault();
            if(post is null)throw new ApiException(T("Пост недоступен или удалён.", "The post is unavailable or deleted."),0);
            if(item.Type is 2 or 3 or 4)await OpenCommentNotification(post,item);else await ShowPostInfo(post);return;
        }
        PushPage(S("notifications", "Уведомления"));mode="notification-detail";var text=Text(item.Label,18);text.Margin=new(24);FeedPanel.Children.Add(text);
    }
    internal async Task SmokeMessaging(string path)
    {
        await ShowChats();await OpenChat(chatItems[0]);DesktopSnapshot(path+"-chat.png");
        if(chatListBorder!.ActualWidth<250 || chatDetailBorder!.ActualWidth<500)throw new Exception("Desktop chat does not split into list and conversation");
        DesktopSnapshot(path+"-chat-narrow.png",440,820);if(chatListBorder.Visibility!=Visibility.Collapsed)throw new Exception("Narrow conversation does not adapt");
        messageInput!.Text="unsent draft";await OpenChat(chatItems[1]);await OpenChat(chatItems[0]);if(messageInput!.Text!="unsent draft")throw new Exception("Chat draft was lost during navigation");
        await ShowNotifications();DesktopSnapshot(path+"-notifications.png");
        await ShowChats(false);await OpenChat(chatItems[0]);
    }
    internal async Task SmokeSend()
    {
        messageInput!.Text="Only the mock handler receives this message";await SendCurrentMessage();if(messageInput.Text.Length!=0)throw new Exception("Acknowledged draft was not cleared");
    }
    internal async Task SmokeFailedSend()
    {
        messageInput!.Text="draft kept after a timeout";try{await SendCurrentMessage();throw new Exception("Expected send timeout");}catch(ApiException){}
        if(messageInput.Text!="draft kept after a timeout")throw new Exception("Failed message draft was lost");
    }
}
