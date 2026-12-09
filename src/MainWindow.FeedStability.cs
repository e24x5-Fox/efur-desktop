using System.Windows;
using System.Windows.Media;

namespace Efur.Desktop;

public partial class MainWindow
{
    private sealed record FeedAnchor(FrameworkElement Card,double Top,string Feed);
    private FeedAnchor? pendingMediaAnchor;
    private double pendingMediaContentTop;
    private void PreserveFeedAnchorAfterLayout()
    {
        if (pendingMediaAnchor is not null || CaptureFeedAnchor() is not FeedAnchor anchor) return;
        pendingMediaAnchor = anchor;
        pendingMediaContentTop = anchor.Top + FeedScroll.VerticalOffset;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            pendingMediaAnchor = null;
            if (mode != "feed" || feed != anchor.Feed || !FeedPanel.Children.Contains(anchor.Card)) return;
            double top = anchor.Card.TransformToAncestor(FeedScroll).Transform(new Point()).Y + FeedScroll.VerticalOffset;
            double change = top - pendingMediaContentTop;
            if (Math.Abs(change) <= .2) return;
            double offset = Math.Clamp(FeedScroll.VerticalOffset + change, 0, FeedScroll.ScrollableHeight);
            FeedScroll.ScrollToVerticalOffset(offset);
            if (ReferenceEquals(wheelViewer, FeedScroll))
            {
                wheelTarget += change;
                wheelPosition += change;
            }
        }));
    }
    private FeedAnchor? CaptureFeedAnchor()
    {
        if(mode!="feed"||FeedScroll.VerticalOffset<1)return null;
        foreach(var card in FeedPanel.Children.OfType<FrameworkElement>())
        {
            if(card.Visibility!=Visibility.Visible||card.Tag is not Post)continue;var box=card.TransformToAncestor(FeedScroll).TransformBounds(new Rect(card.RenderSize));
            if(box.Bottom>0&&box.Top<FeedScroll.ViewportHeight)return new(card,box.Top,feed);
        }
        return null;
    }
    private void RestoreFeedAnchor(FeedAnchor anchor)
    {
        if(mode!="feed"||feed!=anchor.Feed||!FeedPanel.Children.Contains(anchor.Card))return;
        double current=anchor.Card.TransformToAncestor(FeedScroll).Transform(new Point(0,0)).Y;double change=current-anchor.Top;
        if(Math.Abs(change)>.2){FeedScroll.ScrollToVerticalOffset(FeedScroll.VerticalOffset+change);if(ReferenceEquals(wheelViewer,FeedScroll)){wheelTarget+=change;wheelPosition+=change;}FeedScroll.UpdateLayout();}
    }
}
