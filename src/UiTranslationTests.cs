using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunUiTranslationTests(List<string> log,string directory)
    {
        void Check(bool value,string name) { if(!value)throw new Exception(name);log.Add("PASS "+name); }
        static IEnumerable<T> Visuals<T>(DependencyObject parent) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) { var child=VisualTreeHelper.GetChild(parent,i);if(child is T found)yield return found;foreach(var item in Visuals<T>(child))yield return item; }
        }
        static void Render(FrameworkElement element,string path,double width,double height)
        {
            element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)width,(int)height,96,96,PixelFormats.Pbgra32);bitmap.Render(element);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(path);png.Save(file);
        }
        var calls=new List<string>();
        string mixed="Больше музыки можно найти здесь.\r\nMore music can be found here.\r\nhttps://suno.com/@e24x5\r\nНАЖМИ НА МЕНЯ, CLICK ON ME";
        string output=await PostTextTranslation.Translate(mixed,"ru",text=> { calls.Add(text);return Task.FromResult("RU["+text+"]"); });
        Check(output.StartsWith("Больше музыки можно найти здесь.\r\n") && output.Contains("RU[More music can be found here.]") && output.Contains("НАЖМИ НА МЕНЯ, RU[CLICK ON ME]"),"Mixed post text preserves Russian and translates adjacent English fragments");
        Check(output.Contains("https://suno.com/@e24x5") && output.Count(ch=>ch=='\n')==3 && !calls.Any(text=>text.Contains("http") || text.Any(ch=>ch>='А'&&ch<='я')),"Translation keeps links and exact line breaks out of requests");
        calls.Clear();output=await PostTextTranslation.Translate("More music can be found here.","en",text=> { calls.Add(text);return Task.FromResult("altered"); });
        Check(output=="More music can be found here." && calls.Count==0,"Existing English sentence stays unchanged for English UI");
        calls.Clear();output=await PostTextTranslation.Translate("Добрий день","ru",text=> { calls.Add(text);return Task.FromResult("Добрый день"); });
        Check(output=="Добрый день" && calls.Count==1,"Sharing a Cyrillic script alone does not classify a foreign phrase as Russian");
        bool fail=false;var requests=new List<(string Text,string Target)>();var handler=new TestHandler();
        handler.Handle=async request=>
        {
            if(request.RequestUri!.AbsolutePath!="/translate")throw new Exception("Unexpected UI test request");
            var body=JsonNode.Parse(await request.Content!.ReadAsStringAsync());string text=body.S("q"),target=body.S("target");requests.Add((text,target));
            if(fail && text=="Foreign body")return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content=new StringContent("{\"error\":\"synthetic failure\"}") };
            bool cyrillic=text.Any(ch=>ch>='А'&&ch<='я');
            var reply=new JsonObject { ["translatedText"]=target.ToUpperInvariant()+"["+text+"]",["detectedLanguage"]=new JsonObject { ["language"]=cyrillic?"ru":"en" } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(reply.ToJsonString()) };
        };
        using var api=new EfurApi(handler,false);
        Check(await api.Translate("Keep THIS exact spacing!","en")=="Keep THIS exact spacing!","Server language detection preserves original text when it already matches the target");requests.Clear();
        static Post Fixture(string id)=>Post.From(new JsonObject { ["p"]=new JsonObject { ["objectId"]=id,["v"]=1,["f"]="Привет мир",["g"]="НАЖМИ НА МЕНЯ, CLICK ON ME",["i"]="Описание на русском.\nMore music can be found here.",["u"]=new JsonObject { ["dn"]="Test author",["objectId"]="fixture-author" } },["d"]=10 })!;
        var window=new MainWindow(false,false,api);var first=Fixture("first");var second=Fixture("second");string original=first.Data.ToJsonString();
        try
        {
            window.FeedPanel.Children.Add(window.PostCard(first));window.FeedPanel.Children.Add(window.PostCard(second));
            int windowCount=Application.Current.Windows.Count;await window.TranslatePost(first);window.DesktopSnapshot(Path.Combine(directory,"translation-inline.png"),900,700);
            Check(window.PostField(first,"g")=="НАЖМИ НА МЕНЯ, RU[CLICK ON ME]" && window.PostField(second,"g")==second.Data.S("g"),"Translation replaces only the selected post in the feed");
            Check(first.Data.ToJsonString()==original && first.Author.Name()=="Test author" && window.activeDialog is null && Application.Current.Windows.Count==windowCount,"Inline translation changes no source fields, author or windows");
            Check(window.PostField(first,"f")=="Привет мир" && window.PostField(first,"i").StartsWith("Описание на русском.\n"),"Already Russian title and description remain byte-for-byte unchanged");
            int count=requests.Count;await window.TranslatePost(first);Check(window.PostField(first,"g")==first.Data.S("g") && requests.Count==count,"Original toggle restores exact source without another request");
            await window.TranslatePost(first);Check(window.IsTranslated(first) && requests.Count==count,"Cached translation toggles back without new requests");
            fail=true;var failed=Fixture("failed");failed.Data["f"]="Foreign title";failed.Data["g"]="Foreign body";
            try { await window.TranslatePost(failed);throw new Exception("Expected translation error"); }catch(ApiException) { }
            Check(!window.IsTranslated(failed) && window.PostField(failed,"f")=="Foreign title","Failed translation does not partially replace the post");fail=false;
            window.preferences.Language="en";Locale.Language="en";requests.Clear();await window.TranslatePost(second);
            Check(requests.Count>0 && requests.All(request=>request.Target=="en") && window.PostField(second,"g").EndsWith("CLICK ON ME"),"Target follows interface language and existing English fragments stay unchanged");
            window.preferences.Language="ru";Locale.Language="ru";window.RefreshTranslatedViews();
            window.DesktopSnapshot(Path.Combine(directory,"drawer-wide.png"));window.sidebarHidden=true;window.UpdateResponsiveLayout();
            Check(window.DrawerOverlay.Visibility==Visibility.Collapsed,"Desktop sidebar can be hidden");
            window.DesktopSnapshot(Path.Combine(directory,"drawer-narrow-closed.png"),440,700);window.AnimateDrawer(true);window.UpdateResponsiveLayout();
            Check(window.drawerOpen && window.DrawerOverlay.Visibility==Visibility.Visible,"Hidden desktop state does not prevent opening the narrow drawer");
            window.DesktopSnapshot(Path.Combine(directory,"drawer-narrow-open.png"),500,650);
            Check(window.drawerOpen && window.DrawerOverlay.Visibility==Visibility.Visible && ((TranslateTransform)window.DrawerSurface.RenderTransform).X==0,"Open narrow drawer survives window resizing with no stale transform");
            window.busy=true;window.Back();window.busy=false;Check(!window.drawerOpen,"Back closes the drawer even while a request is busy");
            window.preferences.Transient=false;
            try
            {
                window.AnimateDrawer(true);await Task.Delay(40);window.AnimateDrawer(false);await Task.Delay(40);window.AnimateDrawer(true);await Task.Delay(260);
                Check(window.drawerOpen && window.DrawerOverlay.Visibility==Visibility.Visible && Math.Abs(((TranslateTransform)window.DrawerSurface.RenderTransform).X)<1,"Rapid drawer toggling settles at the requested open state");
                window.AnimateDrawer(false);window.sidebarHidden=false;window.DesktopSnapshot(Path.Combine(directory,"drawer-restored.png"));await Task.Delay(260);
                Check(window.desktopLayout && window.DrawerOverlay.Visibility==Visibility.Visible && window.NavigationColumn.Width.Value==272,"A cancelled close animation cannot hide the pinned desktop sidebar");
            }
            finally { window.preferences.Transient=true; }
            foreach (string language in Locale.Languages.Keys)
            {
                Locale.Language = language;
                var overflow = window.BuildOverflowMenu().Items.OfType<MenuItem>().Select(item => item.Header.ToString()!).ToArray();
                Check(overflow.Length >= 7 && (language is "ru" or "uk" || overflow.All(label =>
                    !label.Any(ch => ch >= '\u0400' && ch <= '\u04ff'))), "Overflow follows the interface language: " + language);
                if (language == "es")
                {
                    Check(overflow.Contains("Pantalla completa · F11") && overflow.Contains(Locale.Get("refresh"))
                        && overflow.Contains(Locale.Get("search")) && overflow.Contains(Locale.Get("about")),
                        "Spanish overflow uses the translated refresh, search, fullscreen and about labels");
                }
            }
            Locale.Language = "ru";
            foreach(string theme in new[]{"light","dark"})
            {
                Palette.Apply(theme);
                var menu=new ContextMenu();foreach(string title in new[]{"Обновить","Поиск","Настройки"})menu.Items.Add(new MenuItem { Header=title });
                Render(menu,Path.Combine(directory,"menu-"+theme+".png"),280,132);
                var foreground=((SolidColorBrush)menu.Foreground).Color;var background=((SolidColorBrush)menu.Background).Color;
                Check(Math.Abs(foreground.R-background.R)>100 && Math.Abs(foreground.G-background.G)>100,"Context menu uses contrasting theme colors: "+theme);
                var entries=Visuals<MenuItem>(menu).ToList();Check(entries.Count==3 && entries.All(item=>Visuals<ContentPresenter>(item).Any(presenter=>presenter.Content?.ToString()==item.Header?.ToString())),"Context menu renders full headers without the native icon gutter: "+theme);
            }
            Palette.Apply("dark");
            var stack=new StackPanel();for(int i=0;i<30;i++)stack.Children.Add(new TextBlock { Text="Scrollable row "+i,Height=24 });
            var scroll=new ScrollViewer { Content=stack,Width=220,Height=140 };
            Render(scroll,Path.Combine(directory,"thin-scrollbar.png"),220,140);scroll.ScrollToBottom();scroll.UpdateLayout();
            var vertical=Visuals<ScrollBar>(scroll).Single(bar=>bar.Orientation==Orientation.Vertical);
            Check(scroll.VerticalOffset>0 && vertical.ActualWidth>=13.9 && vertical.ActualWidth<=14.1 && vertical.ViewportSize>0,"Default scroll viewer scrolls with a stable fourteen-pixel vertical hit target");
            var horizontal=new ScrollViewer { Content=new Border { Width=1000,Height=30 },Width=220,Height=80,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled };
            Render(horizontal,Path.Combine(directory,"horizontal-scrollbar.png"),220,80);horizontal.ScrollToRightEnd();horizontal.UpdateLayout();
            Check(horizontal.HorizontalOffset>0 && Visuals<ScrollBar>(horizontal).Single(bar=>bar.Orientation==Orientation.Horizontal).ActualHeight<=14.1,"Horizontal scrolling uses the expanded stable hit target too");
        }
        finally { window.preferences.Transient=true;Locale.Language="ru";Palette.Apply("dark");window.Close(); }
    }
}
