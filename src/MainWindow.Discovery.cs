using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Efur.Desktop;

public partial class MainWindow
{
    private sealed class DiscoveryListView(string kind,int order,string? search)
    {
        internal string Kind=kind;
        internal int Order=order;
        internal string? Search=search;
        internal long Cursor=-1;
        internal int Count;
        internal HashSet<string> Seen=[];
        internal StackPanel Rows=new();
        internal Button More=new();
        internal ComboBox Sort=new();
        internal Button SearchButton=new();
        internal bool UpdatingSort;
    }
    private Border DiscoveryGroup(string title,out StackPanel panel)
    {
        panel=new StackPanel { Margin=new(16) };var heading=Text(title,20,"#CEB641");heading.FontWeight=FontWeights.Bold;heading.Margin=new(0,0,0,12);panel.Children.Add(heading);
        return new Border { Child=panel,Background=Brush("#1B2025"),BorderBrush=Brush("#405C5A61"),BorderThickness=new(1),CornerRadius=new(15),Margin=new(12,12,12,8) };
    }
    private Button DiscoveryAction(string title,Func<Task> action,bool primary=false)
    {
        var button=Button(title,action,primary?"Primary":"Outlined");button.MinHeight=44;button.FontSize=16;button.Margin=new(0,4,0,6);button.HorizontalContentAlignment=HorizontalAlignment.Center;
        if(!primary){button.Background=Brush("#004B6F");button.Foreground=Brush("#E3DCCC");}return button;
    }
    private Task RenderDiscovery(bool push=true)
    {
        PushPage(T("Поиск","Discover"),push);mode="discover";peopleMode=false;UpdateResponsiveLayout();
        FeedPanel.Children.Add(DiscoveryGroup(T("Посты","Posts"),out var posts));
        posts.Children.Add(DiscoveryAction(T("Искать посты","Search posts"),SearchPostsPrompt,true));
        var advanced=new StackPanel();Button expand=null!;expand=DiscoveryAction(T("Расширенный поиск","Advanced search"),()=>{advanced.Children.Clear();expand.Visibility=Visibility.Collapsed;BuildAdvancedSearch(advanced,()=>expand.Visibility=Visibility.Visible);return Task.CompletedTask;},true);posts.Children.Add(expand);posts.Children.Add(advanced);
        posts.Children.Add(DiscoveryAction(T("#  Просмотр тегов","#  Browse tags"),()=>ShowDiscoveryList("tags")));
        FeedPanel.Children.Add(DiscoveryGroup(T("Чаты","Chats"),out var chats));chats.Children.Add(DiscoveryAction(T("Просмотр публичных чатов","Browse public chats"),()=>ShowDiscoveryList("chats")));
        FeedPanel.Children.Add(DiscoveryGroup(T("Пользователи","Users"),out var users));users.Children.Add(DiscoveryAction(T("Поиск по имени пользователя","Search by username"),async()=>{string? name=await DiscoveryPrompt(T("Поиск по имени пользователя","Search by username"),T("Поиск нечувствителен к регистру (A=a).","Search is case insensitive (A=a)."));if(name is not null)await ShowDiscoveryList("users",-1,name);},true));users.Children.Add(DiscoveryAction(T("Просмотр пользователей","Browse users"),()=>ShowDiscoveryList("users")));
        StatusBar.Visibility=Visibility.Collapsed;return Task.CompletedTask;
    }
    private async Task<string?> DiscoveryPrompt(string title,string description,string initial="")
    {
        var dialog=MaterialDialog(title,out var panel);panel.Children.Add(Text(description,14,"#DFCEA6"));
        var input=new TextBox { Text=initial,MaxLength=20,MinHeight=48,Margin=new(0,12,0,2),ToolTip=T("Введите текст поиска","Enter search text") };panel.Children.Add(input);
        var count=Text("",12,"#B6A680");count.HorizontalAlignment=HorizontalAlignment.Right;panel.Children.Add(count);void Update()=>count.Text=$"{input.Text.Length}/20";input.TextChanged+=(_,_)=>Update();Update();
        string? result=null;var actions=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,16,0,0) };
        var cancel=new Button { Content=S("cancel","Отмена") };cancel.Click+=(_,_)=>dialog.DialogResult=false;actions.Children.Add(cancel);
        var search=new Button { Content=S("search","Поиск"),Style=(Style)FindResource("Primary"),Margin=new(12,0,0,0) };void Accept(){if(string.IsNullOrWhiteSpace(input.Text))return;result=input.Text.Trim();dialog.DialogResult=true;}search.Click+=(_,_)=>Accept();actions.Children.Add(search);panel.Children.Add(actions);
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Accept();e.Handled=true;}};dialog.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};await dialog.ShowDialog();return result;
    }
    private async Task SearchPostsPrompt()
    {
        var text=await DiscoveryPrompt(T("Искать посты","Search posts"),T("Поиск в заголовках, описаниях, текстах, исполнителях и тегах. Поиск нечувствителен к регистру.","Search titles, descriptions, text, artists and tags. Search is case insensitive."));if(text is null)return;
        await OpenDiscoveryPosts("searchPosts",text,T("Поиск постов","Search posts"));
    }
    private async Task OpenDiscoveryPosts(string function,string parameters,string title)
    {
        Api.RequireLogin();PushPage(title);mode="feed";feed=function;query=parameters;profileId=null;peopleMode=false;UpdateResponsiveLayout();await LoadFeed(true);
    }
    private void BuildAdvancedSearch(StackPanel target,Action? dismissed=null)
    {
        var options=new PostSearchOptions();int mask=CurrentAccount.Rating==0?4:CurrentAccount.Rating;options.Ratings=Enumerable.Range(0,3).Where(i=>(mask&(4<<i))!=0).ToList();
        var panel=new StackPanel { Margin=new(0,10,0,8) };target.Children.Add(panel);
        void Heading(string text){var heading=Text(text,15);heading.FontWeight=FontWeights.Bold;heading.Margin=new(0,14,0,6);panel.Children.Add(heading);}
        Heading(T("Рейтинг постов","Post ratings"));var ratings=new WrapPanel();panel.Children.Add(ratings);
        foreach(var item in new[]{(0,T("Безопасное","Safe")),(1,T("Сомнительное","Suggestive")),(2,T("Откровенное","Explicit"))})
        {
            var toggle=new CheckBox { Style=(Style)FindResource("DiscoveryCheckBox"), Content=item.Item2,IsChecked=options.Ratings.Contains(item.Item1),Margin=new(0,6,18,6) };toggle.Checked+=(_,_)=>{if(!options.Ratings.Contains(item.Item1))options.Ratings.Add(item.Item1);};toggle.Unchecked+=(_,_)=>options.Ratings.Remove(item.Item1);ratings.Children.Add(toggle);
        }
        void Selection(string title,int kind,List<long> selected,string empty,Action<bool> setAny)
        {
            Heading(title);var any=new CheckBox { Style=(Style)FindResource("DiscoveryCheckBox"), Content=T("Достаточно любого из выбранных","Match any selected item"),Margin=new(0,6,0,8),Visibility=Visibility.Collapsed };any.Checked+=(_,_)=>setAny(true);any.Unchecked+=(_,_)=>setAny(false);
            Button choose=null!;choose=DiscoveryAction(empty,async()=>
            {
                IReadOnlyList<(long Id,string Name,string Description)> Definitions()=>kind==0?Api.UploadCategories.Select(x=>(x.Id,x.Name,Description:"")).ToList():(kind==1?Api.StandardContent:Api.SensitiveContent).Select(x=>(x.Id,Locale.Get("post_theme_"+x.Id,x.Name),x.Description)).ToList();
                var definitions=Definitions();if(definitions.Count==0){await Api.LoadContentDefinitions();definitions=Definitions();}
                if(await SelectSearchFlags(title,definitions,selected))
                {
                    choose.Content=selected.Count==0?empty:string.Join(", ",definitions.Where(x=>selected.Contains(x.Id)).Select(x=>x.Name));
                    any.Visibility=selected.Count>=2?Visibility.Visible:Visibility.Collapsed;
                }
            });panel.Children.Add(choose);panel.Children.Add(any);
        }
        Selection(T("В категориях","In categories"),0,options.Categories,T("Все категории","All categories"),v=>options.AnyCategory=v);
        Selection(T("С содержанием/темами","With content/themes"),1,options.Content,T("Все темы","All themes"),v=>options.AnyContent=v);
        Selection(T("С деликатным содержанием/темами","With sensitive content/themes"),2,options.Sensitive,T("Все деликатные темы","All sensitive themes"),v=>options.AnySensitive=v);
        Heading(T("Теги","Tags"));panel.Children.Add(Text(T("Введите теги через пробел. Пример: dog digital_art — посты, содержащие оба тега.","Separate tags with spaces. Example: dog digital_art finds posts containing both tags."),13,"#DFCEA6"));
        var tags=new TextBox { MaxLength=200,MinHeight=48,Margin=new(0,8,0,0) };tags.TextChanged+=(_,_)=>options.Tags=tags.Text;panel.Children.Add(tags);var tagCount=Text("0/200",12,"#B6A680");tagCount.HorizontalAlignment=HorizontalAlignment.Right;tags.TextChanged+=(_,_)=>tagCount.Text=$"{tags.Text.Length}/200";panel.Children.Add(tagCount);
        Heading(T("Сортировать по","Order by"));var order=new ComboBox { Style=(Style)FindResource("DiscoveryComboBox"), ItemsSource=new[]{T("Сначала новые","Newest first"),T("Сначала старые","Oldest first"),T("Больше лайков","Most likes"),T("Меньше лайков","Least likes"),T("Случайно","Random")},SelectedIndex=0,MinHeight=40 };order.SelectionChanged+=(_,_)=>options.Order=order.SelectedIndex;panel.Children.Add(order);
        Heading(T("Типы постов","Post types"));var types=new WrapPanel();panel.Children.Add(types);
        foreach(var item in new[]{(0,T("Изображения","Images")),(2,"GIF"),(4,T("Видео","Video")),(1,T("Текстовые посты","Text posts")),(3,T("Опросы","Polls")),(6,T("Несколько изображений","Multiple images"))})
        {var check=new CheckBox { Style=(Style)FindResource("DiscoveryCheckBox"), Content=item.Item2,IsChecked=true,Margin=new(0,8,18,8) };check.Checked+=(_,_)=>{if(!options.Types.Contains(item.Item1))options.Types.Add(item.Item1);};check.Unchecked+=(_,_)=>options.Types.Remove(item.Item1);types.Children.Add(check);}
        var actions=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,16,0,0) };actions.Children.Add(DiscoveryAction(T("Отмена","Cancel"),()=>{target.Children.Clear();dismissed?.Invoke();return Task.CompletedTask;}));actions.Children.Add(DiscoveryAction(S("search","Поиск"),async()=>{if(options.Ratings.Count==0||options.Types.Count==0){Notify(T("Выберите рейтинг и хотя бы один тип поста.","Choose a rating and at least one post type."));return;}await OpenDiscoveryPosts("postSearch2",options.Parameters().ToJsonString(),T("Расширенный поиск","Advanced search"));},true));panel.Children.Add(actions);
    }
    private async Task<bool> SelectSearchFlags(string title,IReadOnlyList<(long Id,string Name,string Description)> definitions,List<long> selected)
    {
        var dialog=MaterialDialog(title,out var panel);var draft=selected.ToHashSet();
        foreach(var item in definitions)
        {
            var row=new Grid { Margin=new(0,6,0,6),MinHeight=44 };row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var text=Text(item.Name,15);text.Margin=new(0,0,16,0);text.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(text);
            if(item.Description.Length>0){text.ToolTip=item.Description;}
            var toggle=new ToggleButton { Style=(Style)FindResource("MaterialSwitch"),IsChecked=draft.Contains(item.Id),VerticalAlignment=VerticalAlignment.Center };toggle.Checked+=(_,_)=>draft.Add(item.Id);toggle.Unchecked+=(_,_)=>draft.Remove(item.Id);Grid.SetColumn(toggle,1);row.Children.Add(toggle);panel.Children.Add(row);
        }
        bool accepted=false;var actions=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,20,0,0) };
        var cancel=new Button { Content=S("cancel","Отмена") };cancel.Click+=(_,_)=>dialog.DialogResult=false;actions.Children.Add(cancel);var save=new Button { Content=S("save","Сохранить"),Style=(Style)FindResource("Primary"),Margin=new(12,0,0,0) };save.Click+=(_,_)=>{selected.Clear();selected.AddRange(draft.Order());accepted=true;dialog.DialogResult=true;};actions.Children.Add(save);panel.Children.Add(actions);await dialog.ShowDialog();return accepted;
    }
    private string[] DiscoveryOrders(string kind)=>kind switch
    {
        "tags"=>[T("Недавние","Recent"),T("Популярные","Popular")],
        "chats"=>[T("Последнее сообщение","Last message"),T("Число участников","Member count"),T("Число сообщений","Message count")],
        _=>[T("Сначала новые","Newest first"),T("Сначала старые","Oldest first"),T("По подписчикам","Most followers"),T("По лайкам","Most likes"),T("По постам","Most posts"),T("По уровню","Highest level")]
    };
    private async Task ShowDiscoveryList(string kind,int order=0,string? search=null,bool push=true)
    {
        if(kind=="chats")Api.RequireLogin();
        var view=new DiscoveryListView(kind,order,search);PushPage(kind switch {"tags"=>T("Просмотр тегов","Browse tags"),"chats"=>T("Просмотр чатов","Browse chats"),_=>T("Просмотр пользователей","Browse users")},push);mode="discovery-list";peopleMode=false;UpdateResponsiveLayout();
        var root=new StackPanel { Tag=view,Margin=new(12) };FeedPanel.Children.Add(root);var actions=new WrapPanel { Margin=new(0,0,0,10) };root.Children.Add(actions);
        view.Sort=new ComboBox { Style=(Style)FindResource("DiscoveryComboBox"), ItemsSource=DiscoveryOrders(kind),SelectedIndex=Math.Max(0,order),MinWidth=180,MinHeight=40,Margin=new(4) };actions.Children.Add(view.Sort);
        view.SearchButton=DiscoveryAction(T("Поиск","Search"),async()=>{var text=await DiscoveryPrompt(kind=="chats"?T("Поиск чатов","Search chats"):T("Поиск по имени пользователя","Search by username"),T("Поиск нечувствителен к регистру.","Search is case insensitive."),view.Search??"");if(text is null)return;await LoadDiscoveryList(view,true,-1,text);});if(kind!="tags")actions.Children.Add(view.SearchButton);
        var reset=DiscoveryAction(T("Сбросить поиск","Clear search"),()=>LoadDiscoveryList(view,true,0,null));if(kind!="tags")actions.Children.Add(reset);
        view.Sort.SelectionChanged+=async(_,_)=>{if(!view.UpdatingSort&&view.Sort.SelectedIndex>=0)await Run(()=>LoadDiscoveryList(view,true,view.Sort.SelectedIndex,null));};
        root.Children.Add(view.Rows);view.More=DiscoveryAction(T("Загрузить ещё","Load more"),()=>LoadDiscoveryList(view,false));root.Children.Add(view.More);await LoadDiscoveryList(view,true);
    }
    private async Task LoadDiscoveryList(DiscoveryListView view,bool reset,int? newOrder=null,string? newSearch=null,CancellationToken cancel=default)
    {
        int order=newOrder??view.Order;string? search=newOrder.HasValue?newSearch:view.Search;long previous=reset?-1:view.Cursor;
        var result=await Api.DiscoveryList(view.Kind,order,search,previous,Api.SignedIn&&(Api.RatingMask&24)!=0,cancel);
        if(cancel.CanBeCanceled)await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        cancel.ThrowIfCancellationRequested();
        var rows=result.Items().ToList();
        if(reset){view.Rows.Children.Clear();view.Seen.Clear();view.Count=0;view.Order=order;view.Search=search;view.Cursor=-1;view.UpdatingSort=true;try{view.Sort.SelectedIndex=search is null?Math.Max(0,order):-1;}finally{view.UpdatingSort=false;}FeedScroll.ScrollToTop();}
        view.Count+=rows.Count;
        foreach(var item in rows)
        {
            var data=view.Kind=="users"?item["u"]??item:view.Kind=="chats"?item["c"]??item:item;string id=data.S("objectId");if(id.Length==0||!view.Seen.Add(id))continue;
            view.Rows.Children.Add(DiscoveryRow(view.Kind,view.Order,item,data));
        }
        view.Cursor=DiscoveryProtocol.ListCursor(view.Kind,view.Order,view.Search is not null,view.Count,rows);view.More.Visibility=rows.Count>0&&view.Cursor!=previous?Visibility.Visible:Visibility.Collapsed;
        if(view.Seen.Count==0&&reset)view.Rows.Children.Add(Empty(T("Ничего не найдено","Nothing found")));StatusBar.Visibility=Visibility.Collapsed;ScheduleFeedPrefetch();
    }
    private UIElement DiscoveryRow(string kind,int order,JsonNode item,JsonNode data)
    {
        var row=new Grid { Margin=new(12,14,12,14) };row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var labels=new StackPanel { VerticalAlignment=VerticalAlignment.Center,Margin=new(12,0,12,0) };Grid.SetColumn(labels,1);row.Children.Add(labels);var trailing=Text("",12,"#DFCEA6");trailing.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(trailing,2);row.Children.Add(trailing);
        Func<Task> open;
        if(kind=="tags")
        {
            string tag=data.S("t");labels.Children.Add(Text(tag,18));trailing.Text=T($"{data.L("c")} постов",$"{data.L("c")} posts");if(data.B("s"))row.Children.Add(Text("18+",12,"#B6A680"));open=()=>OpenDiscoveryPosts("postSearch2",new JsonObject { ["t"]=new JsonArray(tag) }.ToJsonString(),"#"+tag);
        }
        else if(kind=="users")
        {
            row.Children.Add(Avatar(data,48));labels.Children.Add(Text(data.Name(),17));labels.Children.Add(Text("@"+data.S("username"),12,"#B6A680"));trailing.Text=order is 0 or 1?T("Присоединился ","Joined ")+RelativeDate(data):order>=2?item.L("s").ToString():"";open=()=>ShowProfile(data.S("objectId"));
        }
        else
        {
            string name=(data.B("e")?"18+  ":"")+data.S("n",T("Чат","Chat"));if(data.S("j").Length>0)row.Children.Add(Image(Api.Media(data.S("j"),"thumb"),48,48));else row.Children.Add(Glyph("chats",40));
            labels.Children.Add(Text(name,17));labels.Children.Add(Text(T($"{data.L("sa")} участников, {data.L("sb")} сообщений",$"{data.L("sa")} members, {data.L("sb")} messages"),12,"#DFCEA6"));var description=Text(data.S("d"),13,"#B6A680");description.MaxHeight=58;description.TextTrimming=TextTrimming.CharacterEllipsis;labels.Children.Add(description);
            trailing.Text=RelativeTimestamp(data.L("l"));var chat=new ChatItem(data.S("objectId"),data.S("n"),null,data.S("j"),data.S("d"),data.L("l"),0,item.DeepClone());open=()=>OpenChat(chat);
        }
        var button=Button("",open);button.Content=row;button.Padding=new(0);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Margin=new(0,0,0,4);return button;
    }
    private static string RelativeTimestamp(long value)=>value<=0?"":RelativeDate(new JsonObject { ["createdAt"]=DateTimeOffset.FromUnixTimeMilliseconds(value).ToString("O") });
    private DiscoveryListView? CurrentDiscoveryView()=>FeedPanel.Children.OfType<FrameworkElement>().Select(x=>x.Tag).OfType<DiscoveryListView>().FirstOrDefault();
    private bool NeedsNextDiscoveryPage()
    {
        var view=CurrentDiscoveryView();if(mode!="discovery-list"||view is null||view.More.Visibility!=Visibility.Visible||!view.More.IsDescendantOf(FeedScroll))return false;
        return view.More.TransformToAncestor(FeedScroll).Transform(new Point(0,0)).Y<=FeedScroll.ViewportHeight+300;
    }
    private Task RefreshDiscoveryList()
    {
        var view=CurrentDiscoveryView();return view is null?Task.CompletedTask:LoadDiscoveryList(view,true);
    }
}
