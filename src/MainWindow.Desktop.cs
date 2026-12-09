using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal Task SmokeInitialize()=>Initialize();
    private bool desktopLayout, sidebarHidden, fullscreen;
    private WindowState previousWindowState;
    private void RootSizeChanged(object sender, SizeChangedEventArgs e) => UpdateResponsiveLayout();
    private void UpdateResponsiveLayout()
    {
        if (MobileRoot is null || DrawerSurface is null) return;
        bool wasDesktop = desktopLayout;
        desktopLayout = MobileRoot.ActualWidth >= 1060;
        bool pinned = desktopLayout && !sidebarHidden;
        NavigationColumn.Width = new GridLength(pinned ? SidebarSizing.Clamp(preferences.SidebarWidth) : 0);
        Grid.SetColumnSpan(DrawerOverlay, pinned ? 1 : 2);
        DrawerScrim.Visibility = pinned ? Visibility.Collapsed : Visibility.Visible;
        double previousDrawerWidth=DrawerSurface.Width;
        DrawerSurface.Width = Math.Min(SidebarSizing.Clamp(preferences.SidebarWidth), Math.Max(1, MobileRoot.ActualWidth - 30));
        DrawerHeader.Height = pinned ? 196 : 220;
        DrawerResize.Visibility=pinned?Visibility.Visible:Visibility.Collapsed;DrawerResizeColumn.Width=new GridLength(pinned?6:0);
        if(desktopLayout)
        {
            drawerOpen=false;ResetDrawerMotion();DrawerOverlay.Visibility=pinned?Visibility.Visible:Visibility.Collapsed;
        }
        else
        {
            if(wasDesktop)drawerOpen=false;
            if(wasDesktop || Math.Abs(previousDrawerWidth-DrawerSurface.Width)>0.1)ResetDrawerMotion();
            DrawerOverlay.Visibility=drawerOpen?Visibility.Visible:Visibility.Collapsed;
        }
        foreach (var item in DrawerItems.Children.OfType<Button>()) { if(item.Content is StackPanel row)foreach(var label in row.Children.OfType<TextBlock>().Where(x=>x.Tag?.ToString()!="unread"))label.MaxWidth=Math.Max(70,DrawerSurface.Width-130);item.Height=pinned?44:48;item.Padding=new Thickness(14,pinned?10:12,14,pinned?10:12); }
        bool messaging = mode is "chats" or "chat";
        AddButton.Visibility = history.Count > 0 && !messaging ? Visibility.Collapsed : Visibility.Visible;
        System.Windows.Automation.AutomationProperties.SetName(AddButton,messaging?T("Новый чат","New chat"):T("Создать пост","Create post"));
        FeedPanel.MaxWidth = messaging ? double.PositiveInfinity : desktopLayout ? mode is "comments" or "comment-replies"?900:1080 : double.PositiveInfinity;
        FeedPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
        Composer.MaxWidth = desktopLayout && !messaging ? mode is "comments" or "comment-replies"?900:1080 : double.PositiveInfinity;
        FeedScroll.VerticalScrollBarVisibility = messaging ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        if (chatRoot is not null && messaging)
        {
            double height = Math.Max(330, MobileRoot.ActualHeight - 64 - (StatusBar.Visibility == Visibility.Visible ? StatusBar.ActualHeight : 0));
            if (Math.Abs(chatRoot.Height - height) > 1 || double.IsNaN(chatRoot.Height)) chatRoot.Height = height;
            bool split = MobileRoot.ActualWidth - NavigationColumn.Width.Value >= 760;
            chatListColumn!.Width = new GridLength(split ? 300 : activeChat is null ? 1 : 0, split ? GridUnitType.Pixel : GridUnitType.Star);
            chatDetailColumn!.Width = new GridLength(split || activeChat is not null ? 1 : 0, GridUnitType.Star);
            chatListBorder!.Visibility = split || activeChat is null ? Visibility.Visible : Visibility.Collapsed;
            chatDetailBorder!.Visibility = split || activeChat is not null ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateDrawerSelection();UpdateActivityInterval();
    }
    private void ToggleFullscreen()
    {
        if (!fullscreen)
        {
            SaveWindowSize();
            previousWindowState = WindowState; WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; fullscreen = true;
        }
        else { WindowState = WindowState.Normal; WindowStyle = WindowStyle.SingleBorderWindow; ResizeMode = ResizeMode.CanResize; WindowState = previousWindowState; fullscreen = false; }
    }
    private void RestoreWindowSize()
    {
        var size=WindowGeometry.Fit(preferences.WindowWidth,preferences.WindowHeight,new Size(MinWidth,MinHeight),SystemParameters.WorkArea.Size);
        Width=size.Width;Height=size.Height;
        if (preferences.WindowMaximized) WindowState = WindowState.Maximized;
    }
    private void SaveWindowSize()
    {
        if (!CaptureWindowSize()||preferences.Transient) return;
        try { preferences.Save(); } catch (Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException) { }
    }
    internal void DesktopSnapshot(string path,double width=1440,double height=900)
    {
        MobileRoot.Width=width;MobileRoot.Height=height;MobileRoot.Measure(new Size(width,height));MobileRoot.Arrange(new Rect(0,0,width,height));UpdateResponsiveLayout();MobileRoot.UpdateLayout();
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)width,(int)height,96,96,PixelFormats.Pbgra32);bitmap.Render(MobileRoot);
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using var file=System.IO.File.Create(path);encoder.Save(file);
    }
    internal void SmokeDesktopFeed(string path)
    {
        DesktopSnapshot(path);
        if(NavigationColumn.Width.Value<250 || FeedPanel.ActualWidth<800)throw new Exception("Desktop feed remains constrained to phone width");
    }
    internal void SmokeFeedSizing(string directory)
    {
        static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            {
                var child=VisualTreeHelper.GetChild(parent,i);
                if(child is T match)yield return match;
                foreach(var descendant in Children<T>(child))yield return descendant;
            }
        }
        var preview=Children<Image>(FeedPanel).First(x=>x.Name=="PostMediaPreview");
        var previous=preview.Source;
        var pixels=new byte[300*1800*4];
        for(int i=0;i<pixels.Length;i+=4) { pixels[i]=160; pixels[i+1]=100; pixels[i+2]=40; pixels[i+3]=255; }
        preview.Source=System.Windows.Media.Imaging.BitmapSource.Create(300,1800,96,96,PixelFormats.Bgra32,null,pixels,1200);
        try
        {
            foreach(var size in new[]{new Size(1440,900),new Size(900,640),new Size(440,820)})
            {
                DesktopSnapshot(System.IO.Path.Combine(directory,$"feed-fit-{size.Width}.png"),size.Width,size.Height);
                if(preview.ActualHeight>FeedScroll.ActualHeight-100 || preview.ActualWidth>FeedScroll.ActualWidth || Math.Abs(preview.ActualHeight/preview.ActualWidth-6)>0.05)
                    throw new Exception("Portrait preview does not fit the feed viewport with its aspect ratio intact");
                foreach(var card in FeedPanel.Children.OfType<Border>().Where(x=>x.Tag is Post))
                    if(card.ActualWidth>681 || card.ActualWidth>FeedScroll.ActualWidth)throw new Exception("Post exceeds feed width");
            }
        }
        finally { preview.Source=previous; }
    }
}
