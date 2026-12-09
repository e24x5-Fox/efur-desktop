using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

public partial class MainWindow
{
    private bool accountsExpanded = false;
    private int drawerAnimation;
    private bool Motion => !preferences.Transient && preferences.Animations && SystemParameters.ClientAreaAnimation;
    private void UpdateHeaderImage(Image image,string file,string fallback,int width)
    {
        string key=file.Length>0?Api.Media(file):fallback;
        if(Equals(image.Tag,key))return;
        image.Tag=key; image.MinHeight=0;
        image.Source=new BitmapImage(new Uri("pack://application:,,,/Assets/"+fallback));
        if(file.Length>0)_=LoadImage(image,key,width);
    }
    private void AvatarFrameSizeChanged(object sender, SizeChangedEventArgs e)
    {
        DrawerAvatarFrame.Clip = new RectangleGeometry(new Rect(e.NewSize),18,18);
    }
    private async void HeaderProfileClick(object sender, MouseButtonEventArgs e)
    {
        await Run(async () => { if(Api.User is null) await AddAccount(); else { CloseDrawer(); await ShowProfile(Api.User.S("objectId")); } });
    }
    private void RefreshAccountSwitcher()
    {
        SavedAccountsPanel.Children.Clear();
        foreach(var account in Api.SavedAccounts())
        {
            string id=account.UserId;
            var row=new StackPanel { Orientation=Orientation.Horizontal };
            var avatar=Avatar(account.Profile,32); avatar.Margin=new Thickness(0,0,14,0); row.Children.Add(avatar);
            var name=Text(account.Profile.Name(),15); name.VerticalAlignment=VerticalAlignment.Center; name.MaxWidth=160; name.TextTrimming=TextTrimming.CharacterEllipsis; name.TextWrapping=TextWrapping.NoWrap; row.Children.Add(name);
            if(id==Api.User.S("objectId")) { var check=Text("✓",18,"#CEB641"); check.Margin=new Thickness(12,0,0,0); row.Children.Add(check); }
            var button=Button("",async()=>
            {
                if(id==Api.User.S("objectId") && Api.SignedIn) { CloseDrawer(); return; }
                while(polling) await Task.Delay(50);
                await Api.ActivateAccount(id); UpdateAccount(); Api.RatingMask=CurrentAccount.Rating; BuildRatings(); CloseDrawer(); await NavigateFeed("getNewPosts3","Новое");
            },"DrawerButton");
            button.Height=52; button.Padding=new Thickness(16,8,10,8); button.Content=row;
            var menu=new ContextMenu(); var forget=new MenuItem { Header=T("Забыть на этом ПК","Forget on this PC") };
            forget.Click+=async(_,_)=>await Run(async()=>
            {
                if(await Choice(T("Убрать сохранённый аккаунт?","Remove saved account?"),new[]{("forget",T("Забыть на этом ПК","Forget on this PC"))},"")!="forget")return;
                bool current=id==Api.User.S("objectId"); Api.ForgetAccount(id); UpdateAccount();
                if(current) { Api.RatingMask=CurrentAccount.Rating; BuildRatings(); await NavigateFeed("getNewPosts3","Новое"); }
            });
            menu.Items.Add(forget); button.ContextMenu=menu; SavedAccountsPanel.Children.Add(button);
        }
        var add=Button("",AddAccount,"DrawerButton"); var content=new StackPanel { Orientation=Orientation.Horizontal };
        content.Children.Add(Glyph("add",24,"#DFCEA6")); var label=Text(T("Добавить аккаунт","Add account"),15,"#DFCEA6"); label.Margin=new Thickness(22,0,0,0); label.VerticalAlignment=VerticalAlignment.Center; content.Children.Add(label); add.Content=content; add.Height=52; SavedAccountsPanel.Children.Add(add);
        if(Api.AccountStorageProblem is { } problem) { var warning=Text(problem,11); warning.Margin=new Thickness(24,4,20,8); SavedAccountsPanel.Children.Add(warning); }
    }
    private async Task AddAccount()
    {
        while(polling) await Task.Delay(50);
        await ShowLogin();
    }
    private void ToggleAccountsClick(object sender,RoutedEventArgs e)
    {
        accountsExpanded=!accountsExpanded;
        var rotation=(RotateTransform)AccountsArrow.RenderTransform;
        rotation.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(accountsExpanded?180:0,TimeSpan.FromMilliseconds(Motion?180:0)));
        double from=AccountsSection.ActualHeight;
        AccountsSection.BeginAnimation(HeightProperty,null); AccountsSection.Visibility=Visibility.Visible;
        SavedAccountsPanel.Measure(new Size(DrawerSurface.ActualWidth,double.PositiveInfinity));
        double to=accountsExpanded?SavedAccountsPanel.DesiredSize.Height:0;
        var animation=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(Motion?180:0)) { EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut } };
        animation.Completed+=(_,_)=> { AccountsSection.BeginAnimation(HeightProperty,null); AccountsSection.Height=accountsExpanded?double.NaN:0; AccountsSection.Visibility=accountsExpanded?Visibility.Visible:Visibility.Collapsed; };
        AccountsSection.BeginAnimation(HeightProperty,animation);
    }
    private bool drawerOpen;
    private void ResetDrawerMotion()
    {
        ++drawerAnimation;
        if(DrawerSurface.RenderTransform is TranslateTransform transform) { transform.BeginAnimation(TranslateTransform.XProperty,null);transform.X=0; }
        else DrawerSurface.RenderTransform=new TranslateTransform();
        DrawerScrim.BeginAnimation(OpacityProperty,null);DrawerScrim.Opacity=1;
    }
    private void AnimateDrawer(bool open)
    {
        bool visible=DrawerOverlay.Visibility==Visibility.Visible;
        drawerOpen=open;
        if(desktopLayout) { UpdateResponsiveLayout();return; }
        if(!Motion) { ResetDrawerMotion();DrawerOverlay.Visibility=open?Visibility.Visible:Visibility.Collapsed;return; }
        if(!open && !visible)return;
        double width=DrawerSurface.Width;
        double from=visible && DrawerSurface.RenderTransform is TranslateTransform previous?previous.X:-width;
        double opacity=visible?DrawerScrim.Opacity:0;
        ResetDrawerMotion();int version=drawerAnimation;
        DrawerOverlay.Visibility=Visibility.Visible;
        var transform=(TranslateTransform)DrawerSurface.RenderTransform;transform.X=from;
        var slide=new DoubleAnimation(from,open?0:-width,TimeSpan.FromMilliseconds(180)) { EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut } };
        slide.Completed+=(_,_)=>
        {
            if(version!=drawerAnimation)return;
            ResetDrawerMotion();DrawerOverlay.Visibility=drawerOpen?Visibility.Visible:Visibility.Collapsed;
        };
        transform.BeginAnimation(TranslateTransform.XProperty,slide);
        DrawerScrim.BeginAnimation(OpacityProperty,new DoubleAnimation(opacity,open?1:0,TimeSpan.FromMilliseconds(180)));
    }
}
