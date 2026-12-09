using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Efur.Desktop;

internal sealed class ImageViewport : Grid
{
    internal readonly Image Picture=new() { Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch };
    private readonly ScaleTransform scale=new();
    private readonly TranslateTransform offset=new();
    private Point last;
    private MouseButton? drag;
    internal double Zoom=>scale.ScaleX;
    internal Vector Pan=>new(offset.X,offset.Y);
    internal ImageViewport()
    {
        Background=Brushes.Transparent;ClipToBounds=true;Focusable=true;
        var transform=new TransformGroup();transform.Children.Add(scale);transform.Children.Add(offset);
        Picture.RenderTransform=transform;Picture.RenderTransformOrigin=new(.5,.5);Children.Add(Picture);
        PreviewMouseWheel+=(_,e)=>{ZoomAt(e.GetPosition(this),Math.Pow(1.2,e.Delta/120d));e.Handled=true;};
        PreviewMouseDown+=(_,e)=>{if(e.ChangedButton is not (MouseButton.Left or MouseButton.Middle))return;Focus();drag=e.ChangedButton;last=e.GetPosition(this);CaptureMouse();Cursor=Cursors.SizeAll;e.Handled=true;};
        PreviewMouseMove+=(_,e)=>{if(drag is null)return;var point=e.GetPosition(this);PanBy(point-last);last=point;e.Handled=true;};
        PreviewMouseUp+=(_,e)=>{if(e.ChangedButton!=drag)return;drag=null;ReleaseMouseCapture();Cursor=Cursors.Arrow;e.Handled=true;};
        LostMouseCapture+=(_,_)=>{drag=null;Cursor=Cursors.Arrow;};SizeChanged+=(_,_)=>Clamp();
    }
    internal void Reset(){scale.ScaleX=scale.ScaleY=1;offset.X=offset.Y=0;}
    internal void ZoomAt(Point point,double factor)
    {
        double next=Math.Clamp(Zoom*factor,1,16),change=next/Zoom;
        offset.X=point.X-ActualWidth/2-(point.X-ActualWidth/2-offset.X)*change;
        offset.Y=point.Y-ActualHeight/2-(point.Y-ActualHeight/2-offset.Y)*change;
        scale.ScaleX=scale.ScaleY=next;Clamp();
    }
    internal void PanBy(Vector delta){offset.X+=delta.X;offset.Y+=delta.Y;Clamp();}
    private void Clamp()
    {
        var source=Picture.Source;if(source is null||source.Width<=0||source.Height<=0)return;
        double fit=Math.Min(ActualWidth/source.Width,ActualHeight/source.Height);
        double x=Math.Max(0,(source.Width*fit*Zoom-ActualWidth)/2),y=Math.Max(0,(source.Height*fit*Zoom-ActualHeight)/2);
        offset.X=Math.Clamp(offset.X,-x,x);offset.Y=Math.Clamp(offset.Y,-y,y);
    }
    internal bool HandleKey(KeyEventArgs e)
    {
        if(e.Key is Key.Add or Key.OemPlus){ZoomAt(new(ActualWidth/2,ActualHeight/2),1.2);return true;}
        if(e.Key is Key.Subtract or Key.OemMinus){ZoomAt(new(ActualWidth/2,ActualHeight/2),1/1.2);return true;}
        if(e.Key is Key.D0 or Key.NumPad0){Reset();return true;}return false;
    }
}
