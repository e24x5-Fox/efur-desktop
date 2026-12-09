using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;
public partial class MainWindow
{
    internal static async Task RunDiscoveryTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.Add("PASS "+name);}
        static IEnumerable<T> Visuals<T>(DependencyObject root)where T:DependencyObject
        {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T match)yield return match;foreach(var nested in Visuals<T>(child))yield return nested;}}
        var spec=new PostSearchOptions { Ratings=[0,1],Types=[0,2,4,1,3,6],Categories=[9,1],Content=[12],Sensitive=[7],Tags=" dog  digital_art dog ",Order=3,AnyCategory=true,AnySensitive=true };var parameters=spec.Parameters();
        Check(parameters["r"] is JsonArray { Count:2 }&&parameters["v"].Items().Select(x=>x.ToString()).ToHashSet().SetEquals(["0","1","2","3","4","6"]),"Advanced search preserves Android rating arrays and all six post type IDs");
        Check(parameters["t"]!.ToJsonString()=="[\"dog\",\"digital_art\"]"&&parameters["c"]![0]!.GetValue<long>()==1&&parameters.B("a1")&&!parameters.B("a2")&&parameters.B("a3")&&parameters.L("o")==3,"Advanced search matches APK tag deduplication, sorted IDs, any/all flags and order");
        Check(DiscoveryProtocol.ListParameters("tags",0,null,-1,true).B("s")==false&&DiscoveryProtocol.ListParameters("tags",0,null,-1,true).ContainsKey("s")&&!DiscoveryProtocol.ListParameters("tags",0,null,-1,false).ContainsKey("s"),"Tag discovery sends s=false only when sensitive ratings are enabled, as lp0 does");
        var requests=new List<(string Function,JsonObject Body)>();var handler=new TestHandler();bool fail=false;
        static JsonObject User(string id,long created)=>new(){["objectId"]=id,["username"]=id,["dn"]="Тестовый пользователь",["createdAt"]=DateTimeOffset.FromUnixTimeMilliseconds(created).ToString("O")};
        static JsonObject PostRow(string id,long stamp)=>new(){["p"]=new JsonObject { ["objectId"]=id,["v"]=1,["f"]="Тестовый пост",["g"]="Проверка фильтров поиска",["u"]=User("author",100) },["d"]=stamp,["f"]=false};
        handler.Handle=async request=>
        {
            string name=request.RequestUri!.Segments.Last();var input=JsonNode.Parse(await request.Content!.ReadAsStringAsync())!.AsObject();requests.Add((name,(JsonObject)input.DeepClone()));
            if(name=="login")return new(HttpStatusCode.OK){Content=new StringContent("{\"objectId\":\"fixture\",\"username\":\"fixture\",\"sessionToken\":\"synthetic\"}")};
            if(fail)throw new HttpRequestException("fixture offline");
            if(name=="getChat")return new(HttpStatusCode.OK){Content=new StringContent("{\"result\":{\"c\":{\"objectId\":\"public-fixture\"},\"r\":-3}}")};
            if(name=="getMessages")return new(HttpStatusCode.OK){Content=new StringContent("{\"result\":{\"m\":[]}}")};
            var rows=new JsonArray();long d=input.L("d",-1);int count=d<0?2:d is 2 or 200?1:0;
            for(int i=0;i<count;i++)
            {
                string id=(d<0?"first-":"next-")+i;
                if(name=="getTags")rows.Add(new JsonObject { ["objectId"]=id,["t"]="test_tag_"+id,["c"]=12,["s"]=false,["updatedAt"]=DateTimeOffset.FromUnixTimeMilliseconds(d<0?300-i*100:100).ToString("O") });
                else if(name is "getUsers" or "searchUsers")rows.Add(new JsonObject { ["u"]=User(id,d<0?300-i*100:100),["s"]=42 });
                else if(name is "browseChats" or "searchChats")rows.Add(new JsonObject { ["c"]=new JsonObject { ["objectId"]=id,["className"]="Chat",["t"]=1,["n"]="Тестовый публичный чат",["d"]="Описание публичного чата",["sa"]=6,["sb"]=615,["l"]=1000 } });
                else if(name is "postSearch2" or "searchPosts")rows.Add(PostRow(id,d<0?300-i*100:100));
                else throw new Exception("Unexpected endpoint "+name);
            }
            return new(HttpStatusCode.OK){Content=new StringContent(new JsonObject { ["result"]=rows }.ToJsonString())};
        };
        using var api=new EfurApi(handler,false);await api.Login("fixture","fake",false);api.RatingMask=4;
        await api.Feed("postSearch2",12,parameters.ToJsonString());Check(requests[^1].Function=="postSearch2"&&requests[^1].Body["r"] is JsonArray&&requests[^1].Body.L("d")==12&&requests[^1].Body.L("z")==204&&!requests[^1].Body.ContainsKey("f"),"Advanced search uses postSearch2 and does not overwrite its rating array with the feed bitmask");
        await api.Feed("postSearch2",-1,new JsonObject { ["t"]=new JsonArray("dog") }.ToJsonString());Check(requests[^1].Body.L("r")==4&&requests[^1].Body["t"]![0]!.ToString()=="dog","Opening a tag uses postSearch2 with the current feed rating mask");
        var posts=new[]{Post.From(PostRow("a",300))!,Post.From(PostRow("b",200))!};Check(DiscoveryProtocol.PostCursor("{\"o\":0}",-1,posts)==200&&DiscoveryProtocol.PostCursor("{\"o\":1}",-1,posts)==300&&DiscoveryProtocol.PostCursor("{\"o\":2}",7,posts)==9,"Post search cursors use minimum, maximum or count according to the APK order");
        var window=new MainWindow(false,false,api);
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Width=1440;window.Height=900;window.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            async Task Capture(string filename,double width,double height)
            {
                window.MobileRoot.Width=double.NaN;window.MobileRoot.Height=double.NaN;window.Width=width;window.Height=height;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateResponsiveLayout();window.UpdateLayout();
                var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.MobileRoot.ActualWidth,(int)window.MobileRoot.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window.MobileRoot);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using var file=System.IO.File.Create(System.IO.Path.Combine(directory,filename));encoder.Save(file);
            }
            await window.ShowDiscover();window.UpdateLayout();Check(window.history.Count==0&&window.AddButton.Visibility==Visibility.Visible,"Opening Discover from the sidebar keeps root navigation and the create-post button");Check(Visuals<Button>(window.FeedPanel).Count(b=>b.Content is string)==6,"Discover presents the six Android actions across posts, chats and users");
            await Capture("discovery-wide.png",1440,900);
            var expand=Visuals<Button>(window.FeedPanel).Single(b=>b.Content?.ToString()==T("Расширенный поиск","Advanced search"));expand.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateLayout();
            Check(Visuals<CheckBox>(window.FeedPanel).Count()==12&&Visuals<TextBox>(window.FeedPanel).Single().MaxLength==200&&Visuals<ComboBox>(window.FeedPanel).Single().Items.Count==5,"Advanced form contains rating, any/all, six type filters, 200-character tags and five sort orders");
            await Capture("discovery-advanced.png",1000,1200);
            Check(Visuals<CheckBox>(window.FeedPanel).All(c=>c.Style==window.FindResource("DiscoveryCheckBox")),"Search checkboxes use readable themed foreground and accent checks");
            var sortControl=Visuals<ComboBox>(window.FeedPanel).Single();sortControl.IsDropDownOpen=true;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);var popup=(Popup)sortControl.Template.FindName("PART_Popup",sortControl);Check(popup.IsOpen&&popup.Child is Border&&sortControl.ItemContainerGenerator.ContainerFromIndex(0) is ComboBoxItem,"The themed sort selector opens a real selectable ComboBox popup");sortControl.IsDropDownOpen=false;
            var selected=new List<long>{1};var choose=window.SelectSearchFlags("Fixture selection",new List<(long,string,string)>{(1,"Первый","Описание"),(2,"Второй","")},selected);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);var toggles=Visuals<ToggleButton>(window.activeDialog!).Where(x=>x.Style==window.FindResource("MaterialSwitch")).ToList();toggles[0].IsChecked=false;toggles[1].IsChecked=true;window.activeDialog!.DialogResult=false;Check(!await choose&&selected.SequenceEqual([1L]),"Cancelling a category picker discards local edits");
            choose=window.SelectSearchFlags("Fixture selection",new List<(long,string,string)>{(1,"Первый","Описание"),(2,"Второй","")},selected);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);toggles=Visuals<ToggleButton>(window.activeDialog!).Where(x=>x.Style==window.FindResource("MaterialSwitch")).ToList();toggles[1].IsChecked=true;Visuals<Button>(window.activeDialog!).Single(b=>b.Content?.ToString()==S("save","Сохранить")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Check(await choose&&selected.SequenceEqual([1L,2L]),"Saving a category picker commits the selected IDs locally");
            var prompt=window.DiscoveryPrompt("Fixture search","Description");await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(Visuals<TextBox>(window.activeDialog!).Single().MaxLength==20,"Post and username search dialogs enforce the APK 20-character limit");window.activeDialog!.DialogResult=false;Check(await prompt is null,"Cancelling search sends no query");
            await window.ShowDiscoveryList("tags");var tagView=(DiscoveryListView)((FrameworkElement)window.FeedPanel.Children[0]).Tag;window.UpdateLayout();Check(window.NeedsNextDiscoveryPage(),"Discovery prefetch detects when the next-page control is near the viewport");Check(tagView.Cursor==200&&tagView.Seen.Count==2,"Recent tags use the last tag updatedAt cursor");await window.LoadDiscoveryList(tagView,false);Check(requests[^1].Body.L("d")==200&&tagView.Seen.Count==3,"Tag pagination appends the next page without replacing existing rows");await window.LoadDiscoveryList(tagView,false);Check(tagView.More.Visibility==Visibility.Collapsed,"An empty tag page stops pagination");
            await window.LoadDiscoveryList(tagView,true,1);Check(tagView.Cursor==2&&requests[^1].Body.L("o")==1,"Popular tags paginate by offset and reset on sort changes");
            await window.ShowDiscoveryList("users");var userView=(DiscoveryListView)((FrameworkElement)window.FeedPanel.Children[0]).Tag;Check(userView.Cursor==200&&userView.Sort.Items.Count==6,"User browsing offers six sort orders and a createdAt cursor");await window.LoadDiscoveryList(userView,true,5);Check(userView.Cursor==2&&requests[^1].Body.L("o")==5,"Ranked users paginate by count instead of creation time");await window.LoadDiscoveryList(userView,true,-1,"FOX");Check(requests[^1].Function=="searchUsers"&&requests[^1].Body.S("n")=="FOX"&&!requests[^1].Body.ContainsKey("o")&&userView.Cursor==2,"Username search uses n, retains case and paginates by count");
            window.PushPage("Fixture profile");window.mode="profile";window.Back();Check(((FrameworkElement)window.FeedPanel.Children[0]).Tag==userView&&userView.Search=="FOX","Returning from a profile restores discovery filters and loaded rows");
            await window.ShowDiscoveryList("chats");window.UpdateLayout();var chatView=(DiscoveryListView)((FrameworkElement)window.FeedPanel.Children[0]).Tag;Check(requests[^1].Function=="browseChats"&&chatView.Cursor==2&&chatView.Sort.Items.Count==3&&Visuals<TextBlock>(chatView.Rows).Any(t=>t.Text.Contains("615")),"Public chat discovery uses browseChats and displays member/message counts with three orders");await window.OpenChat(new ChatItem("public-fixture","Fixture public chat",null,"","",0,0,new JsonObject()));Check(!window.chatCanSend&&window.messageInput?.IsEnabled==false,"Opening a public chat respects the server role and does not silently join it");window.Back();Check(window.mode=="discovery-list"&&ReferenceEquals(window.CurrentDiscoveryView(),chatView),"Back from a public chat returns directly to its discovery list");await window.LoadDiscoveryList(chatView,true,-1,"Furry");Check(requests[^1].Function=="searchChats"&&requests[^1].Body.S("n")=="Furry","Public chat search uses searchChats rather than the personal conversations endpoint");
            fail=true;int retained=chatView.Rows.Children.Count;try{await window.LoadDiscoveryList(chatView,true,0);}catch(HttpRequestException){}Check(chatView.Rows.Children.Count==retained&&chatView.Search=="Furry","A failed directory reload preserves current rows and query for retry");fail=false;
            await window.OpenDiscoveryPosts("postSearch2",new PostSearchOptions {Order=2}.Parameters().ToJsonString(),"Fixture search");await window.LoadFeed(false);Check(window.cursor==3&&window.seen.Count==3,"Advanced result pagination appends posts using the count cursor");string saved=window.query!;window.PushPage("Fixture profile");window.mode="profile";window.Back();Check(window.query==saved&&window.feed=="postSearch2"&&window.cursor==3,"Returning from a post or profile preserves advanced criteria and result cursor");
            await window.ShowDiscover();await Capture("discovery-narrow.png",440,900);Check(window.FeedPanel.ActualWidth<=window.FeedScroll.ActualWidth,"Discover fits a narrow window without horizontal overflow");
            Check(!requests.Any(r=>r.Function is "setContentPreference" or "sendMessage" or "joinChat" or "favPost"),"Discovery verification never edits account preferences, joins chats, sends messages or changes likes");
        }
        finally{window.Close();}
    }
}
