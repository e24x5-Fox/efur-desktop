using System.Globalization;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal static class ModelTime
{
    public static long At(JsonNode? node, string key) => DateTimeOffset.TryParse(node.S(key), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time.ToUnixTimeMilliseconds() : node.L(key);
}
internal sealed record ChatItem(string Id, string Name, JsonNode? User, string Image, string Preview, long Updated, long Unread, JsonNode Raw)
{
    public static ChatItem? From(JsonNode item)
    {
        var member = item["c"]; var chat = member?["c"] ?? (member?.S("className") == "Chat" ? member : null);
        if (chat is null || chat.S("objectId").Length == 0) return null;
        var user = item["u"];
        string name = chat.L("t") == 0 ? user.Name() : chat.S("n", "Чат");
        return new(chat.S("objectId"), name, user?.DeepClone(), chat.L("t") == 0 ? user.S("is") : chat.S("j"), ChatMessage.From(item["m"])?.Preview ?? "", ModelTime.At(member, "updatedAt"), item.L("n"), item.DeepClone());
    }
}
internal sealed record ChatMessage(string Id, string ChatId, JsonNode? Author, string Text, long Created, bool Deleted, int Type, string File, string Video, string? ReplyId, string ReplyText)
{
    public string Preview => Deleted ? "Сообщение удалено" : Type >= 3 ? ControlText : Text.Length > 0 ? Text : File.Length > 0 ? "Медиа" : "";
    public string ControlText
    {
        get
        {
            string format = Locale.Get("chat_control_message_" + Type, "Служебное сообщение");
            return format.Replace("%1$s", Author.Name()).Replace("%2$s", Text);
        }
    }
    public static ChatMessage? From(JsonNode? node)
    {
        if (node is not JsonObject || node.S("objectId").Length == 0) return null;
        static string Reference(JsonNode? value)=>value is JsonObject?value.S("objectId"):value is JsonValue?value.ToString():"";
        return new(node.S("objectId"), Reference(node["c"]), node["u"]?.DeepClone(), node.S("b"), ModelTime.At(node,"createdAt"), node.B("x"), (int)node.L("t"), node["d"] is JsonObject?node["d"].S("f"):"", node["d"] is JsonObject?node["d"].S("v"):"", Reference(node["i"]), node["i"] is JsonObject?node["i"].S("b"):"");
    }
}
internal sealed record NotificationItem(string Id, int Type, bool Active, JsonNode? Actor, JsonNode? PostData, string Comment, long Cursor, long Timestamp, JsonNode Raw)
{
    public string Label
    {
        get
        {
            string key = Type switch
            {
                0 => "notification_type_faved_post" + (PostData?.L("v") switch { 0 => "_image", 1 => "_text", 2 => "_gif", 3 => "_poll", 4 => "_video", 6 => "_multi_image", _ => "" }),
                1 => Active ? "notification_type_followed" : "notification_type_unfollowed",
                2 => "notification_type_commented_post", 3 => "notification_type_replied", 4 => "notification_type_mentioned_in_comment", 5 => "notification_type_mentioned_in_post",
                50 => "notification_type_mod_deleted_post", 51 => "notification_type_mod_deleted_comment", _ => ""
            };
            return key.Length > 0 ? Locale.Get(key, "Уведомление").Replace("%1$s", Comment) : Raw.S("r", "Уведомление аккаунта");
        }
    }
    public static NotificationItem? From(JsonNode node)
    {
        if (node.S("objectId").Length == 0) return null;
        return new(node.S("objectId"), (int)node.L("t"), node.B("a"), node["f"]?.DeepClone(), node["p"]?.DeepClone(), node["c"].S("t"), ModelTime.At(node,"updatedAt"), node.L("d", ModelTime.At(node,"createdAt")), node.DeepClone());
    }
}
