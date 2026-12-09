using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal sealed class CommentItem
{
    internal required string Id,PostId;
    internal string? ParentId,ReplyId;
    internal JsonNode? Author,ReplyAuthor;
    internal string Text="",DeletedText="";
    internal long Created,Likes,Replies;
    internal bool Favorite,Deleted;
    internal static string Reference(JsonNode? node)=>node is JsonObject?node.S("objectId"):node is JsonValue?node.ToString():"";
    internal static CommentItem? From(JsonNode row,string post,HashSet<string>? favorites=null)
    {
        var data=row.S("objectId").Length>0?row:row["c"]??row;string id=data.S("objectId");if(id.Length==0)return null;
        return new(){Id=id,PostId=Reference(data["p"]) is {Length:>0} p?p:post,ParentId=Reference(data["c"]),ReplyId=Reference(data["r"]),Author=data["u"]?.DeepClone(),ReplyAuthor=data["r"] is JsonObject reply?reply["u"]?.DeepClone():null,Text=data.S("t"),DeletedText=data.S("z"),Created=ModelTime.At(data,"createdAt"),Likes=Math.Max(0,data.L("s")),Replies=Math.Max(0,data.L("q")),Favorite=favorites?.Contains(id)==true||row.B("f"),Deleted=data.B("x")};
    }
    internal static List<CommentItem> Page(JsonNode? result,string post)
    {
        var favorites=(result is JsonObject?result["f"].Items():[]).Select(x=>x.ToString()).ToHashSet();var rows=result is JsonArray?result:result?["c"];
        if(rows is not JsonArray)throw new ApiException("Неожиданный ответ списка комментариев.",0);
        return rows.Items().Select(x=>From(x,post,favorites)).OfType<CommentItem>().ToList();
    }
}

internal sealed partial class EfurApi
{
    internal Task<JsonNode?> Comments(string post,long before,string? parent=null,CancellationToken cancel=default)
    {var data=new JsonObject{["p"]=post,["d"]=before};if(!string.IsNullOrEmpty(parent))data["c"]=parent;return Cloud("getComments",data,cancel);}
    internal Task<JsonNode?> CreateComment(string post,string text,string? parent=null,string? reply=null)
    {RequireLogin();if(string.IsNullOrWhiteSpace(text)||text.Length>10000)throw new ApiException("Введите комментарий длиной до 10000 символов.",0);var data=new JsonObject{["p"]=post,["t"]=text};if(!string.IsNullOrEmpty(parent))data["c"]=parent;if(!string.IsNullOrEmpty(reply))data["r"]=reply;return Cloud("createComment",data);}
    internal Task<JsonNode?> FavoriteComment(string id,bool value){RequireLogin();return Cloud("favComment",new(){["c"]=id,["a"]=value});}
    internal Task<JsonNode?> EditComment(string id,string text){RequireLogin();return Cloud("editComment",new(){["c"]=id,["t"]=text});}
    internal Task<JsonNode?> DeleteComment(string id){RequireLogin();return Cloud("deleteComment",new(){["c"]=id});}
}
