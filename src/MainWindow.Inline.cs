using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

internal class InlineDialog : ContentControl
{
    private readonly TaskCompletionSource<bool?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal MainWindow? Owner { get; set; }
    internal bool FullScreen { get; set; }
    internal bool CanDismiss { get; set; } = true;
    internal Func<KeyEventArgs,bool>? KeyHandler { get; set; }
    internal Action? RequestDismiss { get; set; }
    internal bool? DialogResult { set => completion.TrySetResult(value); }
    internal Task<bool?> Completion => completion.Task;
    internal event EventHandler? Closed;
    internal event EventHandler? Closing;
    internal void OnClosing() => Closing?.Invoke(this,EventArgs.Empty);
    internal void OnClosed() => Closed?.Invoke(this,EventArgs.Empty);
    internal Task<bool?> ShowDialog() => (Owner ?? throw new InvalidOperationException("Dialog needs an owner")).PresentDialog(this);
    internal InlineDialog()
    {
        HorizontalContentAlignment=HorizontalAlignment.Stretch; VerticalContentAlignment=VerticalAlignment.Stretch;
        SetResourceReference(ForegroundProperty,"BodyText"); SetResourceReference(FontFamilyProperty,"Roboto"); FontSize=14;
        Focusable=true; FocusManager.SetIsFocusScope(this,true);
        KeyboardNavigation.SetTabNavigation(this,KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(this,KeyboardNavigationMode.Cycle);
    }
}

public partial class MainWindow
{
    private InlineDialog? activeDialog;
    internal async Task<bool?> PresentDialog(InlineDialog dialog)
    {
        if(activeDialog is not null)throw new InvalidOperationException("Close the current dialog first");
        var previousFocus=Keyboard.FocusedElement;
        var disabled=MobileRoot.Children.OfType<UIElement>().Select(child=>(child,child.IsEnabled)).ToList();
        var layer=new Grid { Cursor=Cursors.Arrow, Background=dialog.FullScreen?Brush("#171B20"):new SolidColorBrush(Color.FromArgb(153,0,0,0)) };
        layer.MouseLeftButtonDown+=(_,e)=> { if(!dialog.FullScreen && dialog.CanDismiss && ReferenceEquals(e.OriginalSource,layer)) { dialog.DialogResult=false; e.Handled=true; } };
        Grid.SetColumnSpan(layer,2); Grid.SetRowSpan(layer,5); Panel.SetZIndex(layer,50);
        dialog.HorizontalAlignment=dialog.FullScreen?HorizontalAlignment.Stretch:HorizontalAlignment.Center;
        dialog.VerticalAlignment=dialog.FullScreen?VerticalAlignment.Stretch:VerticalAlignment.Center;
        if(!dialog.FullScreen)
        {
            dialog.Margin=new Thickness(16);
            dialog.SetBinding(MaxHeightProperty,new System.Windows.Data.Binding("ActualHeight") { Source=MobileRoot,Converter=new DialogHeightConverter() });
            dialog.SetBinding(MaxWidthProperty,new System.Windows.Data.Binding("ActualWidth") { Source=MobileRoot,Converter=new DialogHeightConverter() });
        }
        layer.Children.Add(dialog);
        activeDialog=dialog;
        foreach(var item in disabled)item.child.IsEnabled=false;
        MobileRoot.Children.Add(layer);
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            dialog.Focus(); dialog.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            return await dialog.Completion;
        }
        finally
        {
            dialog.OnClosing();
            MobileRoot.Children.Remove(layer); layer.Children.Clear(); activeDialog=null;
            foreach(var item in disabled)item.child.IsEnabled=item.IsEnabled;
            dialog.OnClosed();
            if(previousFocus is UIElement element && element.IsVisible && element.IsEnabled)Keyboard.Focus(element);
        }
    }
    private bool HandleDialogKey(KeyEventArgs e)
    {
        if(activeDialog is null)return false;
        if(activeDialog.KeyHandler?.Invoke(e)==true)return true;
        if(e.Key==Key.Escape || e.Key==Key.Left && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            if(activeDialog.CanDismiss)activeDialog.DialogResult=false;
            e.Handled=true;return true;
        }
        return false;
    }
    private async Task ShowLogin()
    {
        var dialog=new LoginPanel(Api) { Owner=this };
        if(await dialog.ShowDialog()!=true)return;
        UpdateAccount(); Api.RatingMask=CurrentAccount.Rating; BuildRatings(); CloseDrawer(); await NavigateFeed("getNewPosts3","Новое");
    }
    internal void ShowAppError(string message) => Notify(message,false);
}

internal sealed class DialogHeightConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture) => value is double height && height>0?Math.Max(100,height-32):700d;
    public object ConvertBack(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture) => DependencyProperty.UnsetValue;
}
