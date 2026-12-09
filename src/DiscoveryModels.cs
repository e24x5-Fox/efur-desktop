using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal sealed class PostSearchOptions
{
    public List<int> Ratings { get; set; }=[0];
    public List<int> Types { get; set; }=[0,2,4,1,3,6];
    public List<long> Categories { get; set; }=[];
    public List<long> Content { get; set; }=[];
    public List<long> Sensitive { get; set; }=[];
    public string Tags { get; set; }="";
    public int Order { get; set; }
    public bool AnyCategory { get; set; }
    public bool AnyContent { get; set; }
    public bool AnySensitive { get; set; }
    private static JsonArray Numbers<T>(IEnumerable<T> values)=>new(values.Select(x=>JsonValue.Create(x)).ToArray());
    internal JsonObject Parameters()=>new()
    {
        ["r"]=Numbers(Ratings),["v"]=Numbers(Types),["c"]=Numbers(Categories.Order()),["cf"]=Numbers(Content.Order()),["cw"]=Numbers(Sensitive.Order()),
        ["a1"]=AnyCategory,["a2"]=AnyContent,["a3"]=AnySensitive,["o"]=Order,
        ["t"]=new JsonArray(Tags.Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).Select(x=>JsonValue.Create(x)).ToArray())
    };
}

internal static class DiscoveryProtocol
{
    internal static JsonObject ListParameters(string kind,int order,string? search,long cursor,bool includeSensitiveTags)
    {
        var result=new JsonObject { ["d"]=cursor };
        if(search is null)result["o"]=order;else result["n"]=search;
        if(kind=="tags"&&includeSensitiveTags)result["s"]=false;
        return result;
    }
    internal static string Function(string kind,string? search)=>kind switch {"tags"=>"getTags","chats"=>search is null?"browseChats":"searchChats",_=>search is null?"getUsers":"searchUsers"};
    internal static long ListCursor(string kind,int order,bool searching,int count,IReadOnlyList<JsonNode> rows)
    {
        if(rows.Count==0)return -1;
        if(kind=="chats"||searching||kind=="tags"&&order==1||kind=="users"&&order>=2)return count;
        var row=rows[^1];return ModelTime.At(kind=="users"?row["u"]??row:row,kind=="users"?"createdAt":"updatedAt");
    }
    internal static double PostCursor(string? serialized,double previous,IReadOnlyList<Post> posts)
    {
        int order=(int)JsonNode.Parse(serialized??"{}").L("o");
        if(order>=2)return (previous<0?0:previous)+posts.Count;
        foreach(var post in posts)if(post.Cursor>=0)previous=previous<0?post.Cursor:order==1?Math.Max(previous,post.Cursor):Math.Min(previous,post.Cursor);
        return previous;
    }
}

internal sealed partial class EfurApi
{
    internal Task<JsonNode?> DiscoveryList(string kind,int order,string? search,long cursor,bool includeSensitiveTags,CancellationToken cancel=default)=>Cloud(DiscoveryProtocol.Function(kind,search),DiscoveryProtocol.ListParameters(kind,order,search,cursor,includeSensitiveTags),cancel);
}
