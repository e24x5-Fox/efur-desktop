using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Efur.Desktop;

public partial class MainWindow
{
    private sealed record TranslationView(Post Post,string Field);
    private sealed class PostTranslation(string language,string fingerprint,Dictionary<string,string> fields)
    {
        internal string Language=language,Fingerprint=fingerprint;
        internal Dictionary<string,string> Fields=fields;
        internal bool Enabled=true;
    }
    private readonly Dictionary<string,PostTranslation> postTranslations=[];
    private static string PostFingerprint(Post post)=>new JsonArray(post.Data.S("f"),post.Data.S("g"),post.Data.S("i")).ToJsonString();
    private bool IsTranslated(Post post)=>postTranslations.TryGetValue(post.Id,out var translation)&&translation.Enabled&&translation.Language==preferences.Language&&translation.Fingerprint==PostFingerprint(post);
    private string PostField(Post post,string field)=>IsTranslated(post)?postTranslations[post.Id].Fields.GetValueOrDefault(field,post.Data.S(field)):post.Data.S(field);
    private TextBlock PostText(Post post,string field,double size=14,string color="#E3DCCC")
    {
        var text=Text(PostField(post,field),size,color);text.Tag=new TranslationView(post,field);return text;
    }
    private async Task TranslatePost(Post post)
    {
        string language=preferences.Language,identity=Api.User.S("objectId"),fingerprint=PostFingerprint(post);
        if(postTranslations.TryGetValue(post.Id,out var saved)&&saved.Language==language&&saved.Fingerprint==fingerprint)
        { saved.Enabled=!saved.Enabled;RefreshTranslatedViews();Notify(saved.Enabled?T("Показан перевод","Translation shown"):T("Показан оригинал","Original shown"));return; }
        Notify(T("Переводим публикацию…","Translating post…"),false);
        var translated=new Dictionary<string,string>();
        foreach(string field in new[]{"f","g","i"})translated[field]=await PostTextTranslation.Translate(post.Data.S(field),language,value=>Api.Translate(value,language,lifetime.Token),lifetime.Token);
        if(language!=preferences.Language || identity!=Api.User.S("objectId") || fingerprint!=PostFingerprint(post))return;
        postTranslations[post.Id]=new(language,fingerprint,translated);RefreshTranslatedViews();Notify(T("Перевод показан в публикации","Translation shown in the post"));
    }
    private void RefreshTranslatedViews()
    {
        var visited=new HashSet<DependencyObject>();
        void Visit(DependencyObject element)
        {
            if(!visited.Add(element))return;
            if(element is TextBlock { Tag:TranslationView binding } text)text.Text=PostField(binding.Post,binding.Field);
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)Visit(VisualTreeHelper.GetChild(element,i));
        }
        Visit(FeedPanel);foreach(var page in history.Concat(mainFeedPages.Values))foreach(var element in page.Elements)Visit(element);
    }
}
