using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;

namespace Efur.Desktop;

internal sealed class AccountPreferences
{
    public string BlockedTags { get; set; } = "";
    public string DesktopBackground { get; set; } = "default";
    public string DesktopAccent { get; set; } = "default";
    public int WallpaperOpacity { get; set; } = 35;
    public HashSet<long> HiddenFlags { get; set; } = [];
    public HashSet<long> EnabledSensitiveFlags { get; set; } = [];
    public HashSet<string> HiddenComments { get; set; } = [];
    public HashSet<string> HiddenPosts { get; set; } = [];
    public int Rating { get; set; } = 0;
    public bool HasContentPreferences { get; set; }
    public bool Allows(Post post)
    {
        if (HiddenPosts.Contains(post.Id)) return false;
        var tags = NormalizeTags(BlockedTags);
        if (post.Data["t"].Items().Any(x => tags.Contains(x.ToString().TrimStart('#')))) return false;
        return !post.Data["cf"].Items().Any(x => long.TryParse(x.ToString(), out var id) && HiddenFlags.Contains(id));
    }
    public static HashSet<string> NormalizeTags(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().TrimStart('#')).Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
    public bool RequiresWarning(Post post) => post.Data["cw"].Items().Any(x => !long.TryParse(x.ToString(), out var id) || !EnabledSensitiveFlags.Contains(id));
}

internal sealed class ClientPreferences
{
    [System.Text.Json.Serialization.JsonIgnore] public bool Transient { get; set; }
    public string Theme { get; set; } = "dark";
    public string Language { get; set; } = "ru";
    public bool SpellChecking { get; set; }=true;
    public string SpellingLanguage { get; set; }="auto";
    public bool QuickDeleteMode { get; set; }
    public bool WindowsNotifications { get; set; }=true;
    public bool NotifyChats { get; set; }=true;
    public bool NotifyAccountEvents { get; set; }=true;
    public bool NotificationPreview { get; set; }
    public bool NotificationSound { get; set; }=true;
    public bool NotifyWhileActive { get; set; }
    public bool AutoStartWindows { get; set; }
    public string LaunchMode { get; set; }="normal";
    public bool CloseToTray { get; set; }
    public bool MinimizeToTray { get; set; }
    public double SidebarWidth { get; set; }=SidebarSizing.Default;
    public double WheelSpeed { get; set; }=1;
    public bool SmoothScrolling { get; set; }
    public bool Animations { get; set; }=true;
    public bool AutoLoadFeed { get; set; }=true;
    public int ImageCacheMiB {get;set;}=2048;
    public int VideoCacheMiB {get;set;}=4096;
    public int MemoryCacheMiB {get;set;}=512;
    public int IdlePollSeconds {get;set;}=45;
    public int BackgroundPollSeconds {get;set;}=120;
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 860;
    public bool WindowMaximized { get; set; }
    public Dictionary<string, AccountPreferences> Accounts { get; set; } = [];
    private static string DefaultPath => Path.Combine(SessionStore.DirectoryPath, "preferences.json");
    public AccountPreferences For(string? userId)
    {
        string key = string.IsNullOrEmpty(userId) ? "guest" : userId;
        if (!Accounts.TryGetValue(key, out var account)) Accounts[key] = account = new();
        return account;
    }
    public static ClientPreferences Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new();
        try
        {
            var result = JsonSerializer.Deserialize<ClientPreferences>(File.ReadAllText(path)) ?? new();
            result.Accounts ??= [];
            result.SidebarWidth=SidebarSizing.Clamp(result.SidebarWidth);
            var budget=CacheBudget.From(result);result.ImageCacheMiB=budget.ImagesMiB;result.VideoCacheMiB=budget.VideoMiB;result.MemoryCacheMiB=budget.MemoryMiB;
            result.IdlePollSeconds=Math.Clamp(result.IdlePollSeconds,30,300);result.BackgroundPollSeconds=Math.Clamp(result.BackgroundPollSeconds,60,900);
            if(result.LaunchMode is not ("normal" or "minimized" or "tray"))result.LaunchMode="normal";
            result.WheelSpeed=double.IsFinite(result.WheelSpeed)?Math.Clamp(result.WheelSpeed,.25,4):1;
            if (result.Theme is not ("dark" or "light" or "system")) result.Theme = "dark";
            if (!Locale.Languages.ContainsKey(result.Language)) result.Language = "ru";
            if(result.SpellingLanguage is not ("auto" or "ru-RU" or "en-US"))result.SpellingLanguage="auto";
            return result;
        }
        catch (JsonException) { return new(); }
    }
    public void Save(string? path = null)
    {
        if (Transient && path is null) return;
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this)); File.Move(temp, path, true);
    }
}

internal static class Locale
{
    public static readonly IReadOnlyDictionary<string, string> Languages = new Dictionary<string, string>
    { ["en"]="English", ["es"]="Español", ["pl"]="Polski", ["pt"]="Português", ["ru"]="Русский", ["it"]="Italiano", ["zh"]="简体中文", ["tr"]="Türkçe", ["nl"]="Nederlands", ["fr"]="French", ["de"]="Deutsche", ["uk"]="Українська", ["fa"]="فارسی" };
    private static readonly JsonNode? strings = Load();
    public static string Language { get; set; } = "ru";
    private static JsonNode? Load()
    {
        var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/locales.json"));
        if (info is null) return null;
        using var stream = info.Stream; return JsonNode.Parse(stream);
    }
    public static string Get(string key, string fallback = "") => strings?[Language]?[key]?.ToString() ?? strings?["en"]?[key]?.ToString() ?? (fallback.Length > 0 ? fallback : key);
    public static string Label(string russian)
    {
        if (Language == "ru" || strings?["ru"] is not JsonObject ru) return russian;
        string? key = ru.FirstOrDefault(p => p.Value?.ToString() == russian).Key;
        if (key is null && strings?["en"] is JsonObject en) key = en.FirstOrDefault(p => p.Value?.ToString() == russian).Key;
        return key is null ? russian : Get(key, russian);
    }
}

internal static class Palette
{
    private static readonly Dictionary<string, SolidColorBrush> cache = new(StringComparer.OrdinalIgnoreCase);
    private static bool light;
    private static readonly Dictionary<string, string> LightColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["#171B20"]="#FFFFFF", ["#1B2025"]="#FFFFFF", ["#1E2227"]="#FBFBFB", ["#E3DCCC"]="#403D3A", ["#DFCEA6"]="#2B2520", ["#B6A680"]="#665C47", ["#CEB641"]="#ECC347", ["#8BCEFF"]="#2499CF", ["#343A40"]="#E6E5E2", ["#282D31"]="#EDECE2", ["#334B4739"]="#338C856C", ["#3A3D42"]="#EDECE2", ["#4B4739"]="#8C856C", ["#004B6F"]="#B8DFF3", ["#094251"]="#DCEFF5", ["#26272D"]="#FFFFFF", ["#405C5A61"]="#305E594E"
    };
    public static SolidColorBrush Brush(string hex)
    {
        if (!cache.TryGetValue(hex, out var brush)) cache[hex] = brush = new(Color(hex));
        return brush;
    }
    private static Color Color(string hex)
    {
        if(light && LightColors.TryGetValue(hex,out var value))hex=value;
        else if(!light)hex=hex.ToUpperInvariant() switch { "#171B20"=>"#1E1C21", "#1B2025"=>"#242126", "#1E2227"=>"#242126", "#282D31"=>"#302C33", _=>hex };
        return (Color)ColorConverter.ConvertFromString(hex);
    }
    public static void Apply(string theme)
    {
        light = theme == "light";
        if (theme == "system")
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            light = (key?.GetValue("AppsUseLightTheme") as int? ?? 0) != 0;
        }
        foreach (var pair in cache) pair.Value.Color = Color(pair.Key);
        foreach (var pair in new Dictionary<string,string> { ["Bg"]="#171B20", ["Panel"]="#1B2025", ["Surface"]="#1E2227", ["Accent"]="#CEB641", ["Muted"]="#DFCEA6", ["BodyText"]="#E3DCCC", ["Tertiary"]="#B6A680", ["MenuHover"]="#004B6F" })
            if (Application.Current.Resources[pair.Key] is SolidColorBrush brush)
            { if (!brush.IsFrozen) brush.Color = Color(pair.Value); else Application.Current.Resources[pair.Key] = new SolidColorBrush(Color(pair.Value)); }
    }
}
