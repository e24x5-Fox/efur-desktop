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

internal sealed class FakeStartupEntry:IStartupEntry
{
    internal string? Value;internal int Writes,Deletes;
    public string? Read()=>Value;
    public void Write(string command){Value=command;Writes++;}
    public void Delete(){Value=null;Deletes++;}
}
public partial class MainWindow
{
    internal static async Task RunWindowsClientTests(List<string> log,string directory)
    {
        void Check(bool value,string title){if(!value)throw new Exception(title);log.Add("PASS "+title);}
        static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject
        {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T match)yield return match;foreach(var item in Visuals<T>(child))yield return item;}}
        var narrow=WindowGeometry.Fit(440,820,new Size(360,550),new Size(1920,1080));Check(narrow==new Size(440,820),"Saved narrow window keeps its width and aspect ratio");
        var fitted=WindowGeometry.Fit(1600,1000,new Size(360,550),new Size(1000,800));Check(fitted==new Size(1000,625),"A smaller screen scales saved window dimensions proportionally");
        var invalid=WindowGeometry.Fit(double.NaN,double.PositiveInfinity,new Size(360,550),new Size(1920,1080));Check(invalid==new Size(1280,860),"Invalid saved dimensions fall back to usable defaults");
        var geometry=new MainWindow(false);
        try
        {
            geometry.WindowStartupLocation=WindowStartupLocation.Manual;geometry.Left=-20000;geometry.Top=-20000;geometry.ShowInTaskbar=false;geometry.ShowActivated=false;geometry.Width=440;geometry.Height=650;geometry.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            geometry.CaptureWindowSize();Check(geometry.preferences.WindowWidth==440&&geometry.preferences.WindowHeight==650&&!geometry.preferences.WindowMaximized,"Normal window records both dimensions without a forced maximize state");
            string path=Path.Combine(directory,"window-geometry-"+Guid.NewGuid().ToString("N")+".json");geometry.preferences.Save(path);var saved=ClientPreferences.Load(path);Check(saved.WindowWidth==440&&saved.WindowHeight==650,"Window proportions survive saving and reloading preferences");
            geometry.Width=800;geometry.Height=600;geometry.preferences.WindowWidth=440;geometry.preferences.WindowHeight=650;geometry.RestoreWindowSize();Check(geometry.Width==440&&geometry.Height==650,"Restoring a phone-like window does not increase its width to 600");
            geometry.WindowState=WindowState.Maximized;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);geometry.CaptureWindowSize();Check(geometry.preferences.WindowMaximized&&Math.Abs(geometry.preferences.WindowWidth-440)<1&&Math.Abs(geometry.preferences.WindowHeight-650)<1,"Maximizing remembers the normal restore size separately");
            geometry.fullscreen=true;bool captured=geometry.CaptureWindowSize();Check(!captured&&geometry.preferences.WindowMaximized&&Math.Abs(geometry.preferences.WindowWidth-440)<1,"Temporary fullscreen cannot replace saved window proportions or maximize state");geometry.fullscreen=false;
            geometry.desktopRestoredState=WindowState.Maximized;geometry.WindowState=WindowState.Minimized;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);geometry.CaptureWindowSize();Check(geometry.preferences.WindowMaximized&&Math.Abs(geometry.preferences.WindowWidth-440)<1,"Minimizing retains the preceding maximized state and normal bounds");
        }
        finally{geometry.Close();}
        using(var fixture=new MessagingFixture())using(var api=new EfurApi(fixture,false))
        {
            await api.Login("fixture","fake",false);var chatWindow=new MainWindow(false,false,api);
            try
            {
                await chatWindow.ShowChats();await chatWindow.OpenChat(chatWindow.chatItems[0]);Check(chatWindow.messages.Count==2&&fixture.MessageRequests[0]==(true,-1),"Opening a chat requests the latest messages with Android n=true and renders them");
                long latest=chatWindow.messages.Values.Max(m=>m.Created);await chatWindow.LoadMessages();Check(fixture.MessageRequests[^1]==(true,latest),"Chat refresh requests messages newer than the latest displayed timestamp");
                long oldest=chatWindow.messages.Values.Min(m=>m.Created);await chatWindow.LoadMessages(older:true);Check(fixture.MessageRequests[^1]==(false,oldest),"Earlier messages use n=false and the oldest displayed timestamp");
                fixture.Role=-1;await chatWindow.OpenChat(chatWindow.chatItems[0]);Check(chatWindow.messages.Count==2&&!chatWindow.sendButton!.IsEnabled&&!chatWindow.messageInput!.IsEnabled,"A restricted role can display server-permitted history while sending stays disabled");
                var pointer=fixture.Message("pointer","Text");pointer["c"]="chat-test";Check(ChatMessage.From(pointer)?.ChatId=="chat-test","Message parsing accepts a chat reference without dropping the message text");
            }
            finally{chatWindow.Close();}
        }
        int purchaseReads = 0;
        var informationHandler = new TestHandler
        {
            Handle = request =>
            {
                string endpoint = request.RequestUri!.Segments[^1];
                string json = endpoint switch
                {
                    "login" => """{"objectId":"viewer","username":"viewer","sessionToken":"fixture-session","le":15,"p":{"iso":"2099-01-01T00:00:00Z"}}""",
                    "getStats" => """{"result":{"b":57397,"j":1200000000000,"e":1368}}""",
                    "getAbout" => """{"result":{"c":[{"w":"Fixture contributor","u":{"objectId":"author","username":"author"}}],"m":[{"w":"Fixture moderator","u":{"objectId":"moderator","username":"moderator"}}]}}""",
                    "getPurchases" => """{"result":[{"p":"level_up_5","q":1,"a":true}]}""",
                    _ => throw new InvalidOperationException(endpoint)
                };
                if (endpoint == "getPurchases") purchaseReads++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
            }
        };
        using (var informationApi = new EfurApi(informationHandler, false))
        {
            var informationWindow = new MainWindow(false, false, informationApi) { mode = "settings" };
            try
            {
                informationWindow.Width = 440;
                informationWindow.Height = 720;
                informationWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                informationWindow.Left = -20000;
                informationWindow.ShowActivated = false;
                informationWindow.ShowInTaskbar = false;
                informationWindow.Show();
                await informationWindow.ShowPremium();
                informationWindow.UpdateLayout();
                Check(purchaseReads == 0 && !Visuals<Button>(informationWindow.FeedPanel).Any(),
                    "Guest Premium opens without purchase requests or payment controls");
                informationWindow.Back();

                await informationApi.Login("viewer", "fixture", false);
                await informationWindow.ShowPremium();
                informationWindow.UpdateLayout();
                var premiumText = Visuals<TextBlock>(informationWindow.FeedPanel).Select(label => label.Text).ToArray();
                Check(purchaseReads == 1 && premiumText.Contains(T("Уровень аккаунта · 15", "Account level · 15")) &&
                    premiumText.Contains(T("Уровень +5", "Level +5")) && premiumText.Contains(T("Активирована", "Activated")),
                    "Signed-in Premium reads account level and purchase history");
                Check(Visuals<Button>(informationWindow.FeedPanel).Select(button => button.Content).SequenceEqual(
                    new[] { T("Обновить историю", "Refresh history") }),
                    "Signed-in Premium exposes only the purchase-history refresh action");
                informationWindow.Back();

                await informationWindow.ShowAbout();
                informationWindow.UpdateLayout();
                var aboutText = Visuals<TextBlock>(informationWindow.FeedPanel).Select(label => label.Text).ToArray();
                Check(aboutText.Contains("Fixture contributor") && aboutText.Contains("Fixture moderator") &&
                    aboutText.Contains(57397L.ToString("N0")),
                    "Information and support renders live statistics and both public role lists");
                informationWindow.Back();
                Check(informationWindow.mode == "settings", "Both information pages return to the previous page");
            }
            finally
            {
                informationWindow.Close();
            }
        }
        string prefsPath=Path.Combine(directory,"windows-preferences-test.json");var prefs=new ClientPreferences { LaunchMode="tray",WheelSpeed=2.25,CloseToTray=true,MinimizeToTray=true,SmoothScrolling=true,Animations=false,AutoLoadFeed=false };prefs.Save(prefsPath);var loaded=ClientPreferences.Load(prefsPath);
        Check(loaded.LaunchMode=="tray"&&loaded.WheelSpeed==2.25&&loaded.CloseToTray&&loaded.MinimizeToTray&&loaded.SmoothScrolling&&!loaded.Animations&&!loaded.AutoLoadFeed,"Windows-only preferences survive save and reload");
        File.WriteAllText(prefsPath,"{\"Theme\":\"dark\"}");loaded=ClientPreferences.Load(prefsPath);Check(loaded.Animations&&loaded.AutoLoadFeed&&!loaded.AutoStartWindows&&loaded.WheelSpeed==1,"Older preference files get compatible defaults without enabling startup");
        Check(ResolveLaunchMode(prefs,[])=="tray"&&ResolveLaunchMode(prefs,["--minimized"])=="minimized"&&ResolveLaunchMode(prefs,["--settings"])=="normal","Launch preference and explicit launch flags have predictable precedence");
        var entry=new FakeStartupEntry();string startupDir=Path.Combine(directory,"startup-test");var registration=new WindowsStartup(startupDir,entry);string exe=Path.Combine(directory,"eFur test.exe"),bat=Path.Combine(directory,"proxy launcher.bat");registration.Set(true,exe,bat);
        Check(entry.Writes==1&&entry.Value!.Length<=260&&entry.Value.Contains("-WindowStyle Hidden")&&File.ReadAllText(Path.Combine(startupDir,"launch-startup.ps1")).Contains("--startup"),"Startup registration uses a hidden launcher and supports the external proxy BAT");
        registration.Set(true,exe,bat);Check(entry.Writes==1,"An unchanged startup registration is not rewritten on launch");registration.Set(false,exe,bat);Check(entry.Value is null&&entry.Deletes==1,"Disabling startup removes only the application's own registration");
        Check(WindowsStartup.Script(@"C:\folder's name\eFur.exe",null).Contains("folder''s name"),"Startup script safely quotes paths containing spaces and apostrophes");
        Check(!WindowsStartup.Script(exe,null).Contains("-WindowStyle Hidden"),"Direct startup leaves the GUI launch mode to the application preferences");
        TaskCompletionSource<HttpResponseMessage>? pending=null;var handler=new TestHandler {Handle=req=>pending?.Task??throw new Exception("Unexpected feed request")};using var feedApi=new EfurApi(handler,false);var window=new MainWindow(false,false,feedApi);
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Width=1100;window.Height=760;window.Show();
            window.mode="feed";window.feed="getNewPosts3";window.cursor=1000;window.StatusBar.Visibility=Visibility.Collapsed;window.MoreButton.Visibility=Visibility.Visible;
            Post Fixture(string id)=>Post.From(new JsonObject { ["p"]=new JsonObject { ["objectId"]=id,["v"]=1,["g"]="Fixture",["u"]=new JsonObject { ["objectId"]="author" } },["d"]=999 })!;
            for(int i=0;i<14;i++){var post=Fixture("anchor"+i);window.seen.Add(post.Id);window.FeedPanel.Children.Add(new Border { Tag=post,Height=180,Margin=new(8),Background=Brush("#26272D") });}
            window.UpdateResponsiveLayout();window.UpdateLayout();window.FeedScroll.ScrollToVerticalOffset(700);window.UpdateLayout();var anchor=window.CaptureFeedAnchor()!;double top=anchor.Card.TransformToAncestor(window.FeedScroll).Transform(new Point()).Y;double height=window.FeedScroll.ViewportHeight;
            pending=new(TaskCreationOptions.RunContinuationsAsynchronously);var load=window.LoadFeed(false);await Dispatcher.Yield(DispatcherPriority.Loaded);window.UpdateLayout();Check(window.StatusBar.Visibility==Visibility.Collapsed&&Math.Abs(window.FeedScroll.ViewportHeight-height)<1,"Loading more posts does not show a status row or resize the feed viewport");
            pending.SetResult(new(HttpStatusCode.OK){Content=new StringContent("""{"result":[{"p":{"objectId":"appended","v":1,"g":"Another post","u":{"objectId":"author"}},"d":900}]}""")});await load;window.UpdateLayout();Check(Math.Abs(anchor.Card.TransformToAncestor(window.FeedScroll).Transform(new Point()).Y-top)<1,"Appending posts retains the visible card's screen position");
            var metadata = new Post(new JsonObject { ["objectId"] = "metadata", ["r"] = 0,
                ["t"] = new JsonArray("fox", "illustration"), ["cw"] = new JsonArray(44) }, false, 0) { Revealed = true };
            window.FeedPanel.Children.Add(window.PostCard(metadata));
            window.UpdateLayout();
            Check(Visuals<TextBlock>(window.FeedPanel).Any(label => label.Text.Contains("#fox") && label.Text.Contains("#illustration")) &&
                Visuals<TextBlock>(window.FeedPanel).Any(label => label.Text.Contains("Безопасное")) &&
                Visuals<TextBlock>(window.FeedPanel).Any(label => label.Text.Contains("44")),
                "Feed cards show tags, safety rating and a readable fallback for an unknown warning");
            window.FeedPanel.Children.RemoveAt(window.FeedPanel.Children.Count - 1);

            var monitor = new ApiShapeMonitor();
            monitor.CheckFeed("fixture", JsonNode.Parse("""[{"p":{"objectId":"valid","r":0}},{"p":{"objectId":"bad","t":"fox","cw":[{}]}}]"""));
            Check(monitor.Reports().Single().Issues.Order().SequenceEqual(new[] { "post.cw[]", "post.t[]" }),
                "API diagnostics flag unexpected tag and warning shapes while allowing omitted optional fields");
            monitor.CheckFeed("fixture", JsonNode.Parse("[]"));
            Check(monitor.Reports().Single().Issues.Length == 0, "A valid empty API page clears old shape warnings");

            monitor.CheckContentDefinitions(JsonNode.Parse("""{"results":[{"i":0,"d":[]},{"i":1,"d":[]}]}"""));
            Check(monitor.Reports().All(report => report.Issues.Length == 0),
                "Normal guest responses may omit the sensitive definition group");

            pending = null;
            int countBeforeReselect = window.FeedPanel.Children.Count;
            double offsetBeforeReselect = window.FeedScroll.VerticalOffset;
            await window.NavigateFeed("getNewPosts3", "Новое");
            Check(window.FeedPanel.Children.Count == countBeforeReselect && window.FeedScroll.VerticalOffset == offsetBeforeReselect,
                "Selecting the current sidebar feed keeps its cards and position without a network request");

            pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var automatic = new CancellationTokenSource())
            {
                window.automaticFeedLoad = automatic;
                var background = window.LoadFeed(false, automatic.Token);
                bool userActionRan = false;
                await window.Run(() => { userActionRan = true; return Task.CompletedTask; });
                pending.TrySetResult(new(HttpStatusCode.OK) { Content = new StringContent("""{"result":[{"p":{"objectId":"stale","v":1,"g":"Stale post","u":{"objectId":"author"}},"d":800}]}""") });
                try { await background; } catch (OperationCanceledException) { }
                window.automaticFeedLoad = null;
                Check(userActionRan && automatic.IsCancellationRequested && !window.seen.Contains("stale"),
                    "A user action takes priority over a pending automatic page and discards its result");
            }

            anchor=window.CaptureFeedAnchor()!;top=anchor.Top;((Border)window.FeedPanel.Children[0]).Height+=250;window.UpdateLayout();window.RestoreFeedAnchor(anchor);Check(Math.Abs(anchor.Card.TransformToAncestor(window.FeedScroll).Transform(new Point()).Y-top)<1,"Growing media above the viewport preserves the current post anchor");
            window.preferences.WheelSpeed=1;window.FeedScroll.ScrollToVerticalOffset(400);window.UpdateLayout();window.ApplyDesktopWheel(window.FeedScroll,-120,48);window.UpdateLayout();double normal=window.FeedScroll.VerticalOffset;
            window.preferences.WheelSpeed=2;window.FeedScroll.ScrollToVerticalOffset(400);window.UpdateLayout();window.ApplyDesktopWheel(window.FeedScroll,-120,48);window.UpdateLayout();Check(Math.Abs(normal-448)<1&&Math.Abs(window.FeedScroll.VerticalOffset-496)<1,"Wheel speed changes pixel movement without changing the scroll position unexpectedly");
            window.preferences.WheelSpeed=.5;window.FeedScroll.ScrollToVerticalOffset(400);window.UpdateLayout();window.ApplyDesktopWheel(window.FeedScroll,-60,48);window.UpdateLayout();Check(Math.Abs(window.FeedScroll.VerticalOffset-412)<1,"High-resolution wheel deltas retain fractional speed scaling");
            window.preferences.AutoLoadFeed=false;window.preferences.Transient=false;window.ScheduleFeedPrefetch();Check(!window.feedPrefetch.IsEnabled,"Manual-loading preference keeps automatic feed prefetch disabled");window.preferences.Transient=true;
            await window.ShowWindowsSettings();window.UpdateLayout();Check(Visuals<TextBlock>(window.FeedPanel).Any(t=>t.Text.Contains("Скорость колеса"))&&Visuals<Slider>(window.FeedPanel).Any(s=>s.Minimum==.25&&s.Maximum==4),"Windows settings expose a separate page with the wheel speed control");
            Check(window.DrawerItems.Children.OfType<Button>().Single(b=>b.Tag?.ToString()=="Настройки").FontWeight==FontWeights.Bold,"Windows application settings keep the Settings navigation item selected");
            window.preferences.Animations=false;window.ApplyDesktopMotion();var transitions=Visuals<FrameworkElement>(window.FeedPanel).SelectMany(e=>VisualStateManager.GetVisualStateGroups(e).OfType<VisualStateGroup>()).SelectMany(g=>g.Transitions.OfType<VisualTransition>()).ToList();Check(transitions.Count>0&&transitions.All(t=>t.GeneratedDuration.TimeSpan==TimeSpan.Zero),"Disabling interface animations also disables button transitions");window.preferences.Animations=true;window.ApplyDesktopMotion();
            var bitmap=new RenderTargetBitmap((int)window.MobileRoot.ActualWidth,(int)window.MobileRoot.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window.MobileRoot);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(directory,"windows-settings.png")))png.Save(file);
        }
        finally{window.preferences.Transient=true;window.Close();}
        foreach(string launch in new[]{"tray","minimized"})
        {
            var shell=new MainWindow(false);shell.preferences.LaunchMode=launch;shell.WindowStartupLocation=WindowStartupLocation.Manual;shell.Left=-20000;shell.Top=-20000;shell.ShowActivated=false;shell.SetupWindowsShell();shell.PrepareDesktopLaunch([]);
            try
            {
                shell.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if(launch=="tray")
                {
                    Check(shell.tray?.Available==true&&!shell.IsVisible&&!shell.ShowInTaskbar,"Tray launch creates a native tray icon and hides the main window");shell.RestoreFromTray(false);Check(shell.IsVisible&&shell.ShowInTaskbar&&shell.WindowState!=WindowState.Minimized,"The tray can restore a usable taskbar window");
                    shell.preferences.CloseToTray=true;shell.Close();Check(!shell.IsVisible&&shell.tray?.Available==true,"Close-to-tray keeps the process available through its tray icon");shell.RestoreFromTray(false);
                }
                else Check(shell.WindowState==WindowState.Minimized&&shell.ShowInTaskbar,"Minimized launch remains available on the Windows taskbar");
                shell.exitRequested=true;shell.Close();Check(shell.tray is null,"Explicit exit disposes the native tray icon");
            }
            finally{shell.exitRequested=true;shell.Close();}
        }
    }
}
