using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static bool DownloadsAllowed(Post post)=>!post.Data.B("l")&&!post.LocallyDeleted;
    private ContextMenu PostContextMenu(Post post,string? mediaUrl=null,Action<Func<Task>>? dispatch=null,Action? reset=null)
    {
        var menu=new ContextMenu { Placement=PlacementMode.MousePoint };
        dispatch??=action=>_=Run(action);
        void Item(string title,Func<Task> action,bool direct=false)
        {
            var item=new MenuItem { Header=title };item.Click+=async(_,_)=>{if(direct){try{await action();}catch(Exception ex){Notify(ex.Message);}}else dispatch(action);};menu.Items.Add(item);
        }
        Item(T("Копировать ссылку на пост","Copy post link"),()=>{Clipboard.SetText(Api.PostLink(post.Id));return Task.CompletedTask;},true);
        Item(T("Поделиться…","Share…"),()=>SharePost(post));
        if(!string.IsNullOrWhiteSpace(post.Title+post.Text))Item(IsTranslated(post)?T("Оригинал","Original"):T("Перевод","Translate"),()=>TranslatePost(post));
        Item(T("Информация о публикации","Post information"),()=>ShowPostInfo(post));
        if(mediaUrl is not null)
        {
            menu.Items.Add(new Separator());
            if(DownloadsAllowed(post))Item(T("Сохранить файл…","Save file…"),()=>DownloadPostMedia(post,mediaUrl),true);
            else menu.Items.Add(new MenuItem { Header=T("Скачивание запрещено автором","Downloads disabled by author"),IsEnabled=false });
        }
        if(reset is not null)Item(T("Сбросить масштаб · 0","Reset zoom · 0"),()=>{reset();return Task.CompletedTask;},true);
        if(OwnPost(post)){menu.Items.Add(new Separator());Item(T("Удалить публикацию","Delete post"),()=>ConfirmDeletePost(post));}
        return menu;
    }
    private bool mediaDownloadPending;
    private static readonly HttpClient downloadClient=new() { Timeout=TimeSpan.FromMinutes(3) };
    private async Task DownloadPostMedia(Post post,string url)
    {
        if(!DownloadsAllowed(post))throw new IOException(T("Автор запретил скачивание этой публикации.","The author disabled downloads for this post."));
        if(mediaDownloadPending)return;
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https")throw new IOException("Invalid media URL");
        string name=Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
        foreach(char invalid in Path.GetInvalidFileNameChars())name=name.Replace(invalid,'_');
        var choose=new SaveFileDialog { FileName=name,Title=T("Сохранить файл","Save file"),Filter=T("Медиафайл|*.*","Media file|*.*"),AddExtension=true,DefaultExt=Path.GetExtension(name) };
        if(choose.ShowDialog(this)!=true)return;
        mediaDownloadPending=true;
        try{await SavePostMedia(post,uri,choose.FileName,downloadClient);Notify(T("Файл сохранён","File saved"));}
        finally{mediaDownloadPending=false;}
    }
    private async Task SavePostMedia(Post post,Uri uri,string destination,HttpClient client)
    {
        if(!DownloadsAllowed(post))throw new IOException("Downloads disabled");
        if(uri.Scheme!="https")throw new IOException("Invalid media URL");
        string? temporary=null;
        try
        {
            using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,lifetime.Token);response.EnsureSuccessStatusCode();
            const long limit=100L*1024*1024;if(response.Content.Headers.ContentLength>limit)throw new IOException(T("Файл превышает 100 МБ.","The file exceeds 100 MB."));
            temporary=destination+"."+Guid.NewGuid().ToString("N")+".download";
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            using(var source=await response.Content.ReadAsStreamAsync(lifetime.Token))
            {
                byte[] buffer=new byte[65536];long total=0;int read;
                while((read=await source.ReadAsync(buffer,lifetime.Token))>0){total+=read;if(total>limit)throw new IOException(T("Файл превышает 100 МБ.","The file exceeds 100 MB."));await output.WriteAsync(buffer.AsMemory(0,read),lifetime.Token);}
                if(total==0)throw new IOException(T("Сервер вернул пустой файл.","The server returned an empty file."));
            }
            if(!DownloadsAllowed(post))throw new IOException("Downloads disabled");
            File.Move(temporary,destination,true);temporary=null;
        }
        finally{if(temporary is not null)try{File.Delete(temporary);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}}
    }
}
