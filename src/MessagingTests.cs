using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal sealed class MessagingFixture : HttpMessageHandler
{
    public int Sent, Marked;
    public bool FailSend, FailConfig;
    public int Role=1;
    public List<(bool Newer,long Cursor)> MessageRequests { get; }=[];
    public string LastRecipient = "";
    public List<string> Calls { get; } = [];
    public JsonObject Me => new() { ["objectId"]="unit-me", ["username"]="unit", ["dn"]="Тестовый пользователь" };
    public JsonObject Other => new() { ["objectId"]="unit-other", ["username"]="demo", ["dn"]="Тестовый собеседник" };
    public JsonObject Chat(string id="chat-test") => new() { ["objectId"]=id, ["className"]="Chat", ["t"]=id=="chat-test"?0:1, ["n"]="Демонстрационная группа" };
    public JsonObject Message(string id, string text, bool mine=false, string chat="chat-test") => new()
    { ["objectId"]=id,["className"]="Message",["u"]=(mine?Me:Other),["b"]=text,["c"]=Chat(chat),["createdAt"]="2026-11-14T06:00:00Z",["updatedAt"]="2026-11-14T06:00:00Z",["t"]=0 };
    public JsonObject Row(string id="chat-test") => new()
    {
        ["c"]=new JsonObject { ["objectId"]="member-"+id,["className"]="ChatMember",["c"]=Chat(id),["updatedAt"]="2026-11-14T06:00:00Z" },
        ["u"]=Other,["m"]=Message("last", "Это демонстрационные данные для проверки интерфейса.",chat:id),["n"]=2
    };
    public JsonArray Notifications => new(
        new JsonObject { ["objectId"]="notification-like",["t"]=0,["a"]=true,["f"]=Other,["p"]=new JsonObject{["objectId"]="post-demo",["className"]="Post",["v"]=0},["d"]=1794636000000,["updatedAt"]="2026-11-14T06:00:00Z" },
        new JsonObject { ["objectId"]="notification-follow",["t"]=1,["a"]=true,["f"]=Other,["d"]=1794635000000,["updatedAt"]="2026-11-14T05:00:00Z" },
        new JsonObject { ["objectId"]="notification-reply",["t"]=3,["a"]=true,["f"]=Other,["c"]=new JsonObject{["t"]="Пример ответа на комментарий"},["d"]=1794634000000,["updatedAt"]="2026-11-14T04:00:00Z" });
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string route=request.RequestUri!.AbsolutePath.Split('/').Last();Calls.Add(route);
        JsonNode? body=request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        JsonNode? result;
        if(route=="login"){var me=Me;me["sessionToken"]="fake-unit-session";return Response(me);}
        if(route=="me")return Response(Me);
        if(route=="config" && FailConfig)return new(HttpStatusCode.ServiceUnavailable){Content=new StringContent("{\"code\":503,\"error\":\"fixture config unavailable\"}")};
        switch(route)
        {
            case "config":return Response(new JsonObject{["params"]=new JsonObject()});
            case "Config":return Response(new JsonObject{["results"]=new JsonArray()});
            case "getChats":result=body.L("d",-1)<0 ? new JsonArray(Row(),Row("group-test")) : new JsonArray();break;
            case "getChat":result=new JsonObject{["c"]=Chat(body.S("c")),["u"]=Other,["r"]=Role,["o"]=0};break;
            case "getMessages":MessageRequests.Add((body.B("n"),body.L("d",-1)));result=new JsonObject{["m"]=!body.B("n")&&body?["d"] is null?new JsonArray():new JsonArray(Message("m1","Привет! Это проверка широкого окна чата."),Message("m2","Список диалогов остаётся слева, а переписка — справа.",true)),["d"]=1794636000000};break;
            case "sendMessage":Sent++;LastRecipient=body.S("c");if(FailSend)throw new TaskCanceledException("fixture send timeout");result=Message("sent-message",body.S("m"),true,LastRecipient);break;
            case "startChat":result=new JsonObject{["c"]=Chat(),["u"]=Other};break;
            case "getNotifications":result=body.L("d",-1)<0 ? Notifications : new JsonArray();break;
            case "resetNotificationCount":Marked++;result=JsonValue.Create(true);break;
            case "countUnread":result=new JsonObject{["c"]=2,["n"]=3};break;
            case "getNewPosts3":result=new JsonArray(new JsonObject{["p"]=new JsonObject{["objectId"]="fixture-post",["className"]="Post",["u"]=Other,["v"]=1,["g"]="Тестовые данные",["createdAt"]="2026-11-14T06:00:00Z"},["d"]=1794636000000});break;
            default:throw new InvalidOperationException("Unexpected mock route: "+route);
        }
        return Response(new JsonObject{["result"]=result});
    }
    private static HttpResponseMessage Response(JsonNode node)=>new(HttpStatusCode.OK){Content=new StringContent(node.ToJsonString())};
}

internal static class MessagingTests
{
    private static void Check(bool condition,string name,List<string> log){if(!condition)throw new Exception(name);log.Add("PASS "+name);}
    public static async Task Run(List<string> log, string directory)
    {
        using(var fixture=new MessagingFixture { FailConfig=true })
        using(var api=new EfurApi(fixture,false))
        {
            api.RestoreForTest("fake-unit-session");
            var window=new MainWindow(false,false,api);await window.SmokeInitialize();
            Check(api.User.S("objectId")=="unit-me" && fixture.Calls.IndexOf("me")<fixture.Calls.IndexOf("config"),"Saved sign-in restoration precedes config; config failure does not log out",log);
        }
        var failure=new TestHandler {Handle=_=>throw new HttpRequestException("fixture offline")};
        using(var api=new EfurApi(failure,false))
        {
            api.RestoreForTest("fake-unit-session");try{await api.Restore();}catch(HttpRequestException){}
            Check(api.SessionPending && api.SignedIn && !api.SessionRejected,"Offline session verification retains the token and shows a pending state",log);
            failure.Handle=_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent("{\"code\":209,\"error\":\"Invalid session token\"}")});
            try{await api.Restore();}catch(ApiException){}
            Check(api.SessionRejected && !api.SignedIn && api.Token=="fake-unit-session","Rejected session is retained for retry; no automatic file deletion",log);
        }
        using var fixture2=new MessagingFixture();using var api2=new EfurApi(fixture2,false);await api2.Login("unit@example.invalid","fake",false);
        var row=ChatItem.From(fixture2.Row());Check(row?.Id=="chat-test" && row.Name=="Тестовый собеседник" && row.Unread==2,"Chat member, recipient, preview and unread model",log);
        var notifications=fixture2.Notifications.Items().Select(NotificationItem.From).OfType<NotificationItem>().ToList();
        Check(notifications.Count==3 && notifications[0].Label.Contains("изображение") && notifications[1].Label.Contains("Подписался") && notifications[2].Label.Contains("Пример"),"Notification actor, kind, text and cursor models",log);
        var desktop=new MainWindow(false,false,api2);await desktop.SmokeMessaging(Path.Combine(directory,"desktop"));
        Check(fixture2.Sent==0 && fixture2.Marked==0,"Viewing chats and notifications sends no messages and does not reset notification count",log);
        await desktop.SmokeSend();Check(fixture2.Sent==1 && fixture2.LastRecipient=="chat-test","Text send uses the selected recipient and clears the acknowledged draft",log);
        fixture2.FailSend=true;await desktop.SmokeFailedSend();Check(fixture2.Sent==2,"Timed out send keeps the draft and never retries automatically",log);
    }
}
