using System.Text;
using System.Text.RegularExpressions;

namespace Efur.Desktop;

internal static class PostTextTranslation
{
    private static readonly Regex protectedParts=new(@"https?://[^\s]+|(?<!\S)[@#][\p{L}\p{N}_-]+|`[^`\r\n]+`|\r\n|\r|\n|(?<=[.!?…])[ \t]+",RegexOptions.Compiled|RegexOptions.IgnoreCase);
    private static readonly Regex scripts=new(@"[\u0400-\u04FF]+(?:[ \t]+[\u0400-\u04FF]+)*|[A-Za-z\u00C0-\u024F]+(?:[ \t]+[A-Za-z\u00C0-\u024F]+)*",RegexOptions.Compiled);
    private static readonly Regex english=new(@"\b(the|and|this|that|with|your|you|my|me|on|in|is|are|can|could|wish|more|music|hello|world|click|made|love|cats|profile)\b",RegexOptions.IgnoreCase|RegexOptions.Compiled);
    private static readonly Regex russian=new(@"\b(привет|мир|описание|русском|нажми|меня|тебя|больше|здесь|можно|найти|профиле|сегодня|ничего|нравится|хочу|спать)\b",RegexOptions.IgnoreCase|RegexOptions.Compiled);
    internal static bool Keep(string text,string language)
    {
        if(!text.Any(char.IsLetter))return true;
        string clean=text.Trim();
        if(Regex.IsMatch(clean,@"^[@#][\p{L}\p{N}_-]+$") || clean.Equals("eFur",StringComparison.OrdinalIgnoreCase) || clean.Equals("SUNO",StringComparison.OrdinalIgnoreCase))return true;
        bool cyrillic=Regex.IsMatch(text,@"[\u0400-\u04FF]");bool latin=Regex.IsMatch(text,@"[A-Za-z\u00C0-\u024F]");
        if(language=="ru" && cyrillic && !latin && !Regex.IsMatch(text,"[іїєґўІЇЄҐЎ]") && (Regex.IsMatch(text,"[ыэъёЫЭЪЁ]") || russian.Matches(text).Count>=2))return true;
        if(language=="uk" && cyrillic && !latin && Regex.IsMatch(text,"[іїєґІЇЄҐ]"))return true;
        return language=="en" && latin && !cyrillic && english.Matches(text).Count>=2;
    }
    internal static async Task<string> Translate(string text,string language,Func<string,Task<string>> translate,CancellationToken cancellationToken=default)
    {
        language=language.Split('-','_')[0].ToLowerInvariant();
        async Task<string> Part(string value)
        {
            cancellationToken.ThrowIfCancellationRequested();if(Keep(value,language))return value;
            if(Regex.IsMatch(value,@"[\u0400-\u04FF]") && Regex.IsMatch(value,@"[A-Za-z\u00C0-\u024F]"))
            {
                var mixed=new StringBuilder();int last=0;
                foreach(Match match in scripts.Matches(value)) { mixed.Append(value,last,match.Index-last);mixed.Append(Keep(match.Value,language)?match.Value:await translate(match.Value));last=match.Index+match.Length; }
                mixed.Append(value,last,value.Length-last);return mixed.ToString();
            }
            int start=0,end=value.Length;while(start<end&&char.IsWhiteSpace(value[start]))start++;while(end>start&&char.IsWhiteSpace(value[end-1]))end--;
            if(start==end)return value;
            return value[..start]+await translate(value[start..end])+value[end..];
        }
        var result=new StringBuilder();int position=0;
        foreach(Match match in protectedParts.Matches(text)) { result.Append(await Part(text[position..match.Index]));result.Append(match.Value);position=match.Index+match.Length; }
        result.Append(await Part(text[position..]));return result.ToString();
    }
}
