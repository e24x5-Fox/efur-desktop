using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal sealed class SavedAccount
{
    public string UserId { get; set; } = "";
    public string Token { get; set; } = "";
    public JsonObject Profile { get; set; } = new();
    public bool Remembered { get; set; }
    public override string ToString() => "Saved account";
    public static SavedAccount Create(string token, JsonNode user, bool remembered)
    {
        var safe = new JsonObject();
        foreach (string key in new[] { "objectId", "username", "dn", "is", "ie", "bs", "be", "email" })
            if (user[key] is JsonValue value) safe[key] = value.DeepClone();
        return new() { UserId = user.S("objectId"), Token = token, Profile = safe, Remembered = remembered };
    }
}
internal sealed class AccountEnvelope
{
    public string? ActiveUserId { get; set; }
    public List<SavedAccount> Accounts { get; set; } = [];
}
internal sealed class AccountVault(string? customPath = null)
{
    private string PathName => customPath ?? Path.Combine(SessionStore.DirectoryPath, "accounts.bin");
    public AccountEnvelope Read()
    {
        if (!File.Exists(PathName)) return new();
        byte[] clear = SessionStore.Protect(File.ReadAllBytes(PathName), false);
        try
        {
            var envelope = JsonSerializer.Deserialize<AccountEnvelope>(clear) ?? throw new InvalidDataException("Account data is empty");
            if (envelope.Accounts is null || envelope.Accounts.Any(a => a.UserId.Length == 0 || a.Token.Length == 0)) throw new InvalidDataException("Account data is invalid");
            return envelope;
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(clear); }
    }
    private void Write(AccountEnvelope envelope)
    {
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(envelope);
        byte[] encrypted;
        try { encrypted = SessionStore.Protect(clear, true); }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(clear); }
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        string temp = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temp, encrypted); File.Move(temp, PathName, true);
    }
    public void Remember(SavedAccount account, bool active)
    {
        var envelope = Read(); var previous = envelope.Accounts.FirstOrDefault(a => a.UserId == account.UserId);
        bool same = previous is not null && previous.Token == account.Token && previous.Profile.ToJsonString() == account.Profile.ToJsonString() && previous.Remembered;
        if (same && (!active || envelope.ActiveUserId == account.UserId)) return;
        envelope.Accounts.RemoveAll(a => a.UserId == account.UserId); envelope.Accounts.Add(account);
        if (active) envelope.ActiveUserId = account.UserId;
        Write(envelope);
    }
    public void Deactivate()
    {
        var envelope = Read(); if (envelope.ActiveUserId is null) return; envelope.ActiveUserId = null; Write(envelope);
    }
    public void Remove(string id)
    {
        var envelope = Read(); if (envelope.Accounts.RemoveAll(a => a.UserId == id) == 0) return;
        if (envelope.ActiveUserId == id) envelope.ActiveUserId = null; Write(envelope);
    }
}
