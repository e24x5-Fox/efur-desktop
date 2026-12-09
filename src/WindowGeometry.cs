using System.Windows;
using System.Windows.Threading;

namespace Efur.Desktop;

internal static class WindowGeometry
{
    internal static Size Fit(double width,double height,Size minimum,Size work)
    {
        if(!double.IsFinite(width)||width<=0)width=1280;
        if(!double.IsFinite(height)||height<=0)height=860;
        double maxWidth=Math.Max(minimum.Width,work.Width),maxHeight=Math.Max(minimum.Height,work.Height);
        double smallest=Math.Max(minimum.Width/width,minimum.Height/height),largest=Math.Min(maxWidth/width,maxHeight/height);
        if(smallest<=largest){double scale=Math.Clamp(1,smallest,largest);return new(width*scale,height*scale);}
        return new(Math.Clamp(width,minimum.Width,maxWidth),Math.Clamp(height,minimum.Height,maxHeight));
    }
}

public partial class MainWindow
{
    private readonly DispatcherTimer windowGeometrySaveTimer=new() { Interval=TimeSpan.FromMilliseconds(400) };
    private void SetupWindowGeometry()
    {
        windowGeometrySaveTimer.Tick+=(_,_)=>{windowGeometrySaveTimer.Stop();SaveWindowSize();};
        void Queue(){if(preferences.Transient||!IsLoaded||desktopStarting||fullscreen)return;windowGeometrySaveTimer.Stop();windowGeometrySaveTimer.Start();}
        SizeChanged+=(_,_)=>Queue();StateChanged+=(_,_)=>Queue();
        Closed+=(_,_)=>windowGeometrySaveTimer.Stop();
    }
    private bool CaptureWindowSize()
    {
        if(fullscreen)return false;
        var bounds=WindowState==WindowState.Normal?new Rect(0,0,Width,Height):RestoreBounds;
        if(!double.IsFinite(bounds.Width)||!double.IsFinite(bounds.Height)||bounds.Width<=0||bounds.Height<=0)return false;
        preferences.WindowWidth=bounds.Width;preferences.WindowHeight=bounds.Height;
        preferences.WindowMaximized=WindowState==WindowState.Maximized||WindowState==WindowState.Minimized&&desktopRestoredState==WindowState.Maximized;
        return true;
    }
}
