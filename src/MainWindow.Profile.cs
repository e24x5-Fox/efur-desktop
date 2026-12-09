using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

public partial class MainWindow
{
    private bool profileAdult;
    private async Task ShowProfile(string userId,bool push=true)
    {
        if(string.IsNullOrWhiteSpace(userId))return;
        var result=await Api.Cloud("getUserProfile3",new(){["u"]=userId,["r"]=Api.RatingMask});
        if(result?["u"] is not JsonNode user)throw new ApiException(T("Профиль недоступен.","Profile unavailable."),0);
        var draft = new StackPanel();
        var initialLoads = new List<Task>();
        RenderProfile(result, user, profileAdult, draft, initialLoads);
        await WaitForPageThumbnails(initialLoads);

        PushPage(user.Name(),push);mode="profile";profileId=userId;UpdateDrawerSelection();
        var page = draft.Children[0];
        draft.Children.RemoveAt(0);
        FeedPanel.Children.Add(page);
        StatusBar.Visibility=Visibility.Collapsed;
    }
    private static Border ProfileBlock(UIElement content)
    {
        var block = new Border
        {
            Child = content, CornerRadius = new CornerRadius(20),
            Margin = new Thickness(12, 0, 12, 18), Padding = new Thickness(0, 4, 0, 4), ClipToBounds = true
        };
        block.SetResourceReference(Border.BackgroundProperty, "Panel");
        return block;
    }
    private void RenderProfile(JsonNode result,JsonNode user,bool adult,Panel? destination=null,List<Task>? initialLoads=null)
    {
        bool own=Api.SignedIn&&user.S("objectId")==Api.User.S("objectId");string uid=user.S("objectId");
        bool desktopAuthor = uid == DesktopCreatorId;
        var page=new StackPanel { MaxWidth=860,HorizontalAlignment=HorizontalAlignment.Stretch };
        System.Windows.Automation.AutomationProperties.SetAutomationId(page,"ProfilePage");(destination ?? FeedPanel).Children.Add(page);
        if (desktopAuthor) page.Children.Add(DesktopAuthorHeader(user, adult, own && LocalPremium));
        else
        {
            var hero = new Grid { Height = 340, Margin = new(0, 0, 0, 10) };
            hero.Children.Add(ProfileCover(user, adult));
            hero.SizeChanged += (_, _) => hero.Height = Math.Clamp(hero.ActualWidth * .56, 210, 380);
            hero.Children.Add(new System.Windows.Shapes.Path
            {
                Fill = Brush("#171B20"), Data = Geometry.Parse("M0,0 C150,55 300,-25 500,4 L500,60 L0,60 Z"),
                Stretch = Stretch.Fill, Height = 45, VerticalAlignment = VerticalAlignment.Bottom
            });
            var portrait = Avatar(ProfileUser(user, adult), 132, 20);
            portrait.HorizontalAlignment = HorizontalAlignment.Center;
            portrait.VerticalAlignment = VerticalAlignment.Bottom;
            portrait.Margin = new(0, 0, 0, -16);
            hero.Children.Add(portrait);
            page.Children.Add(hero);
        }
        var actions=new DockPanel { Margin=new(10,4,10,4),LastChildFill=false };
        if (own)
        {
            var create = IconAction("add", T("Создать пост", "Create post"), ShowCreatePost);
            System.Windows.Automation.AutomationProperties.SetAutomationId(create, "ProfileCreatePost");
            create.Foreground = Brush("#CEB641");
            DockPanel.SetDock(create, Dock.Right);
            actions.Children.Add(create);
            var edit=Button(T("Редактировать профиль","Edit profile"),()=>EditProfile());edit.Foreground=Brush("#CEB641");edit.Padding=new(14,10,14,10);DockPanel.SetDock(edit,Dock.Right);actions.Children.Add(edit);
            var menu=IconAction("dots",T("Меню профиля","Profile menu"),ShowProfileMenu);DockPanel.SetDock(menu,Dock.Right);actions.Children.Add(menu);
        }
        if(!string.IsNullOrWhiteSpace(user.S("dnad"))||!string.IsNullOrWhiteSpace(result["a"].S("iad")))
        {
            var variant=Button(adult?T("Обычный профиль","Regular profile"):T("Профиль для взрослых","Adult profile"),()=>{profileAdult=!adult;FeedPanel.Children.Clear();RenderProfile(result,user,profileAdult);return Task.CompletedTask;});variant.Padding=new(10);actions.Children.Add(variant);
        }
        if (actions.Children.Count > 0) page.Children.Add(ProfileBlock(actions));
        var identity = new StackPanel { Margin = new Thickness(12, 8, 12, 8) };
        if (!desktopAuthor)
        {
            var name = InformationText(adult ? user.S("dnad", user.Name()) : user.Name(), 28);
            name.FontWeight = FontWeights.Bold;
            name.TextAlignment = TextAlignment.Center;
            name.Margin = new(12, 8, 12, 4);
            identity.Children.Add(name);
            var handle = InformationText("@" + user.S("username"), 17);
            handle.TextAlignment = TextAlignment.Center;
            identity.Children.Add(handle);
        }
        if(DateTimeOffset.TryParse(user.S("createdAt"),out var joined))
        {var since=InformationText(T($"Аккаунт существует {Math.Max(0,(int)(DateTimeOffset.Now-joined).TotalDays)} дней",$"Member for {Math.Max(0,(int)(DateTimeOffset.Now-joined).TotalDays)} days"),13);since.TextAlignment=TextAlignment.Center;since.Margin=new(0,8,0,2);identity.Children.Add(since);}
        if (identity.Children.Count > 0) page.Children.Add(ProfileBlock(identity));
        var stats=result["s"];var counters=new UniformGrid { Columns=3,Margin=new(8,18,8,14) };
        foreach(var item in new[]{("a",T("подписки","following")),("b",T("подписчиков","followers")),("g",T("постов","posts"))})
        {
            var col=new StackPanel();var value=Text(stats is null?"—":stats.L(item.Item1).ToString(),26);value.FontWeight=FontWeights.Bold;value.TextAlignment=TextAlignment.Center;col.Children.Add(value);var label=Text(item.Item2,14,"#DFCEA6");label.TextAlignment=TextAlignment.Center;col.Children.Add(label);
            var button=Button("",()=>item.Item1=="g"?ProfileGallery(uid,user.Name(),false):ShowProfilePeople(uid,item.Item1=="a"));button.Content=col;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Padding=new(4,10,4,10);counters.Children.Add(button);
        }
        page.Children.Add(ProfileBlock(counters));
        if(!own)
        {
            var row=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Center,Margin=new(8,0,8,14) };bool following=result.B("f");Button? follow=null;
            follow=Button(following?T("Отслеживается","Following"):T("Отслеживать","Follow"),async()=>{Api.RequireLogin();await Api.Cloud("followUser",new(){["u"]=uid,["a"]=!following});following=!following;follow!.Content=following?T("Отслеживается","Following"):T("Отслеживать","Follow");},"Outlined");row.Children.Add(follow);row.Children.Add(Button(T("Написать сообщение","Send a message"),()=>StartConversation(uid),"Outlined"));page.Children.Add(ProfileBlock(row));
        }
        string about=adult?result["a"].S("iad"):result["a"].S("i");
        if(!string.IsNullOrWhiteSpace(about)){var text=InformationText(about,17);text.LineHeight=26;text.TextAlignment=TextAlignment.Center;text.Margin=new(22,12,22,12);page.Children.Add(ProfileBlock(text));}
        ProfileGalleryPreview(page,result["p"],uid,user.Name(),false,stats,initialLoads);
        ProfileGalleryPreview(page,result["q"],uid,user.Name(),true,stats,initialLoads);
        var fursonas=result["g"].Items().ToList();
        if(fursonas.Count>0)
        {
            var panel=new StackPanel { Margin=new(14) };panel.Children.Add(Text(T("Фурсоны","Fursonas"),20));
            foreach(var f in fursonas){var row=new DockPanel { Margin=new(0,10,0,10) };if(!string.IsNullOrWhiteSpace(f.S("t"))){var image=Image(Api.Media(f.S("t"),"thumb"),88);image.Width=88;image.Margin=new(0,0,12,0);row.Children.Add(image);}var labels=new StackPanel();labels.Children.Add(Text(f.S("n",T("Фурсона","Fursona")),18));labels.Children.Add(Text(f.S("s"),14,"#DFCEA6"));if(!string.IsNullOrWhiteSpace(f.S("d")))labels.Children.Add(Text(f.S("d"),14));row.Children.Add(labels);panel.Children.Add(row);}page.Children.Add(ProfileBlock(panel));
        }
        var comments=result["c"];
        if(comments is JsonArray || comments is JsonValue)
        {
            var panel=new StackPanel();
            foreach(var c in comments.Items().Take(3)){var text=Text(c.B("x")?T("Комментарий удалён","Comment deleted"):c.S("t"),16);text.Margin=new(14,10,14,4);panel.Children.Add(text);var meta=Text("♡ "+c.L("s")+"    "+RelativeDate(c),12,"#DFCEA6");meta.Margin=new(14,0,14,12);panel.Children.Add(meta);}
            if(comments is JsonArray)panel.Children.Add(Button(T($"Показать все {stats.L("e")} комментариев",$"Show all {stats.L("e")} comments"),()=>ShowProfileComments(uid)));
            else panel.Children.Add(Text(T("Комментарии скрыты владельцем","Comments are private"),14));page.Children.Add(ProfileBlock(panel));
        }
        ProfilePeoplePreview(page,result["ia"],uid,true,stats.L("a"));ProfilePeoplePreview(page,result["ib"],uid,false,stats.L("b"));
        if(stats is not null)
        {
            var panel=new StackPanel { Margin=new(14) };var heading=Text(T("Статистика","Statistics"),19);heading.FontWeight=FontWeights.Bold;panel.Children.Add(heading);
            foreach(var pair in new[]{("c",T("понравившихся постов","liked posts")),("d",T("полученных лайков","likes received")),("j",T("отправленных сообщений","messages sent")),("e",T("написанных комментариев","comments written")),("f",T("полученных комментариев","comments received")),("i",T("купленных уровней аккаунта","account levels purchased")),("h",T("месяцев премиума","premium months"))}){var line=Text(stats.L(pair.Item1)+" "+pair.Item2,15,"#DFCEA6");line.Margin=new(0,4,0,0);panel.Children.Add(line);}
            panel.Children.Add(Text(T($"Хранится {stats.L("k")/1_000_000d:0.##} МБ",$"Stored: {stats.L("k")/1_000_000d:0.##} MB"),15,"#DFCEA6"));page.Children.Add(ProfileBlock(panel));
        }
    }
    private FrameworkElement DesktopAuthorHeader(JsonNode user, bool adult, bool localPremium)
    {
        var banner = new Grid { Height = 340, Background = Brush("#352237") };
        banner.SizeChanged += (_, e) =>
        {
            Rect bounds = new(0, 0, e.NewSize.Width, e.NewSize.Height);
            banner.Clip = new RectangleGeometry(bounds, 22, 22);
            banner.Height = Math.Clamp(e.NewSize.Width * .52, 254, 394);
        };
        banner.Children.Add(ProfileCover(user, adult));
        var shade = new LinearGradientBrush
        {
            StartPoint = new Point(.72, .04),
            EndPoint = new Point(.26, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 39, 15, 37), .14),
                new GradientStop(Color.FromArgb(82, 45, 16, 43), .48),
                new GradientStop(Color.FromArgb(228, 30, 17, 36), .88),
                new GradientStop(Color.FromRgb(34, 20, 42), 1)
            }
        };
        banner.Children.Add(new Border { Background = shade, IsHitTestVisible = false });

        var accent = new LinearGradientBrush(Color.FromRgb(255, 213, 169), Color.FromRgb(220, 115, 172), 25);
        var avatar = Avatar(ProfileUser(user, adult), 88, 17);
        var portrait = new Border
        {
            Child = avatar, BorderBrush = accent, BorderThickness = new(2), Padding = new(2),
            CornerRadius = new(23), Background = Brush("#312035"), VerticalAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(portrait, "DesktopAuthorPortrait");

        var identity = new Grid { Margin = new(22, 0, 22, 22), VerticalAlignment = VerticalAlignment.Bottom };
        identity.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        identity.ColumnDefinitions.Add(new ColumnDefinition());
        identity.Children.Add(portrait);
        var labels = new StackPanel { Margin = new(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(labels, 1);
        identity.Children.Add(labels);

        var name = Text(adult ? user.S("dnad", user.Name()) : user.Name(), 33, "#FFF5F3");
        name.FontWeight = FontWeights.Bold;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.TextWrapping = TextWrapping.NoWrap;
        labels.Children.Add(name);
        labels.Children.Add(Text("@" + user.S("username"), 15, "#F5CBDF"));

        var credit = new Border
        {
            Background = Brush("#56304A"), BorderBrush = accent, BorderThickness = new(1),
            CornerRadius = new(10), Padding = new(9, 4, 9, 4), Margin = new(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = Text(T("Автор Windows-клиента", "Windows client creator"), 12, "#FFDFC7")
        };
        labels.Children.Add(credit);
        if (localPremium)
        {
            var local = Text(T("Premium · локально", "Premium · local"), 12, "#FFD69A");
            local.Margin = new(0, 5, 0, 0);
            labels.Children.Add(local);
        }
        banner.Children.Add(identity);
        System.Windows.Automation.AutomationProperties.SetAutomationId(banner, "DesktopAuthorBanner");

        var border = new Border { Child = banner, CornerRadius = new(23), BorderThickness = new(1),
            BorderBrush = accent, Margin = new(12, 10, 12, 4), Background = Brush("#312035") };
        return border;
    }

    private Image ProfileCover(JsonNode user,bool adult)
    {
        string file=adult?user.S("be",user.S("bs")):user.S("bs");var image=string.IsNullOrEmpty(file)?new Image{Source=new BitmapImage(new Uri("pack://application:,,,/Assets/user-background.png"))}:Image(Api.Media(file),480);
        image.Stretch=Stretch.UniformToFill;return image;
    }
    private static JsonNode ProfileUser(JsonNode user,bool adult)
    {var copy=user.DeepClone();if(adult){copy["is"]=user.S("ie",user.S("is"));copy["dn"]=user.S("dnad",user.Name());}return copy;}
    private Task ProfileGallery(string uid,string name,bool favorites)
    {if(favorites)Api.RequireLogin();PushPage((favorites?T("Избранное","Favorites"):T("Посты","Posts"))+" · "+name);mode="feed";feed=favorites?"getUserGalleryFav":"getUserGallery2";profileId=uid;query=null;peopleMode=false;seen.Clear();UpdateDrawerSelection();return LoadFeed(true);}
    private void ProfileGalleryPreview(Panel page,JsonNode? data,string uid,string name,bool favorites,JsonNode? stats,List<Task>? initialLoads)
    {
        var panel=new StackPanel();var tiles=new UniformGrid { Columns=4,Margin=new(8) };
        foreach(var item in data.Items().Take(4))
        {
            var post=Post.From(item);if(post is null)continue;ProtectPostMedia(post);if(CurrentAccount.HiddenPosts.Contains(post.Id))continue;
            // Reuse the feed's content filters before exposing thumbnails.
            if(!CurrentAccount.Allows(post) || CurrentAccount.RequiresWarning(post))continue;
            var button=Button("",()=>ShowPostInfo(post));button.Padding=new(0);button.Margin=new(3);button.Height=136;
            var grid=new Grid();string file=post.ImageFile;if(!string.IsNullOrWhiteSpace(file)){var image=PageThumbnail(Api.Media(file,"thumb"),136,320,initialLoads);image.Stretch=Stretch.UniformToFill;grid.Children.Add(image);}else grid.Children.Add(Text(string.IsNullOrWhiteSpace(post.Title)?post.Text:post.Title,14));
            if(!string.IsNullOrWhiteSpace(post.VideoFile))grid.Children.Add(new TextBlock { Text="▶",FontSize=26,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center });button.Content=new Border { Child=grid,CornerRadius=new(12),ClipToBounds=true };tiles.Children.Add(button);
        }
        if(tiles.Children.Count>0)panel.Children.Add(tiles);
        long count=stats.L(favorites?"c":"g");bool hidden=data is JsonValue;
        string label=favorites?T($"Показать все {count} понравившихся постов",$"Show all {count} liked posts"):T($"Показать все {count} постов",$"Show all {count} posts");
        if(hidden){var text=Text(T("Избранное скрыто владельцем","Favorites are private"),15);text.Margin=new(14);panel.Children.Add(text);}else panel.Children.Add(Button(label,()=>ProfileGallery(uid,name,favorites)));page.Children.Add(ProfileBlock(panel));
    }
    private UIElement ProfilePerson(JsonNode item,bool following)
    {
        var user=item[following?"t":"f"]??item["u"]??item;var grid=new Grid { MinHeight=78,Margin=new(10,5,10,5) };grid.ColumnDefinitions.Add(new(){Width=new(60)});grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        grid.Children.Add(Avatar(user,48));var labels=new StackPanel { VerticalAlignment=VerticalAlignment.Center };labels.Children.Add(Text(user.Name(),17));labels.Children.Add(Text("@"+user.S("username"),12,"#DFCEA6"));Grid.SetColumn(labels,1);grid.Children.Add(labels);
        var date=Text(RelativeDate(item),12,"#DFCEA6");date.Margin=new(8,0,0,0);date.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(date,2);grid.Children.Add(date);
        var button=Button("",()=>ShowProfile(user.S("objectId")));button.Padding=new(0);button.Content=grid;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        if(!string.IsNullOrWhiteSpace(user.S("bs"))){var cover=Image(Api.Media(user.S("bs"),"thumb"),90);cover.Stretch=Stretch.UniformToFill;cover.Opacity=.25;grid.Children.Insert(0,cover);Grid.SetColumnSpan(cover,3);}return button;
    }
    private void ProfilePeoplePreview(Panel page,JsonNode? items,string uid,bool following,long count)
    {var panel=new StackPanel();foreach(var item in items.Items().Take(3))panel.Children.Add(ProfilePerson(item,following));panel.Children.Add(Button(following?T($"Показать все {count} подписок",$"Show all {count} following"):T($"Показать всех {count} подписчиков",$"Show all {count} followers"),()=>ShowProfilePeople(uid,following)));page.Children.Add(ProfileBlock(panel));}
    private async Task ShowProfilePeople(string uid,bool following)
    {
        var result=await Api.Cloud("getFollowers",new(){["u"]=uid,["f"]=following});PushPage(following?T("Подписки","Following"):T("Подписчики","Followers"));mode="profile-people";profileId=uid;UpdateDrawerSelection();
        var list=new StackPanel { MaxWidth=860 };FeedPanel.Children.Add(list);var seenPeople=new HashSet<string>();Button? more=null;long before=0;
        void Append(JsonNode? data){var items=data.Items().ToList();foreach(var item in items)if(seenPeople.Add(item.S("objectId"))){list.Children.Add(ProfilePerson(item,following));if(DateTimeOffset.TryParse(item.S("createdAt"),out var date))before=date.ToUnixTimeMilliseconds();}if(more is not null)more.Visibility=items.Count>0&&before>0?Visibility.Visible:Visibility.Collapsed;}
        Append(result);if(list.Children.Count==0)list.Children.Add(Empty(T("Здесь пока никого нет","No users yet")));
        more=Button(T("Загрузить ещё","Load more"),async()=>{long previous=before;var data=await Api.Cloud("getFollowers",new(){["u"]=uid,["f"]=following,["d"]=before});list.Children.Remove(more!);Append(data);list.Children.Add(more!);if(before>=previous)more!.Visibility=Visibility.Collapsed;});more.Visibility=before>0?Visibility.Visible:Visibility.Collapsed;list.Children.Add(more);StatusBar.Visibility=Visibility.Collapsed;
    }
    private async Task ShowProfileComments(string uid)
    {
        var data=await Api.Cloud("getProfileComments",new(){["u"]=uid});PushPage(T("Комментарии","Comments"));mode="profile-comments";profileId=uid;UpdateDrawerSelection();var panel=new StackPanel { MaxWidth=860 };FeedPanel.Children.Add(panel);long before=0;var ids=new HashSet<string>();
        int Append(JsonNode? items){int added=0;foreach(var c in items.Items()){if(!ids.Add(c.S("objectId")))continue;added++;var box=new StackPanel { Margin=new(14) };box.Children.Add(Text(c.B("x")?T("Комментарий удалён","Comment deleted"):c.S("t"),16));box.Children.Add(Text(RelativeDate(c),12,"#DFCEA6"));panel.Children.Add(ProfileBlock(box));if(DateTimeOffset.TryParse(c.S("createdAt"),out var date))before=date.ToUnixTimeMilliseconds();}return added;}
        Append(data);if(panel.Children.Count==0)panel.Children.Add(Empty(T("Комментарии недоступны или отсутствуют","No comments available")));Button? more=null;more=Button(T("Загрузить ещё","Load more"),async()=>{long previous=before;var next=await Api.Cloud("getProfileComments",new(){["u"]=uid,["d"]=before});panel.Children.Remove(more!);int added=Append(next);panel.Children.Add(more!);more!.Visibility=added>0&&before<previous?Visibility.Visible:Visibility.Collapsed;});more.Visibility=before>0?Visibility.Visible:Visibility.Collapsed;panel.Children.Add(more);StatusBar.Visibility=Visibility.Collapsed;
    }
    private async Task ShowProfileMenu()
    {
        string? selected=await Choice(T("Профиль","Profile"),new[]{("blocked",T("Заблокированные пользователи","Blocked users")),("logout",T("Выйти из аккаунта","Log out"))},"");
        if(selected=="logout")await AccountAction();else if(selected=="blocked")await ShowBlockedProfileUsers();
    }
}
