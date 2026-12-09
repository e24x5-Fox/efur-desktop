using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal async Task SmokeInline(List<string> log,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new Exception(name); log.Add("PASS "+name); }
        static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            {
                var child=VisualTreeHelper.GetChild(parent,i); if(child is T match)yield return match;
                foreach(var item in Descendants<T>(child))yield return item;
            }
        }
        int windowCount=Application.Current.Windows.Count;
        DesktopSnapshot(System.IO.Path.Combine(directory,"inline-before.png"));
        var choice=Choice("Тема",new[]{("dark","Тёмная"),("light","Светлая")},"dark");
        await Dispatcher.Yield(DispatcherPriority.Loaded); MobileRoot.UpdateLayout();
        Check(activeDialog is not null && !Toolbar.IsEnabled && Application.Current.Windows.Count==windowCount,"Settings dialog stays inside the main window and blocks background controls");
        DesktopSnapshot(System.IO.Path.Combine(directory,"inline-choice.png"),900,640);
        var select=Descendants<Button>(activeDialog!).First(button=>Descendants<TextBlock>(button).Any(text=>text.Text=="Светлая"));
        select.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(await choice.WaitAsync(TimeSpan.FromSeconds(5))=="light" && activeDialog is null && Toolbar.IsEnabled,"Inline selection returns its result and restores background controls");
        var tags=EditBlockedTags(); await Dispatcher.Yield(DispatcherPriority.Loaded); MobileRoot.UpdateLayout(); Back(); await tags.WaitAsync(TimeSpan.FromSeconds(5));
        Check(activeDialog is null,"Back cancels the inline tag editor without saving");
        var login=new LoginPanel(Api) { Owner=this }; var loginTask=login.ShowDialog();
        await Dispatcher.Yield(DispatcherPriority.Loaded); MobileRoot.UpdateLayout();
        var password=Descendants<PasswordBox>(login).Single(); password.Password="synthetic password never sent";
        DesktopSnapshot(System.IO.Path.Combine(directory,"inline-login.png"),900,640);
        Back(); await loginTask.WaitAsync(TimeSpan.FromSeconds(5));
        Check(password.SecurePassword.Length==0 && activeDialog is null && Application.Current.Windows.Count==windowCount,"Cancelling inline login clears the password and creates no extra window");
        DesktopSnapshot(System.IO.Path.Combine(directory,"inline-before.png"));
        FeedScroll.ScrollToVerticalOffset(120); MobileRoot.UpdateLayout(); double offset=FeedScroll.VerticalOffset; int historyCount=history.Count; string title=PageTitle.Text;
        var fixture=Descendants<Image>(FeedPanel).First(image=>image.Name=="PostMediaPreview" && image.Source is not null);
        var source=fixture.Tag as string ?? throw new Exception("Missing public image fixture");
        var media=Run(()=>OpenMedia(source,false,fixture.Source));
        await Dispatcher.Yield(DispatcherPriority.Loaded); MobileRoot.UpdateLayout();
        Check(busy && activeDialog?.FullScreen==true && Application.Current.Windows.Count==windowCount,"Image viewer opens inside the app without an OS window");
        var picture=Descendants<Image>(activeDialog!).Single();
        for(int i=0;i<160 && picture.Source is null;i++)await Task.Delay(50);
        Check(picture.Source is not null,"Inline image viewer renders a loaded media image");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        DesktopSnapshot(System.IO.Path.Combine(directory,"inline-media.png"));
        var back=Descendants<Button>(activeDialog!).First(); back.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await media.WaitAsync(TimeSpan.FromSeconds(5)); MobileRoot.UpdateLayout();
        Check(!busy && history.Count==historyCount && PageTitle.Text==title && Math.Abs(FeedScroll.VerticalOffset-offset)<1,"Closing media restores the same page and feed scroll position");
        var video=OpenMedia("https://example.invalid/test.mp4",true);
        await Dispatcher.Yield(DispatcherPriority.Loaded); MobileRoot.UpdateLayout();
        var player=Descendants<MediaElement>(activeDialog!).Single(); Back(); await video.WaitAsync(TimeSpan.FromSeconds(5));
        Check(player.Source is null && activeDialog is null && Application.Current.Windows.Count==windowCount,"Closing inline video releases its player without opening another window");
        var transfer=ShowVideo(new Uri("https://example.invalid/test.mp4"),new VideoPlaybackState(12,1.5,.4,true,true));
        await Dispatcher.Yield(DispatcherPriority.Loaded);Back();var state=await transfer.WaitAsync(TimeSpan.FromSeconds(5));
        Check(state.Position==12 && state.Playing && state.Speed==1.5 && state.Volume==.4 && state.Muted,"Expanded video preserves playback position and settings for return to the feed");
    }
}
