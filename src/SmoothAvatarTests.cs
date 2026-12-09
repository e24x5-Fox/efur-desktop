using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunSmoothAvatarTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.Add("PASS "+name);}
        static IEnumerable<T> Visuals<T>(DependencyObject root)where T:DependencyObject
        {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T match)yield return match;foreach(var nested in Visuals<T>(child))yield return nested;}}
        var first=SmoothWheel.Advance(0,0,72,1d/60);Check(first.Position>0&&first.Position<72*.15,"A wheel notch starts with a small eased step instead of a one-third jump");
        WheelFrame Motion(int frames,double dt){var state=new WheelFrame(0,0);for(int i=0;i<frames;i++)state=SmoothWheel.Advance(state.Position,state.Velocity,72,dt);return state;}
        var sixty=Motion(15,1d/60);var fast=Motion(36,1d/144);Check(Math.Abs(sixty.Position-fast.Position)<.001&&Math.Abs(sixty.Velocity-fast.Velocity)<.001,"Wheel motion has the same timing on 60 Hz and 144 Hz displays");
        var settled=Motion(40,1d/60);Check(Math.Abs(settled.Position-72)<.01&&Math.Abs(settled.Velocity)<1,"Wheel movement settles without oscillation or lingering drift");
        var window=new MainWindow(false);
        try
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowInTaskbar=false;window.ShowActivated=false;window.Width=1100;window.Height=820;window.Show();
            for(int i=0;i<20;i++)window.FeedPanel.Children.Add(new Border { Height=160,Background=Brush("#26272D"),Margin=new(10) });window.UpdateResponsiveLayout();window.UpdateLayout();window.FeedScroll.ScrollToVerticalOffset(400);window.UpdateLayout();
            window.preferences.Transient=false;window.preferences.SmoothScrolling=true;window.preferences.Animations=true;window.preferences.WheelSpeed=1.5;
            if(SystemParameters.ClientAreaAnimation)
            {
                window.ApplyDesktopWheel(window.FeedScroll,-120,48);Check(window.wheelAnimating&&window.wheelTarget==472&&window.FeedScroll.VerticalOffset==400,"An enabled smooth wheel queues motion without snapping the viewer");
                window.AdvanceDesktopScroll(1d/60);window.UpdateLayout();Check(window.FeedScroll.VerticalOffset>400&&window.FeedScroll.VerticalOffset<411,"The actual WPF viewer moves by an eased intermediate frame");
                double position=window.wheelPosition;window.ApplyDesktopWheel(window.FeedScroll,-120,48);Check(window.wheelTarget==544&&window.wheelPosition==position,"Consecutive wheel input extends the target without resetting the current frame");
                window.ApplyDesktopWheel(window.FeedScroll,120,48);Check(window.wheelTarget<position&&window.wheelPosition==position&&window.wheelVelocity==0,"Reversing the wheel discards the pending opposite-direction motion without jumping");
                window.PushPage("Test navigation");Check(!window.wheelAnimating&&window.wheelViewer is null,"Changing pages detaches the frame-driven wheel animation");
                window.ApplyDesktopWheel(window.FeedScroll,-120,48);window.Back();Check(!window.wheelAnimating&&window.wheelViewer is null,"Back navigation cancels pending wheel motion before restoring the previous page");
            }
            else log.Add("SKIP Live wheel animation respects disabled Windows motion; deterministic frame tests passed");
            window.preferences.Transient=true;
            var data=JsonNode.Parse("""{"u":{"objectId":"fixture","dn":"Тестовый профиль","username":"fixture"},"a":{"i":"Аватар с радиусом углов из Android: 20 dp."},"s":{"a":0,"b":0,"g":0},"p":[],"q":[],"ia":[],"ib":[]}""")!;
            window.FeedPanel.Children.Clear();window.mode="profile";window.RenderProfile(data,data["u"]!,false);
            async Task Capture(string name,double width=1100)
            {window.Width=width;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);window.UpdateResponsiveLayout();window.UpdateLayout();var bitmap=new RenderTargetBitmap((int)window.MobileRoot.ActualWidth,(int)window.MobileRoot.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window.MobileRoot);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(directory,name));png.Save(file);}
            await Capture("profile-avatar-wide.png");var profile=Visuals<Border>(window.FeedPanel).Single(b=>b.Width==132&&b.Height==132);Check(profile.CornerRadius.TopLeft==20&&profile.Clip is RectangleGeometry { RadiusX:20,RadiusY:20 },"The profile avatar uses the Android 20 dp corner radius in both border and clip");
            await Capture("profile-avatar-narrow.png",440);Check(profile.CornerRadius.TopLeft==20&&profile.Clip is RectangleGeometry { RadiusX:20 },"The profile avatar retains the same corner shape in a narrow window");
            var editor=window.CreateProfileEditor(JsonNode.Parse("""{"u":"fixture","dn":"Тестовый профиль","i":"Описание","bd":946684800000}""")!);var shown=editor.ShowDialog();await Capture("profile-avatar-editor.png");var edited=Visuals<Border>(editor).Single(b=>b.Width==118&&b.Height==118);Check(edited.CornerRadius.TopLeft==20&&edited.Clip is RectangleGeometry { RadiusX:20 },"The profile editor uses the same Android avatar corner radius");editor.DialogResult=false;await shown;
            var preview=(Border)window.Avatar(new JsonObject(),132,20);preview.Margin=new(0);preview.Child=null;preview.Background=Brushes.Coral;preview.Measure(new Size(132,132));preview.Arrange(new Rect(0,0,132,132));preview.UpdateLayout();var raster=new RenderTargetBitmap(132,132,96,96,PixelFormats.Pbgra32);raster.Render(preview);byte[] pixels=new byte[132*132*4];raster.CopyPixels(pixels,132*4,0);Check(pixels[(8*132+8)*4+3]>200&&pixels[3]==0,"Avatar raster preserves the near-corner image area while rounding only the outer corner");
        }
        finally{window.preferences.Transient=true;window.Close();}
    }
}
