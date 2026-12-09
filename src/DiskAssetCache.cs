using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Efur.Desktop;

internal sealed record CacheUsage(long Bytes,int Files);

internal sealed class DiskAssetCache
{
    internal readonly string DirectoryPath;
    internal long Limit {get;private set;}
    private readonly int maxEntry;
    private readonly object sync=new();
    private long generation, readHits;
    internal long ReadHits=>Interlocked.Read(ref readHits);
    private readonly ConcurrentDictionary<string,Lazy<Task<byte[]>>> pending=new();
    private readonly Func<string,bool>? bypass;
    private readonly Func<string,bool>? encrypt;
    private static bool ProtectionError(Exception ex)=>ex is CryptographicException or System.ComponentModel.Win32Exception;
    internal bool Volatile(string key)=>bypass?.Invoke(key)==true||encrypt?.Invoke(key)==true;
    private bool SkipDisk(string key)=>bypass?.Invoke(key)==true;
    internal Task Initialization {get;set;}=Task.CompletedTask;
    internal string? RemovalError {get;private set;}
    internal DiskAssetCache(string directory,long limit,int maxEntry=30_000_000,Func<string,bool>? bypass=null,Func<string,bool>? encrypt=null)
    {
        DirectoryPath=Path.GetFullPath(directory);Limit=limit;this.maxEntry=maxEntry;this.bypass=bypass;this.encrypt=encrypt;
    }
    internal static string Key(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private string Entry(string key,bool protectedEntry=false)=>Path.Combine(DirectoryPath,Key(protectedEntry?"dpapi-v1:"+key:key)+(protectedEntry?".protected.entry":".entry"));
    private bool SafeDirectory()
    {
        if(!Directory.Exists(DirectoryPath))return true;
        return (File.GetAttributes(DirectoryPath)&FileAttributes.ReparsePoint)==0;
    }
    private FileInfo[] Files()=>SafeDirectory()&&Directory.Exists(DirectoryPath)?new DirectoryInfo(DirectoryPath).GetFiles("*.entry",SearchOption.TopDirectoryOnly).Where(f=>(f.Attributes&FileAttributes.ReparsePoint)==0&&(f.Name.Length==70||f.Name.Length==80&&f.Name.EndsWith(".protected.entry",StringComparison.Ordinal))).ToArray():[];
    private FileInfo[] Parts()=>SafeDirectory()&&Directory.Exists(DirectoryPath)?new DirectoryInfo(DirectoryPath).GetFiles("*.part",SearchOption.TopDirectoryOnly).Where(f=>(f.Attributes&FileAttributes.ReparsePoint)==0&&(f.Name.Length==108&&f.Name.Substring(64,7)==".entry."||f.Name.Length==118&&f.Name.Substring(64,17)==".protected.entry.")&&f.Name[..64].All(Uri.IsHexDigit)).ToArray():[];
    internal Task<bool> HasRemnants()=>Task.Run(()=>{lock(sync)return Files().Length>0||Parts().Length>0;});
    internal async Task<byte[]?> Read(string key, CancellationToken cancel = default)
    {
        await Initialization.WaitAsync(cancel);
        return await Task.Run<byte[]?>(()=>{
        lock(sync)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if(SkipDisk(key)||!SafeDirectory())return null;bool protectedEntry=encrypt?.Invoke(key)==true;string path=Entry(key,protectedEntry);var info=new FileInfo(path);
                if(!info.Exists)return null;if(info.Length<=0||info.Length>(long)maxEntry+(protectedEntry?4096:0)||(info.Attributes&FileAttributes.ReparsePoint)!=0){return null;}
                byte[] data=File.ReadAllBytes(path);
                if(protectedEntry)
                {
                    data=SessionStore.Protect(data,false);
                    if(data.Length==0||data.Length>maxEntry)return null;
                }
                if(!protectedEntry&&encrypt?.Invoke(key)==true)return null;
                File.SetLastWriteTimeUtc(path,DateTime.UtcNow);return data;
            }
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException||ProtectionError(ex)){return null;}
        }
        }, cancel);
    }
    internal async Task<byte[]?> ReadCached(string key, CancellationToken cancel)
    {
        var data = await Read(key, cancel);
        if (data is not null) Interlocked.Increment(ref readHits);
        return data;
    }
    internal Task Remove(string key,bool plaintextOnly=false)=>Task.Run(()=>{lock(sync){try{if(SafeDirectory()){File.Delete(Entry(key));if(!plaintextOnly)File.Delete(Entry(key,true));
                    string prefix=Key(key)+".entry.", encryptedPrefix=Key("dpapi-v1:"+key)+".protected.entry.";
                    foreach(var file in Parts().Where(f=>f.Name.StartsWith(prefix,StringComparison.Ordinal)||!plaintextOnly&&f.Name.StartsWith(encryptedPrefix,StringComparison.Ordinal)))file.Delete();}}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){RemovalError="Часть старого кеша не удалена. Закройте старые версии приложения и повторите очистку.";}}});
    internal async Task<byte[]> Get(string key,Func<Task<byte[]>> fetch,CancellationToken cancel=default)
    {
        await Initialization.WaitAsync(cancel);
        if(SkipDisk(key))return await fetch().WaitAsync(cancel);
        var cached=await Read(key);if(cached is not null){Interlocked.Increment(ref readHits);return cached;}
        long epoch;lock(sync)epoch=generation;
        string operation=epoch+":"+Key(key);
        var lazy=pending.GetOrAdd(operation,ignored=>new Lazy<Task<byte[]>>(async()=>
        {
            try
            {
                var existing=await Read(key);if(existing is not null){Interlocked.Increment(ref readHits);return existing;}
                var bytes=await fetch();if(bytes.Length==0||bytes.Length>maxEntry)throw new IOException("Cache entry exceeds the size limit");
                await Task.Run(()=>Write(key,bytes,epoch));return bytes;
            }
            finally{pending.TryRemove(operation,out _);}
        }));
        return await lazy.Value.WaitAsync(cancel);
    }
    private void Write(string key,byte[] data,long epoch)
    {
        lock(sync)
        {
            if(epoch!=generation||data.Length>Limit||SkipDisk(key))return;
            string? temp=null;
            try
            {
                if(!SafeDirectory())return;Directory.CreateDirectory(DirectoryPath);bool protectedEntry=encrypt?.Invoke(key)==true;
                byte[] stored=protectedEntry?SessionStore.Protect(data,true):data;
                if(stored.Length>Limit||!protectedEntry&&encrypt?.Invoke(key)==true)return;
                string destination=Entry(key,protectedEntry);temp=destination+"."+Guid.NewGuid().ToString("N")+".part";
                File.WriteAllBytes(temp,stored);File.Move(temp,destination,true);temp=null;TrimCore();
            }
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException||ProtectionError(ex)){}
            finally{if(temp is not null)try{File.Delete(temp);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException||ProtectionError(ex)){}}
        }
    }
    private void TrimCore()
    {
        if(SafeDirectory()&&Directory.Exists(DirectoryPath))foreach(var part in new DirectoryInfo(DirectoryPath).GetFiles("*.part"))
            if(part.Name.Length==108&&part.Name.Contains(".entry.")&&(part.Attributes&FileAttributes.ReparsePoint)==0&&part.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-1))try{part.Delete();}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException||ProtectionError(ex)){}
        var files=Files().OrderBy(f=>f.LastWriteTimeUtc).ToArray();long total=files.Sum(f=>f.Length);
        foreach(var file in files){if(total<=Limit)break;try{long size=file.Length;file.Delete();total-=size;}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException||ProtectionError(ex)){}}
    }
    internal Task Trim()=>Task.Run(()=>{lock(sync){try{TrimCore();}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException||ProtectionError(ex)){}}});
    internal async Task SetLimit(long limit){await Initialization;lock(sync)Limit=Math.Max(0,limit);await Trim();}
    internal Task<CacheUsage> Usage()=>Task.Run(()=>{lock(sync){try{var files=Files();return new CacheUsage(files.Sum(f=>f.Length),files.Length);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return new CacheUsage(0,0);}}});
    internal Task Clear(bool plaintextOnly=false)=>Task.Run(()=>
    {
        lock(sync)
        {
            generation++;
            RemovalError=null;
            // Only immediate cache entries owned by this store. Never remove account data or directories.
            foreach(var file in Files().Concat(Parts()).Where(f=>!plaintextOnly||!f.Name.Contains(".protected.entry",StringComparison.Ordinal)))try{file.Delete();}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){RemovalError="Часть старого кеша не удалена. Закройте старые версии приложения и повторите очистку.";}
        }
    });
}
