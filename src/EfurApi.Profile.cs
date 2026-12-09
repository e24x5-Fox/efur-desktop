using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal sealed partial class EfurApi
{
    public Task<JsonNode?> EditProfileData() { RequireLogin();return Cloud("getUserEditProfile3",new(){["u"]=User.S("objectId")}); }
    public async Task SaveProfile(ProfileDraft draft,bool adult)
    {
        RequireLogin();var data=draft.Payload(User.S("objectId"),adult);
        var result=await Cloud("editProfile3",data);
        if(!result.B("b"))throw new ApiException("Сервер не подтвердил сохранение профиля.",0);
    }
    public async Task SetProfileImage(byte[] bytes,bool icon,bool adult)
    {
        RequireLogin();if(bytes.Length==0 || bytes.Length>15_000_000)throw new ArgumentException("Размер изображения должен быть не больше 15 МБ.");
        string name=Guid.NewGuid().ToString("N")+".jpg";
        using var req=new HttpRequestMessage(HttpMethod.Post,BaseUrl+"files/"+name);
        req.Headers.Add("X-Parse-Session-Token",Token);
        req.Content=new ByteArrayContent(bytes);req.Content.Headers.ContentType=new MediaTypeHeaderValue("image/jpeg");
        CheckCooldown();CountNetworkRequest();using var response=await client.SendAsync(req);ObserveResponse(response);var file=JsonNode.Parse(await response.Content.ReadAsStringAsync());
        if(!response.IsSuccessStatusCode || string.IsNullOrEmpty(file.S("name")))throw new ApiException("Не удалось загрузить изображение.",(int)response.StatusCode);
        await Cloud("setProfileIcon3",new(){["h"]=new JsonObject{["__type"]="File",["name"]=file.S("name"),["url"]=file.S("url")},["i"]=icon,["a"]=adult});
    }
    public Task<JsonNode?> RemoveProfileImage(bool icon,bool adult)
    { RequireLogin();return Cloud("deleteProfileImage",new(){["u"]=User.S("objectId"),["i"]=icon,["a"]=adult}); }
}

internal sealed class ProfileDraft
{
    internal string Username="",Name="",AdultName="",About="",AdultAbout="";
    internal int Favorites,Rating,Authors;
    internal bool PublicComments=true;
    internal long? Birthday;
    internal bool BirthdayLocked;
    internal static ProfileDraft From(JsonNode? n)=>new(){Username=n.S("u"),Name=n.S("dn"),AdultName=n.S("dnad"),About=n.S("i"),AdultAbout=n.S("iad"),Favorites=(int)n.L("f"),Rating=(int)n.L("h"),Authors=(int)n.L("d"),PublicComments=n?["e"] is null||n.B("e"),Birthday=n.L("bd",-1)>0?n.L("bd"):null,BirthdayLocked=n.L("bd",-1)>0};
    internal int Age=>Birthday is long ms?AgeAt(DateTimeOffset.FromUnixTimeMilliseconds(ms).Date,DateTime.Today):0;
    internal static int AgeAt(DateTime birth,DateTime now)=>now.Year-birth.Year-(now.Date<birth.AddYears(now.Year-birth.Year).Date?1:0);
    internal JsonObject Payload(string owner,bool adult)
    {
        string name=(adult?AdultName:Name).Trim(),about=adult?AdultAbout:About;
        if(string.IsNullOrWhiteSpace(owner))throw new ArgumentException("Аккаунт не определён.");
        if(name.Length is <1 or >20)throw new ArgumentException("Имя должно содержать от 1 до 20 символов.");
        if(Username.Length is <1 or >15 || Username.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='.'&&c!='-'))throw new ArgumentException("Логин: 1–15 символов, латинские буквы, цифры, _, . и -.");
        if(about.Length>1000)throw new ArgumentException("Описание должно содержать не больше 1000 символов.");
        if(Favorites is <0 or >3 || Rating is <0 or >2 || Authors is <0 or >2)throw new ArgumentException("Некорректный вариант настройки.");
        if((adult||Rating>0||Favorites is 1 or 2)&&Age<18)throw new ArgumentException("Эти настройки доступны только совершеннолетним аккаунтам.");
        if(Authors==1&&Age<16 || Authors==2&&Age<18)throw new ArgumentException("Настройка возраста авторов недоступна для вашего возраста.");
        JsonObject data=new(){["u"]=owner,["ad"]=adult,["dn"]=name,["n"]=Username,["j"]=about,["f"]=Favorites,["b"]=Rating,["d"]=Authors,["e"]=PublicComments};
        if(!BirthdayLocked&&Birthday is long birthday)data["bd"]=birthday;
        return data;
    }
}
