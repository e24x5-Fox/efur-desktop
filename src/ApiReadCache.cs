using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal sealed class ApiReadCache(Func<DateTimeOffset> now)
{
    private sealed record Entry(JsonNode? Value,DateTimeOffset Expires,int Bytes,long Age);
    private readonly object sync=new();
    private readonly Dictionary<(string Scope, string Key),Entry> entries=[];
    private readonly Dictionary<string,long> scopeGenerations=[];
    private readonly ConcurrentDictionary<(long Generation, long ScopeGeneration, string Scope, string Key),Lazy<Task<JsonNode?>>> pending=new();
    private long generation,age,hits,shared;
    internal long Hits=>Interlocked.Read(ref hits);
    internal long Shared=>Interlocked.Read(ref shared);
    internal void Clear()
    {
        lock (sync)
        {
            generation++;
            entries.Clear();
            scopeGenerations.Clear();
        }
    }

    internal void ClearScope(string scope)
    {
        lock (sync)
        {
            scopeGenerations[scope] = scopeGenerations.GetValueOrDefault(scope) + 1;
            foreach (var key in entries.Keys.Where(key => key.Scope == scope).ToArray())
                entries.Remove(key);
        }
    }
    internal static string Canonical(JsonNode? node)=>node switch
    {
        JsonObject obj=>"{"+string.Join(',',obj.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>System.Text.Json.JsonSerializer.Serialize(p.Key)+":"+Canonical(p.Value)))+"}",
        JsonArray array=>"["+string.Join(',',array.Select(Canonical))+"]",_=>node?.ToJsonString()??"null"
    };
    internal async Task<JsonNode?> Get(string key,TimeSpan ttl,Func<Task<JsonNode?>> fetch,CancellationToken cancel=default,string scope="")
    {
        long epoch, scopeEpoch;
        var cacheKey = (Scope: scope, Key: key);
        lock(sync)
        {
            foreach(var expired in entries.Where(p=>p.Value.Expires<=now()).Select(p=>p.Key).ToArray())entries.Remove(expired);
            if(entries.TryGetValue(cacheKey,out var hit)){entries[cacheKey]=hit with {Age=++age};Interlocked.Increment(ref hits);return hit.Value?.DeepClone();}
            epoch=generation;
            scopeEpoch=scopeGenerations.GetValueOrDefault(scope);
        }
        var operation = (epoch, scopeEpoch, scope, key);
        var fresh=new Lazy<Task<JsonNode?>>(async()=>
        {
            try
            {
                var result=await fetch();int bytes=Encoding.UTF8.GetByteCount(result?.ToJsonString()??"null");
                lock(sync)
                {
                    if(epoch==generation&&scopeEpoch==scopeGenerations.GetValueOrDefault(scope)&&bytes<=2*1024*1024)
                    {
                        entries[cacheKey]=new(result?.DeepClone(),now()+ttl,bytes,++age);long used=entries.Values.Sum(e=>(long)e.Bytes);
                        foreach(var oldest in entries.OrderBy(e=>e.Value.Age).ToArray()){if(entries.Count<=64&&used<=16*1024*1024)break;used-=oldest.Value.Bytes;entries.Remove(oldest.Key);}
                    }
                }
                return result;
            }
            finally{pending.TryRemove(operation,out _);}
        });
        var selected=pending.GetOrAdd(operation,fresh);if(!ReferenceEquals(selected,fresh))Interlocked.Increment(ref shared);
        return (await selected.Value.WaitAsync(cancel))?.DeepClone();
    }
}

internal static class ApiReadRules
{
    private static readonly HashSet<string> live=["countUnread","getChat","getMessages","getComments","getUserEditProfile3","getQuota2","getPurchases"];
    private static readonly HashSet<string> feeds=["getNewPosts3","getTrendingPosts","getFollowingPosts2","getNewsPosts2","getUserGallery2","getUserGalleryFav","postSearch2","searchPosts"];
    private static readonly HashSet<string> metadata=["getStats","getAbout","getUserProfile3","getFollowers","getProfileComments","getBlockedUsers","getContentPreferences","getUsers","searchUsers","getComics","getSinglePost2","getNotificationCommentData"];
    internal static bool IsRead(string path,JsonObject? data)=>data is null||path.StartsWith("functions/",StringComparison.Ordinal)&&(live.Contains(path[10..])||feeds.Contains(path[10..])||metadata.Contains(path[10..])||path is "functions/getChats" or "functions/getNotifications");
    internal static TimeSpan Lifetime(string path,JsonObject? data)
    {
        if(path=="config")return TimeSpan.FromMinutes(15);
        if(path.StartsWith("classes/Config?",StringComparison.Ordinal))return TimeSpan.FromMinutes(30);
        if(!path.StartsWith("functions/",StringComparison.Ordinal))return TimeSpan.Zero;
        string name=path[10..];
        if(name=="countUnread")return TimeSpan.FromSeconds(2);
        if(name is "getChats" or "getNotifications")return TimeSpan.FromSeconds(data.L("d",-1)>0?120:60);
        if(name=="getNewsPosts2")return TimeSpan.FromMinutes(3);
        if(name=="getUserProfile3")return TimeSpan.FromMinutes(2);
        if(feeds.Contains(name))return TimeSpan.FromSeconds(data.L("d",-1)>0?120:30);
        if(metadata.Contains(name))return TimeSpan.FromSeconds(30);
        return TimeSpan.Zero;
    }
}

internal sealed partial class EfurApi
{
    private readonly ApiReadCache readCache;
    private readonly SemaphoreSlim apiSlots=new(2);
    private readonly object cooldownSync=new();
    private DateTimeOffset cooldownUntil;
    private long networkRequests;
    internal Func<DateTimeOffset> Clock {get;set;}=()=>DateTimeOffset.UtcNow;
    internal bool ReadCachingEnabled {get;set;}
    internal long NetworkRequests=>Interlocked.Read(ref networkRequests);
    internal long ReadCacheHits=>readCache.Hits;
    internal long SharedReads=>readCache.Shared;
    internal TimeSpan CooldownRemaining {get{lock(cooldownSync)return cooldownUntil>Clock()?cooldownUntil-Clock():TimeSpan.Zero;}}
    internal void InvalidateReadCache()=>readCache.Clear();
    internal void InvalidateFunctionCache(string name)=>readCache.ClearScope("functions/"+name);
    internal void CountNetworkRequest()=>Interlocked.Increment(ref networkRequests);
    private void CheckCooldown(){if(CooldownRemaining>TimeSpan.Zero)throw new ApiException("Сервер попросил подождать перед следующим запросом. Повторите позже.",429);}
    internal void ObserveResponse(System.Net.Http.HttpResponseMessage response)
    {
        if((int)response.StatusCode!=429)return;
        var retry=response.Headers.RetryAfter;var until=retry?.Date??Clock()+(retry?.Delta??TimeSpan.FromMinutes(1));
        lock(cooldownSync){if(until>cooldownUntil)cooldownUntil=until;}
    }
    private async Task<JsonNode?> ReadAwareRequest(string path,JsonObject? data,CancellationToken cancel)
    {
        string? authentication=SignedIn&&path!="login"?Token:null;
        var snapshot=data?.DeepClone().AsObject();bool isRead=ApiReadRules.IsRead(path,snapshot);var ttl=ApiReadRules.Lifetime(path,snapshot);
        if(!isRead)InvalidateReadCache();
        try
        {
            if(ReadCachingEnabled&&ttl>TimeSpan.Zero)
            {
                string key=DiskAssetCache.Key(authentication??"guest")+":"+ApiReadCache.Canonical(snapshot);
                return await readCache.Get(key,ttl,async()=>
                {
                    var body=await SendRequestCore(path,snapshot,authentication,CancellationToken.None);
                    bool valid=path.StartsWith("functions/",StringComparison.Ordinal)?body is JsonObject envelope&&envelope.ContainsKey("result"):path=="config"?body?["params"] is JsonObject:body?["results"] is JsonArray;
                    if(!valid)throw new ApiException("Сервер вернул неожиданный формат данных. Ответ не сохранён в кеше.",0);
                    return body;
                },cancel,path);
            }
            return await SendRequestCore(path,snapshot,authentication,cancel);
        }
        finally{if(!isRead)InvalidateReadCache();}
    }
}
