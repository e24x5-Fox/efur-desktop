using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunPostingTests(List<string> log,string directory)
    {
        void Check(bool ok,string title){if(!ok)throw new Exception(title);log.Add("PASS "+title);}
        static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject
        {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T match)yield return match;foreach(var next in Visuals<T>(child))yield return next;}}
        var bitmap=new RenderTargetBitmap(80,40,96,96,PixelFormats.Pbgra32);var drawing=new DrawingVisual();using(var ctx=drawing.RenderOpen()){ctx.DrawRectangle(Brushes.SteelBlue,null,new Rect(0,0,40,40));ctx.DrawRectangle(Brushes.Coral,null,new Rect(40,0,40,40));}bitmap.Render(drawing);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));string path=Path.Combine(directory,"posting-image-test.png");using(var stream=File.Create(path))png.Save(stream);
        string gif=Path.Combine(directory,"posting-test.GIF");File.WriteAllBytes(gif,Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7"));string video=Path.Combine(directory,"posting-test.mp4");File.WriteAllBytes(video,[0,0,0,8,102,116,121,112]);
        var draft=new PostDraft { Owner="owner",Kind=PostKind.Story,Title="Story",Story="Fixture story",Description="Description",Artist="Artist",Source="https://example.invalid/source",Rating=1,Categories=[2,1],Content=[21],Warnings=[3],Tags=["#cat fox"],HideFromNew=true,DisableComments=true,PreventDownloads=true,Comic=true,ComicId="comic-fixture" };
        draft.Validate("owner");var payload=draft.Payload([]);Check(payload.L("u")==1&&payload.S("g")=="Fixture story"&&payload.S("i")=="Description"&&payload.S("e")=="Artist"&&payload.S("s")==draft.Source,"Story payload maps text, description, artist and source to the APK fields");
        Check(payload.L("r")==1&&payload["c"]!.ToJsonString()=="[1,2]"&&payload["t"]![0]!.ToString()=="cat_fox"&&payload.B("x")&&payload.B("dc")&&payload.B("l")&&payload.B("ic")&&payload.S("ci")=="comic-fixture","Post payload preserves categories, tags, rating, warnings and all four options");
        var poll=new PostDraft { Owner="owner",Kind=PostKind.Poll,Question="Question?",Options=["Yes","No"],MultipleVotes=true };poll.Validate("owner");payload=poll.Payload([]);Check(payload.L("u")==3&&payload["p"].S("q")=="Question?"&&payload["p"].B("v")&&payload["p"]!["o"]!.AsArray().Count==2,"Poll payload uses type 3, question, distinct options and multiple-vote flag");
        poll.Options=["Yes","Yes"];try{poll.Validate("owner");throw new Exception("Missing validation");}catch(ArgumentException){log.Add("PASS A poll rejects duplicate or missing answers before upload");}
        try{draft.Validate("another");throw new Exception("Missing isolation");}catch(ArgumentException){log.Add("PASS Posting refuses a draft from another account");}
        draft.Tags=[new string('a',51)];try{draft.Validate("owner");throw new Exception("Missing tag validation");}catch(ArgumentException){log.Add("PASS Tag length is checked before any network mutation");}draft.Tags=["fox"];
        var attachment=new PostAttachment { Path=path,Crop=[.5,0,.5,1] };byte[] crop=attachment.CroppedPng();var decoded=BitmapDecoder.Create(new MemoryStream(crop),BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];Check(decoded.PixelWidth==40&&decoded.PixelHeight==40,"Crop preparation preserves the manually selected pixel rectangle");
        var single=new PostDraft { Owner="owner",Kind=PostKind.Images,Attachments=[new(){Path=gif}] };Check(single.Payload([new(){["name"]="gif"}]).L("u")==2,"A single GIF uses APK post type 2");single.Attachments.Add(new(){Path=path});Check(single.Payload([new(){["name"]="gif"},new(){["name"]="png"}]).L("u")==6,"Multiple images use APK post type 6 without dropping file order");
        var clip=new PostDraft { Owner="owner",Kind=PostKind.Video,Attachments=[new(){Path=video}] };clip.Validate("owner");payload=clip.Payload([new(){["name"]="video"}],new(){["name"]="cover"});Check(payload.L("u")==4&&payload["v"].S("name")=="video"&&payload["j"].S("name")=="cover","Video uses type 4 with a Parse video file and optional cover");
        string storage = Path.Combine(directory, "posting-store-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storage);
        var store = new PostDraftStore(storage);
        string accountKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("owner")))[..24];
        string legacyPath = Path.Combine(storage, $"post-draft-{accountKey}.bin");
        File.WriteAllBytes(legacyPath, SessionStore.Protect(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(draft), true));
        var migrated = store.LoadAll("owner").Single();
        Check(migrated.Story == draft.Story && migrated.Id != Guid.Empty && !File.Exists(legacyPath),
            "The legacy single draft migrates into the library");
        byte[] encrypted = File.ReadAllBytes(Directory.GetFiles(storage, "*.bin").Single());
        Check(!Encoding.UTF8.GetString(encrypted).Contains(draft.Story), "Post drafts are protected with Windows DPAPI");
        var second = new PostDraft { Id = Guid.NewGuid(), Owner = "owner", Title = "Second", UpdatedAt = migrated.UpdatedAt.AddMinutes(1) };
        store.Save(second);
        Check(store.LoadAll("owner").Select(d => d.Id).SequenceEqual([second.Id, migrated.Id]) && store.LoadAll("other").Count == 0,
            "Multiple drafts are sorted by date and isolated by account");
        store.Delete(second);
        Check(store.LoadAll("owner").Single().Id == migrated.Id, "Discard removes only the chosen draft");

        var savedPreset = PostPreset.Capture("Story settings", draft);
        store.SavePresets("owner", [savedPreset]);
        var applied = new PostDraft { Kind = PostKind.Story, Attachments = [new() { Path = path }] };
        store.LoadPresets("owner").Single().ApplyTo(applied);
        Check(applied.Title == draft.Title && applied.Story == draft.Story && applied.Tags.SequenceEqual(draft.Tags) &&
            applied.Attachments.Single().Path == path && store.LoadPresets("other").Count == 0,
            "A saved preset fills fields, keeps attachments and is isolated by account");
        int uploads=0,commits=0;long quota=10, sizeQuota=100;string responseMode="success";JsonNode? sent=null;var marks=new List<(bool pending,bool done)>();TaskCompletionSource<bool>? hold=null;
        var uploadedMedia = new List<(string Route, string? Mime, byte[] Bytes)>();
        var handler=new TestHandler();handler.Handle=async req=>
        {
            string route=req.RequestUri!.AbsolutePath;if(route.EndsWith("/login"))return new(HttpStatusCode.OK){Content=new StringContent("""{"objectId":"owner","username":"fixture","sessionToken":"fake-posting"}""")};
            if(route.Contains("/files/")){uploadedMedia.Add((route, req.Content!.Headers.ContentType?.MediaType, await req.Content.ReadAsByteArrayAsync()));uploads++;return new(HttpStatusCode.Created){Content=new StringContent($$"""{"name":"fixture-{{uploads}}.png","url":"https://example.invalid/file"}""")};}
            var data=req.Content is null?null:JsonNode.Parse(await req.Content.ReadAsStringAsync());
            if(route.EndsWith("/getQuota2")){Check(data.S("v")=="a"&&data.L("z")==204,"Quota request matches Android v=a and z=204");return new(HttpStatusCode.OK){Content=new StringContent(new JsonObject { ["result"]=new JsonObject { ["q"]=quota,["m"]=sizeQuota,["r"]=30,["d"]=0 } }.ToJsonString())};}
            if(route.EndsWith("/getComics"))return new(HttpStatusCode.OK){Content=new StringContent("""{"result":[{"objectId":"comic-fixture","f":"Тестовый комикс"}]}""")};
            if(route.EndsWith("/createComic")){Check(data.S("f")=="Новый комикс","New comic uses the Android createComic title field");return new(HttpStatusCode.OK){Content=new StringContent("""{"result":"comic-new"}""")};}
            if(route.EndsWith("/createPost3")){commits++;sent=data;if(hold is not null)await hold.Task;if(responseMode=="timeout")throw new TaskCanceledException("fixture timeout");if(responseMode=="bad-json")return new(HttpStatusCode.OK){Content=new StringContent("not json")};if(responseMode=="reject")return new(HttpStatusCode.BadRequest){Content=new StringContent("""{"code":141,"error":"Fixture rejection"}""")};return new(HttpStatusCode.OK){Content=new StringContent("""{"result":"post-fixture"}""")};}
            throw new Exception("Unexpected posting fixture route: "+route);
        };
        using var api=new EfurApi(handler,false);await api.Login("fixture","fake",false);
        void Save(PostDraft value)=>marks.Add((value.MayHavePublished,value.ConfirmedPublished));
        var imageDraft=new PostDraft { Owner="owner",Kind=PostKind.Images,Title="Fixture image",Attachments=[new(){Path=path}] };
        await api.PublishPost(imageDraft,Save,_=>{},CancellationToken.None);Check(uploads==1&&commits==1&&sent.L("u")==0&&sent?["m"]?[0].S("__type")=="File"&&marks[0].pending&&marks[^1].done,"Publication uploads the file first and persists pending/confirmed markers around one createPost3 call");
        try{await api.PublishPost(imageDraft,Save,_=>{},CancellationToken.None);throw new Exception("Duplicate published");}catch(ArgumentException){Check(commits==1,"A confirmed draft cannot be published twice");}
        var blocked=new PostDraft { Owner="owner",Kind=PostKind.Images,Attachments=[new(){Path=path}] };quota=0;try{await api.PublishPost(blocked,Save,_=>{},CancellationToken.None);throw new Exception("Quota ignored");}catch(ApiException){Check(uploads==1&&commits==1,"Exhausted quota prevents both file upload and post creation");}quota=10;
        using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();try{await api.PublishPost(blocked,Save,_=>{},cancelled.Token);throw new Exception("Cancel ignored");}catch(OperationCanceledException){Check(commits==1,"Cancelling before publication sends no create request");}}
        responseMode="reject";try{await api.PublishPost(blocked,Save,_=>{},CancellationToken.None);throw new Exception("Rejection ignored");}catch(ApiException){Check(!blocked.MayHavePublished&&!blocked.ConfirmedPublished,"An explicit server rejection leaves an editable draft");}
        int previousUploads=uploads;responseMode="success";await api.PublishPost(blocked,Save,_=>{},CancellationToken.None);Check(uploads==previousUploads,"Retry after an explicit rejection reuses unchanged uploaded files");
        foreach(string mode in new[]{"timeout","bad-json"})
        {responseMode=mode;var uncertain=new PostDraft { Owner="owner",Kind=PostKind.Story,Title="Fixture story" };try{await api.PublishPost(uncertain,Save,_=>{},CancellationToken.None);throw new Exception("Uncertainty ignored");}catch(PostResultUncertainException){Check(uncertain.MayHavePublished&&!uncertain.ConfirmedPublished,"Uncertain publication retains its duplicate-prevention marker: "+mode);}int previous=commits;try{await api.PublishPost(uncertain,Save,_=>{},CancellationToken.None);}catch(ArgumentException){}Check(commits==previous,"Uncertain publication is not automatically repeated: "+mode);}
        responseMode = "success";
        using (var animation = new ImageMagick.MagickImageCollection())
        {
            var random = new Random(7234);
            foreach (uint delay in new uint[] { 12, 21 })
            {
                byte[] pixels = new byte[220 * 160 * 3];
                random.NextBytes(pixels);
                var frame = new ImageMagick.MagickImage(pixels,
                    new ImageMagick.MagickReadSettings { Format = ImageMagick.MagickFormat.Rgb, Width = 220, Height = 160 });
                frame.AnimationDelay = delay;
                animation.Add(frame);
            }
            foreach (var (format, ext, mime) in new[]
            {
                (ImageMagick.MagickFormat.Gif, ".gif", "image/gif"),
                (ImageMagick.MagickFormat.WebP, ".webp", "image/webp")
            })
            {
                string fixture = Path.Combine(directory, "compression-fixture" + ext);
                animation.Write(fixture, format);
                byte[] source = File.ReadAllBytes(fixture);
                var image = new PostAttachment { Path = fixture, TargetImageKiB = 16 };
                var reduced = await PostMediaCompression.Prepare(image, 16, CancellationToken.None);
                var frames = RasterMedia.Decode(reduced.Bytes, 220);
                Check(source.Length > 16 * 1024 && reduced.Bytes.Length <= 16 * 1024 &&
                    frames.Frames.Count == 2 && frames.Delays[0].TotalMilliseconds == 120 &&
                    frames.Delays[1].TotalMilliseconds == 210 && source.SequenceEqual(File.ReadAllBytes(fixture)),
                    $"Compressed {ext} meets the target and preserves animation timing and the original");
                var mediaDraft = new PostDraft { Owner = "owner", Kind = PostKind.Images, Attachments = [image] };
                await api.PublishPost(mediaDraft, Save, _ => { }, CancellationToken.None);
                var upload = uploadedMedia[^1];
                Check(upload.Route.EndsWith(ext) && upload.Mime == mime && upload.Bytes.Length <= 16 * 1024 &&
                    sent.L("u") == (ext == ".gif" ? 2 : 0), $"Compressed {ext} retains its upload format and post type");
            }
        }

        if (Environment.GetEnvironmentVariable("EFUR_TEST_AV1_FIXTURE") is string av1)
        {
            string posterPath = Path.Combine(directory, "av1-preview.jpg");
            string playbackPath = Path.Combine(directory, "av1-preview.mp4");
            await PostMediaCompression.CreatePlaybackPreview(av1, posterPath, true, CancellationToken.None);
            await PostMediaCompression.CreatePlaybackPreview(av1, playbackPath, false, CancellationToken.None);
            Check(RasterMedia.FirstFrame(File.ReadAllBytes(posterPath), 480).PixelWidth == 480 &&
                new FileInfo(playbackPath).Length > 4096,
                "AV1 upload can prepare a poster and compatible playback copy");
        }

        string? videoFixture = Environment.GetEnvironmentVariable("EFUR_TEST_VIDEO_FIXTURE");
        if (!string.IsNullOrWhiteSpace(videoFixture))
        {
            var movie = new PostAttachment { Path = videoFixture, TargetImageKiB = 128 };
            var videoDraft = new PostDraft { Owner = "owner", Kind = PostKind.Video,
                Attachments = [movie], VideoCover = path, VideoCoverTargetKiB = 16 };
            byte[] original = File.ReadAllBytes(videoFixture);
            Check(original.Length > 1_000_000, "MP4 fixture exceeds the mock server's one-megabyte limit");
            sizeQuota = 1;
            var oversized = new PostDraft { Owner = "owner", Kind = PostKind.Video,
                Attachments = [new() { Path = videoFixture }] };
            int beforeUploads = uploads, beforePosts = commits;
            try
            {
                await api.PublishPost(oversized, Save, _ => { }, CancellationToken.None);
                throw new Exception("Uncompressed MP4 passed quota");
            }
            catch (ApiException) { Check(uploads == beforeUploads && commits == beforePosts, "Size quota blocks the original MP4 before upload"); }
            var sentBytes = new List<(string Label, long Sent, long Total)>();
            await api.PublishPost(videoDraft, Save, _ => { }, CancellationToken.None,
                (label, sent, total) => sentBytes.Add((label, sent, total)));
            Check(sentBytes.Count >= 4 && sentBytes[0].Sent == 0 && sentBytes[^1].Sent == sentBytes[^1].Total &&
                sentBytes.Any(p => p.Label == "Файл 1 из 1" && p.Sent == p.Total && p.Total == uploadedMedia[^2].Bytes.Length) &&
                sentBytes[^1].Total == uploadedMedia[^1].Bytes.Length,
                "Upload progress reports the exact MP4 and cover byte counts");
            var upload = uploadedMedia[^2];
            Check(upload.Route.EndsWith(".mp4") && upload.Mime == "video/mp4" &&
                upload.Bytes.Length <= 128 * 1024 && upload.Bytes.AsSpan(4, 4).SequenceEqual("ftyp"u8) &&
                sent.L("u") == 4 && original.SequenceEqual(File.ReadAllBytes(videoFixture)),
                "MP4 stays within its target and mock quota, uploads as video, and leaves the source intact");
            File.WriteAllBytes(Path.Combine(directory, "compressed-preview-test.mp4"), upload.Bytes);
            Check(uploadedMedia[^1].Mime == "image/jpeg" && uploadedMedia[^1].Bytes.Length <= 16 * 1024 &&
                sent?["j"] is not null, "Compressed MP4 cover is uploaded with the video");
            sizeQuota = 100;
        }

        responseMode="success";var window=new MainWindow(false,false,api);
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Show();
            async Task Capture(string name,double width=1200,double height=860){window.Width=width;window.Height=height;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateResponsiveLayout();window.MobileRoot.UpdateLayout();var rendered=new RenderTargetBitmap((int)window.MobileRoot.ActualWidth,(int)window.MobileRoot.ActualHeight,96,96,PixelFormats.Pbgra32);rendered.Render(window.MobileRoot);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(rendered));using var file=File.Create(Path.Combine(directory,name));encoder.Save(file);}
            var compression=new PostAttachment {Path=path};byte[] beforeCompression=File.ReadAllBytes(path);byte[] compressed=compression.CompressImage(16);Check(compressed.Length<=16*1024&&compressed[0]==255&&compressed[1]==216&&beforeCompression.SequenceEqual(File.ReadAllBytes(path)),"Target-sized JPEG preserves the original source file");
            var uiDraft=new PostDraft { Owner="owner",Kind=PostKind.Images,Title="Тестовая публикация",Description="Описание, категории и опции доступны ниже.",Attachments=[new(){Path=path}] };var composer=window.CreatePostComposer(uiDraft);var run=window.Run(async()=>{await composer.ShowDialog();});await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);await Capture("post-composer.png");await Capture("post-composer-narrow.png",440,820);
            Button Find(string id)=>Visuals<Button>(composer).First(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)==id);
            Check(Visuals<Border>(composer).Any(b => b.AllowDrop &&
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "PostMediaDrop"),
                "File drop target is present in the composer");
            Check(Visuals<TextBlock>(composer).Any(t => t.Text.Contains("Квота")),
                "Quota is visible in the composer while adding media");
            Find("PreviewPostCompression").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for (int i = 0; i < 100 && !Find("ApplyPostCompression").IsEnabled; i++) await Task.Delay(20);
            Check(Find("ApplyPostCompression").IsEnabled, "Compression preview enables Apply in the real composer");
            Find("ApplyPostCompression").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(uiDraft.Attachments[0].TargetImageKiB == 976, "Applying the preview retains the target in the draft");
            Check(Visuals<TextBlock>(composer).Any(t => t.Text.StartsWith("После сжатия")) &&
                Visuals<TextBlock>(composer).Any(t => t.Text.StartsWith("Исходник")),
                "Original and compressed previews stay visible together after applying");
            foreach (string previewButton in new[] { "FullscreenOriginalPostMedia", "FullscreenCompressedPostMedia" })
            {
                Find(previewButton).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(Visuals<DockPanel>(composer).Any(panel =>
                    System.Windows.Automation.AutomationProperties.GetAutomationId(panel) == "FullscreenPostMedia"),
                    previewButton + " opens the full-screen viewer inside the composer");
                window.Back();
                Check(window.activeDialog == composer && uiDraft.Attachments[0].TargetImageKiB == 976,
                    "Closing full-screen preview keeps the same draft and compression settings");
            }
            Find("PostCategories").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);var category=Visuals<CheckBox>(composer).Single();category.IsChecked=true;category.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Visuals<Button>(composer).Last(b=>b.Content?.ToString()=="Применить").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Check(uiDraft.Categories.SequenceEqual([0L]),"Category picker applies the selected server category to the draft");
            Find("CropPostImage").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.Back();Check(window.activeDialog is not null,"Back leaves the crop screen before closing the composer");
            var tagInput=Visuals<TextBox>(composer).Single(t=>System.Windows.Automation.AutomationProperties.GetAutomationId(t)=="PostTagInput");tagInput.Text="#test fox";Find("AddPostTag").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Check(uiDraft.Tags.SequenceEqual(["test_fox"]),"Tag input normalizes the tag through the actual composer controls");
            var clipboard = new DataObject(DataFormats.UnicodeText, "#fox art.digital_art #fox..  blue");
            tagInput.RaiseEvent(new DataObjectPastingEventArgs(clipboard, false, DataFormats.UnicodeText));
            Check(uiDraft.Tags.SequenceEqual(["test_fox", "fox", "art", "digital_art", "blue"]),
                "Pasting adds separate space/period-delimited tags and skips duplicates");
            Find("PostComic").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Visuals<Button>(composer).Single(b=>b.Content?.ToString()=="Тестовый комикс").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Check(uiDraft.Comic&&uiDraft.ComicId=="comic-fixture","Comic picker attaches an existing comic and enables the page option");
            Find("PostComic").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Visuals<TextBox>(composer).Last(t=>t.MaxLength==240).Text="Новый комикс";Visuals<Button>(composer).Single(b=>b.Content?.ToString()=="Создать комикс и выбрать").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(uiDraft.ComicId=="comic-new","Creating a comic selects only the ID returned by the mock server");
            var bodyScroll=Visuals<ScrollViewer>(composer).First(s=>s.Content is StackPanel stack&&System.Windows.Automation.AutomationProperties.GetAutomationId(stack)=="PostComposer");bodyScroll.ScrollToBottom();await Capture("post-composer-options.png",440,820);
            var back=Visuals<Button>(composer).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="PostComposerBack");back.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await run.WaitAsync(TimeSpan.FromSeconds(5));Check(window.activeDialog is null&&window.postDrafts[uiDraft.Id].Title==uiDraft.Title&&!window.busy,"Composer Back exits through the real busy action and retains the draft");
            window.FeedPanel.Children.Clear();
            window.RenderProfile(new JsonObject(), new JsonObject { ["objectId"] = "hexuuiZSGE", ["username"] = "e24x5" }, false);
            window.UpdateLayout();
            Check(Visuals<Border>(window.FeedPanel).Any(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "DesktopAuthorPortrait"),
                "The creator portrait theme is rendered to a visitor of the public profile");
            window.FeedPanel.Children.Clear();
            window.RenderProfile(new JsonObject(), new JsonObject { ["objectId"] = "hexuuiZSGE", ["username"] = "e24x5", ["dn"] = "иксi :3" }, false);
            await Capture("desktop-author-profile-narrow.png", 440, 820);
            var banner = Visuals<Grid>(window.FeedPanel).Single(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "DesktopAuthorBanner");
            Check(Visuals<TextBlock>(banner).Any(label => label.Text == "@e24x5") &&
                Visuals<TextBlock>(banner).Any(label => label.Text.Contains("Автор Windows")),
                "The author handle and attribution are inside the profile banner on a narrow window");
            window.FeedPanel.Children.Clear();
            window.RenderProfile(new JsonObject(), new JsonObject { ["objectId"] = "other-author", ["username"] = "e24x5" }, false);
            window.UpdateLayout();
            Check(!Visuals<Border>(window.FeedPanel).Any(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "DesktopAuthorPortrait"),
                "The creator theme is attached to the account ID, not the handle");
            window.FeedPanel.Children.Clear();
            window.RenderProfile(new JsonObject(), new JsonObject { ["objectId"] = "visitor", ["username"] = "visitor" }, false);
            window.UpdateLayout();
            Check(!Visuals<Button>(window.FeedPanel).Any(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "ProfileCreatePost"),
                "Other profiles do not expose the create-post button");
            window.FeedPanel.Children.Clear();
            window.RenderProfile(new JsonObject(), new JsonObject { ["objectId"] = "owner", ["username"] = "fixture" }, false);
            window.UpdateLayout();
            window.postDrafts[uiDraft.Id] = uiDraft;
            var profileCreate = Visuals<Button>(window.FeedPanel).Single(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "ProfileCreatePost");
            async Task WaitForComposer(InlineDialog previous)
            {
                for (int i = 0; i < 150; i++)
                {
                    if (window.activeDialog is InlineDialog editor && !ReferenceEquals(editor, previous) &&
                        Visuals<Button>(editor).Any(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "PublishPost"))
                        return;
                    await Task.Delay(20);
                }
            }
            async Task OpenListedDraft()
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var library = window.activeDialog ?? throw new Exception("Draft list did not open");
                var row = Visuals<Button>(library).Single(b => b.Content is DockPanel panel &&
                    panel.Children.OfType<TextBlock>().Any(label => label.Text.Contains(uiDraft.Title)));
                row.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                await WaitForComposer(library);
            }
            profileCreate.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await OpenListedDraft();
            Check(window.activeDialog is not null && Visuals<Button>(window.activeDialog).Any(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "PublishPost"),
                "The profile plus opens the saved draft through the normal post composer");
            Button InComposer(string id) => Visuals<Button>(window.activeDialog!).Single(b =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(b) == id);
            InComposer("PostPresets").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Visuals<TextBox>(window.activeDialog!).Single(box =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(box) == "PostPresetName").Text = "Fixture preset";
            InComposer("SavePostPreset").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            uiDraft.Description = "Changed after saving preset";
            var beforePreset = window.activeDialog!;
            InComposer("ApplyPostPreset").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await WaitForComposer(beforePreset);
            Check(uiDraft.Description == "Описание, категории и опции доступны ниже." &&
                uiDraft.Attachments.Single().Path == path && InComposer("PostPresets").IsEnabled,
                "Applying a named preset reloads the editor with its fields and the same media");
            window.Back();
            for (int i = 0; i < 50 && window.busy; i++) await Task.Delay(20);
            Check(window.activeDialog is null && !window.busy, "Back closes the composer opened from the profile");
            window.postDrafts[uiDraft.Id]=uiDraft;
            window.AddButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await OpenListedDraft();
            Check(window.activeDialog is not null&&Visuals<Button>(window.activeDialog).Any(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="PublishPost"),"Toolbar create action reopens the saved draft in the editor");
            window.Back();for(int i=0;i<50&&window.busy;i++)await Task.Delay(20);Check(window.activeDialog is null&&!window.busy,"Closing an unchanged draft from the toolbar returns to the previous page");
            var storyDraft=new PostDraft { Owner="owner",Kind=PostKind.Story,Title="Fixture publish" };composer=window.CreatePostComposer(storyDraft);run=window.Run(async()=>{await composer.ShowDialog();});await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);var upload=Visuals<Button>(composer).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="PublishPost");int before=commits;upload.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));Check(commits==before,"Upload first shows a review prompt without publishing");
            var confirm=Visuals<Button>(composer).Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ConfirmPostAction");hold=new(TaskCreationOptions.RunContinuationsAsynchronously);confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Check(commits==before+1,"Double clicking Publish creates only one request");hold.SetResult(true);await run.WaitAsync(TimeSpan.FromSeconds(5));hold=null;Check(window.activeDialog is null&&storyDraft.ConfirmedPublished,"Confirmed publication closes the composer");
        }
        finally{window.Close();}
    }
}
