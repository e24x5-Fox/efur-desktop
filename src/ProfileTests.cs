using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunProfileTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.Add("PASS "+name);}
        static IEnumerable<T> Visuals<T>(DependencyObject obj) where T:DependencyObject
        {for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++){var child=VisualTreeHelper.GetChild(obj,i);if(child is T value)yield return value;foreach(var nested in Visuals<T>(child))yield return nested;}}
        var edit=JsonNode.Parse("""{"u":"fixture","dn":"Тестовый лис","dnad":"Вечерний лис","i":"Обычное описание","iad":"Взрослое описание","bd":946684800000,"h":2,"f":2,"d":0,"e":false}""")!;
        var draft=ProfileDraft.From(edit);var regular=draft.Payload("owner",false);var adult=draft.Payload("owner",true);
        Check(regular.S("dn")=="Тестовый лис"&&regular.S("j")=="Обычное описание"&&!regular.B("ad")&&adult.S("dn")=="Вечерний лис"&&adult.S("j")=="Взрослое описание"&&adult.B("ad"),"Normal and adult editor payloads keep their text separate");
        Check(regular.L("b")==2&&regular.L("f")==2&&regular.L("d")==0&&!regular.B("e")&&regular.S("n")=="fixture"&&regular.S("u")=="owner","Editor maps server rating, favorites, author age and comment privacy exactly");
        Check(regular["bd"] is null,"An existing birthday is never included in profile updates");
        draft.Username="нельзя";try{draft.Payload("owner",false);throw new Exception("Validation missing");}catch(ArgumentException){log.Add("PASS Invalid username is rejected before any request");}draft.Username="fixture";
        draft.About=new string('a',1001);try{draft.Payload("owner",false);throw new Exception("Validation missing");}catch(ArgumentException){log.Add("PASS Oversized bio is rejected before any request");}draft.About="Обычное описание";
        var minor=ProfileDraft.From(JsonNode.Parse("""{"u":"minor","dn":"Minor","dnad":"Adult","bd":1577836800000}"""));try{minor.Payload("minor",true);throw new Exception("Age check missing");}catch(ArgumentException){log.Add("PASS Adult editing is unavailable to an underage account");}
        Check(ProfileDraft.AgeAt(new DateTime(2008,11,16),new DateTime(2026,11,15))==17&&ProfileDraft.AgeAt(new DateTime(2008,11,15),new DateTime(2026,11,15))==18,"Age boundary changes on the birthday, not just the calendar year");
        var newBirthday=ProfileDraft.From(JsonNode.Parse("""{"u":"new","dn":"New"}"""));newBirthday.Birthday=946684800000;Check(newBirthday.Payload("new",false).L("bd")==946684800000,"A newly set birthday is sent explicitly once");
        var profile=JsonNode.Parse("""{"u":{"objectId":"owner","username":"fixture","dn":"Тестовый лис","dnad":"Вечерний лис","createdAt":"2025-01-01T00:00:00Z"},"a":{"i":"Здесь описание обычного профиля.\n\nПереносы строк сохраняются.","iad":"Описание взрослого профиля"},"s":{"a":40,"b":49,"g":103,"c":1977,"d":621,"e":158,"f":100,"j":49,"k":846581074},"p":[],"q":[],"c":[{"objectId":"comment","t":"Комментарий из тестовых данных","s":3,"createdAt":"2026-11-01T00:00:00Z"}],"ia":[{"objectId":"follow1","t":{"objectId":"alice","username":"alice","dn":"Алиса"},"createdAt":"2026-10-01T00:00:00Z"}],"ib":[],"g":[{"n":"Тестовая фурсона","s":"Лис","d":"Описание персонажа"}]}""")!;
        int writes=0;bool reject=false;JsonNode? sent=null;var requests=new List<(string path,JsonNode? data)>();
        var handler=new TestHandler();handler.Handle=async req=>
        {
            string path=req.RequestUri!.AbsolutePath;var data=req.Content is null||path.Contains("/files/")?null:JsonNode.Parse(await req.Content.ReadAsStringAsync());requests.Add((path,data?.DeepClone()));JsonNode? result;
            if(path.EndsWith("/login"))return new(HttpStatusCode.OK){Content=new StringContent("""{"objectId":"owner","username":"fixture","sessionToken":"fake-profile-test"}""")};
            if(path.EndsWith("/getUserEditProfile3"))result=edit;
            else if(path.EndsWith("/getUserProfile3"))result=profile;
            else if(path.EndsWith("/editProfile3")){writes++;sent=data?.DeepClone();if(reject)return new(HttpStatusCode.BadRequest){Content=new StringContent("""{"code":141,"error":"Fixture rejection"}""")};result=new JsonObject{["b"]=true};}
            else if(path.EndsWith("/getFollowers"))result=data?["d"] is null?profile["ia"]:new JsonArray();
            else if(path.EndsWith("/getProfileComments"))result=profile["c"];
            else if(path.EndsWith("/setProfileIcon3")||path.EndsWith("/deleteProfileImage"))result=new JsonObject{["b"]=true};
            else if(path.Contains("/files/"))return new(HttpStatusCode.Created){Content=new StringContent("""{"name":"fixture.jpg","url":"https://example.invalid/fixture.jpg"}""")};
            else throw new Exception("Unexpected profile fixture request: "+path);
            return new(HttpStatusCode.OK){Content=new StringContent(new JsonObject{["result"]=result?.DeepClone()}.ToJsonString())};
        };
        using var api=new EfurApi(handler,false);await api.Login("fixture","fake",false);var window=new MainWindow(false,false,api);
        async Task Capture(string filename,double width=1440,double height=900)
        {
            window.MobileRoot.Width=double.NaN;window.MobileRoot.Height=double.NaN;window.Width=width;window.Height=height;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateResponsiveLayout();window.MobileRoot.UpdateLayout();
            int w=(int)Math.Ceiling(window.MobileRoot.ActualWidth),h=(int)Math.Ceiling(window.MobileRoot.ActualHeight);var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(window.MobileRoot);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(Path.Combine(directory,filename));png.Save(stream);
        }
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Show();
            window.feed="getTrendingPosts";window.mode="feed";window.UpdateDrawerSelection();
            bool Selected(string key)=>window.DrawerItems.Children.OfType<Button>().Single(b=>b.Tag?.ToString()==key).FontWeight==FontWeights.Bold;
            Check(Selected("Тренды"),"Trending feed highlights Trends before opening a profile");
            await window.ShowProfile("owner");await Capture("profile-desktop.png");
            Check(Selected("Мой профиль")&&!Selected("Тренды"),"Own profile highlights My profile and clears the previous feed selection");
            window.Back();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(Selected("Тренды")&&!Selected("Мой профиль"),"Back restores the previous feed highlight");
            await window.ShowProfile("another-user");Check(!Selected("Мой профиль")&&!Selected("Тренды"),"Another user's profile does not highlight My profile or the stale feed");
            await window.ShowProfile("owner");await Capture("profile-desktop.png");
            var texts=Visuals<TextBlock>(window.FeedPanel).Select(x=>x.Text).ToList();Check(texts.Contains("Тестовый лис")&&texts.Any(t=>t.Contains("1977"))&&texts.Contains("Алиса")&&texts.Contains("Тестовая фурсона")&&texts.Contains("Комментарий из тестовых данных"),"Profile renders identity, counters, comment, fursona and following previews");
            Check(writes==0,"Viewing a profile never edits the account");
            var editor=window.CreateProfileEditor(edit);var task=editor.ShowDialog();await Dispatcher.Yield(DispatcherPriority.Loaded);window.MobileRoot.UpdateLayout();
            Check(Visuals<TextBox>(editor).Count()==3,"Editor exposes name, username and bio fields");
            var fields=Visuals<TextBox>(editor).ToList();var name=fields.First(x=>x.MaxLength==20);var bio=fields.First(x=>x.MaxLength==1000);var variant=Visuals<System.Windows.Controls.Primitives.ToggleButton>(editor).Single();
            await Capture("profile-editor.png");await Capture("profile-editor-narrow.png",440,820);
            var saveButton=Visuals<Button>(editor).Single(b=>b.Content?.ToString()?.Contains("✓")==true);var saveBounds=saveButton.TransformToAncestor(window.MobileRoot).TransformBounds(new Rect(saveButton.RenderSize));Check(saveBounds.Right<=window.MobileRoot.ActualWidth&&saveButton.ActualWidth>=80,"Save remains visible inside a narrow desktop window");
            await Capture("profile-editor.png");
            name.Text="Новое имя";variant.IsChecked=true;Check(name.Text=="Вечерний лис"&&bio.Text=="Взрослое описание","Switching editor variant loads its own values");bio.Text+=" — черновик";variant.IsChecked=false;Check(name.Text=="Новое имя","Switching back preserves unsaved text");
            var save=Visuals<Button>(editor).Single(b=>b.Content?.ToString()?.Contains("✓")==true);save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(writes==1&&sent.S("dn")=="Новое имя"&&sent.L("z")==204&&!sent.B("ad"),"Save sends one confirmed editProfile3 request for the selected variant");
            name.Text="После ошибки";reject=true;save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(name.Text=="После ошибки"&&!task.IsCompleted,"A server save error retains the editor and entered text");reject=false;
            window.Back();await Dispatcher.Yield(DispatcherPriority.Loaded);Check(!task.IsCompleted&&Visuals<Button>(editor).Any(b=>b.Content?.ToString()=="Продолжить редактирование"),"Back with unsaved text opens an inline discard prompt");
            await Capture("profile-editor-discard.png");
            editor.DialogResult=false;await task;await window.ShowProfilePeople("owner",true);Check(requests.Last().data.B("f")&&requests.Last().data.S("u")=="owner","Following list uses getFollowers with f=true and the requested user");
            await window.ShowProfilePeople("owner",false);Check(!requests.Last().data.B("f"),"Followers list uses f=false");
            profile["q"]=true;profile["c"]=true;window.FeedPanel.Children.Clear();window.RenderProfile(profile,profile["u"]!,false);texts=Visuals<TextBlock>(window.FeedPanel).Select(x=>x.Text).ToList();Check(texts.Contains("Избранное скрыто владельцем")&&texts.Contains("Комментарии скрыты владельцем"),"Private favorites and comments show privacy placeholders");
            var bitmap=new RenderTargetBitmap(40,20,96,96,PixelFormats.Pbgra32);var visual=new DrawingVisual();using(var ctx=visual.RenderOpen())ctx.DrawRectangle(Brushes.Coral,null,new Rect(0,0,40,20));bitmap.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));string path=Path.Combine(directory,"profile-image-test.png");using(var stream=File.Create(path))png.Save(stream);
            byte[] jpeg=ProfileJpeg(path,true);var decoded=BitmapDecoder.Create(new MemoryStream(jpeg),BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];Check(decoded.PixelWidth==decoded.PixelHeight,"Avatar preparation center-crops the selected image to a square");
            await api.SetProfileImage(jpeg,true,true);var upload=requests.Last();Check(upload.path.EndsWith("/setProfileIcon3")&&upload.data.B("i")&&upload.data.B("a")&&upload.data?["h"].S("__type")=="File","Avatar upload sends a Parse File and the exact icon/adult flags to the mock server");
            await api.RemoveProfileImage(false,false);Check(!requests.Last().data.B("i")&&!requests.Last().data.B("a")&&requests.Last().data.S("u")=="owner","Cover removal sends the current owner and the correct variant flags");
            var editorRun=window.Run(window.EditProfile);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(window.busy&&window.activeDialog is not null,"Regression opens profile editor through the real busy action wrapper");
            var actualBack=Visuals<Button>(window.activeDialog!).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ProfileEditorBack");actualBack.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await editorRun.WaitAsync(TimeSpan.FromSeconds(5));
            Check(window.activeDialog is null&&!window.busy,"Profile toolbar Back exits while the opening action is still busy");
            editorRun=window.Run(window.EditProfile);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);var actualEditor=window.activeDialog!;var actualName=Visuals<TextBox>(actualEditor).Single(t=>t.MaxLength==20);actualName.Text="Сохранить и выйти";int beforeWrites=writes;
            Visuals<Button>(actualEditor).Single(b=>b.Content?.ToString()?.Contains("✓")==true).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await editorRun.WaitAsync(TimeSpan.FromSeconds(5));
            Check(writes==beforeWrites+1&&window.activeDialog is null&&!window.busy,"Successful save closes the profile editor and releases the opening action");
        }
        finally{window.Close();}
    }
}
