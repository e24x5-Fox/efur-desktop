using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Efur.Desktop;

public partial class MainWindow
{
    private void GalleryMediaReleased(Post post, Image image, double x, int attachments, Action<int> move, Func<Task> open)
    {
        double edge = Math.Min(96, image.ActualWidth * .25);
        if (attachments < 2 || edge <= 0 || (x >= edge && x <= image.ActualWidth - edge))
        {
            PostMediaReleased(post, image, open);
            return;
        }

        int direction = x < edge ? -1 : 1;
        PostMediaReleased(post, image, () =>
        {
            move(direction);
            return Task.CompletedTask;
        });
    }

    private Grid PostGallery(Post post)
    {
        ProtectPostMedia(post);
        var files=post.MediaFiles;
        var media=new Grid { Focusable=true };
        int current=0;bool revealed=post.Revealed||!CurrentAccount.RequiresWarning(post);
        Image[]? previews=null;
        Border[]? previewSlots=null;
        void Render()
        {
            foreach(var player in media.Children.OfType<VideoPlayerControl>())player.Dispose();
            media.Children.Clear();media.RowDefinitions.Clear();
            if(!revealed)
            {
                var warning=new StackPanel { Margin=new(22,45,22,45) };var label=Text(T("Чувствительный контент","Sensitive content"),16);label.TextAlignment=TextAlignment.Center;warning.Children.Add(label);
                warning.Children.Add(Button(T("Показать","Show"),()=>{revealed=post.Revealed=true;Render();return Task.CompletedTask;},"Outlined"));media.Children.Add(warning);return;
            }
            // Keep the carousel frames ready as the gallery approaches the viewport.
            previews??=files.Select(file=>
            {
                string name=file.S("f");var image=Image(Api.Media(name,RasterMedia.FullInFeed(name)?"full":"preview"),640,manageRestrictedLifetime:false,deferred:true);
                image.DataContext=new GalleryImageRequest(Api.Media(name,RasterMedia.FullInFeed(name)?"full":"preview"),1000);

                image.Name = "PostMediaPreview";
                image.StretchDirection = StretchDirection.Both;
                image.Margin=new(0);image.HorizontalAlignment=HorizontalAlignment.Stretch;image.Cursor=Cursors.Hand;
                image.MouseLeftButtonUp += (_, e) =>
                {
                    GalleryMediaReleased(post, image, e.GetPosition(image).X, files.Count, Move,
                        () => OpenMedia(Api.Media(file.S("v", name), "full"), file.S("v").Length > 0, post: post));
                    e.Handled = true;
                };
                image.ContextMenu=PostContextMenu(post,Api.Media(file.S("v",name),"full"));
                return image;
            }).ToArray();
            previewSlots ??= files.Select((file, index) =>
            {
                long width = file.L("w"), height = file.L("h");
                double heightPerWidth = width > 0 && height > 0 ? (double)height / width : 0.75;
                var previewHeight = new MultiBinding { Mode = BindingMode.OneWay, Converter = new FeedPreviewHeightConverter(heightPerWidth) };
                previewHeight.Bindings.Add(new Binding(nameof(ActualWidth)) { Source = media });
                previewHeight.Bindings.Add(new Binding(nameof(ActualHeight)) { Source = FeedScroll });
                var slot = new Border { Child = previews[index], ClipToBounds = true };
                slot.SetBinding(HeightProperty, previewHeight);
                return slot;
            }).ToArray();
            if(media.Tag is null){media.Tag="gallery-previews";TrackGalleryImages(media,previews,post.Data.B("l"));}
            media.RowDefinitions.Add(new RowDefinition());
            var selected=files[current];media.Children.Add(previewSlots[current]);
            if(selected.S("v").Length>0)
            {
                var play=Button("▶",()=>{StartInlineVideo(media,Api.Media(selected.S("v"),"full"));return Task.CompletedTask;});
                play.ToolTip=T("Воспроизвести видео","Play video");play.FontSize=32;play.Background=Brush("#B0171B20");play.Foreground=Brushes.White;play.Width=play.Height=68;play.HorizontalAlignment=HorizontalAlignment.Center;play.VerticalAlignment=VerticalAlignment.Center;media.Children.Add(play);
            }
            if(files.Count<=1)return;
            media.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            var count = Text($"{current + 1} / {files.Count}", 13);
            count.HorizontalAlignment = HorizontalAlignment.Center;
            count.Margin = new Thickness(0, 4, 0, 4);
            Grid.SetRow(count, 1);
            media.Children.Add(count);
        }
        void Move(int direction)
        {
            int target=Math.Clamp(current+direction,0,files.Count-1);if(target==current)return;
            if(media.IsDescendantOf(FeedPanel))PreserveFeedAnchorAfterLayout();
            current=target;Render();media.Focus();
            
        }
        media.KeyDown+=(_,e)=>{if(revealed && files.Count > 1 && e.Key is Key.Left or Key.Right && Keyboard.Modifiers==ModifierKeys.None){Move(e.Key==Key.Left?-1:1);e.Handled=true;}};
        Render();return media;
    }
}
