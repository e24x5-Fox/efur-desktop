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
    internal static async Task RunReadabilityTests(List<string> log,string directory)
    {
        void Check(bool value,string name) { if(!value)throw new Exception(name);log.Add("PASS "+name); }
        static IEnumerable<T> Visuals<T>(DependencyObject parent) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) { var child=VisualTreeHelper.GetChild(parent,i);if(child is T match)yield return match;foreach(var value in Visuals<T>(child))yield return value; }
        }
        int deletes=0;var handler=new TestHandler();handler.Handle=request=>
        {
            string path=request.RequestUri!.AbsolutePath;
            if(path.EndsWith("/login"))return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent("{\"objectId\":\"owner\",\"username\":\"fixture\",\"sessionToken\":\"fake-not-real\"}") });
            if(path.EndsWith("/functions/deletePost")) { deletes++;return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent("{\"result\":true}") }); }
            throw new Exception("Unexpected readability test request");
        };
        using var api=new EfurApi(handler,false);await api.Login("fixture","fake",false);var window=new MainWindow(false,false,api);
        Post Fixture(string id,string author)=>Post.From(new JsonObject { ["p"]=new JsonObject { ["objectId"]=id,["v"]=1,["f"]="Читаемая публикация",["g"]="Основной текст публикации с удобным межстрочным интервалом.",["i"]=string.Join("\n",Enumerable.Range(1,14).Select(i=>"Строка описания "+i+". Нажатие на весь этот текст раскрывает и скрывает описание.")),["u"]=new JsonObject { ["objectId"]=author,["dn"]="Тестовый автор" } },["d"]=10 })!;
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Show();
            var own=Fixture("own","owner");var other=Fixture("other","other-author");
            var first=(FrameworkElement)window.PostCard(own);var second=(FrameworkElement)window.PostCard(other);window.FeedPanel.Children.Add(first);window.FeedPanel.Children.Add(second);
            window.DesktopSnapshot(Path.Combine(directory,"readable-feed.png"));
            var firstBounds=first.TransformToAncestor(window.FeedPanel).TransformBounds(new Rect(first.RenderSize));var secondBounds=second.TransformToAncestor(window.FeedPanel).TransformBounds(new Rect(second.RenderSize));
            Check(secondBounds.Top-firstBounds.Bottom>=20,"Posts have a visible gap of at least twenty pixels");
            var description=Visuals<Button>(first).Single(button=>button.Tag?.ToString()=="post-description");
            var body=Visuals<TextBlock>(description).Single(text=>text.Tag is TranslationView view && view.Field=="i");
            double collapsed=body.ActualHeight;
            bool DescriptionHit(Point point)
            {
                var result=VisualTreeHelper.HitTest(description,point)?.VisualHit;
                while(result is not null) { if(ReferenceEquals(result,description))return true;result=VisualTreeHelper.GetParent(result); }return false;
            }
            Point bodyPoint=body.TransformToAncestor(description).Transform(new Point(Math.Max(1,body.ActualWidth/2),Math.Min(30,body.ActualHeight/2)));
            Check(DescriptionHit(bodyPoint) && DescriptionHit(new Point(description.ActualWidth-5,description.ActualHeight/2)),"Description text and its empty edge belong to the same clickable toggle");
            description.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));window.MobileRoot.UpdateLayout();
            Check(body.ActualHeight>collapsed+44,"Clicking the description reveals the full text");
            description.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));window.MobileRoot.UpdateLayout();
            Check(body.ActualHeight<=collapsed+1,"The same description area collapses the text again");
            string[] icons=["following","new","trending","discover","person","chats","notifications","news","settings","premium","shield","support"];
            var sheet=new System.Windows.Controls.Primitives.UniformGrid { Columns=6,Background=Brush("#171B20") };
            foreach(string icon in icons)
            {
                var glyph=window.Glyph(icon);glyph.Measure(new Size(24,24));glyph.Arrange(new Rect(0,0,24,24));glyph.UpdateLayout();
                var bitmap=new RenderTargetBitmap(24,24,96,96,PixelFormats.Pbgra32);bitmap.Render(glyph);byte[] pixels=new byte[24*24*4];bitmap.CopyPixels(pixels,96,0);int ink=0;bool touches=false;
                for(int y=0;y<24;y++)for(int x=0;x<24;x++)if(pixels[(y*24+x)*4+3]>20) { ink++;if(x==0||y==0||x==23||y==23)touches=true; }
                Check(ink>10&&!touches,"Sidebar vector fits its viewport without clipping: "+icon);
                sheet.Children.Add(new Border { Width=56,Height=56,Child=window.Glyph(icon,28),Padding=new Thickness(12) });
            }
            sheet.Measure(new Size(336,112));sheet.Arrange(new Rect(0,0,336,112));sheet.UpdateLayout();var sprite=new RenderTargetBitmap(336,112,96,96,PixelFormats.Pbgra32);sprite.Render(sheet);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(sprite));using(var file=File.Create(Path.Combine(directory,"sidebar-icons.png")))png.Save(file);
            Check(window.DrawerItems.Children.OfType<Button>().All(button=>button.Height-button.Padding.Top-button.Padding.Bottom>=24),"Pinned sidebar rows reserve the full icon height after padding");
            var ownDelete=Visuals<Button>(first).Single(button=>button.Tag is QuickDeleteView);
            Check(ownDelete.Visibility==Visibility.Collapsed && !Visuals<Button>(second).Any(button=>button.Tag is QuickDeleteView),"Quick-delete buttons are off by default and absent on other users' posts");
            window.preferences.QuickDeleteMode=true;window.RefreshQuickDeleteActions();Check(ownDelete.Visibility==Visibility.Visible,"Quick-delete mode exposes the own-post trash action without reloading the feed");
            ownDelete.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.Loaded);Check(window.activeDialog is not null && deletes==0,"Quick-delete still asks for confirmation before any server mutation");window.Back();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(deletes==0 && !own.LocallyDeleted,"Cancelling quick-delete retains the post and sends no request");
            window.preferences.QuickDeleteMode=false;window.RefreshQuickDeleteActions();Check(ownDelete.Visibility==Visibility.Collapsed,"Quick-delete mode can be switched off immediately");
            string folder=Path.Combine(Path.GetTempPath(),"efur-quick-mode-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);string pref=Path.Combine(folder,"preferences.json");
            try { var preferences=new ClientPreferences { QuickDeleteMode=true };preferences.Save(pref);Check(ClientPreferences.Load(pref).QuickDeleteMode,"Quick-delete preference survives save and reload"); }finally { File.Delete(pref);Directory.Delete(folder); }
            Palette.Apply("light");window.DesktopSnapshot(Path.Combine(directory,"readable-feed-light.png"));Palette.Apply("dark");
        }
        finally { Palette.Apply("dark");window.Close(); }
    }
}
