using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    [DllImport("user32.dll")]private static extern uint GetDoubleClickTime();
    private DispatcherTimer? postMediaClick;
    private bool suppressPostMediaOpen;
    private void PostMediaReleased(Post post,FrameworkElement source,Func<Task> open){if(!suppressPostMediaOpen)DeferPostMediaOpen(post,source,open);}
    private void CancelPostMediaOpen(){postMediaClick?.Stop();postMediaClick=null;}
    private void DeferPostMediaOpen(Post post,FrameworkElement source,Func<Task> open)
    {
        CancelPostMediaOpen();var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(Math.Max(1,GetDoubleClickTime())) };postMediaClick=timer;
        timer.Tick+=async(_,_)=>{timer.Stop();if(!ReferenceEquals(postMediaClick,timer))return;postMediaClick=null;if(activeDialog is null&&!post.LocallyDeleted&&source.IsVisible&&source.IsDescendantOf(FeedPanel))await Run(open);};timer.Start();
    }
    private static bool CanDoubleLike(DependencyObject? source,FrameworkElement card)
    {
        while(source is not null&&!ReferenceEquals(source,card))
        {
            if(source is ButtonBase or TextBoxBase or Slider or ScrollBar or Hyperlink or VideoPlayerControl or MediaElement)return false;
            if(source is FrameworkElement { Tag:string tag }&&tag=="post-author-header")return false;
            source=DesktopParent(source);
        }
        return ReferenceEquals(source,card);
    }
    private async Task LikePostFromDoubleTap(Post post)
    {
        CancelPostMediaOpen();if(post.LocallyDeleted)return;await SetPostFavorite(post,true);
    }
    private void WirePostDoubleTap(Border card,Post post)
    {
        card.PreviewMouseLeftButtonDown+=async(_,e)=>
        {
            if(e.ClickCount!=2||!CanDoubleLike(e.OriginalSource as DependencyObject,card))return;
            CancelPostMediaOpen();suppressPostMediaOpen=true;e.Handled=true;await Run(()=>LikePostFromDoubleTap(post));
        };
    }
}
