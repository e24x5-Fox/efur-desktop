using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal static class J
{
    public static string S(this JsonNode? n, string key, string fallback = "") => n?[key]?.ToString() ?? fallback;
    public static long L(this JsonNode? n, string key, long fallback = 0) => long.TryParse(n.S(key), out var v) ? v : fallback;
    public static bool B(this JsonNode? n, string key) => bool.TryParse(n.S(key), out var b) && b;
    public static IEnumerable<JsonNode> Items(this JsonNode? n) => n is JsonArray a ? a.OfType<JsonNode>() : [];
    public static string Name(this JsonNode? n) => n.S("dn", n.S("username", "Пользователь"));
}

internal sealed class ApiException(string message, int code) : Exception(message)
{
    public int Code { get; } = code;
}
internal sealed record ContentDefinition(long Id, string Name, string Description, bool Sensitive);

internal sealed partial class EfurApi : IDisposable
{
    private readonly HttpClient client;
    private readonly HttpClient uploadClient;
    private readonly bool persistentSessions;
    private readonly AccountVault vault = new();
    private readonly Dictionary<string, SavedAccount> accountMemory = [];
    public string? AccountStorageProblem { get; private set; }
    public const string BaseUrl = "https://api.efurry.net/parse/";
    public string DataUrl { get; private set; } = "https://d.efur.app/data/";
    public string WebsiteUrl { get; private set; } = "https://efurry.net/";
    public string? Token { get; private set; }
    public JsonNode? User { get; private set; }
    public bool SessionRejected { get; private set; }
    public bool SessionPending => !string.IsNullOrEmpty(Token) && !SessionRejected && User is null;
    public bool HasSavedSession => persistentSessions && SessionStore.Exists;
    private readonly Dictionary<long, string> categoryNames = new() { [0] = "General" };
    internal ApiShapeMonitor ApiShape { get; } = new();
    public List<ContentDefinition> StandardContent { get; } = [];
    public List<ContentDefinition> SensitiveContent { get; } = [];
    public int RatingMask { get; set; }
    public bool SignedIn => !string.IsNullOrEmpty(Token) && !SessionRejected;
    public EfurApi(HttpMessageHandler? handler = null, bool persistSession = true)
    {
        persistentSessions = persistSession;ReadCachingEnabled=persistSession;readCache=new(()=>Clock());
        client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Add("X-Parse-Application-Id", "MiGt7yG9h5WAf7zXRsDHp");
        client.DefaultRequestHeaders.Add("X-Parse-Revocable-Session", "1");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("eFurDesktop/0.20.4");
        uploadClient=handler is null?new HttpClient():new HttpClient(handler,false);
        uploadClient.Timeout=TimeSpan.FromMinutes(10);
        foreach(var header in client.DefaultRequestHeaders)uploadClient.DefaultRequestHeaders.TryAddWithoutValidation(header.Key,header.Value);
    }
    public Task<JsonNode?> Request(string path,JsonObject? data=null,CancellationToken cancellationToken=default)=>ReadAwareRequest(path,data,cancellationToken);
    private async Task<JsonNode?> SendRequestCore(string path,JsonObject? data,string? authentication,CancellationToken cancellationToken)
    {
        CheckCooldown();await apiSlots.WaitAsync(cancellationToken);try {
        CheckCooldown();using var req = new HttpRequestMessage(data is null ? HttpMethod.Get : HttpMethod.Post, BaseUrl + path);
        if (authentication is not null) req.Headers.Add("X-Parse-Session-Token", authentication);
        if (data is not null) req.Content = new StringContent(data.ToJsonString(), Encoding.UTF8, "application/json");
        CountNetworkRequest();using var response = await client.SendAsync(req,cancellationToken);ObserveResponse(response);
        if((int)response.StatusCode==429)throw new ApiException("Сервер ограничил частоту запросов. Повторите позже.",429);
        JsonNode? body;
        try { body = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken)); }
        catch (System.Text.Json.JsonException) { throw new ApiException("Сервер вернул неожиданный ответ. Попробуйте позже.", (int)response.StatusCode); }
        if (!response.IsSuccessStatusCode || body?["error"] is not null)
        {
            int code = (int)body.L("code", (int)response.StatusCode);
            if (code == 209) { if(path != "login"&&Token==authentication) SessionRejected = true; throw new ApiException("Сервер отклонил сессию. Сохранённый вход оставлен на этом ПК; повторите проверку или войдите снова.", code); }
            if (code == 101 && path == "login") throw new ApiException("Не удалось войти. Проверьте email и пароль.", code);
            if (body.S("error").Contains("Please login", StringComparison.OrdinalIgnoreCase)) throw new ApiException("Для этого действия войдите в аккаунт.", code);
            throw new ApiException(body.S("error", $"Ошибка сервера ({(int)response.StatusCode})"), code);
        }
        return body;
        }finally{apiSlots.Release();}
    }
    public async Task<JsonNode?> Cloud(string name, JsonObject? parameters = null,CancellationToken cancellationToken=default)
    {
        parameters=parameters?.DeepClone().AsObject()??new(); parameters["z"] = 204;
        var body = await Request("functions/" + name, parameters,cancellationToken);
        return body?["result"]?.DeepClone();
    }
    public async Task Configure()
    {
        var config = await Request("config");
        string value = config?["params"].S("website_data_url") ?? "";
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https") DataUrl = value.TrimEnd('/') + "/";
        string website=config?["params"].S("website_base_url")??"";
        if(Uri.TryCreate(website,UriKind.Absolute,out var site) && site.Scheme=="https")WebsiteUrl=website.TrimEnd('/')+"/";
        await LoadContentDefinitions();
    }
    public async Task LoadContentDefinitions()
    {
        var categories = await Request("classes/Config?limit=10&where=%7B%22i%22:%7B%22%24lte%22:2%7D%7D");
        ApiShape.CheckContentDefinitions(categories);
        foreach (var group in (categories as JsonObject)?["results"].Items().OfType<JsonObject>() ?? [])
        {
            if (group.L("i", -1) == 0) foreach (var item in group["d"].Items().OfType<JsonObject>()) categoryNames[item.L("i")] = item.S("n");
            else if (group.L("i", -1) is 1 or 2)
            {
                bool sensitive = group.L("i") == 2;
                var list = sensitive ? SensitiveContent : StandardContent; list.Clear();
                foreach (var item in group["d"].Items().OfType<JsonObject>()) list.Add(new(item.L("i"), item.S("n"), item.S("d"), sensitive));
            }
        }
    }
    public string Categories(JsonNode post)
    {
        var names = post["c"].Items().Select(x => long.TryParse(x.ToString(), out var id) && categoryNames.TryGetValue(id, out var name) ? Locale.Get("post_category_" + id, name) : "");
        var flags = post["cf"].Items().Select(x => long.TryParse(x.ToString(), out var id) ? StandardContent.FirstOrDefault(f => f.Id == id) : null).OfType<ContentDefinition>().Select(x => Locale.Get("post_theme_" + x.Id, x.Name));
        return string.Join(", ", names.Concat(flags).Where(x => x.Length > 0));
    }
    public async Task<JsonNode?> ContentPreferences() { RequireLogin(); return await Cloud("getContentPreferences"); }
    public async Task SetContentPreference(long id, bool sensitive, bool enabled)
    {
        RequireLogin(); await Cloud("setContentPreference", new() { ["i"] = id, ["s"] = !sensitive, ["e"] = enabled });
    }
    public async Task Login(string email, string password, bool remember)
    {
        var user = await Request("login", new() { ["username"] = email.Trim(), ["password"] = password });
        var token = user.S("sessionToken");
        if (string.IsNullOrEmpty(token)) throw new ApiException("Сервер не выдал сессию.", 0);
        var account = SavedAccount.Create(token, user!, remember);
        if (persistentSessions)
        {
            if (remember) { vault.Remember(account, true); SessionStore.Save(token); }
            else { vault.Deactivate(); SessionStore.Delete(); }
        }
        InvalidateReadCache();Token = token; User = user; SessionRejected = false; accountMemory[account.UserId] = account;
    }
    public async Task Restore()
    {
        bool rememberedFromVault = false;
        if (persistentSessions)
        {
            Token ??= SessionStore.Load();
            if (Token is null)
            {
                try { var saved = vault.Read(); var active = saved.Accounts.FirstOrDefault(a => a.UserId == saved.ActiveUserId); Token = active?.Token; rememberedFromVault = active?.Remembered == true; }
                catch (Exception ex) when (IsStorageException(ex)) { AccountStorageProblem = "Не удалось прочитать список сохранённых аккаунтов. Файл оставлен без изменений."; }
            }
        }
        SessionRejected = false;
        if (SignedIn)
        {
            User = await Request("users/me");
            if (User is not null && Token is not null)
            {
                var account = SavedAccount.Create(Token, User, persistentSessions && (SessionStore.Exists || rememberedFromVault));
                accountMemory[account.UserId] = account;
                if (account.Remembered)
                    try { vault.Remember(account, true); } catch (Exception ex) when (IsStorageException(ex)) { AccountStorageProblem = "Вход восстановлен, но список аккаунтов не удалось сохранить."; }
            }
        }
    }
    internal void RestoreForTest(string token) { Token = token; User = null; SessionRejected = false; }
    public async Task Logout()
    {
        if (SignedIn) await Request("logout", new());
        ForgetSession();
    }
    public IReadOnlyList<SavedAccount> SavedAccounts()
    {
        var result = new Dictionary<string,SavedAccount>();
        if (persistentSessions)
            try { foreach (var account in vault.Read().Accounts) result[account.UserId] = account; }
            catch (Exception ex) when (IsStorageException(ex)) { AccountStorageProblem = "Не удалось прочитать список аккаунтов. Существующий файл не изменён."; }
        foreach (var pair in accountMemory) result[pair.Key] = pair.Value;
        return result.Values.ToList();
    }
    public async Task ActivateAccount(string userId)
    {
        InvalidateReadCache();
        var target = SavedAccounts().FirstOrDefault(a => a.UserId == userId) ?? throw new ApiException("Сохранённый аккаунт не найден.",0);
        string? previousToken = Token; var previousUser = User; bool previousRejected = SessionRejected;
        try
        {
            Token = target.Token; User = target.Profile.DeepClone(); SessionRejected = false;
            var verified = await Request("users/me");
            if (verified.S("objectId") != userId) throw new ApiException("Сервер вернул другой аккаунт. Переключение отменено.",0);
            var updated = SavedAccount.Create(target.Token, verified!, target.Remembered);
            if (persistentSessions)
            {
                if (target.Remembered) { vault.Remember(updated,true); SessionStore.Save(target.Token); }
                else { vault.Deactivate(); SessionStore.Delete(); }
            }
            User = verified; accountMemory[userId] = updated;
        }
        catch { Token = previousToken; User = previousUser; SessionRejected = previousRejected; throw; }
    }
    public void ForgetAccount(string userId)
    {
        InvalidateReadCache();if (persistentSessions) vault.Remove(userId); accountMemory.Remove(userId);
        if (User.S("objectId") == userId) { Token = null; User = null; SessionRejected = false; if (persistentSessions) SessionStore.Delete(); }
    }
    public void ForgetSession()
    {
        InvalidateReadCache();string id = User.S("objectId");
        if (persistentSessions) { if (id.Length > 0) vault.Remove(id); vault.Deactivate(); SessionStore.Delete(); }
        accountMemory.Remove(id); Token = null; User = null; SessionRejected = false;
    }
    private static bool IsStorageException(Exception ex) => ex is System.IO.IOException or System.UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException or System.IO.InvalidDataException;
    public void RequireLogin() { if (!SignedIn) throw new ApiException(SessionRejected ? "Сессия отклонена сервером. Войдите снова через меню аккаунта." : "Для этого действия войдите в аккаунт.", SessionRejected ? 209 : 206); }
    public Task<JsonNode?> Chats(long cursor = -1) { RequireLogin(); return Cloud("getChats", new() { ["d"] = cursor }); }
    public Task<JsonNode?> Chat(string id) { RequireLogin(); return Cloud("getChat", new() { ["c"] = id }); }
    public Task<JsonNode?> Messages(string id, long? before = null,bool newer=true)
    {
        RequireLogin(); JsonObject data = new() { ["c"] = id, ["n"] = newer }; if (before > 0) data["d"] = before.Value;
        return Cloud("getMessages", data);
    }
    public Task<JsonNode?> SendMessage(string id, string text, string? reply = null)
    {
        RequireLogin(); if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Введите сообщение.");
        JsonObject data = new() { ["c"] = id, ["m"] = text.Trim() }; if (!string.IsNullOrEmpty(reply)) data["i"] = reply;
        return Cloud("sendMessage", data);
    }
    public Task<JsonNode?> StartChat(string userId) { RequireLogin(); return Cloud("startChat", new() { ["u"] = userId, ["t"] = 0 }); }
    public Task<JsonNode?> Notifications(long cursor = -1) { RequireLogin(); return Cloud("getNotifications", new() { ["d"] = cursor }); }
    public Task<JsonNode?> UnreadCounts() { RequireLogin(); return Cloud("countUnread"); }
    public Task<JsonNode?> MarkNotificationsSeen() { RequireLogin(); return Cloud("resetNotificationCount"); }
    public async Task<JsonNode?> Feed(string name, double cursor = -1, string? query = null, string? userId = null, CancellationToken cancel = default)
    {
        JsonObject p = name=="postSearch2"?JsonNode.Parse(query??"{}")!.AsObject():new() { ["r"] = RatingMask };
        p["d"]=cursor; if(!p.ContainsKey("r"))p["r"]=RatingMask;
        if (query is not null && name!="postSearch2") p["f"] = query;
        if (userId is not null) p["u"] = userId;
        var result = await Cloud(name, p, cancel);
        ApiShape.CheckFeed(name, result);
        return result;
    }
    public string Media(string file, string size = "preview") => DataUrl + size + "/" + file.TrimStart('/');
    public string PostLink(string id)=>WebsiteUrl+"posts/"+Uri.EscapeDataString(id);
    public Task<JsonNode?> DeletePost(string id) { RequireLogin();return Cloud("deletePost",new() { ["p"]=id }); }
    public async Task<string> Translate(string text,string language,CancellationToken cancellationToken=default)
    {
        if(string.IsNullOrWhiteSpace(text))throw new ApiException("В публикации нет текста для перевода.",0);
        if(text.Length>12000)throw new ApiException("Текст слишком длинный для перевода.",0);
        string target=language.Split('-','_')[0].ToLowerInvariant();if(target.Length!=2)target="en";
        using var request=new HttpRequestMessage(HttpMethod.Post,"https://api.efurry.net/translate") { Content=new StringContent(new JsonObject { ["q"]=text,["source"]="auto",["target"]=target,["alternatives"]=0 }.ToJsonString(),Encoding.UTF8,"application/json") };
        CheckCooldown();CountNetworkRequest();using var response=await client.SendAsync(request,cancellationToken);ObserveResponse(response);
        if(!response.IsSuccessStatusCode)throw new ApiException("Сервис перевода сейчас недоступен. Попробуйте позже.",(int)response.StatusCode);
        JsonNode? result;try { result=JsonNode.Parse(await response.Content.ReadAsStringAsync()); }catch(System.Text.Json.JsonException){throw new ApiException("Сервис перевода вернул неожиданный ответ.",0);}
        if(result?["detectedLanguage"] is JsonObject detection && string.Equals(detection.S("language").Split('-','_')[0],target,StringComparison.OrdinalIgnoreCase))return text;
        string translated=result.S("translatedText");if(translated.Length==0)throw new ApiException("Сервис не вернул перевод.",0);return translated;
    }
    public void Dispose() { uploadClient.Dispose();client.Dispose(); }
}

internal static class SessionStore
{
    internal static readonly string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "eFurDesktop");
    private static string FilePath => Path.Combine(DirectoryPath, "session.bin");
    public static bool Exists => File.Exists(FilePath);
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Length; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
    internal static byte[] Protect(byte[] bytes, bool encrypt)
    {
        Blob input = new() { Length = bytes.Length, Data = Marshal.AllocHGlobal(bytes.Length) };
        Blob output = default;
        try
        {
            Marshal.Copy(bytes, 0, input.Data, bytes.Length);
            bool ok = encrypt ? CryptProtectData(ref input, "eFur Desktop session", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            byte[] result = new byte[output.Length]; Marshal.Copy(output.Data, result, 0, result.Length); return result;
        }
        finally { for (int i = 0; i < input.Length; i++) Marshal.WriteByte(input.Data, i, 0); Marshal.FreeHGlobal(input.Data); if (output.Data != IntPtr.Zero) LocalFree(output.Data); }
    }
    public static void Save(string token)
    {
        Directory.CreateDirectory(DirectoryPath);
        byte[] encrypted = Protect(Encoding.UTF8.GetBytes(token), true);
        string temporary = FilePath + ".tmp";
        File.WriteAllBytes(temporary, encrypted); File.Move(temporary, FilePath, true);
    }
    public static string? Load()
    {
        if (!File.Exists(FilePath)) return null;
        try { return Encoding.UTF8.GetString(Protect(File.ReadAllBytes(FilePath), false)); }
        catch (System.ComponentModel.Win32Exception) { throw new ApiException("Не удалось расшифровать сохранённый вход в этой учётной записи Windows. Файл оставлен без изменений; можно повторить вход.",0); }
    }
    public static void Delete() { if (File.Exists(FilePath)) File.Delete(FilePath); }
}

internal sealed record Post(JsonNode Data, bool Favorite, long Cursor)
{
    public bool Revealed { get; set; }
    public bool LocallyDeleted { get; set; }
    public string Id => Data.S("objectId");
    public JsonNode? Author => Data["u"];
    public string Title => Data.S("f");
    public string Text => string.Join("\n\n", new[] { Data.S("i"), Data.S("g") }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
    public IReadOnlyList<JsonNode> MediaFiles => Data["d2"] is JsonArray a ? a.OfType<JsonNode>().ToList() : Data["d1"] is JsonObject o ? [o] : [];
    public string ImageFile => MediaFiles.FirstOrDefault().S("f");
    public string VideoFile => MediaFiles.FirstOrDefault().S("v");
    public long Likes => Data.L("k");
    public long Comments => Data.L("j");
    public bool Sensitive => Data.L("r") > 0 || Data["cw"].Items().Any();
    public static Post? From(JsonNode item)
    {
        var p = item["p"] ?? (item.S("className") == "Post" ? item : null);
        if (p is null || string.IsNullOrEmpty(p.S("objectId"))) return null;
        long cursor = item.L("d", DateTimeOffset.TryParse(p.S("createdAt"), out var date) ? date.ToUnixTimeMilliseconds() : -1);
        return new(p.DeepClone(), item.B("f"), cursor);
    }
}
