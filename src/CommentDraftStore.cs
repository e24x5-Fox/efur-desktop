using System.IO;
using System.Text;
using System.Text.Json;

namespace Efur.Desktop;

internal sealed class CommentDraftStore(string path)
{
    internal Dictionary<string,string> Load()
    {
        try{return File.Exists(path)?JsonSerializer.Deserialize<Dictionary<string,string>>(Encoding.UTF8.GetString(SessionStore.Protect(File.ReadAllBytes(path),false)))??[]:[];}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or JsonException or System.ComponentModel.Win32Exception){return [];}
    }
    internal void Save(Dictionary<string,string> drafts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,SessionStore.Protect(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(drafts)),true));File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
