using System.Windows;
using System.Windows.Controls;

namespace Efur.Desktop;

public partial class MainWindow
{
    private bool OwnPost(Post post)=>Api.SignedIn && Api.User is not null && post.Author.S("objectId")==Api.User.S("objectId");
    private async Task ShowPostMenu(Post post)
    {
        var dialog=new InlineDialog { Owner=this,Width=320 };
        var panel=new StackPanel { Margin=new Thickness(16) };string? selected=null;
        void Item(string key,string title)
        {
            var button=new Button { Content=title,FontSize=16,MinHeight=50,Padding=new Thickness(10,10,10,10),HorizontalContentAlignment=HorizontalAlignment.Left };
            button.Click+=(_,_)=> { selected=key;dialog.DialogResult=true; };panel.Children.Add(button);
        }
        Item("share",T("Поделиться…","Share…"));
        if(!string.IsNullOrWhiteSpace(post.Title+post.Text))Item("translate",IsTranslated(post)?T("Оригинал","Original"):T("Перевод","Translate"));
        if(OwnPost(post))Item("delete",T("Удалить","Delete"));
        dialog.Content=new Border { Background=Brush("#282D31"),CornerRadius=new CornerRadius(28),Child=panel };
        await dialog.ShowDialog();
        switch(selected)
        {
            case "share":await SharePost(post);break;
            case "translate":await TranslatePost(post);break;
            case "delete":await ConfirmDeletePost(post);break;
        }
    }
    private async Task SharePost(Post post)
    {
        var dialog=MaterialDialog(T("Поделиться публикацией","Share post"),out var panel);
        var link=new TextBox { Text=Api.PostLink(post.Id),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(10),MinHeight=48 };panel.Children.Add(link);
        var status=Text("",12);panel.Children.Add(status);
        var copy=new Button { Content=T("Копировать ссылку","Copy link"),Foreground=Brush("#CEB641") };
        copy.Click+=(_,_)=> { try { Clipboard.SetText(link.Text);status.Text=T("Ссылка скопирована","Link copied"); }catch { status.Text=T("Буфер обмена занят. Попробуйте ещё раз.","Clipboard is busy. Try again."); } };panel.Children.Add(copy);
        var close=new Button { Content=T("Готово","Done"),HorizontalAlignment=HorizontalAlignment.Right };close.Click+=(_,_)=>dialog.DialogResult=true;panel.Children.Add(close);
        await dialog.ShowDialog();
    }
    private async Task ConfirmDeletePost(Post post)
    {
        Api.RequireLogin();if(!OwnPost(post))throw new ApiException(T("Удалять можно только свои публикации.","You can only delete your own posts."),0);
        if(await Choice(T("Удалить эту публикацию?","Delete this post?"),new[]{("delete",T("Удалить публикацию","Delete post"))},"")!="delete")return;
        await Api.DeletePost(post.Id);
        post.LocallyDeleted=true;
        foreach(var card in FeedPanel.Children.OfType<FrameworkElement>().Where(element=>element.Tag is Post p && p.Id==post.Id).ToList()) { ((Post)card.Tag).LocallyDeleted=true;FeedPanel.Children.Remove(card); }
        foreach(var state in history.Concat(mainFeedPages.Values))foreach(var element in state.Elements.OfType<FrameworkElement>())if(element.Tag is Post p && p.Id==post.Id) { p.LocallyDeleted=true;element.Visibility=Visibility.Collapsed; }
        seen.Remove(post.Id);Notify(T("Публикация удалена","Post deleted"));
    }
}
