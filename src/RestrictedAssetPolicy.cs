using System.IO;
using System.Text.Json;

namespace Efur.Desktop;

internal sealed class RestrictedAssetPolicy
{
    private readonly object sync=new();
    private readonly HashSet<string> blocked=[];
    private readonly string path;
    private bool migrating;
    internal string? CleanupError {get;private set;}
    internal RestrictedAssetPolicy(string directory)
    {
        path=Path.Combine(directory,"restricted-assets-v1.json");
        try{var hashes=JsonSerializer.Deserialize<string[]>(File.ReadAllText(path));if(hashes is null||hashes.Any(h=>h is null||h.Length!=64||!h.All(Uri.IsHexDigit)))throw new IOException("Invalid cache policy");blocked.UnionWith(hashes.Select(h=>h.ToUpperInvariant()));}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){migrating=true;}
    }
    private static string Identity(string key)=>DiskAssetCache.Key(key.Split('|')[0]);
    internal bool IsRestricted(string key){lock(sync)return blocked.Contains(Identity(key));}
    internal bool MigrationPending {get{lock(sync)return migrating;}}
    internal bool Bypass(string key){lock(sync)return migrating||blocked.Contains(Identity(key));}
    internal bool Block(IEnumerable<string> urls)
    {
        lock(sync)
        {
            bool changed=false;foreach(string url in urls)changed|=blocked.Add(Identity(url));
            if(changed&&!migrating)Persist();return changed;
        }
    }
    private void Persist()
    {
        string? temporary=null;
        try{Directory.CreateDirectory(Path.GetDirectoryName(path)!);temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";File.WriteAllText(temporary,JsonSerializer.Serialize(blocked));File.Move(temporary,path,true);temporary=null;}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){CleanupError="Не удалось сохранить правила кеша. Кеширование отключено до успешной очистки.";migrating=true;}
        finally{if(temporary is not null)try{File.Delete(temporary);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}}
    }
    internal async Task Initialize(DiskAssetCache images,DiskAssetCache media)
    {
        lock(sync){if(!migrating)return;}
        await Task.WhenAll(images.Clear(),media.Clear());
        bool remaining=await images.HasRemnants()||await media.HasRemnants();
        lock(sync)
        {
            if(remaining){CleanupError="Не удалось удалить часть старого кеша. Закройте старые версии eFur и повторите очистку.";return;}
            migrating=false;CleanupError=null;Persist();
        }
    }
}
