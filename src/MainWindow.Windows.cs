using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    private NativeTray? tray;
    private bool exitRequested,desktopStarting;
    private WindowState desktopRestoredState=WindowState.Normal;
    private bool wheelAnimating;
    private TimeSpan? wheelFrameTime;
    private ScrollViewer? wheelViewer;
    private double wheelTarget;
    private double wheelPosition,wheelVelocity;
    private static bool buttonMotionRegistered;
    private WindowsStartup Startup=>new(SessionStore.DirectoryPath);
    private string? StartupLauncher=>File.Exists(Path.Combine(AppContext.BaseDirectory,"START_EFUR_PROXY.bat"))?Path.Combine(AppContext.BaseDirectory,"START_EFUR_PROXY.bat"):null;
    internal static string ResolveLaunchMode(ClientPreferences p,IEnumerable<string> args)
    {var a=args.ToHashSet();return a.Contains("--settings")||a.Contains("--normal")?"normal":a.Contains("--tray")?"tray":a.Contains("--minimized")?"minimized":p.LaunchMode;}
    internal void PrepareDesktopLaunch(string[] args)
    {
        desktopStarting=true;desktopRestoredState=preferences.WindowMaximized?WindowState.Maximized:WindowState.Normal;string mode=ResolveLaunchMode(preferences,args);
        if(mode!="normal"){ShowActivated=false;ShowInTaskbar=mode!="tray";WindowState=WindowState.Minimized;}
        else if(args.Contains("--maximized"))WindowState=WindowState.Maximized;
        Loaded+=(_,_)=>Dispatcher.BeginInvoke(()=>{desktopStarting=false;if(mode=="tray")HideInTray();else if(mode=="minimized"){ShowInTaskbar=true;WindowState=WindowState.Minimized;}},DispatcherPriority.Loaded);
    }
    private void SetupWindowsShell()
    {
        desktopShellReady=true;SourceInitialized+=(_,_)=>EnsureTray();
        Closing+=OnDesktopClosing;
        StateChanged+=(_,_)=>{if(WindowState!=WindowState.Minimized)desktopRestoredState=WindowState;else if(!desktopStarting&&preferences.MinimizeToTray)HideInTray();};
        Closed+=(_,_)=>{StopDesktopScroll();tray?.Dispose();tray=null;};
        if(preferences.AutoStartWindows)try{Startup.Set(true,Environment.ProcessPath!,StartupLauncher);}catch(Exception ex){Notify(T("Не удалось обновить автозапуск: ","Could not update startup: ")+ex.Message,false);}
    }
    private void ApplyButtonMotion(ButtonBase button)
    {
        var duration=new Duration(TimeSpan.FromMilliseconds(preferences.Animations&&SystemParameters.ClientAreaAnimation?120:0));
        void Visit(DependencyObject node){if(node is FrameworkElement element)foreach(var group in VisualStateManager.GetVisualStateGroups(element).OfType<VisualStateGroup>())foreach(var transition in group.Transitions.OfType<VisualTransition>())transition.GeneratedDuration=duration;for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)Visit(VisualTreeHelper.GetChild(node,i));}
        Visit(button);
    }
    private void ApplyDesktopMotion()
    {
        void Visit(DependencyObject node){if(node is ButtonBase button)ApplyButtonMotion(button);for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)Visit(VisualTreeHelper.GetChild(node,i));}
        Visit(MobileRoot);
    }
    private bool EnsureTray()
    {
        try{tray??=new NativeTray(this,RestoreFromTray,TrayMenu);return tray.Available;}catch{return false;}
    }
    private bool HideInTray()
    {
        SaveWindowSize();
        if(!EnsureTray()){ShowInTaskbar=true;Show();Notify(T("Не удалось создать значок в трее. Окно остаётся доступным на панели задач.","Could not create a tray icon. The window remains on the taskbar."),false);return false;}
        StopDesktopScroll();ShowInTaskbar=false;Hide();return true;
    }
    private void RestoreFromTray()
    {RestoreFromTray(true);}
    private void RestoreFromTray(bool activate)
    {
        ShowInTaskbar=true;ShowActivated=activate;Show();if(WindowState==WindowState.Minimized)WindowState=desktopRestoredState;if(activate){Activate();NativeTray.SetForegroundWindow(new WindowInteropHelper(this).Handle);}
    }
    private void OnDesktopClosing(object? sender,CancelEventArgs e)
    {SaveWindowSize();if(!exitRequested&&preferences.CloseToTray&&HideInTray())e.Cancel=true;}
    private void TrayMenu()
    {
        var menu=new ContextMenu { Placement=PlacementMode.MousePoint };
        void Item(string text,Action action){var item=new MenuItem { Header=text };item.Click+=(_,_)=>action();menu.Items.Add(item);}
        Item(T("Открыть eFur","Open eFur"),RestoreFromTray);
        Item(T("Настройки Windows","Windows settings"),()=>{RestoreFromTray();if(activeDialog is null)_=Run(()=>ShowWindowsSettings());});
        menu.Items.Add(new Separator());Item(T("Выход","Exit"),()=>{exitRequested=true;Close();});menu.IsOpen=true;
    }
    private void SetupDesktopScrolling()
    {
        if(!buttonMotionRegistered){buttonMotionRegistered=true;EventManager.RegisterClassHandler(typeof(ButtonBase),FrameworkElement.LoadedEvent,new RoutedEventHandler((sender,_)=>{if(sender is ButtonBase button&&Window.GetWindow(button) is MainWindow owner)owner.ApplyButtonMotion(button);}));}
        MobileRoot.PreviewMouseWheel+=DesktopWheel;
        MobileRoot.PreviewMouseLeftButtonDown+=(_,_)=>{StopDesktopScroll();CancelPostMediaOpen();suppressPostMediaOpen=false;};
    }
    private void WheelRendering(object? sender,EventArgs e)
    {
        if(e is not RenderingEventArgs frame)return;
        double elapsed=wheelFrameTime is TimeSpan previous?(frame.RenderingTime-previous).TotalSeconds:1d/60;
        wheelFrameTime=frame.RenderingTime;if(elapsed>0)AdvanceDesktopScroll(elapsed);
    }
    private void AdvanceDesktopScroll(double elapsed)
    {
        if(wheelViewer is null||!wheelViewer.IsVisible){StopDesktopScroll();return;}
        double maximum=wheelViewer.ScrollableHeight;wheelTarget=Math.Clamp(wheelTarget,0,maximum);
        double bounded=Math.Clamp(wheelPosition,0,maximum);if(bounded!=wheelPosition)wheelVelocity=0;wheelPosition=bounded;
        var frame=SmoothWheel.Advance(wheelPosition,wheelVelocity,wheelTarget,elapsed);wheelPosition=Math.Clamp(frame.Position,0,maximum);wheelVelocity=frame.Velocity;
        if(Math.Abs(wheelTarget-wheelPosition)<.2&&Math.Abs(wheelVelocity)<5){wheelViewer.ScrollToVerticalOffset(wheelTarget);StopDesktopScroll();}
        else wheelViewer.ScrollToVerticalOffset(wheelPosition);
    }
    private static DependencyObject? DesktopParent(DependencyObject node)=>node is Visual||node is System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
    private long lastWheelInput;
    private bool IsWheelActive => wheelAnimating || Environment.TickCount64 - lastWheelInput < 400;

    private void DesktopWheel(object sender, MouseWheelEventArgs e)
    {
        lastWheelInput = Environment.TickCount64;
        CancelPostMediaOpen();
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || e.Delta == 0) return;

        bool down = e.Delta < 0;
        ScrollViewer? viewer = null;
        for (DependencyObject? node = e.OriginalSource as DependencyObject; node is not null; node = DesktopParent(node))
        {
            if (node is ComboBox or Slider or ImageViewport) return;
            if (node is ScrollViewer scroll && scroll.ScrollableHeight > 0)
            {
                double offset = ReferenceEquals(scroll, wheelViewer) && wheelAnimating ? wheelPosition : scroll.VerticalOffset;
                if (down ? offset < scroll.ScrollableHeight - .5 : offset > .5)
                    viewer ??= scroll;
            }
        }
        if (viewer is null) return;
        int lines = SystemParameters.WheelScrollLines;
        if (lines == 0) return;
        double pixels = lines < 0 ? viewer.ViewportHeight : lines * 16d;
        ApplyDesktopWheel(viewer, e.Delta, pixels);
        e.Handled = true;
    }

    internal void ApplyDesktopWheel(ScrollViewer viewer,int delta,double pixels)
    {
        bool continuing=ReferenceEquals(viewer,wheelViewer)&&wheelAnimating;
        double movement=-delta/120d*pixels*preferences.WheelSpeed;
        bool reverse=continuing&&movement*(wheelTarget-wheelPosition)<0;
        double start=continuing?(reverse?wheelPosition:wheelTarget):viewer.VerticalOffset;double target=Math.Clamp(start+movement,0,viewer.ScrollableHeight);
        if(preferences.SmoothScrolling&&preferences.Animations&&SystemParameters.ClientAreaAnimation&&!preferences.Transient)
        {
            if(!continuing){StopDesktopScroll();wheelViewer=viewer;wheelPosition=viewer.VerticalOffset;wheelVelocity=0;}
            else if(reverse||Math.Sign(target-wheelPosition)!=Math.Sign(wheelVelocity))wheelVelocity=0;
            wheelTarget=target;if(!wheelAnimating){wheelAnimating=true;wheelFrameTime=null;CompositionTarget.Rendering+=WheelRendering;}
        }
        else{StopDesktopScroll();viewer.ScrollToVerticalOffset(target);}
    }
    private void StopDesktopScroll(){if(wheelAnimating)CompositionTarget.Rendering-=WheelRendering;wheelAnimating=false;wheelViewer=null;wheelFrameTime=null;wheelVelocity=0;}
    private Task ShowWindowsSettings(bool push=true)
    {
        PushPage(T("Приложение для Windows","Windows application"),push);mode="windows-settings";UpdateDrawerSelection();
        SettingsHeading(T("Запуск и окно","Startup and window"));
        SettingSwitch("settings",T("Запускать с Windows","Start with Windows"),StartupLauncher is null?T("Для текущего пользователя Windows.","For the current Windows user."):T("Через внешний START_EFUR_PROXY.bat; настройки прокси остаются в батнике.","Through external START_EFUR_PROXY.bat; proxy settings remain in the launcher."),preferences.AutoStartWindows,async value=>
        {
            if(preferences.Transient)return;bool previous=preferences.AutoStartWindows;Startup.Set(value,Environment.ProcessPath!,StartupLauncher);try{preferences.AutoStartWindows=value;preferences.Save();}catch{preferences.AutoStartWindows=previous;Startup.Set(previous,Environment.ProcessPath!,StartupLauncher);throw;}await Task.CompletedTask;
        });
        SettingRow("person",T("При запуске","On launch"),LaunchModeName(preferences.LaunchMode),async()=>{string? value=await Choice(T("При запуске","On launch"),new[]{("normal",T("Обычное окно","Normal window")),("minimized",T("Свёрнуто на панели задач","Minimized on the taskbar")),("tray",T("В трее","In the system tray"))},preferences.LaunchMode);if(string.IsNullOrEmpty(value))return;preferences.LaunchMode=value;preferences.Save();await ShowWindowsSettings(false);});
        SettingSwitch("back",T("Кнопка закрытия сворачивает в трей","Close button hides to tray"),T("Полный выход доступен в меню значка в трее.","Use Exit in the tray icon menu to quit."),preferences.CloseToTray,value=>{preferences.CloseToTray=value;preferences.Save();return Task.CompletedTask;});
        SettingSwitch("back",T("Сворачивать в трей вместо панели задач","Minimize to tray instead of taskbar"),T("Открыть окно снова можно нажатием на значок eFur.","Click the eFur tray icon to restore the window."),preferences.MinimizeToTray,value=>{preferences.MinimizeToTray=value;preferences.Save();return Task.CompletedTask;});
        SidebarWidthSetting();WindowsNoticeSettings();ProofingSettings();CacheSettings();
        SettingsHeading(T("Прокрутка и движение","Scrolling and motion"));
        var panel=new StackPanel { Margin=new(18,10,18,18) };var speed=Text("",16);panel.Children.Add(speed);var slider=new Slider { Minimum=.25,Maximum=4,Value=preferences.WheelSpeed,TickFrequency=.25,IsSnapToTickEnabled=true,Margin=new(0,14,0,14),MinHeight=28 };panel.Children.Add(slider);var reset=new Button { Content=T("Обычная скорость · 1×","Default speed · 1×") };reset.Click+=(_,_)=>slider.Value=1;panel.Children.Add(reset);FeedPanel.Children.Add(panel);
        void SpeedText()=>speed.Text=T($"Скорость колеса: {preferences.WheelSpeed:0.##}×",$"Mouse wheel speed: {preferences.WheelSpeed:0.##}×");SpeedText();slider.ValueChanged+=(_,_)=>{StopDesktopScroll();preferences.WheelSpeed=slider.Value;SpeedText();preferences.Save();};
        SettingSwitch("following",T("Плавная прокрутка колёсиком","Smooth mouse wheel scrolling"),T("Короткая анимация вместо резкого перемещения.","Animate mouse wheel movement."),preferences.SmoothScrolling,value=>{StopDesktopScroll();preferences.SmoothScrolling=value;preferences.Save();return Task.CompletedTask;});
        SettingSwitch("new",T("Автоматически подгружать ленту","Automatically load more posts"),T("Если выключено, используйте «Загрузить ещё» внизу.","When disabled, use Load more at the bottom."),preferences.AutoLoadFeed,value=>{preferences.AutoLoadFeed=value;preferences.Save();feedPrefetch.Stop();if(value)ScheduleFeedPrefetch();return Task.CompletedTask;});
        SettingSwitch("moon",T("Анимации интерфейса","Interface animations"),T("Меню, кнопки, раскрытие описаний и плавная прокрутка. Учитывается настройка движения Windows.","Menus, buttons, descriptions and smooth scrolling. Respects Windows motion settings."),preferences.Animations,value=>{preferences.Animations=value;preferences.Save();ApplyDesktopMotion();StopDesktopScroll();ResetDrawerMotion();return Task.CompletedTask;});
        GroupSettingsSections();
        StatusBar.Visibility=Visibility.Collapsed;return Task.CompletedTask;
    }
    private void GroupSettingsSections()
    {
        var items = FeedPanel.Children.Cast<UIElement>().ToArray();
        FeedPanel.Children.Clear();
        var page = new StackPanel { MaxWidth = 860, Margin = new Thickness(18, 8, 18, 20) };
        FeedPanel.Children.Add(page);

        StackPanel? section = null;
        foreach (var item in items)
        {
            if (item is TextBlock heading && ReferenceEquals(heading.Tag, SettingsHeadingTag))
            {
                heading.FontSize = 17;
                heading.Margin = new Thickness(16, 0, 12, 4);
                heading.SetResourceReference(TextBlock.ForegroundProperty, "BodyText");
                section = new StackPanel();
                AddInformationSection(page, section);
            }

            if (section is null)
            {
                section = new StackPanel();
                AddInformationSection(page, section);
            }

            section.Children.Add(item);
        }
    }

    private static string LaunchModeName(string mode)=>mode switch {"tray"=>T("В трее","In the system tray"),"minimized"=>T("Свёрнуто на панели задач","Minimized on the taskbar"),_=>T("Обычное окно","Normal window")};
}
