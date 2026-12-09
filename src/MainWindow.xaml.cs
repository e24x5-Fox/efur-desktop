using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow : Window
{
    internal readonly EfurApi Api;
    private string feed = "getNewPosts3", mode = "feed";
    private string? query, profileId;
    private Post? commentPost;
    private double cursor = -1;
    private bool busy, peopleMode;
    private readonly ClientPreferences preferences;
    private readonly bool startOnSettings;
    private bool filtersDirty;
    private AccountPreferences CurrentAccount => preferences.For(Api.User.S("objectId"));
    private HashSet<string> seen = [];
    private readonly CancellationTokenSource lifetime = new();
    private static readonly HttpClient images = new() { Timeout = TimeSpan.FromSeconds(25) };
    private static readonly SemaphoreSlim imageSlots = new(4);
    private readonly Stack<PageState> history = new();
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private sealed record PageState(string Title, List<UIElement> Elements, object? Composer, double Offset, Visibility More,
        double Cursor, string Feed, string Mode, string? Query, string? Profile, Post? Post, bool People, HashSet<string> Seen, Visibility Search);
    private static SolidColorBrush Brush(string hex) => Palette.Brush(hex);
    private FontFamily Muli => (FontFamily)FindResource("Muli");

    public MainWindow(bool initialize = true, bool openSettings = false) : this(initialize, openSettings, null) { }
    internal MainWindow(bool initialize, bool openSettings, EfurApi? api)
    {
        startOnSettings = openSettings;
        Api = api ?? new EfurApi(null, initialize);
        preferences = initialize ? ClientPreferences.Load() : new() { Transient = true };
        Locale.Language = preferences.Language;
        InitializeComponent(); Palette.Apply(preferences.Theme);ApplyDesktopMotion(); BuildDrawer(); BuildRatings(); UpdateAccount();
        SetupDesktopScrolling();SetupSidebarResize();SetupCommentDrafts(initialize);SyncNavigation();
        if (initialize) { RestoreWindowSize();SetupWindowGeometry(); SetupActivityPolling(); SetupFeedPrefetch();SetupWindowsShell(); }
        PageTitle.Text = S("new_", "Новое"); MoreButton.Content = T("Загрузить ещё", "Load more");
        if (initialize) Loaded += async (_, _) => await Initialize();
        statusTimer.Tick += (_, _) => { statusTimer.Stop(); StatusBar.Visibility = Visibility.Collapsed; };
        Closed += (_, _) => { if(activeDialog is not null)activeDialog.DialogResult=false;StopDesktopScroll();CancelPostMediaOpen();SaveCommentDrafts();sidebarSaveTimer.Stop(); statusTimer.Stop(); activityTimer.Stop(); feedPrefetch.Stop(); SaveWindowSize(); lifetime.Cancel(); Api.Dispose(); };
    }
    private async Task Initialize()
    {
        await AssetCaches.Shared.Ready;
        if (startOnSettings) await Run(ShowSettings);
        await Run(async () =>
        {
            try { await Api.Restore(); }
            catch (ApiException ex) when (ex.Code == 209) { Notify(ex.Message, false); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { Notify(T("Вход сохранён. Не удалось проверить соединение — нажмите «Повторить» в меню аккаунта.", "Your sign-in is saved. Connection verification failed; use Retry in the account menu."), false); }
            finally { UpdateAccount(); }
            Api.RatingMask = CurrentAccount.Rating; BuildRatings();
        });
        await Run(async () => { try { await Api.Configure(); } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ApiException) { Notify(T("Не удалось обновить справочники. Вход сохранён; можно повторить обновление.", "Could not update reference data. Your sign-in is kept; you can retry.")); UpdateAccount(); } });
        if (startOnSettings) await Run(() => RenderSettings(false)); else await Run(() => LoadFeed(true));
        await Run(RefreshUnread);
    }
    private void Notify(string text, bool temporary = true)
    {
        Status.Text = text; StatusBar.Visibility = Visibility.Visible; statusTimer.Stop(); if (temporary) statusTimer.Start();
    }
    private async Task Run(Func<Task> action)
    {
        if (busy) return;
        bool restartPrefetch = StopAutomaticFeedLoad();
        busy = true; MoreButton.IsEnabled = false; Cursor = Cursors.Wait;
        try { await action(); }
        catch (OperationCanceledException) { Notify(T("Сервер не ответил вовремя. Повторите попытку.", "The server timed out. Try again.")); }
        catch (HttpRequestException) { Notify(T("Нет соединения с eFur. Проверьте сеть и обновите ленту.", "Could not connect to eFur. Check your connection and refresh."), false); }
        catch (Exception ex) { Notify(ex is ApiException ? ex.Message : T("Не удалось выполнить действие: ", "Could not complete the action: ") + ex.Message, false); UpdateAccount(); }
        finally { busy = false; MoreButton.IsEnabled = true; Cursor = null; if (restartPrefetch) ScheduleFeedPrefetch(); }
    }
    private void UpdateAccount()
    {
        ResetMessagingIdentity();
        ApplyDesktopAppearance();
        AccountLabel.Text = Api.SignedIn ? Api.User.Name() : T("Гость", "Guest");
        AccountHint.Text = Api.SignedIn ? "@" + Api.User.S("username") : T("Публичные публикации eFur", "Public eFur posts");
        if (Api.SessionPending) { AccountLabel.Text = T("Вход сохранён", "Sign-in saved"); AccountHint.Text = T("Ожидается проверка соединения", "Waiting for connection verification"); }
        if (Api.SessionRejected) AccountHint.Text = T("Сессия отклонена сервером", "Session rejected by server");
        System.Windows.Automation.AutomationProperties.SetHelpText(AccountLabel, Api.SignedIn && !Api.SessionPending ? "Signed in" : "Guest or pending");
        RefreshAccountSwitcher();
        UpdateHeaderImage(DrawerAvatar, Api.User.S("is"), "paw.png", 240);
        UpdateHeaderImage(DrawerBackground, Api.User.S("bs"), "user-background.png", 700);
    }
    private FrameworkElement Glyph(string key,double size=24,string color="#E3DCCC")
    {
        var geometry=((Geometry)FindResource("icon_"+key)).Clone();var bounds=geometry.Bounds;
        double scale=bounds.Width>0&&bounds.Height>0?Math.Min(20/bounds.Width,20/bounds.Height):1;
        var matrix=Matrix.Identity;matrix.Translate(-bounds.X,-bounds.Y);matrix.Scale(scale,scale);matrix.Translate((24-bounds.Width*scale)/2,(24-bounds.Height*scale)/2);geometry.Transform=new MatrixTransform(matrix);
        return new Viewbox { Width=size,Height=size,Stretch=Stretch.Uniform,SnapsToDevicePixels=true,VerticalAlignment=VerticalAlignment.Center,
            Child=new Canvas { Width=24,Height=24,Children={new System.Windows.Shapes.Path { Width=24,Height=24,Data=geometry,Fill=Brush(color),Stretch=Stretch.None,SnapsToDevicePixels=true }} } };
    }
    private static TextBlock Text(string value, double size = 14, string color = "#E3DCCC") => new()
    { Text = value, FontSize = size, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap };
    private Button Button(string title, Func<Task> action, string? style = null)
    {
        var b = new Button { Content = Locale.Label(title) };
        if (style is not null) b.Style = (Style)FindResource(style);
        b.Click += async (_, _) => await Run(action); return b;
    }
    private Button IconAction(string icon, string tooltip, Func<Task> action)
    {
        var b = Button("", action, "IconButton"); b.Content = Glyph(icon); b.ToolTip = tooltip; return b;
    }
    private static Border Card(UIElement child) => new()
    { Background = Brush("#1B2025"), CornerRadius = new(15), Margin = new(0, 0, 0, 7), Child = child, ClipToBounds = true };
    private void BuildDrawer()
    {
        DrawerItems.Children.Clear();
        void Divider() => DrawerItems.Children.Add(new Border { Height = 1, Background = Brush("#334B4739"), Margin = new(0, 8, 0, 8) });
        void Item(string icon, string title, Func<Task> action, bool supported = true)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal }; content.Children.Add(Glyph(icon, 24, "#DFCEA6"));
            var label = Text(Locale.Label(title)); label.Margin = new(16, 0, 0, 0); label.MaxWidth=135;label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;label.VerticalAlignment = VerticalAlignment.Center; content.Children.Add(label);
            var b = Button("", async () => { CloseDrawer(); await action(); }, "DrawerButton"); b.Content = content; b.Tag = title;b.ToolTip=Locale.Label(title);
            if (!supported) { b.IsEnabled = false; b.ToolTip = T("Пока не перенесено в Windows-клиент", "Unavailable in the Windows client"); ToolTipService.SetShowOnDisabled(b, true); }
            DrawerItems.Children.Add(b);
        }
        Item("following", "Отслеживаемое", () => NavigateFeed("getFollowingPosts2", "Отслеживаемое"));
        Item("new", "Новое", () => NavigateFeed("getNewPosts3", "Новое"));
        Item("trending", "Тренды", () => NavigateFeed("getTrendingPosts", "Тренды"));
        Item("discover", "Поиск", ShowDiscover);
        Item("person", "Мой профиль", async () => { Api.RequireLogin(); await ShowProfile(Api.User.S("objectId")); });
        Divider();
        Item("chats", "Чаты", () => ShowChats());
        Item("notifications", "Уведомления", () => ShowNotifications());
        Item("news", "Новости", () => NavigateFeed("getNewsPosts2", "Новости"));
        Divider();
        Item("settings", "Настройки", ShowSettings);
        Item("premium", "Премиум", ShowPremium);
        Item("shield", "Модерация", () => Task.CompletedTask, false);
        Item("support", "Информация и поддержка", ShowAbout);
        UpdateDrawerSelection();
        UpdateUnreadBadges();
    }
    private async Task NavigateFeed(string function, string title)
    {
        if (function == "getFollowingPosts2") Api.RequireLogin();
        bool reselect=mode=="feed" && feed==function && query is null && profileId is null;
        if (reselect && !filtersDirty && seen.Count > 0)
        {
            ScheduleFeedPrefetch();
            return;
        }
        CacheMainFeed();history.Clear();
        if(!reselect && !filtersDirty && mainFeedPages.TryGetValue(FeedKey(function),out var saved)) { RestoreMainFeed(saved);ScheduleFeedPrefetch();return; }
        FeedPanel.Children.Clear(); seen.Clear(); Composer.Content = null;
        feed = function; mode = "feed"; query = profileId = null; peopleMode = false; SearchRow.Visibility = Visibility.Collapsed;
        PageTitle.Text = Locale.Label(title); SyncNavigation(); UpdateDrawerSelection(); await LoadFeed(true);
    }
    private async Task LoadFeed(bool reset, CancellationToken cancel = default)
    {
        MoreButton.Content = T("Загрузить ещё", "Load more");
        if (feed is "getFollowingPosts2" or "getUserGalleryFav") Api.RequireLogin();
        if(reset){StopDesktopScroll();Notify(T("Загрузка…", "Loading…"), false);}
        double next = reset ? -1 : cursor;
        var result = await Api.Feed(feed, next, query, profileId, cancel);
        if (cancel.CanBeCanceled) await Dispatcher.Yield(DispatcherPriority.Background);
        cancel.ThrowIfCancellationRequested();
        var posts = result.Items().OfType<JsonObject>().Select(Post.From).OfType<Post>().ToList();
        if (reset) { FeedPanel.Children.Clear(); seen.Clear(); cursor = -1; filtersDirty=false; feedIdentity=Api.User.S("objectId");FeedScroll.ScrollToTop(); }
        bool refreshExistingReactions = false;
        foreach (var post in posts)
        {
            var updated = new PostReaction(post.Favorite, Math.Max(0, post.Likes));
            if (postReactions.TryGetValue(post.Id, out var previous) && previous != updated) refreshExistingReactions = true;
            postReactions[post.Id]=updated;commentCounts[post.Id]=post.Comments;
            if(seen.Add(post.Id) && !CurrentAccount.HiddenPosts.Contains(post.Id))FeedPanel.Children.Add(PostCard(post));
        }
        cursor=feed=="postSearch2"?DiscoveryProtocol.PostCursor(query,reset?-1:cursor,posts):FeedCursor.Advance(feed,reset?-1:cursor,posts);
        MoreButton.Visibility = posts.Count > 0 && cursor != next ? Visibility.Visible : Visibility.Collapsed;
        if (reset)
        {
            StatusBar.Visibility = Visibility.Collapsed;
            ShowFeedContractWarning();
        }
        if (refreshExistingReactions) RefreshReactionViews();
        if (seen.Count == 0 && reset) FeedPanel.Children.Add(Empty(feed=="getFollowingPosts2"?T("У отслеживаемых авторов пока нет публикаций.","No posts from followed authors yet."):T("Публикаций пока нет","No posts yet")));
        CacheMainFeed();ScheduleFeedPrefetch();
        if(reset && feed=="getFollowingPosts2" && Api.SignedIn)
        {
            try { await Api.Cloud("resetFollowingPostCount");unreadFollowing=0;UpdateUnreadBadges(); }
            catch(Exception ex) when(ex is ApiException or HttpRequestException or OperationCanceledException) { }
        }
    }
    private static string RelativeDate(JsonNode? n)
    {
        if (!DateTimeOffset.TryParse(n.S("createdAt"), out var date)) return "";
        var span = DateTimeOffset.Now - date;
        return span.TotalMinutes < 1 ? "сейчас" : span.TotalHours < 1 ? $"{(int)span.TotalMinutes}м" : span.TotalDays < 1 ? $"{(int)span.TotalHours}ч" : span.TotalDays < 7 ? $"{(int)span.TotalDays}д" : date.ToLocalTime().ToString("dd.MM.yy");
    }
    private UIElement Empty(string message)
    { var text = Text(message, 15, "#DFCEA6"); text.TextAlignment = TextAlignment.Center; text.Margin = new(28, 70, 28, 28); return text; }
    private FrameworkElement Avatar(JsonNode? user, double size,double? cornerRadius=null)
    {
        double radius=cornerRadius??size*.3;
        var border = new Border { Width = size, Height = size, CornerRadius = new(radius), Background = Brush("#343A40"), Margin = new(2), ClipToBounds = true };
        var icon = Glyph("person", size * .78, "#B6A680"); border.Child = icon;
        var file = user.S("is");
        if (!string.IsNullOrEmpty(file)) { var image = Image(Api.Media(file, "thumb"), size, 200); image.Width = image.Height = size; image.Margin = new(0); image.Stretch = Stretch.UniformToFill; var fill=new ImageBrush { Stretch=Stretch.UniformToFill, AlignmentX=AlignmentX.Center, AlignmentY=AlignmentY.Center }; System.Windows.Data.BindingOperations.SetBinding(fill, ImageBrush.ImageSourceProperty, new System.Windows.Data.Binding("Source") { Source=image }); border.Background=fill; border.Child=null; }
        border.SizeChanged += (_, _) => border.Clip = new RectangleGeometry(new Rect(0, 0, border.ActualWidth, border.ActualHeight), radius, radius);
        return border;
    }
    private UIElement PostCard(Post post)
    {
        ProtectPostMedia(post);
        var filtered=FilteredPost(post);if(filtered is not null)return filtered;
        var stack = new StackPanel();
        var header = new Grid { Height = 54, Margin = new(8, 6, 8, 2),Tag="post-author-header" };
        header.ColumnDefinitions.Add(new() { Width = new(44) }); header.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); header.ColumnDefinitions.Add(new() { Width = new(30) });
        var avatar = Avatar(post.Author, 40); avatar.Cursor = Cursors.Hand; avatar.MouseLeftButtonUp += async (_, _) => await Run(() => ShowProfile(post.Author.S("objectId"))); header.Children.Add(avatar);
        var author = new StackPanel { Margin = new(6, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = Text(post.Author.Name(), 16); name.FontFamily = Muli; name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Cursor = Cursors.Hand; name.MouseLeftButtonUp += async (_, _) => await Run(() => ShowProfile(post.Author.S("objectId"))); author.Children.Add(name);
        var category = Text(Api.Categories(post.Data), 12, "#B6A680"); category.FontFamily = Muli; category.TextWrapping = TextWrapping.NoWrap; category.TextTrimming = TextTrimming.CharacterEllipsis; author.Children.Add(category);
        Grid.SetColumn(author, 1); header.Children.Add(author);
        var date = Text(RelativeDate(post.Data), 12, "#DFCEA6"); date.FontFamily = Muli; date.VerticalAlignment = VerticalAlignment.Center; date.Margin = new(6, 0, 2, 0); Grid.SetColumn(date, 2); header.Children.Add(date);
        var options = IconAction("dots", T("Действия с публикацией", "Post actions"), () => ShowPostMenu(post)); options.Width = 30; options.Padding = new(4); Grid.SetColumn(options, 3); header.Children.Add(options); stack.Children.Add(header);
        stack.Children.Add(PostSafetyLabels(post));
        if (!string.IsNullOrWhiteSpace(post.Title)) { var title = PostText(post,"f",18); title.LineHeight=25; title.FontWeight = FontWeights.Bold; title.TextAlignment = TextAlignment.Center; title.Margin = new(10, 2, 10, 6); stack.Children.Add(title); }
        if (post.MediaFiles.Count > 0) stack.Children.Add(PostGallery(post));
        if (!string.IsNullOrEmpty(post.Data.S("g"))) { var body = PostText(post,"g",16); body.LineHeight=24;body.Margin = new(14, 12, 14, 18); stack.Children.Add(body); }
        if(!string.IsNullOrWhiteSpace(post.Data.S("i")))stack.Children.Add(PostDescription(post));

        if (PostTagLabels(post) is TextBlock tagLabels) stack.Children.Add(tagLabels);

        var row = new Grid { Height = 48,Margin=new Thickness(4,0,4,4) }; row.ColumnDefinitions.Add(new() { Width = new(2, GridUnitType.Star) }); row.ColumnDefinitions.Add(new() { Width = new(2, GridUnitType.Star) }); row.ColumnDefinitions.Add(new() { Width = new(2, GridUnitType.Star) });
        Button? like = null;
        object LikeContent()
        { var reaction=Reaction(post);bool favorite=reaction.Favorite;long likes=reaction.Count;var p = new StackPanel { Orientation = Orientation.Horizontal }; p.Children.Add(Glyph(favorite ? "heartFilled" : "heart", 24, favorite ? "#D60000" : "#DFCEA6")); var t = Text(Math.Max(0, likes).ToString()); t.FontFamily = Muli; t.Margin = new(8, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(t); return p; }
        like = Button("", () => TogglePostFavorite(post)); like.Content = LikeContent(); like.Tag=new ReactionView(()=>like.Content=LikeContent()); like.Padding = new(15, 4, 15, 4); like.HorizontalContentAlignment = HorizontalAlignment.Left; row.Children.Add(like);
        var comments = Button("", () => ShowComments(post)); var cc = new StackPanel { Orientation = Orientation.Horizontal }; cc.Children.Add(Glyph("comment", 24, "#DFCEA6")); var ct = Text(commentCounts.GetValueOrDefault(post.Id,post.Comments).ToString());ct.Tag=new CommentCountView(post.Id); ct.Margin = new(8, 0, 0, 0); ct.VerticalAlignment = VerticalAlignment.Center; ct.FontFamily = Muli; cc.Children.Add(ct); comments.Content = cc; comments.Padding = new(8, 4, 8, 4); comments.HorizontalContentAlignment = HorizontalAlignment.Left; Grid.SetColumn(comments, 1); row.Children.Add(comments);
        var info = IconAction("info", "Информация о публикации", () => ShowPostInfo(post)); info.Height = 40; info.Width = 48; info.Padding = new(10, 8, 10, 8); info.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(info, 2); row.Children.Add(info); stack.Children.Add(row);
        if(OwnPost(post)) { var remove=IconAction("delete",T("Удалить публикацию","Delete post"),()=>ConfirmDeletePost(post));remove.Tag=new QuickDeleteView(post);remove.Visibility=preferences.QuickDeleteMode?Visibility.Visible:Visibility.Collapsed;remove.Width=44;remove.Height=44;remove.Padding=new Thickness(10);remove.HorizontalAlignment=HorizontalAlignment.Left;Grid.SetColumn(remove,2);row.Children.Add(remove); }
        var card = Card(stack);StyleFeedCard(card);card.Tag = post;card.ContextMenu=PostContextMenu(post);card.ContextMenuOpening+=(_,_)=>CancelPostMediaOpen();WirePostDoubleTap(card,post); return card;
    }
    internal Image Image(string url, double maxHeight, int width = 1000, bool manageRestrictedLifetime = true, bool deferred = false)
    {
        var image = new Image { MaxHeight = maxHeight, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new(0), ToolTip = T("Загрузка изображения…", "Loading image…") };
        if (!deferred) _ = LoadImage(image, url, width);
        if (manageRestrictedLifetime && Uri.TryCreate(url, UriKind.Absolute, out var source) &&
            (imageCacheOverride ?? AssetCaches.Shared.Images).Volatile(source))
            ReleaseRestrictedPictures(image, [image]);
        return image;
    }

    private static readonly SemaphoreSlim warmImageSlots = new(2);
    private async Task LoadImage(Image image, string url, int width, bool cacheOnly = false, CancellationToken cancel = default, bool warmRestricted = false)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https") return;
        if (!cancel.CanBeCanceled) cancel = lifetime.Token;
        var cache = imageCacheOverride ?? AssetCaches.Shared.Images;
        image.Tag = url;
        if (cache.Volatile(uri)) image.DataContext = new RestrictedImageRequest(url, width);
        var slots = cacheOnly ? warmImageSlots : imageSlots;
        bool entered = false;
        try
        {
            if (!cache.TryGetMemory(uri, width, out var bitmap))
            {
                await slots.WaitAsync(cancel);
                entered = true;
                bitmap = cacheOnly ? await cache.GetCached(uri, width, cancel) : await cache.Get(uri, width, cancel);
                if (bitmap is null && warmRestricted)
                    bitmap = await cache.GetPreviewInMemory(uri, width, cancel);
            }
            if (bitmap is null || cancel.IsCancellationRequested || !Equals(image.Tag, url)) return;
            image.Source = bitmap;
            image.MinHeight = 0;
            image.ToolTip = null;
            if (RasterMedia.MayAnimate(url)) AnimatedRaster.Attach(image, cache, uri, width, lifetime.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch
        {
            if (!cacheOnly && Equals(image.Tag, url))
            {
                image.ToolTip = T("Изображение не загрузилось. Попробуйте обновить.", "Could not load the image. Try refreshing.");
                if (image.MinHeight < 40) image.MinHeight = 40;
            }
        }
        finally { if (entered) slots.Release(); }
    }

    private void PushPage(string title, bool push = true)
    {
        StopDesktopScroll();
        CancelPostMediaOpen();
        CacheMainFeed();if (push) history.Push(new(PageTitle.Text, FeedPanel.Children.Cast<UIElement>().ToList(), Composer.Content, FeedScroll.VerticalOffset, MoreButton.Visibility, cursor, feed, mode, query, profileId, commentPost, peopleMode, new(seen), SearchRow.Visibility));
        FeedPanel.Children.Clear(); Composer.Content = null; MoreButton.Visibility = Visibility.Collapsed; SearchRow.Visibility = Visibility.Collapsed; PageTitle.Text = title; CloseDrawer(); FeedScroll.ScrollToTop(); SyncNavigation();
    }
    private void Back()
    {
        StopDesktopScroll();
        CancelPostMediaOpen();
        if(activeDialog is not null) { if(activeDialog.RequestDismiss is not null)activeDialog.RequestDismiss();else if(activeDialog.CanDismiss)activeDialog.DialogResult=false; return; }
        if (!desktopLayout && drawerOpen) { CloseDrawer(); return; }
        if (busy) return;
        if (BackFromChat()) return;
        if (!history.TryPop(out var state)) return;
        FeedPanel.Children.Clear(); Composer.Content = null;
        foreach (var element in state.Elements) FeedPanel.Children.Add(element);
        Composer.Content = state.Composer; PageTitle.Text = Locale.Label(state.Title); MoreButton.Visibility = state.More; cursor = state.Cursor; feed = state.Feed; mode = state.Mode; query = state.Query; profileId = state.Profile; commentPost = state.Post; peopleMode = state.People; seen = state.Seen; SearchRow.Visibility = state.Search;
        SyncNavigation(); UpdateDrawerSelection(); Dispatcher.BeginInvoke(() => FeedScroll.ScrollToVerticalOffset(state.Offset), DispatcherPriority.Loaded);
        MoreButton.Content = mode == "notifications" ? T("Ещё уведомления", "More notifications") : T("Загрузить ещё", "Load more");
        foreach (var element in FeedPanel.Children.OfType<FrameworkElement>().ToList()) if (element.Tag is Post post)
        {
            if(post.LocallyDeleted || CurrentAccount.HiddenPosts.Contains(post.Id))element.Visibility=Visibility.Collapsed;
            else if(filtersDirty) { post.Revealed=false;int index=FeedPanel.Children.IndexOf(element);FeedPanel.Children.RemoveAt(index);FeedPanel.Children.Insert(index,PostCard(post)); }
            else element.Visibility=Visibility.Visible;
        }
        if (mode == "feed" && (filtersDirty || seen.Count == 0)) { _ = Run(() => LoadFeed(true)); }
    }
    private void SyncNavigation() { NavigationIcon.Data = (Geometry)FindResource(history.Count > 0 ? "icon_back" : "icon_menu"); NavigationButton.ToolTip = history.Count > 0
            ? S("searchview_navigation_content_description", "Back")
            : S("nav_app_bar_open_drawer_description", "Open navigation drawer");
        AddButton.ToolTip = mode is "chats" or "chat" ? T("Новый чат", "New chat") : S("upload_chooser_title", "Create a post");
        OverflowButton.ToolTip = S("abc_action_menu_overflow_description", "More options");
        SearchBox.ToolTip = SearchSubmit.Content = S("search", "Search");
        AccountButton.ToolTip = T("Аккаунты", "Accounts");
        System.Windows.Automation.AutomationProperties.SetName(AccountButton, T("Аккаунты", "Accounts"));
        System.Windows.Automation.AutomationProperties.SetName(DrawerResize, T("Изменить ширину боковой панели", "Resize sidebar")); AddButton.Visibility = history.Count > 0 && mode is not ("chats" or "chat") ? Visibility.Collapsed : Visibility.Visible; Dispatcher.BeginInvoke(UpdateResponsiveLayout, DispatcherPriority.Loaded); }
    private Task ShowComments(Post post,bool push=true)=>OpenComments(post,push);
    private Task ShowPostInfo(Post post)
    {
        PushPage(S("post_info_title", "Post info")); mode = "info"; FeedPanel.Children.Add(PostCard(post));
        var info = new StackPanel { Margin = new(16) }; info.Children.Add(Text("Автор", 11, "#DFCEA6")); info.Children.Add(Text(post.Author.Name(), 18));
        if (DateTimeOffset.TryParse(post.Data.S("createdAt"), out var date)) info.Children.Add(Text(date.ToLocalTime().ToString("dd MMMM yyyy, HH:mm"), 13));
        info.Children.Add(Text("ID: " + post.Id, 11, "#B6A680"));
        if (post.Data["t"].Items().Any()) { var tags = Text(string.Join("  ", post.Data["t"].Items().Select(x => "#" + x)), 13, "#CEB641"); tags.Margin = new(0, 16, 0, 0); info.Children.Add(tags); } FeedPanel.Children.Add(info); return Task.CompletedTask;
    }
    private Task ShowDiscover(){CacheMainFeed();history.Clear();return RenderDiscovery(false);}
    private async Task People(string? search = null, bool push = true)
    {
        var result = await Api.Cloud(string.IsNullOrWhiteSpace(search) ? "getUsers" : "searchUsers", string.IsNullOrWhiteSpace(search) ? new() { ["d"] = -1, ["o"] = 0 } : new() { ["d"] = -1, ["n"] = search });
        PushPage("Пользователи", push); mode = "people"; peopleMode = true; SearchRow.Visibility = Visibility.Visible;
        foreach (var item in result.Items())
        {
            var user = item["u"] ?? item; var row = new DockPanel { Margin = new(12, 6, 12, 6) }; var avatar = Avatar(user, 48); avatar.Margin = new(0, 0, 14, 0); row.Children.Add(avatar);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; var name = Text(user.Name(), 16); name.FontFamily = Muli; labels.Children.Add(name); labels.Children.Add(Text("@" + user.S("username"), 11, "#B6A680")); row.Children.Add(labels);
            var button = Button("", () => ShowProfile(user.S("objectId"))); button.Content = row; button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Padding = new(0); FeedPanel.Children.Add(button);
        }
        if (FeedPanel.Children.Count == 0) FeedPanel.Children.Add(Empty(T("Пользователи не найдены", "No users found"))); StatusBar.Visibility = Visibility.Collapsed;
    }
    private Task ShowSettings()
    {
        return RenderSettings();
    }
    private void CloseDrawer() { if (!desktopLayout || sidebarHidden) AnimateDrawer(false); }
    private void NavigationClick(object sender, RoutedEventArgs e) { if (history.Count > 0 || mode=="chat") Back(); else if(desktopLayout){sidebarHidden=!sidebarHidden;UpdateResponsiveLayout();}else AnimateDrawer(!drawerOpen); }
    private void ScrimClick(object sender, MouseButtonEventArgs e) => CloseDrawer();
    private void WindowKeyDown(object sender, KeyEventArgs e) { if(HandleDialogKey(e))return; if(activeDialog is null && (e.Key==Key.F5 || e.Key==Key.R && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))){e.Handled=true;_=Run(Refresh);return;} if(e.Key==Key.F11){ToggleFullscreen();e.Handled=true;return;} if(e.Key==Key.Escape && fullscreen){ToggleFullscreen();e.Handled=true;return;} if (e.Key == Key.Escape || (e.Key == Key.Left && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))) { Back(); e.Handled = true; } }
    private async void AddClick(object sender, RoutedEventArgs e) { if(mode is "chats" or "chat") await Run(NewChat);else await Run(ShowCreatePost); }
    private void OverflowClick(object sender, RoutedEventArgs e)
    {
        BuildOverflowMenu().IsOpen = true;
    }

    private ContextMenu BuildOverflowMenu()
    {
        var menu = new ContextMenu { PlacementTarget = OverflowButton };
        void Item(string title, Func<Task> action) { var item = new MenuItem { Header = title }; item.Click += async (_, _) => await Run(action); menu.Items.Add(item); }
        Item(S("upload_chooser_title", "Create a post"), ShowCreatePost);
        Item(S("refresh", "Refresh"), Refresh); Item(S("search", "Search"), () => { SearchRow.Visibility = SearchRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; if (SearchRow.Visibility == Visibility.Visible) SearchBox.Focus(); return Task.CompletedTask; });
        Item(S("desktop_fullscreen", "Fullscreen") + " · F11", () => { ToggleFullscreen(); return Task.CompletedTask; });
        if (Api.HasSavedSession || Api.SessionPending) Item(S("desktop_retry_sign_in", "Retry sign-in verification"), RetrySession);
        Item(Locale.Get("settings", "Настройки"), ShowSettings); Item(Api.SignedIn ? S("action_log_out", "Log out") : S("action_log_in", "Log in"), AccountAction); Item(S("about", "About"), ShowAbout); return menu;
    }
    private async Task Refresh()
    {
        if(mode=="feed") { if(DateTime.UtcNow<nextFeedRefresh)return;nextFeedRefresh=DateTime.UtcNow.AddSeconds(3); }
        Api.InvalidateReadCache();if (Api.SessionPending) await RetrySession();
        if(mode is "chats" or "chat") { if(activeChat is not null)await LoadMessages();else await ShowChats(false);return; }
        if(mode=="notifications"){await ShowNotifications(false);return;}
        if(mode=="discovery-list"){await RefreshDiscoveryList();return;}
        if(mode=="discover"){await RenderDiscovery(false);return;}
        if (mode == "profile" && profileId is not null) await ShowProfile(profileId, false);
        else if (mode is "comments" or "comment-replies" && CurrentCommentView() is {} comments) await LoadCommentPage(comments,true);
        else if (mode == "people") await People(SearchBox.Text.Trim(), false);
        else if (mode == "content-settings") await ShowContentSettings(false);
        else if (mode == "windows-settings") await ShowWindowsSettings(false);
        else if (mode == "about") await ShowAbout(false);
        else if (mode == "premium") await ShowPremium(false);
        else if (mode == "feed") await LoadFeed(true);
    }
    private async void MoreClick(object sender, RoutedEventArgs e) => await Run(async()=>{if(mode=="notifications"){await AppendNotifications(await Api.Notifications(notificationsCursor));return;}if(CurrentCommentView() is {} comments){await LoadCommentPage(comments);return;}await LoadFeed(false);});
    private void FeedScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, FeedScroll)) return;
        if (e.VerticalChange != 0) PauseOffscreenVideos();
        ScheduleGalleryWarm();
        ScheduleFeedPrefetch();
    }
    private async void SearchClick(object sender, RoutedEventArgs e) => await Run(Search);
    private async void SearchKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; await Run(Search); } }
    private async Task Search()
    {
        if (peopleMode) { await People(SearchBox.Text.Trim(), mode != "people"); return; }
        if (!Api.SignedIn && !string.IsNullOrWhiteSpace(SearchBox.Text)) { Notify(T("Для поиска постов войдите в аккаунт.", "Sign in to search posts.")); return; }
        query = SearchBox.Text.Trim(); profileId = null; mode = "feed";
        if (query.Length == 0) { feed = "getNewPosts3"; query = null; PageTitle.Text = S("new_", "New"); }
        else { feed = "searchPosts"; PageTitle.Text = S("search", "Search"); }
        await LoadFeed(true);
    }
    private async void AccountClick(object sender, RoutedEventArgs e) => await Run(AccountAction);
    private async Task AccountAction()
    {
        CloseDrawer();
        if (Api.SessionPending) { await RetrySession(); return; }
        if (Api.SignedIn) { if(await Choice(T("Выйти из аккаунта?", "Log out?"), new[]{("logout",T("Выйти", "Log out"))},"")!="logout")return; await Api.Logout(); UpdateAccount(); Api.RatingMask = CurrentAccount.Rating; BuildRatings(); await NavigateFeed("getNewPosts3", "Новое"); return; }
        await ShowLogin();
    }
    private async Task RetrySession()
    {
        try { await Api.Restore(); } finally { UpdateAccount(); }
        Api.RatingMask=CurrentAccount.Rating; BuildRatings(); Notify(Api.SignedIn&&!Api.SessionPending ? T("Вход восстановлен", "Sign-in restored") : T("Сохранённой сессии нет. Войдите через меню аккаунта.", "No saved session. Sign in through the account menu."));
    }
    internal async Task SmokeLoad()
    {
        await Api.Configure(); await LoadFeed(true);
        if (seen.Count == 0) throw new Exception("WPF live feed did not load"); await Task.Delay(3500);
    }
    internal async Task SmokeScreens(string path)
    {
        Snapshot(path + "-feed.png"); AnimateDrawer(true); Snapshot(path + "-drawer.png"); CloseDrawer();
        FeedScroll.ScrollToVerticalOffset(120); MobileRoot.UpdateLayout(); double originalOffset = FeedScroll.VerticalOffset;
        if (originalOffset < 100) throw new Exception("Mobile feed does not scroll");
        var result = await Api.Feed("getNewPosts3"); var post = result.Items().OfType<JsonObject>().Select(Post.From).OfType<Post>().First();
        await ShowProfile(post.Author.S("objectId")); await Task.Delay(1500); Snapshot(path + "-profile.png"); Back();
        await Dispatcher.Yield(DispatcherPriority.Loaded); MobileRoot.UpdateLayout();
        if (PageTitle.Text != "Новое" || seen.Count == 0) throw new Exception("Back navigation lost feed state");
        if (Math.Abs(FeedScroll.VerticalOffset - originalOffset) > 1) throw new Exception("Back navigation lost scroll position");
        await ShowComments(post); await Task.Delay(1200); Snapshot(path + "-comments.png"); Back();
        var login = new LoginPanel(Api); login.Snapshot(path + "-login.png");
    }
    private void Snapshot(string path)
    {
        MobileRoot.Width = 440; MobileRoot.Height = 820; MobileRoot.Measure(new Size(440, 820)); MobileRoot.Arrange(new Rect(0, 0, 440, 820)); MobileRoot.UpdateLayout();
        var bitmap = new RenderTargetBitmap(440, 820, 96, 96, PixelFormats.Pbgra32); bitmap.Render(MobileRoot);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(path); encoder.Save(file);
    }
}

internal sealed class LoginPanel : InlineDialog
{
    private static string T(string ru, string en) => Locale.Language == "ru" ? ru : en;
    private readonly TextBox emailInput;
    private readonly PasswordBox passwordInput;
    public LoginPanel(EfurApi api)
    {
        FullScreen = true;
        var root = new Grid(); var tileSource = new BitmapImage(new Uri("pack://application:,,,/Assets/login-background.jpg")); var tile = new ImageBrush(tileSource) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, tileSource.PixelWidth, tileSource.PixelHeight), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }; root.Background = tile;
        root.RowDefinitions.Add(new RowDefinition { Height=new GridLength(56) }); root.RowDefinitions.Add(new RowDefinition());
        var top=new DockPanel { Background=(Brush)FindResource("Surface") };
        var back=new Button { Content="‹  " + Locale.Get("searchview_navigation_content_description", "Back"), MinWidth=96 }; back.Click+=(_,_)=> { if(CanDismiss)DialogResult=false; }; DockPanel.SetDock(back,Dock.Left); top.Children.Add(back);
        top.Children.Add(new TextBlock { Text=Locale.Get("login"),FontSize=20,VerticalAlignment=VerticalAlignment.Center }); root.Children.Add(top);
        var p = new StackPanel { Margin = new(16), HorizontalAlignment = HorizontalAlignment.Center, Width = 320 };
        p.Children.Add(new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/paw.png")), Width = 36, Height = 36, Margin = new(0, 24, 0, 2) });
        p.Children.Add(new TextBlock { Text = Locale.Get("login_title"), FontSize = 18, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center });
        p.Children.Add(new TextBlock { Text = Locale.Get("login_subtitle"), TextAlignment = TextAlignment.Center, Margin = new(0, 4, 0, 20) });
        p.Children.Add(new TextBlock { Text = Locale.Get("login_email_text"), FontSize = 12 }); var email = emailInput = new TextBox { MaxLength = 80, MinHeight = 52 }; p.Children.Add(email);
        p.Children.Add(new TextBlock { Text = Locale.Get("login_password_text"), FontSize = 12 }); var password = passwordInput = new PasswordBox { MaxLength = 64, MinHeight = 52 }; p.Children.Add(password);
        var remember = new CheckBox { Content = T("Запомнить вход", "Remember sign-in"), Foreground = Foreground, Margin = new(0, 0, 0, 14) }; p.Children.Add(remember);
        var login = new Button { Content = Locale.Get("action_log_in"), Style = (Style)FindResource("Primary"), Width = 220, IsDefault = true }; p.Children.Add(login);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon, TextAlignment = TextAlignment.Center, Margin = new(0, 12, 0, 0) }; p.Children.Add(status);
        p.Children.Add(new TextBlock { Text = Locale.Get("login_new_user"), TextAlignment = TextAlignment.Center, Margin = new(0, 16, 0, 10) });
        var register = new Button { Content = Locale.Get("register"), Background = new SolidColorBrush(Color.FromRgb(0x53, 0x46, 0)), Width = 220 }; register.Click += (_, _) => status.Text = T("Регистрация пока доступна в оригинальном приложении eFur.", "Registration is available in the original eFur app."); p.Children.Add(register);
        var reset = new Button { Content = Locale.Get("login_reset"), Style = (Style)FindResource("Outlined"), Width = 220, Margin = new(0, 10, 0, 20) }; reset.Click += (_, _) => status.Text = T("Сброс пароля пока доступен в оригинальном приложении eFur.", "Password reset is available in the original eFur app."); p.Children.Add(reset);
        p.Children.Add(new TextBlock { Text = T("Неофициальный Windows-клиент. Пароль не сохраняется. Сохранённый вход защищён вашей учётной записью Windows.", "Unofficial Windows client. Your password is never stored. Windows protects saved sign-in."), FontSize = 11, Opacity = .7, TextAlignment = TextAlignment.Center });
        login.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(email.Text) || password.SecurePassword.Length == 0) { status.Text = T("Введите email и пароль.", "Enter your email and password."); return; }
            CanDismiss=false; login.IsEnabled = email.IsEnabled = password.IsEnabled = back.IsEnabled = remember.IsEnabled = false; status.Text = T("Входим…", "Signing in…");
            try { await api.Login(email.Text, password.Password, remember.IsChecked == true); password.Clear(); DialogResult = true; }
            catch (HttpRequestException) { status.Text = T("Не удалось связаться с eFur. Проверьте подключение.", "Could not reach eFur. Check your connection."); }
            catch (OperationCanceledException) { status.Text = T("Сервер не ответил вовремя. Попробуйте снова.", "The server timed out. Try again."); }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { CanDismiss=true; login.IsEnabled = email.IsEnabled = password.IsEnabled = back.IsEnabled = remember.IsEnabled = true; }
        };
        var scroll=new ScrollViewer { Style = (Style)FindResource("MobileScroll"), Content = p }; Grid.SetRow(scroll,1); root.Children.Add(scroll); Content = root; Loaded += (_, _) => email.Focus(); Closed += (_,_)=>password.Clear();
    }
    internal void Snapshot(string path)
    {
        var root = (FrameworkElement)Content; root.Width = 440; root.Height = 720; root.Measure(new Size(440, 720)); root.Arrange(new Rect(0, 0, 440, 720)); root.UpdateLayout();
        if (emailInput.ActualHeight < 50 || passwordInput.ActualHeight < 50) throw new Exception("Login fields collapsed");
        var bitmap = new RenderTargetBitmap(440, 720, 96, 96, PixelFormats.Pbgra32); bitmap.Render(root); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(path); encoder.Save(file);
    }
}
