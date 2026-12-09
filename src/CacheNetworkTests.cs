using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunCacheNetworkTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);lock(log)log.Add("PASS "+name);}
        DateTimeOffset clock=new(2026,11,16,0,0,0,TimeSpan.Zero);
        var calls=new ConcurrentDictionary<string,int>();TaskCompletionSource<bool>? gate=null;bool entered=false,fail=false,malformed=false,rate=false;
        static HttpResponseMessage Reply(JsonNode? result)=>new(HttpStatusCode.OK){Content=new StringContent(new JsonObject{["result"]=result}.ToJsonString())};
        var handler=new TestHandler {Handle=async request=>
        {
            string endpoint=request.RequestUri!.AbsolutePath.Split('/').Last();int count=calls.AddOrUpdate(endpoint,1,(_,n)=>n+1);string auth=request.Headers.TryGetValues("X-Parse-Session-Token",out var headers)?headers.Single():"guest";
            if(endpoint=="login"){var data=JsonNode.Parse(await request.Content!.ReadAsStringAsync());string user=data.S("username");return new(HttpStatusCode.OK){Content=new StringContent(new JsonObject{["objectId"]=user,["username"]=user,["sessionToken"]="fake-"+user}.ToJsonString())};}
            if(endpoint=="config")return new(HttpStatusCode.OK){Content=new StringContent("{\"params\":{\"website_data_url\":\"https://fixture.invalid/data/\"}}")};
            if(endpoint=="Config")return new(HttpStatusCode.OK){Content=new StringContent("{\"results\":[]}")};
            if(endpoint=="getUserProfile3")
            {
                entered=true;if(gate is not null)await gate.Task;
                if(rate){var response=new HttpResponseMessage(HttpStatusCode.TooManyRequests){Content=new StringContent("{\"code\":429,\"error\":\"fixture limit\"}")};response.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(90));return response;}
                if(fail)return new(HttpStatusCode.InternalServerError){Content=new StringContent("{\"error\":\"fixture failure\",\"code\":141}")};
                if(malformed)return new(HttpStatusCode.OK){Content=new StringContent("{}")};
                return Reply(new JsonObject{["u"]=new JsonObject{["dn"]="Fixture profile",["objectId"]="target"},["serial"]=count,["viewer"]=auth});
            }
            if(endpoint=="getMessages")return Reply(new JsonObject{["m"]=new JsonArray()});
            if(endpoint is "getChats" or "getNotifications" or "getNewsPosts2")return Reply(new JsonArray());
            if(endpoint=="countUnread")return Reply(new JsonObject{["c"]=0,["n"]=0,["f"]=0});
            return Reply(new JsonObject{["ok"]=true});
        }};
        using var api=new EfurApi(handler,false){ReadCachingEnabled=true,Clock=()=>clock};await api.Login("owner","fake",false);
        gate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var concurrent=Enumerable.Range(0,8).Select(i=>api.Cloud("getUserProfile3",i%2==0?new(){["u"]="target",["r"]=0}:new(){["r"]=0,["u"]="target"})).ToArray();for(int i=0;i<100&&!entered;i++)await Task.Delay(5);gate.SetResult(true);var profiles=await Task.WhenAll(concurrent);gate=null;
        Check(calls["getUserProfile3"]==1&&api.SharedReads==7,"Eight identical profile reads with different property order share one HTTP request");
        profiles[0]!["u"]!["dn"]="Local edit";var cached=await api.Cloud("getUserProfile3",new(){["u"]="target",["r"]=0});Check(calls["getUserProfile3"]==1&&cached?["u"].S("dn")=="Fixture profile"&&profiles[1]?["u"].S("dn")=="Fixture profile","Read cache returns independent JSON copies and reuses a recent response");
        clock=clock.AddSeconds(121);await api.Cloud("getUserProfile3",new(){["u"]="target",["r"]=0});Check(calls["getUserProfile3"]==2,"An expired profile response performs a fresh HTTP read");
        int previous=calls["getUserProfile3"];await api.Cloud("favPost",new(){["p"]="post",["a"]=true});await api.Cloud("getUserProfile3",new(){["u"]="target",["r"]=0});Check(calls["getUserProfile3"]==previous+1,"An account mutation invalidates cached read data");
        api.InvalidateReadCache();fail=true;try{await api.Cloud("getUserProfile3",new(){["u"]="failure"});}catch(ApiException){}fail=false;previous=calls["getUserProfile3"];await api.Cloud("getUserProfile3",new(){["u"]="failure"});Check(calls["getUserProfile3"]==previous+1,"Failed responses do not poison the read cache");
        malformed=true;try{await api.Cloud("getUserProfile3",new(){["u"]="malformed"});}catch(ApiException){}malformed=false;previous=calls["getUserProfile3"];await api.Cloud("getUserProfile3",new(){["u"]="malformed"});Check(calls["getUserProfile3"]==previous+1,"Malformed success envelopes are not cached");
        await api.SendMessage("chat","fixture");await api.SendMessage("chat","fixture");Check(calls["sendMessage"]==2,"Writes are sent separately and are never replayed from cache");await api.Messages("chat");await api.Messages("chat");Check(calls["getMessages"]==2,"Live message reads always reach the server");
        await api.Configure();await api.Configure();Check(calls["config"]==1&&calls["Config"]==1,"Repeated configuration loading reuses both configuration reads");
        await api.Login("second","fake",false);var second=await api.Cloud("getUserProfile3",new(){["u"]="target",["r"]=0});Check(second.S("viewer")=="fake-second","Switching sessions cannot reuse another account's cached response");
        api.InvalidateReadCache();entered=false;gate=new(TaskCreationOptions.RunContinuationsAsynchronously);using var cancellation=new CancellationTokenSource();var canceled=api.Cloud("getUserProfile3",new(){["u"]="cancel"},cancellation.Token);var waiting=api.Cloud("getUserProfile3",new(){["u"]="cancel"});cancellation.Cancel();bool canceledObserved=false;try{await canceled;}catch(OperationCanceledException){canceledObserved=true;}gate.SetResult(true);await waiting;gate=null;Check(canceledObserved,"Canceling one waiter does not cancel a shared read for other callers");
        api.InvalidateReadCache();rate=true;bool limited=false;try{await api.Cloud("getUserProfile3",new(){["u"]="limited"});}catch(ApiException ex){limited=ex.Code==429;}long network=api.NetworkRequests;try{await api.UnreadCounts();}catch(ApiException){}Check(limited&&api.NetworkRequests==network&&api.CooldownRemaining.TotalSeconds==90,"Retry-After prevents further HTTP calls during the server cooldown");rate=false;clock=clock.AddSeconds(91);await api.UnreadCounts();Check(api.NetworkRequests==network+1,"Requests resume after the server cooldown without an automatic retry loop");

        var isolated=new ApiReadCache(()=>clock);var pending=new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);var old=isolated.Get("key",TimeSpan.FromMinutes(1),()=>pending.Task);isolated.Clear();pending.SetResult(new JsonObject{["v"]="old"});await old;int fresh=0;var after=await isolated.Get("key",TimeSpan.FromMinutes(1),()=>{fresh++;return Task.FromResult<JsonNode?>(new JsonObject{["v"]="new"});});Check(fresh==1&&after.S("v")=="new","Invalidation during an in-flight read cannot repopulate stale cache data");
        int fetches=0;for(int i=0;i<70;i++){int value=i;await isolated.Get("bounded-"+i,TimeSpan.FromMinutes(1),()=>{fetches++;return Task.FromResult<JsonNode?>(new JsonObject{["v"]=value});});}await isolated.Get("bounded-0",TimeSpan.FromMinutes(1),()=>{fetches++;return Task.FromResult<JsonNode?>(new JsonObject());});Check(fetches==71,"Read-response LRU eviction keeps the cache bounded");
        var prefs=new ClientPreferences();Check(ActivityPolling.Interval(prefs,true,false,0).TotalSeconds==45&&ActivityPolling.Interval(prefs,false,false,0).TotalSeconds==120&&ActivityPolling.Interval(prefs,true,true,0).TotalSeconds==15,"Foreground, background and active-chat polling use distinct economical intervals");Check(ActivityPolling.Interval(prefs,true,false,4).TotalSeconds==240,"Repeated failures apply exponential polling backoff");
        var window=new MainWindow(false,false,api){activityClock=()=>clock.UtcDateTime};
        try
        {
            int before=calls.GetValueOrDefault("countUnread");api.InvalidateReadCache();await window.PollActivity();int once=calls["countUnread"];await window.PollActivity();Check(once==before+1&&calls["countUnread"]==once,"A background poll does not repeatedly fetch counters before its due time");clock=clock.AddSeconds(121);await window.PollActivity();Check(calls["countUnread"]==once+1,"Background counters refresh again after their configured interval");
            int unreadReads = calls["countUnread"];
            await window.ShowNotifications(false);
            int noticeReads = calls["getNotifications"];
            await window.ShowNotifications(false);
            Check(calls["getNotifications"] == noticeReads && calls["countUnread"] == unreadReads,
                "Reopening notifications reuses the cached page without polling badge counts");
            await api.Cloud("getNewsPosts2");
            int newsReads = calls["getNewsPosts2"];
            clock = clock.AddSeconds(40);
            await window.ShowNotifications(false, force:true);
            await api.Cloud("getNewsPosts2");
            Check(calls["getNotifications"] == noticeReads + 1 && calls["getNewsPosts2"] == newsReads,
                "Explicit notification refresh bypasses that cache and preserves cached news");
            await window.ShowChats(false);int chatReads=calls["getChats"];await window.ShowChats(false);Check(calls["getChats"]==chatReads,"Reopening a recent chat list reuses its short-lived response");await window.ShowChats(false,force:true);Check(calls["getChats"]==chatReads+1,"Explicit chat-list refresh bypasses the short-lived response cache");
        }
        finally{window.Close();}

        string root=Path.Combine(directory,"budget-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var disk=new DiskAssetCache(Path.Combine(root,"small"),16,64);await disk.Get("a",()=>Task.FromResult(new byte[8]));await disk.Get("b",()=>Task.FromResult(new byte[8]));await disk.SetLimit(8);Check((await disk.Usage()).Bytes<=8,"Reducing a disk budget immediately trims old cache entries");
        var image=BitmapSource.Create(16,16,96,96,PixelFormats.Bgra32,null,new byte[16*16*4],64);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var data=new MemoryStream();encoder.Save(data);byte[] png=data.ToArray();using var imageHttp=new HttpClient(new TestHandler{Handle=_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(png)})});using var assets=new AssetCaches(Path.Combine(root,"assets"),imageHttp);await assets.Ready;Check(assets.ImageDisk.Limit==2L*1024*1024*1024&&assets.MediaDisk.Limit==4L*1024*1024*1024&&assets.Images.MemoryLimit==512L*1024*1024,"Desktop defaults provide 2 GiB images, 4 GiB video and 512 MiB decoded-image RAM cache");
        var uri=new Uri("https://fixture.invalid/allowed.png");await assets.Images.Get(uri,32);await assets.MediaDisk.Get("allowed-video",()=>Task.FromResult(new byte[8]));await assets.ClearVideo();Check((await assets.MediaDisk.Usage()).Files==0&&(await assets.ImageDisk.Usage()).Files==1,"Selective video clearing preserves cached images");await assets.MediaDisk.Get("allowed-video",()=>Task.FromResult(new byte[8]));await assets.ClearImages();Check((await assets.ImageDisk.Usage()).Files==0&&(await assets.MediaDisk.Usage()).Files==1,"Selective image clearing preserves video cache entries");
        await assets.Resize(new(128,256,64));Check(assets.ImageDisk.Limit==128L*1024*1024&&assets.MediaDisk.Limit==256L*1024*1024&&assets.Images.MemoryLimit==64L*1024*1024,"New cache limits apply immediately without restarting the process");await assets.Images.Get(uri,32);assets.Images.SetMemoryLimit(1);Check(assets.Images.MemoryBytes==0,"Reducing the decoded-image memory budget evicts retained bitmaps");
        assets.Protect([uri.AbsoluteUri],[]);await assets.Cleanup;await assets.Resize(new(8192,32768,2048));await assets.Images.Get(uri,32);Check((await assets.ImageDisk.Usage()).Files==0&&assets.Images.MemoryBytes==0,"Increasing budgets cannot re-enable caching for a restricted asset");
        string encryptedRoot=Path.Combine(root,"encrypted");
        using var encrypted=new AssetCaches(encryptedRoot,imageHttp,encryptRestricted:true);
        await encrypted.Ready;
        encrypted.Protect([uri.AbsoluteUri],["https://fixture.invalid/video.mp4"]);
        await encrypted.Cleanup;
        await encrypted.Images.Data(uri);
        string videoKey="https://fixture.invalid/video.mp4|fixture|0";
        await encrypted.MediaDisk.Get(videoKey,()=>Task.FromResult(png));
        Check(Directory.GetFiles(encrypted.ImageDisk.DirectoryPath,"*.entry").Length==1&&
            Directory.GetFiles(encrypted.MediaDisk.DirectoryPath,"*.entry").Length==1&&
            Directory.EnumerateFiles(encryptedRoot,"*.entry",SearchOption.AllDirectories)
                .All(file=>!File.ReadAllBytes(file).AsSpan().StartsWith(png.AsSpan(0,8))),
            "Restricted images and video blocks are stored as ciphertext");
        using var reopenedEncrypted=new AssetCaches(encryptedRoot,imageHttp,encryptRestricted:true);
        await reopenedEncrypted.Ready;
        reopenedEncrypted.Protect([uri.AbsoluteUri],[]);
        await reopenedEncrypted.Cleanup;
        foreach(var (store,key) in new[]{(reopenedEncrypted.ImageDisk,uri.AbsoluteUri),(reopenedEncrypted.MediaDisk,videoKey)})
        {
            var restored=await store.Get(key,()=>throw new IOException("Unexpected network fallback"));
            Check(restored.SequenceEqual(png),"Protected cache survives restart and serves original bytes without network");
        }
        Check(reopenedEncrypted.ImageDisk.ReadHits==1&&reopenedEncrypted.MediaDisk.ReadHits==1,"Encrypted cache reads count as disk hits for images and video");
        await assets.Images.Get(new Uri("https://fixture.invalid/counter.png"),32);
        await assets.Images.Get(new Uri("https://fixture.invalid/counter.png"),32);
        Check(assets.Images.MemoryHits>0,"Repeated decoded image reads count as RAM hits");
        string encryptedImage=Directory.GetFiles(encrypted.ImageDisk.DirectoryPath,"*.entry").Single();
        File.WriteAllBytes(encryptedImage,[1,2,3]);
        Check((await reopenedEncrypted.Images.Data(uri)).SequenceEqual(png),"Corrupted encrypted entries are fetched again");

        string preferencePath=Path.Combine(root,"preferences.json");prefs.ImageCacheMiB=4096;prefs.VideoCacheMiB=8192;prefs.MemoryCacheMiB=1024;prefs.IdlePollSeconds=60;prefs.BackgroundPollSeconds=300;prefs.Save(preferencePath);var loaded=ClientPreferences.Load(preferencePath);Check(loaded.ImageCacheMiB==4096&&loaded.VideoCacheMiB==8192&&loaded.MemoryCacheMiB==1024&&loaded.BackgroundPollSeconds==300,"Cache budgets and polling intervals survive preference reload");
        File.WriteAllText(preferencePath,"{\"ImageCacheMiB\":-1,\"MemoryCacheMiB\":999999,\"BackgroundPollSeconds\":0}");loaded=ClientPreferences.Load(preferencePath);Check(loaded.ImageCacheMiB==128&&loaded.MemoryCacheMiB==2048&&loaded.BackgroundPollSeconds==60,"Invalid cache and polling preferences are bounded safely");
        var settings=new MainWindow(false){assetCachesOverride=assets,imageCacheOverride=assets.Images};try{await settings.ShowWindowsSettings();Check(settings.FeedPanel.Children.Count>0,"Expanded cache and network settings render without fetching account data");}finally{settings.Close();}
    }
}
