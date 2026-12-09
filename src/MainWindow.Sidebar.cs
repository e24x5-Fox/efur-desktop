using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Efur.Desktop;

internal static class SidebarSizing
{
    internal const double Minimum=240,Maximum=400,Default=272;
    internal static double Clamp(double value)=>double.IsFinite(value)?Math.Clamp(value,Minimum,Maximum):Default;
}

public partial class MainWindow
{
    private readonly DispatcherTimer sidebarSaveTimer=new() { Interval=TimeSpan.FromMilliseconds(300) };
    private Slider? sidebarWidthControl;
    private TextBlock? sidebarWidthReadout;
    private void SetupSidebarResize()
    {
        sidebarSaveTimer.Tick+=(_,_)=>SaveSidebarWidth();
        DrawerResize.DragDelta+=(_,e)=>ChangeSidebarWidth(preferences.SidebarWidth+e.HorizontalChange);
        DrawerResize.DragCompleted+=(_,_)=>SaveSidebarWidth();
        DrawerResize.PreviewKeyDown+=(_,e)=>{if(e.Key is System.Windows.Input.Key.Left or System.Windows.Input.Key.Right){ChangeSidebarWidth(preferences.SidebarWidth+(e.Key==System.Windows.Input.Key.Left?-4:4));e.Handled=true;}};
    }
    private void SaveSidebarWidth()
    {
        sidebarSaveTimer.Stop();try{preferences.Save();}catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
    }
    private void ChangeSidebarWidth(double value)
    {
        value=SidebarSizing.Clamp(value);if(Math.Abs(preferences.SidebarWidth-value)<.01)return;
        PreserveFeedAnchorAfterLayout();StopDesktopScroll();CancelPostMediaOpen();preferences.SidebarWidth=value;
        UpdateResponsiveLayout();
        if(sidebarWidthControl is not null)sidebarWidthControl.Value=value;
        UpdateSidebarWidthReadout();if(!preferences.Transient){sidebarSaveTimer.Stop();sidebarSaveTimer.Start();}
    }
    private void UpdateSidebarWidthReadout()
    {
        if(sidebarWidthReadout is not null)sidebarWidthReadout.Text=T($"Ширина боковой панели: {preferences.SidebarWidth:0} px",$"Sidebar width: {preferences.SidebarWidth:0} px");
    }
    private void SidebarWidthSetting()
    {
        SettingsHeading(T("Боковая панель","Sidebar"));
        var panel=new StackPanel { Margin=new(18,10,18,18) };
        sidebarWidthReadout=Text("",16);panel.Children.Add(sidebarWidthReadout);UpdateSidebarWidthReadout();
        var slider=new Slider { Minimum=SidebarSizing.Minimum,Maximum=SidebarSizing.Maximum,Value=SidebarSizing.Clamp(preferences.SidebarWidth),TickFrequency=1,IsSnapToTickEnabled=true,Margin=new(0,14,0,14),MinHeight=28,ToolTip="240–400 px" };
        sidebarWidthControl=slider;slider.ValueChanged+=(_,_)=>ChangeSidebarWidth(slider.Value);panel.Children.Add(slider);
        var reset=new Button { Content=T("По умолчанию · 272 px","Default · 272 px") };reset.Click+=(_,_)=>ChangeSidebarWidth(SidebarSizing.Default);panel.Children.Add(reset);
        panel.Children.Add(Text(T("240–400 px. В широком окне также можно перетащить правый край панели.","240–400 px. In a wide window, you can also drag the right edge of the sidebar."),12));FeedPanel.Children.Add(panel);
    }
}
