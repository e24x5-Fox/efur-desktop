using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Efur.Desktop;

internal sealed record VideoPlaybackState(double Position=0,double Speed=1,double Volume=1,bool Muted=false,bool Playing=true);

internal sealed class VideoPlayerControl : UserControl,IDisposable
{
    internal readonly MediaElement Player;
    private readonly Grid hud=new();
    private readonly Button play;
    private readonly Slider timeline;
    private readonly TextBlock clock;
    private readonly StackPanel settings;
    private readonly Border settingsSurface;
    private readonly TextBlock status;
    private readonly DispatcherTimer timer=new() { Interval=TimeSpan.FromMilliseconds(200) };
    private readonly Uri uri;
    private readonly AssetCaches? caches;
    internal bool Restricted=>uri.Scheme=="https"&&(caches??AssetCaches.Shared).Policy.IsRestricted(uri.AbsoluteUri);
    private VideoPlaybackState state;
    private bool ready,seeking,disposed,updating,failed;
    private double duration;
    private double measuredAspect=9d/16;
    private DateTime lastInput=DateTime.UtcNow;
    internal event EventHandler? FullscreenRequested;
    internal VideoPlaybackState State => state with { Position=ready?Player.Position.TotalSeconds:state.Position };
    internal Uri SourceUri => uri;
    internal bool Released => Player.Source is null && !timer.IsEnabled;
    internal bool FitInFeed { get; init; }
    internal bool Ready => ready;
    internal double Duration => duration;
    private static string L(string ru,string en)=>Locale.Language=="ru"?ru:en;
    private static Button Action(object content,string tooltip,Action action,double size=48)
    {
        var button=new Button { Content=content,ToolTip=tooltip,Width=size,Height=size,Padding=new Thickness(4),Foreground=Brushes.White,Background=Brushes.Transparent,FontSize=24 };
        System.Windows.Automation.AutomationProperties.SetName(button,tooltip);
        button.Click+=(_,_)=>action();return button;
    }
    internal VideoPlayerControl(Uri source,VideoPlaybackState? initial=null,AssetCaches? caches=null)
    {
        uri=source;this.caches=caches;state=initial??new(); Focusable=true;
        var root=new Grid { Background=Brushes.Black,ClipToBounds=true };Content=root;
        Player=new MediaElement { LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Manual,Stretch=Stretch.Uniform,Volume=state.Volume,IsMuted=state.Muted,SpeedRatio=state.Speed };
        root.Children.Add(Player);
        hud.Background=new SolidColorBrush(Color.FromArgb(40,0,0,0)); root.Children.Add(hud);
        var center=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
        center.Children.Add(Action(SkipIcon("↶","5"),L("Назад на 5 секунд","Back 5 seconds"),()=>SeekBy(-5),56));
        play=Action(PlayIcon(true),L("Пауза / воспроизведение","Pause / play"),Toggle,76);play.Margin=new Thickness(12,0,12,0);center.Children.Add(play);
        center.Children.Add(Action(SkipIcon("↷","15"),L("Вперёд на 15 секунд","Forward 15 seconds"),()=>SeekBy(15),56));hud.Children.Add(center);
        var full=Action(new System.Windows.Shapes.Path { Data=Geometry.Parse("M3,9V3H9V5H5V9ZM15,3H21V9H19V5H15ZM3,15H5V19H9V21H3ZM19,15H21V21H15V19H19Z"),Fill=Brushes.White,Width=24,Height=24,Stretch=Stretch.Uniform },L("Полный экран","Fullscreen"),()=>FullscreenRequested?.Invoke(this,EventArgs.Empty));full.HorizontalAlignment=HorizontalAlignment.Right;full.VerticalAlignment=VerticalAlignment.Top;full.Margin=new Thickness(8);hud.Children.Add(full);
        var bottom=new Grid { VerticalAlignment=VerticalAlignment.Bottom,Background=new LinearGradientBrush(Color.FromArgb(0,0,0,0),Color.FromArgb(235,0,0,0),90),Margin=new Thickness(0) };
        bottom.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });bottom.RowDefinitions.Add(new RowDefinition { Height=new GridLength(48) });
        timeline=new Slider { Minimum=0,Maximum=1,Value=0,IsEnabled=false,IsMoveToPointEnabled=true,Margin=new Thickness(12,8,12,0),Height=26,Foreground=Brushes.White,ToolTip=L("Позиция воспроизведения","Playback position") };
        timeline.Style=(Style)FindResource("PlayerSlider");
        timeline.PreviewMouseLeftButtonDown+=(_,_)=>seeking=true;
        timeline.PreviewMouseLeftButtonUp+=(_,_)=> { if(seeking){seeking=false;Seek(timeline.Value);} };
        timeline.LostMouseCapture+=(_,_)=> { if(seeking){seeking=false;Seek(timeline.Value);} };
        timeline.ValueChanged+=(_,_)=> { if(!updating&&!seeking&&ready)Seek(timeline.Value); };
        bottom.Children.Add(timeline);
        var details=new DockPanel { Margin=new Thickness(14,0,10,0) };Grid.SetRow(details,1);
        var gear=Action(new System.Windows.Shapes.Path { Data=(Geometry)FindResource("icon_settings"),Fill=Brushes.White,Width=24,Height=24,Stretch=Stretch.Uniform },L("Настройки плеера","Player settings"),ToggleSettings);DockPanel.SetDock(gear,Dock.Right);details.Children.Add(gear);
        clock=new TextBlock { Text="00:00 · --:--",Foreground=Brushes.White,FontSize=15,FontWeight=FontWeights.Medium,VerticalAlignment=VerticalAlignment.Center };details.Children.Add(clock);bottom.Children.Add(details);hud.Children.Add(bottom);
        settings=new StackPanel { Margin=new Thickness(16),MinWidth=190 };
        settingsSurface=new Border { Background=new SolidColorBrush(Color.FromArgb(245,20,20,23)),CornerRadius=new CornerRadius(16),Child=settings,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(12,0,12,80),Visibility=Visibility.Collapsed };
        hud.Children.Add(settingsSurface);settingsSurface.Child=new ScrollViewer { Content=settings,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };BuildSettings();
        SizeChanged+=(_,e)=> { settingsSurface.MaxHeight=Math.Max(90,e.NewSize.Height-96);settingsSurface.MaxWidth=Math.Max(180,e.NewSize.Width-24); };
        status=new TextBlock { Text=L("Загрузка видео…","Loading video…"),TextWrapping=TextWrapping.Wrap,Foreground=Brushes.White,FontSize=13,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(20,64,20,0),MaxWidth=400,IsHitTestVisible=false };root.Children.Add(status);
        Player.MouseLeftButtonUp+=(_,e)=> { Focus();if(hud.Opacity<.1)ShowControls();else Toggle();e.Handled=true; };
        hud.MouseLeftButtonUp+=(_,e)=> { if(ReferenceEquals(e.OriginalSource,hud)){Focus();if(settingsSurface.Visibility==Visibility.Visible){settingsSurface.Visibility=Visibility.Collapsed;ShowControls();}else Toggle();e.Handled=true;} };
        MouseMove+=(_,_)=>ShowControls();PreviewKeyDown+=OnKey;
        Player.MediaOpened+=(_,_)=>
        {
            ready=true;duration=Player.NaturalDuration.HasTimeSpan?Player.NaturalDuration.TimeSpan.TotalSeconds:0;
            timeline.Maximum=Math.Max(1,duration);timeline.IsEnabled=duration>0;status.Visibility=Visibility.Collapsed;
            Player.Volume=state.Volume;Player.IsMuted=state.Muted;Player.SpeedRatio=state.Speed;Seek(state.Position);
            if(state.Playing)Player.Play();else Player.Pause();UpdatePlay();timer.Start();
            InvalidateMeasure();
        };
        Player.MediaEnded+=(_,_)=> { state=state with { Playing=false,Position=duration };UpdatePlay();ShowControls(); };
        Player.MediaFailed+=(_,_)=> { ready=false;failed=true;state=state with { Playing=false };status.Text=L("Не удалось воспроизвести видео. Нажмите ▶, чтобы повторить.","Could not play this video. Press ▶ to retry.");status.Visibility=Visibility.Visible;UpdatePlay();ShowControls(); };
        Loaded+=(_,_)=>Open();Unloaded+=(_,_)=>Release();
        timer.Tick+=(_,_)=>Tick();
    }
    private static Grid SkipIcon(string arrow,string seconds)
    {
        var grid=new Grid();grid.Children.Add(new TextBlock { Text=arrow,Foreground=Brushes.White,FontSize=42,FontFamily=new FontFamily("Segoe UI Symbol"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center });
        grid.Children.Add(new TextBlock { Text=seconds,Foreground=Brushes.White,FontSize=11,FontWeight=FontWeights.Bold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,10,0,0) });return grid;
    }
    private static Grid PlayIcon(bool playing)
    {
        var grid=new Grid { Width=64,Height=64 };grid.Children.Add(new System.Windows.Shapes.Ellipse { Fill=Brushes.White });
        grid.Children.Add(new System.Windows.Shapes.Path { Data=Geometry.Parse(playing?"M 21,19 H 29 V 45 H 21 Z M 35,19 H 43 V 45 H 35 Z":"M 25,17 L 47,32 L 25,47 Z"),Fill=Brushes.Black });return grid;
    }
    private void BuildSettings()
    {
        settings.Children.Clear();
        settings.Children.Add(new TextBlock { Text=L("Скорость","Speed"),Foreground=Brushes.White,FontSize=15,Margin=new Thickness(0,0,0,8) });
        var speeds=new WrapPanel { MaxWidth=230 };
        foreach(double speed in new[]{.5,.75,1,1.25,1.5,2})
        {
            var button=new Button { Content=(speed==1?L("Обычная","Normal"):speed.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+"×"),Padding=new Thickness(8,6,8,6),Foreground=Brushes.White,Background=new SolidColorBrush(speed==state.Speed?Color.FromRgb(65,65,72):Colors.Transparent),FontSize=12,MinHeight=32 };
            button.Click+=(_,_)=> { state=state with { Speed=speed };Player.SpeedRatio=speed;BuildSettings();ShowControls(); };speeds.Children.Add(button);
        }
        settings.Children.Add(speeds);settings.Children.Add(new TextBlock { Text=L("Аудио · громкость","Audio · volume"),Foreground=Brushes.White,FontSize=15,Margin=new Thickness(0,14,0,4) });
        var volume=new Slider { Minimum=0,Maximum=1,Value=state.Volume,SmallChange=.05,Height=28,ToolTip=L("Громкость","Volume") };
        volume.Style=(Style)FindResource("PlayerSlider");
        volume.ValueChanged+=(_,_)=> { state=state with { Volume=volume.Value };Player.Volume=volume.Value;ShowControls(); };settings.Children.Add(volume);
        var mute=new CheckBox { Content=L("Без звука","Mute"),IsChecked=state.Muted,Foreground=Brushes.White,Margin=new Thickness(0,6,0,0) };
        mute.Click+=(_,_)=> { state=state with { Muted=mute.IsChecked==true };Player.IsMuted=state.Muted;ShowControls(); };settings.Children.Add(mute);
    }
    private void ToggleSettings() { if(settingsSurface.Visibility!=Visibility.Visible)BuildSettings();settingsSurface.Visibility=settingsSurface.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;ShowControls(); }
    private void Open()
    {
        if(disposed || Player.Source is not null)return;ready=false;failed=false;Player.Source=uri.Scheme=="https"?(caches??AssetCaches.Shared).Playback(uri):uri;Player.Play();
        if(!state.Playing)Player.Pause();timer.Start();ShowControls();
    }
    internal void Toggle()
    {
        if(disposed)return;
        if(Player.Source is null){state=state with { Playing=true };Open();return;}
        if(failed) { Player.Source=null;state=state with { Playing=true };Open();return; }
        state=state with { Playing=!state.Playing };if(state.Playing){if(duration>0&&Player.Position.TotalSeconds>=duration-.1)Seek(0);Player.Play();}else Player.Pause();UpdatePlay();ShowControls();
    }
    internal void Pause() { state=State with { Playing=false };if(ready)Player.Pause();UpdatePlay();ShowControls(); }
    internal void Suspend(){if(Player.Source is not null)Release();UpdatePlay();}
    internal void Apply(VideoPlaybackState value) { state=value;Player.Volume=value.Volume;Player.IsMuted=value.Muted;Player.SpeedRatio=value.Speed;if(ready){Seek(value.Position);if(value.Playing)Player.Play();else Player.Pause();}UpdatePlay(); }
    internal static double SeekTarget(double position,double delta,double length)=>Math.Clamp(position+delta,0,Math.Max(0,length));
    internal void SeekBy(double delta)=>Seek(SeekTarget(ready?Player.Position.TotalSeconds:state.Position,delta,duration));
    private void Seek(double seconds)
    {
        if(!ready || duration<=0)return;seconds=Math.Clamp(seconds,0,duration);Player.Position=TimeSpan.FromSeconds(seconds);state=state with { Position=seconds };ShowControls();
    }
    private void UpdatePlay() => play.Content=PlayIcon(state.Playing);
    private void ShowControls()
    {
        lastInput=DateTime.UtcNow;hud.IsHitTestVisible=true;
        if(hud.Opacity<1)hud.BeginAnimation(OpacityProperty,new DoubleAnimation(1,TimeSpan.FromMilliseconds(100)));
    }
    private void Tick()
    {
        if(Restricted&&Window.GetWindow(this) is {} host&&(!host.IsVisible||host.WindowState==WindowState.Minimized)){Suspend();return;}
        if(ready&&!seeking){updating=true;timeline.Value=Math.Min(timeline.Maximum,Math.Max(0,Player.Position.TotalSeconds));updating=false;clock.Text=TimeLabel(Player.Position.TotalSeconds)+" · "+(duration>0?TimeLabel(duration):"--:--");}
        if(state.Playing && ready && !seeking && settingsSurface.Visibility!=Visibility.Visible && hud.Opacity>0 && DateTime.UtcNow-lastInput>TimeSpan.FromSeconds(3))
        { hud.IsHitTestVisible=false;hud.BeginAnimation(OpacityProperty,new DoubleAnimation(0,TimeSpan.FromMilliseconds(200))); }
    }
    internal static string TimeLabel(double seconds) { var t=TimeSpan.FromSeconds(Math.Max(0,seconds));return t.TotalHours>=1?$"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}":$"{(int)t.TotalMinutes:00}:{t.Seconds:00}"; }
    private void OnKey(object sender,KeyEventArgs e)
    {
        HandleViewerKey(e);
    }
    internal bool HandleViewerKey(KeyEventArgs e)
    {
        if(e.Key==Key.Escape && settingsSurface.Visibility==Visibility.Visible) { settingsSurface.Visibility=Visibility.Collapsed;e.Handled=true;ShowControls();return true; }
        if(settingsSurface.IsKeyboardFocusWithin)return false;
        if(e.OriginalSource is Slider)return false;
        switch(e.Key)
        {
            case Key.Space:Toggle();break;
            case Key.Left:if(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))return false;SeekBy(-5);break;
            case Key.Right:SeekBy(15);break;
            case Key.M:state=state with { Muted=!state.Muted };Player.IsMuted=state.Muted;BuildSettings();break;
            default:return false;
        }
        e.Handled=true;ShowControls();return true;
    }
    private void Release()
    {
        state=State with { Playing=false };ready=false;timer.Stop();Player.Stop();Player.Close();Player.Source=null;
    }
    public void Dispose() { if(disposed)return;Release();disposed=true; }
    protected override Size MeasureOverride(Size availableSize)
    {
        if(!FitInFeed)return base.MeasureOverride(availableSize);
        double width=double.IsFinite(availableSize.Width)?availableSize.Width:680;
        if(ready&&Player.NaturalVideoWidth>0)measuredAspect=(double)Player.NaturalVideoHeight/Player.NaturalVideoWidth;
        double height=Math.Min(640,width*measuredAspect);
        if(double.IsFinite(availableSize.Height))height=Math.Min(height,availableSize.Height);
        height=Math.Max(120,height);base.MeasureOverride(new Size(width,height));return new Size(width,height);
    }
}
