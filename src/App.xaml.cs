using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

public partial class App : Application
{
    public App()
    {
        System.Windows.Controls.ToolTipService.IsEnabledProperty.OverrideMetadata(typeof(FrameworkElement),new FrameworkPropertyMetadata(false,null,(_,_)=>false));
        System.Windows.Controls.ToolTipService.IsEnabledProperty.OverrideMetadata(typeof(FrameworkContentElement),new FrameworkPropertyMetadata(false,null,(_,_)=>false));
    }
    protected override void OnExit(ExitEventArgs e){AssetCaches.Shutdown();base.OnExit(e);}
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args.Contains("--cache-network-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunCacheNetworkTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--restricted-media-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunRestrictedMediaTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--proofing-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunProofingTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--media-experience-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunMediaExperienceTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--comments-notices-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunCommentsTests(results,Path.GetDirectoryName(target)!,e.Args.Contains("--headless"));await Efur.Desktop.MainWindow.RunDesktopNoticeTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--cache-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunCacheTests(results,Path.GetDirectoryName(target)!,!e.Args.Contains("--headless"));File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--discovery-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunDiscoveryTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--double-like-sidebar-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunDoubleLikeSidebarTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--smooth-avatar-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunSmoothAvatarTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--windows-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunWindowsClientTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--posting-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunProfileTests(results,Path.GetDirectoryName(target)!);await Efur.Desktop.MainWindow.RunPostingTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--profile-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try{await Efur.Desktop.MainWindow.RunProfileTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0);}catch(Exception ex){results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1);}return;
        }
        if(e.Args.Contains("--readability-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try { await Efur.Desktop.MainWindow.RunReadabilityTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0); }
            catch(Exception ex) { results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1); }
            return;
        }
        if(e.Args.Contains("--ui-translation-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try { await Efur.Desktop.MainWindow.RunUiTranslationTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0); }
            catch(Exception ex) { results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1); }
            return;
        }
        if(e.Args.Contains("--feed-mechanics-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try { await Efur.Desktop.MainWindow.RunFeedMechanicsTests(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0); }
            catch(Exception ex) { results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1); }
            return;
        }
        if(e.Args.Contains("--player-actions-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First();var results=new List<string>();
            try { await PlayerActionsTests.Run(results,Path.GetDirectoryName(target)!);File.WriteAllLines(target,results);Shutdown(0); }
            catch(Exception ex) { results.Add("FAIL "+ex);File.WriteAllLines(target,results);Shutdown(1); }
            return;
        }
        if(e.Args.Contains("--accounts-test"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            string target=e.Args.SkipWhile(x=>x!="--output").Skip(1).First(); var results=new List<string>();
            try { await AccountsTests.Run(results,Path.GetDirectoryName(target)!); File.WriteAllLines(target,results); Shutdown(0); }
            catch(Exception ex) { results.Add("FAIL "+ex); File.WriteAllLines(target,results); Shutdown(1); }
            return;
        }
        if (e.Args.Contains("--self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            string path = e.Args.SkipWhile(x => x != "--output").Skip(1).FirstOrDefault() ?? Path.Combine(AppContext.BaseDirectory, "test-results.txt");
            var log = new List<string>();
            try
            {
                await SelfTest.Run(log, e.Args.Contains("--skip-dpapi"));
                var window = new MainWindow(false);
                await window.SmokeLoad();
                var grid = (FrameworkElement)window.Content;
                grid.Margin = new Thickness(0);
                grid.Width = 440; grid.Height = 820;
                grid.Measure(new Size(440, 820)); grid.Arrange(new Rect(0, 0, 440, 820)); grid.UpdateLayout();
                var bitmap = new RenderTargetBitmap(440, 820, 96, 96, PixelFormats.Pbgra32); bitmap.Render(grid);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var file = File.Create(Path.ChangeExtension(path, ".png"))) encoder.Save(file);
                log.Add("PASS WPF main window loads live feed and renders offscreen");
                await window.SmokeScreens(Path.Combine(Path.GetDirectoryName(path)!, "mobile"));
                log.Add("PASS Mobile feed, drawer, profile, comments, login render; back preserves feed");
                await window.SmokeSettings(Path.Combine(Path.GetDirectoryName(path)!, "settings"));
                log.Add("PASS Settings, light/dark themes, English localization and content filter screen render");
                window.SmokeDesktopFeed(Path.Combine(Path.GetDirectoryName(path)!, "desktop-feed.png"));
                log.Add("PASS Wide layout removes phone-width limit and pins navigation");
                window.SmokeFeedSizing(Path.GetDirectoryName(path)!);
                log.Add("PASS Portrait previews fit wide, short and narrow windows without cropping; post widths stay bounded");
                await window.SmokeInline(log,Path.GetDirectoryName(path)!);
                await MessagingTests.Run(log,Path.GetDirectoryName(path)!);
                await AccountsTests.Run(log,Path.GetDirectoryName(path)!);
                await PlayerActionsTests.Run(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunFeedMechanicsTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunUiTranslationTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunReadabilityTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunProfileTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunPostingTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunWindowsClientTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunSmoothAvatarTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunDoubleLikeSidebarTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunDiscoveryTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunCacheTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunCommentsTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunDesktopNoticeTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunMediaExperienceTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunRestrictedMediaTests(log,Path.GetDirectoryName(path)!);
                await Efur.Desktop.MainWindow.RunCacheNetworkTests(log,Path.GetDirectoryName(path)!);
                window.Api.Dispose();
                File.WriteAllLines(path, log); Shutdown(0);
            }
            catch (Exception ex) { log.Add("FAIL " + ex); File.WriteAllLines(path, log); Shutdown(1); }
            return;
        }
        DispatcherUnhandledException += (_, args) =>
        {
            if(MainWindow is Efur.Desktop.MainWindow window)window.ShowAppError("Возникла ошибка. Попробуйте обновить ленту или перезапустить приложение.\n" + args.Exception.Message);
            args.Handled = true;
        };
        var main = new MainWindow(openSettings: e.Args.Contains("--settings"));
        main.PrepareDesktopLaunch(e.Args);
        main.Show();
    }
}

internal sealed class TestHandler : HttpMessageHandler
{
    public Func<HttpRequestMessage, Task<HttpResponseMessage>> Handle { get; set; } = _ => throw new InvalidOperationException();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Handle(request);
}
internal static class SelfTest
{
    private static void Check(bool condition, string name, List<string> log)
    { if (!condition) throw new Exception(name); log.Add("PASS " + name); }
    public static async Task Run(List<string> log, bool skipDpapi = false)
    {
        await SettingsTests(log);
        if (skipDpapi) log.Add("SKIP DPAPI under PowerShell Remoting; validate in interactive Windows user session.");
        else
        {
            byte[] plain = Encoding.UTF8.GetBytes("test session, not a real credential");
            byte[] encrypted = SessionStore.Protect(plain, true);
            Check(!plain.SequenceEqual(encrypted) && plain.SequenceEqual(SessionStore.Protect(encrypted, false)), "Windows DPAPI round trip", log);
        }
        var fixture = JsonNode.Parse("""{"p":{"objectId":"p1","f":"Title","i":"Text","u":{"dn":"Author"},"createdAt":"2026-01-01T00:00:00Z","r":0,"d1":{"f":"x.jpg"}},"f":true,"d":42}""")!;
        var post = Post.From(fixture)!;
        Check(post.Id == "p1" && post.Favorite && post.Cursor == 42 && post.Author.Name() == "Author" && !post.Sensitive, "Post mapping preserves author, favorite and pagination cursor", log);
        fixture["p"]!["cw"] = new JsonArray(3);
        Check(Post.From(fixture)!.Sensitive, "Content warning is preserved", log);
        var handler = new TestHandler();
        using (var mock = new EfurApi(handler, false))
        {
            handler.Handle = async req =>
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync())!;
                Check(req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/functions/getNewPosts3"), "Cloud endpoint and POST method", log);
                Check(body.L("z") == 204 && body.L("d") == 567 && body.L("r") == 0, "Cloud version, pagination and default rating", log);
                Check(!req.Headers.Contains("X-Parse-Session-Token"), "Guest request has no session token", log);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"result\":[]}") };
            };
            await mock.Feed("getNewPosts3", 567);
            handler.Handle = req => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"code\":101,\"error\":\"invalid login\"}") });
            try { await mock.Request("login", new() { ["username"] = "test@example.invalid", ["password"] = "fake" }); throw new Exception("Expected login failure"); }
            catch (ApiException ex) { Check(ex.Code == 101 && ex.Message.Contains("email"), "Login rejection is explained", log); }
        }
        using var api = new EfurApi(null, false);
        await api.Configure();
        var first = (await api.Feed("getNewPosts3")).Items().Select(Post.From).OfType<Post>().ToList();
        Check(first.Count > 0, "Live anonymous feed", log);
        var second = (await api.Feed("getNewPosts3", first[^1].Cursor)).Items().Select(Post.From).OfType<Post>().ToList();
        Check(second.Count > 0 && !second.Select(p => p.Id).Intersect(first.Select(p => p.Id)).Any(), "Live pagination returns distinct next page", log);
        var profile = await api.Cloud("getUserProfile3", new() { ["u"] = first[0].Author.S("objectId"), ["r"] = 0 });
        Check(profile?["u"].S("objectId") == first[0].Author.S("objectId"), "Live profile", log);
        var comments = await api.Cloud("getComments", new() { ["p"] = first[0].Id, ["d"] = -1 });
        log.Add("PASS Live comments response: " + (comments?.GetType().Name ?? "null"));
        var users = await api.Cloud("getUsers", new() { ["d"] = -1, ["o"] = 0 });
        Check(users.Items().Any(), "Live user discovery", log);
        try
        {
            await api.Cloud("searchPosts", new() { ["f"] = "art", ["d"] = -1, ["r"] = 0 });
            throw new Exception("Expected guest search restriction");
        }
        catch (ApiException ex) { Check(ex.Code == 142, "Live search correctly requires account login", log); }
        log.Add("Account login, favorites, following and comment submission require manual testing with the user's account. No account changes made by tests.");
    }
    private static async Task SettingsTests(List<string> log)
    {
        var post = Post.From(JsonNode.Parse("""{"p":{"objectId":"test-post","t":["Cat","digital_art"],"cf":[21],"cw":[7],"r":0}}""")!)!;
        var prefs = new ClientPreferences { Theme = "light", Language = "en" };
        var account = prefs.For("test-user"); account.BlockedTags = "#cat";
        Check(!account.Allows(post), "Tag blocking is exact and case insensitive", log);
        account.BlockedTags = "catfish"; Check(account.Allows(post), "Tag blocking does not match substrings", log);
        account.HiddenFlags.Add(21); Check(!account.Allows(post), "Disabled content flag filters the post", log);
        account.HiddenFlags.Clear(); Check(account.RequiresWarning(post), "Sensitive content starts hidden", log);
        account.EnabledSensitiveFlags.Add(7); Check(!account.RequiresWarning(post), "Explicitly enabled content warning is respected", log);
        Check(prefs.For("other-user").Allows(post) && prefs.For(null).Rating == 0, "Account preferences are isolated; guest rating stays safe", log);
        string directory = Path.Combine(Path.GetTempPath(), "efur-settings-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "preferences.json"); prefs.Save(path);
            var restored = ClientPreferences.Load(path);
            Check(restored.Theme == "light" && restored.Language == "en" && restored.For("test-user").EnabledSensitiveFlags.Contains(7), "Preferences survive save and reload", log);
            File.WriteAllText(path, "bad json"); Check(ClientPreferences.Load(path).Theme == "dark", "Invalid preferences fall back safely", log);
        }
        finally { if (File.Exists(Path.Combine(directory,"preferences.json"))) File.Delete(Path.Combine(directory,"preferences.json")); Directory.Delete(directory); }
        Palette.Apply("dark"); var surface = Palette.Brush("#171B20"); Palette.Apply("light"); Check(surface.Color == Colors.White, "Light theme updates existing brushes", log); Palette.Apply("dark");
        Locale.Language = "en"; Check(Locale.Get("settings") == "Settings", "APK English settings localization loads", log); Locale.Language = "ru";
        var handler = new TestHandler(); using var mock = new EfurApi(handler, false);
        handler.Handle = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"objectId\":\"test\",\"username\":\"unit@example.invalid\",\"sessionToken\":\"unit-test-not-a-real-session\"}") });
        await mock.Login("unit@example.invalid", "not-a-real-password", false);
        handler.Handle = req => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"result\":{\"cf\":[21],\"cw\":[7]}}") });
        var content = await mock.ContentPreferences(); Check(content?["cf"] is JsonArray && content?["cw"] is JsonArray, "Account content preferences response", log);
        foreach (bool sensitive in new[] { false, true })
        {
            handler.Handle = async req =>
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync())!;
                Check(req.RequestUri!.AbsolutePath.EndsWith("/functions/setContentPreference") && body.B("s") == !sensitive && body.B("e") && body.L("i") == 7 && req.Headers.Contains("X-Parse-Session-Token"), "Content preference request distinguishes standard/sensitive and authenticates", log);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"result\":true}") };
            };
            await mock.SetContentPreference(7, sensitive, true);
        }
        handler.Handle = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"code\":209,\"error\":\"Invalid session token\"}") });
        try { await mock.ContentPreferences(); throw new Exception("Expected expired session rejection"); }
        catch (ApiException ex) { Check(ex.Code == 209 && !mock.SignedIn, "Expired content session is rejected without writing real session files", log); }
    }
}
