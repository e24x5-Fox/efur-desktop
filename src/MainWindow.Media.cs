using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Efur.Desktop;

public partial class MainWindow
{
    private async Task OpenMedia(string url,bool video,ImageSource? preloaded=null,Post? post=null)
    {
        if(post is not null)ProtectPostMedia(post);
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme!="https")throw new ApiException(T("Некорректный адрес медиа.","Invalid media address."),0);
        var viewer=new InlineDialog { Owner=this,FullScreen=true };
        Func<Task>? afterClose=null;
        var root=new Grid { Background=Brushes.Black };
        root.RowDefinitions.Add(new RowDefinition { Height=new GridLength(56) });
        root.RowDefinitions.Add(new RowDefinition());
        var toolbar=new DockPanel { Background=Brush("#1E2227") };
        var back=new Button { Content="‹  "+T("Назад","Back"),MinWidth=100 };
        back.Click+=(_,_)=>viewer.DialogResult=false; DockPanel.SetDock(back,Dock.Left); toolbar.Children.Add(back);
        toolbar.Children.Add(new TextBlock { Text=video?T("Видео","Video"):T("Изображение","Image"),FontSize=20,VerticalAlignment=VerticalAlignment.Center }); root.Children.Add(toolbar);
        if(video)
        {
            await ShowVideo(uri); return;
        }
        else
        {
            var area=new ImageViewport { Margin=new Thickness(8) };
            var image=area.Picture;
            if(post?.Data.B("l")==true)ReleaseRestrictedPictures(area,[image]);
            viewer.KeyHandler=area.HandleKey;
            var reset=new Button { Content=T("Вписать · 0","Fit · 0"),ToolTip=T("Колесо — масштаб; ЛКМ / СКМ — перемещение","Wheel: zoom; left / middle drag: pan") };reset.Click+=(_,_)=>area.Reset();reset.MinWidth=100;DockPanel.SetDock(reset,Dock.Right);toolbar.Children.Insert(1,reset);
            if(post is not null)area.ContextMenu=PostContextMenu(post,url,action=>{afterClose=action;viewer.DialogResult=false;},area.Reset);
            else {var menu=new ContextMenu();var item=new MenuItem { Header=T("Сбросить масштаб · 0","Reset zoom · 0") };item.Click+=(_,_)=>area.Reset();menu.Items.Add(item);area.ContextMenu=menu;}
            var status=new TextBlock { Text=T("Загрузка…","Loading…"),Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
            area.Children.Add(status); Grid.SetRow(area,1); root.Children.Add(area);
            async Task Load()
            {
                await LoadImage(image,url,2200);
                if(image.Source is not null)status.Visibility=Visibility.Collapsed;
                else status.Text=T("Не удалось загрузить изображение. Вернитесь и попробуйте снова.","Could not load the image. Go back and try again.");
            }
            if(preloaded is not null&&post?.Data.B("l")!=true) { image.Source=preloaded;status.Visibility=Visibility.Collapsed; }
            else _=Load();
        }
        viewer.Content=root;
        await viewer.ShowDialog();
        if(afterClose is not null)await afterClose();
    }
}
