using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

public partial class MainWindow
{
    private async Task EditProfile()
    {
        Api.RequireLogin();var data=await Api.EditProfileData();if(data is not JsonObject)throw new ApiException(T("Редактор профиля недоступен.","Profile editor unavailable."),0);
        var editor=CreateProfileEditor(data);await editor.ShowDialog();
        if(Api.SignedIn){try{await Api.Restore();UpdateAccount();}catch{Notify(T("Изменения сохранены, но обновить сведения аккаунта не удалось. Повторите обновление.","Could not refresh account details. Refresh again."));}if(profileId==Api.User.S("objectId"))await ShowProfile(profileId!,false);}
    }
    private InlineDialog CreateProfileEditor(JsonNode data)
    {
        var draft=ProfileDraft.From(data);var dialog=new InlineDialog { Owner=this,FullScreen=true,CanDismiss=false };
        bool adult=false,saving=false,committed=false;string savedNormal="",savedAdult="",savedSettings="";
        var root=new DockPanel { LastChildFill=true };
        root.SetBinding(Panel.BackgroundProperty, new System.Windows.Data.Binding(nameof(Panel.Background)) { Source = MobileRoot });
        var toolbar=new DockPanel { LastChildFill=false,Margin=new(12,6,12,6) };DockPanel.SetDock(toolbar,Dock.Top);root.Children.Add(toolbar);
        var status=Text("",14,"#CEB641");status.Margin=new(18,8,18,8);DockPanel.SetDock(status,Dock.Top);root.Children.Add(status);
        var leavePrompt=new StackPanel { Margin=new(18),Visibility=Visibility.Collapsed };DockPanel.SetDock(leavePrompt,Dock.Bottom);root.Children.Add(leavePrompt);
        leavePrompt.Children.Add(Text(T("Есть несохранённые изменения. Закрыть редактор?","Discard unsaved changes?"),16));
        Button EditorAction(string title,Func<Task> action)
        {
            var button=new Button { Content=title };
            button.Click+=async(_,_)=>{if(saving)return;try{await action();}catch(Exception ex){status.Text=ex.Message;}};
            return button;
        }
        var form=new StackPanel { MaxWidth=760,Margin=new(12),HorizontalAlignment=HorizontalAlignment.Stretch };
        var scroll=new ScrollViewer { Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };root.Children.Add(scroll);dialog.Content=root;
        System.Windows.Automation.AutomationProperties.SetAutomationId(form,"ProfileEditor");
        var previewUser=new JsonObject { ["is"]=data.S("is"),["bs"]=data.S("bs"),["ie"]=data.S("ie"),["be"]=data.S("be") };
        var hero=new Grid { Height=300,Margin=new(0,0,0,18) };form.Children.Add(hero);
        var name=new TextBox { MaxLength=20,FontSize=19,Padding=new(12),MinHeight=52 };
        var username=new TextBox { MaxLength=15,Text=draft.Username,FontSize=19,Padding=new(12),MinHeight=52 };
        var about=new TextBox { MaxLength=1000,FontSize=17,Padding=new(12),MinHeight=180,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        var nameLabel=Text("",14);var aboutLabel=Text("",14);var countName=Text("",12,"#DFCEA6");var countAbout=Text("",12,"#DFCEA6");
        var variant=new ToggleButton { Style=(Style)FindResource("MaterialSwitch"),IsEnabled=draft.Age>=18,VerticalAlignment=VerticalAlignment.Center,Margin=new(12,0,0,0) };
        var variantRow=new DockPanel { Margin=new(4,4,4,12) };DockPanel.SetDock(variant,Dock.Right);variantRow.Children.Add(variant);variantRow.Children.Add(Text(T("Редактировать профиль для взрослых (AD/NSFW)","Edit adult profile (AD/NSFW)"),16));
        form.Children.Add(variantRow);var help=Text(T("У обычного и взрослого профиля отдельные имя, описание, аватар и обложка. Сохраняйте каждый вариант своей кнопкой «Сохранить».","Regular and adult profiles have separate names, bios, avatars and covers. Save each variant separately."),13,"#DFCEA6");help.Margin=new(4,0,4,18);form.Children.Add(help);
        form.Children.Add(nameLabel);form.Children.Add(name);form.Children.Add(countName);
        var usernameLabel=Text(T("Имя пользователя","Username"),14);usernameLabel.Margin=new(0,14,0,4);form.Children.Add(usernameLabel);form.Children.Add(username);
        var usernameHint=Text(T("1–15 символов: a–z, A–Z, цифры, _, . и -. Другие пользователи могут упоминать вас по @логину.","1–15 characters: a–z, A–Z, digits, _, . and -. People can mention your @username."),12,"#DFCEA6");usernameHint.Margin=new(4,4,4,16);form.Children.Add(usernameHint);
        form.Children.Add(aboutLabel);form.Children.Add(about);form.Children.Add(countAbout);
        var heading=Text(T("Настройки","Settings"),23);heading.FontWeight=FontWeights.Bold;heading.Margin=new(0,24,0,14);form.Children.Add(heading);
        Proofread(about);var chips=new List<(int group,int index,Button button)>();
        var birthdayPanel=new StackPanel { Margin=new(14) };birthdayPanel.Children.Add(Text(T("Дата моего рождения","My birthday"),17));
        if(draft.BirthdayLocked)
        {var reveal=new Button { Content=T("Скрыто, нажмите, чтобы показать","Hidden, click to show"),Margin=new(0,10,0,10) };reveal.Click+=(_,_)=>reveal.Content=DateTimeOffset.FromUnixTimeMilliseconds(draft.Birthday!.Value).ToString("MM.yyyy");birthdayPanel.Children.Add(reveal);}
        else
        {
            var row=new WrapPanel { Margin=new(0,10,0,10) };var year=new ComboBox { Width=110,Margin=new(0,0,10,0),ItemsSource=Enumerable.Range(1900,DateTime.Now.Year-1899).Reverse().ToArray() };var month=new ComboBox { Width=170,ItemsSource=Enumerable.Range(1,12).Select(i=>new DateTime(2000,i,1).ToString("MMMM")).ToArray() };
            row.Children.Add(year);row.Children.Add(month);birthdayPanel.Children.Add(row);
            void ChangeBirthday(){if(year.SelectedItem is int y&&month.SelectedIndex>=0){draft.Birthday=new DateTimeOffset(new DateTime(y,month.SelectedIndex+1,1),TimeSpan.Zero).ToUnixTimeMilliseconds();variant.IsEnabled=draft.Age>=18;UpdateAgeChoices();}}
            year.SelectionChanged+=(_,_)=>ChangeBirthday();month.SelectionChanged+=(_,_)=>ChangeBirthday();
        }
        birthdayPanel.Children.Add(Text(T("Не показывается другим пользователям. После установки может быть изменена только модератором.","Never shown to other users. Once set, only a moderator can change it."),13,"#DFCEA6"));form.Children.Add(ProfileBlock(birthdayPanel));
        
        void ChoiceGroup(int group,string title,string[] options,int initial,Action<int> set)
        {
            var panel=new StackPanel { Margin=new(14) };var label=Text(title,17);label.FontWeight=FontWeights.SemiBold;panel.Children.Add(label);var row=new WrapPanel { Margin=new(0,8,0,0) };panel.Children.Add(row);
            foreach(var entry in options.Select((text,index)=>(text,index)))
            {
                var button=new Button { Content=new TextBlock { Text=entry.text,TextWrapping=TextWrapping.Wrap },Padding=new(12,8,12,8),Margin=new(0,0,8,8),FontSize=14 };
                panel.SizeChanged+=(_,_)=>button.MaxWidth=Math.Max(60,panel.ActualWidth-8);
                void Style(bool selected){button.Foreground=Brush(selected?"#CEB641":"#E3DCCC");button.Background=selected?Brush("#22534600"):Brushes.Transparent;button.BorderBrush=Brush(selected?"#CEB641":"#4B4739");button.BorderThickness=new(1);}
                Style(entry.index==initial);button.Click+=(_,_)=>{set(entry.index);foreach(var c in chips.Where(x=>x.group==group)){bool selected=c.index==entry.index;c.button.Foreground=Brush(selected?"#CEB641":"#E3DCCC");c.button.Background=selected?Brush("#22534600"):Brushes.Transparent;c.button.BorderBrush=Brush(selected?"#CEB641":"#4B4739");}};chips.Add((group,entry.index,button));row.Children.Add(button);
            }
            form.Children.Add(ProfileBlock(panel));
        }
        ChoiceGroup(0,T("Показывать содержание с максимальным рейтингом","Maximum content rating"),new[]{T("Безопасное","Safe"),T("Непристойное (18+)","Suggestive (18+)"),T("Откровенное (18+)","Explicit (18+)")},draft.Rating,i=>draft.Rating=i);
        ChoiceGroup(1,T("Моё избранное","My favorites"),new[]{T("Публичное","Public"),T("Скрыть откровенное","Hide explicit"),T("Скрыть сомнительное и откровенное","Hide suggestive and explicit"),T("Частное","Private")},draft.Favorites,i=>draft.Favorites=i);
        ChoiceGroup(2,T("Мои комментарии","My comments"),new[]{T("Отображать в моём профиле","Show on my profile"),T("Приватные","Private")},draft.PublicComments?0:1,i=>draft.PublicComments=i==0);
        ChoiceGroup(3,T("Я хочу видеть посты, созданные","Show posts created by"),new[]{T("Всеми пользователями","All users"),T("Пользователями 16 лет и старше","Users aged 16+"),T("Пользователями 18 лет и старше","Users aged 18+")},draft.Authors,i=>draft.Authors=i);
        void UpdateAgeChoices(){foreach(var c in chips)c.button.IsEnabled=c.group switch {0=>c.index==0||draft.Age>=18,1=>c.index is 0 or 3||draft.Age>=18,3=>c.index==0||draft.Age>=(c.index==1?16:18),_=>true};}
        UpdateAgeChoices();
        void Capture(){if(adult){draft.AdultName=name.Text;draft.AdultAbout=about.Text;}else{draft.Name=name.Text;draft.About=about.Text;draft.Username=username.Text;}}
        string Fingerprint(bool ad)=>string.Join("\u001f",ad?draft.AdultName:draft.Name,ad?draft.AdultAbout:draft.About);
        string SettingsFingerprint()=>string.Join("\u001f",draft.Username,draft.Favorites,draft.Rating,draft.Authors,draft.PublicComments,draft.Birthday);
        void Counts(){countName.Text=$"{name.Text.Length}/20";countAbout.Text=$"{about.Text.Length}/1000";}
        name.TextChanged+=(_,_)=>Counts();about.TextChanged+=(_,_)=>Counts();
        void Preview()
        {
            hero.Children.Clear();var cover=ProfileCover(previewUser,adult);hero.Children.Add(cover);var icon=Avatar(ProfileUser(previewUser,adult),118,20);icon.HorizontalAlignment=HorizontalAlignment.Center;icon.VerticalAlignment=VerticalAlignment.Bottom;icon.Margin=new(0,0,0,-6);hero.Children.Add(icon);
            var bgButton=EditorAction(T("Изменить обложку","Change cover"),()=>ChangeImage(false));bgButton.VerticalAlignment=VerticalAlignment.Top;bgButton.HorizontalAlignment=HorizontalAlignment.Right;bgButton.Margin=new(8);hero.Children.Add(bgButton);
            var iconButton=EditorAction(T("Изменить аватар","Change avatar"),()=>ChangeImage(true));iconButton.VerticalAlignment=VerticalAlignment.Bottom;iconButton.HorizontalAlignment=HorizontalAlignment.Right;iconButton.Margin=new(8);hero.Children.Add(iconButton);
            var remove=new StackPanel { VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,Margin=new(8) };
            if(!string.IsNullOrWhiteSpace(previewUser.S(adult?"ie":"is")))remove.Children.Add(EditorAction(T("Убрать аватар","Remove avatar"),()=>RemoveImage(true)));
            if(!string.IsNullOrWhiteSpace(previewUser.S(adult?"be":"bs")))remove.Children.Add(EditorAction(T("Убрать обложку","Remove cover"),()=>RemoveImage(false)));hero.Children.Add(remove);
        }
        Task RemoveImage(bool icon)
        {
            if(saving)return Task.CompletedTask;hero.IsEnabled=false;var check=new StackPanel { Margin=new(12) };check.Children.Add(Text(T("Удалить выбранное изображение с профиля сейчас?","Remove this profile image now?"),16));var yes=new Button { Content=T("Удалить изображение","Remove image") };var no=new Button { Content=T("Отмена","Cancel") };check.Children.Add(yes);check.Children.Add(no);form.Children.Insert(1,check);
            no.Click+=(_,_)=>{form.Children.Remove(check);hero.IsEnabled=true;};
            yes.Click+=async(_,_)=>{if(saving)return;saving=true;root.IsEnabled=false;try{await Api.RemoveProfileImage(icon,adult);committed=true;previewUser[icon?(adult?"ie":"is"):(adult?"be":"bs")]="";form.Children.Remove(check);Preview();status.Text=T("Изображение удалено.","Image removed.");}catch(Exception ex){status.Text=ex.Message;}finally{saving=false;root.IsEnabled=true;hero.IsEnabled=true;}};
            return Task.CompletedTask;
        }
        async Task ChangeImage(bool icon)
        {
            await Task.CompletedTask;if(saving)return;var picker=new Microsoft.Win32.OpenFileDialog { Filter="Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif",Title=icon?T("Выберите аватар","Choose avatar"):T("Выберите обложку","Choose cover") };
            if(picker.ShowDialog(this)!=true)return;
            byte[] jpeg;
            try{jpeg=ProfileJpeg(picker.FileName,icon);}catch(Exception){status.Text=T("Не удалось открыть изображение (максимум 30 МБ, 40 Мп).","Could not open image (maximum 30 MB, 40 MP).");return;}
            var check=new StackPanel { Margin=new(12),Background=Brush("#1B2025") };var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=new MemoryStream(jpeg);bitmap.EndInit();check.Children.Add(new Image { Source=bitmap,MaxHeight=200,Stretch=Stretch.Uniform });check.Children.Add(Text(T("Заменить изображение на сервере сейчас? Это действие сохраняется отдельно от текста профиля.","Replace this image on the server now? Images are saved separately from profile text."),14));
            var options=new WrapPanel();check.Children.Add(options);var apply=new Button { Content=T("Загрузить","Upload"),Margin=new(4) };var cancel=new Button { Content=T("Отмена","Cancel"),Margin=new(4) };options.Children.Add(apply);options.Children.Add(cancel);form.Children.Insert(1,check);hero.IsEnabled=false;
            cancel.Click+=(_,_)=>{form.Children.Remove(check);hero.IsEnabled=true;};
            apply.Click+=async(_,_)=>{if(saving)return;saving=true;root.IsEnabled=false;status.Text=T("Загрузка…","Uploading…");try{await Api.SetProfileImage(jpeg,icon,adult);committed=true;var refreshed=await Api.EditProfileData();foreach(string field in new[]{"is","ie","bs","be"})previewUser[field]=refreshed.S(field);form.Children.Remove(check);Preview();status.Text=T("Изображение сохранено.","Image saved.");}catch(Exception ex){status.Text=ex.Message;}finally{saving=false;root.IsEnabled=true;hero.IsEnabled=true;}};
        }
        void LoadVariant(){name.Text=adult?draft.AdultName:draft.Name;about.Text=adult?draft.AdultAbout:draft.About;username.IsEnabled=!adult;nameLabel.Text=adult?T("Имя профиля для взрослых","Adult profile name"):T("Имя","Name");aboutLabel.Text=adult?T("Обо мне (профиль для взрослых)","Adult profile bio"):T("Обо мне","About me");Counts();Preview();}
        LoadVariant();savedNormal=Fingerprint(false);savedAdult=Fingerprint(true);savedSettings=SettingsFingerprint();
        variant.Checked+=(_,_)=>{Capture();adult=true;LoadVariant();};variant.Unchecked+=(_,_)=>{Capture();adult=false;LoadVariant();};
        void Close(){if(saving)return;Capture();if(Fingerprint(false)!=savedNormal||Fingerprint(true)!=savedAdult||SettingsFingerprint()!=savedSettings){leavePrompt.Visibility=Visibility.Visible;return;}dialog.DialogResult=committed;}
        dialog.RequestDismiss=Close;
        var keep=new Button { Content=T("Продолжить редактирование","Keep editing"),Margin=new(4) };keep.Click+=(_,_)=>leavePrompt.Visibility=Visibility.Collapsed;leavePrompt.Children.Add(keep);var discard=new Button { Content=T("Закрыть без сохранения текста","Discard unsaved text"),Margin=new(4) };discard.Click+=(_,_)=>dialog.DialogResult=committed;leavePrompt.Children.Add(discard);
        var back=EditorAction("",()=>{Close();return Task.CompletedTask;});back.Style=(Style)FindResource("IconButton");back.Content=Glyph("back");back.ToolTip=T("Назад","Back");System.Windows.Automation.AutomationProperties.SetAutomationId(back,"ProfileEditorBack");toolbar.Children.Add(back);var title=Text(T("Редактировать профиль","Edit profile"),22);title.VerticalAlignment=VerticalAlignment.Center;title.Margin=new(8);root.SizeChanged+=(_,_)=>title.MaxWidth=Math.Max(100,root.ActualWidth-240);toolbar.Children.Add(title);
        var save=new Button { Content=T("✓ Сохранить","✓ Save"),Padding=new(14,10,14,10),Foreground=Brush("#CEB641") };DockPanel.SetDock(save,Dock.Right);toolbar.Children.Add(save);
        var tabs = new WrapPanel { Margin = new(16, 0, 16, 6) };
        DockPanel.SetDock(tabs, Dock.Top);
        root.Children.Insert(root.Children.IndexOf(scroll), tabs);
        var appearance = new ScrollViewer { Content = DesktopAppearanceSettings(),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        int contentIndex = root.Children.IndexOf(scroll);
        root.Children.RemoveAt(contentIndex);
        var tabBody = new Grid();
        tabBody.Children.Add(scroll);
        tabBody.Children.Add(appearance);
        root.Children.Insert(contentIndex, tabBody);
        var profileTab = new Button { Content = T("Профиль", "Profile"), Padding = new(12, 7, 12, 7) };
        var premiumTab = new Button { Content = T("Оформление Premium", "Premium appearance"), Padding = new(12, 7, 12, 7) };
        System.Windows.Automation.AutomationProperties.SetAutomationId(premiumTab, "DesktopAppearanceTab");
        void SelectAppearance(bool selected)
        {
            scroll.Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
            appearance.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            save.Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
            profileTab.IsEnabled = selected;
            premiumTab.IsEnabled = !selected;
        }
        profileTab.Click += (_, _) => SelectAppearance(false);
        premiumTab.Click += (_, _) => SelectAppearance(true);
        tabs.Children.Add(profileTab);
        tabs.Children.Add(premiumTab);
        SelectAppearance(false);
        save.Click+=async(_,_)=>{if(saving)return;Capture();try{draft.Payload(Api.User.S("objectId"),adult);}catch(Exception ex){status.Text=ex.Message;return;}saving=true;root.IsEnabled=false;status.Text=T("Сохранение…","Saving…");try{await Api.SaveProfile(draft,adult);committed=true;draft.BirthdayLocked=draft.Birthday.HasValue;savedSettings=SettingsFingerprint();foreach(var combo in birthdayPanel.Children.OfType<WrapPanel>().SelectMany(r=>r.Children.OfType<ComboBox>()))combo.IsEnabled=!draft.BirthdayLocked;if(adult)savedAdult=Fingerprint(true);else savedNormal=Fingerprint(false);status.Text=adult?T("Профиль для взрослых сохранён.","Adult profile saved."):T("Обычный профиль сохранён.","Regular profile saved.");if(Fingerprint(false)==savedNormal&&Fingerprint(true)==savedAdult)dialog.DialogResult=true;else status.Text+=T(" Сохраните изменения во втором варианте или нажмите «Назад»."," Save the other variant or press Back.");}catch(Exception ex){status.Text=ex.Message;}finally{saving=false;root.IsEnabled=true;}};
        dialog.KeyHandler=e=>{if(e.Key==Key.Escape||e.Key==Key.Left&&Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)){Close();return true;}return false;};
        return dialog;
    }
    internal static byte[] ProfileJpeg(string path,bool icon)
    {
        var file=new FileInfo(path);if(file.Length>30_000_000)throw new IOException("Image too large");
        using var input=File.OpenRead(path);var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);BitmapSource image=decoder.Frames[0];
        if((long)image.PixelWidth*image.PixelHeight>40_000_000)throw new IOException("Image too large");
        if(icon){int edge=Math.Min(image.PixelWidth,image.PixelHeight);image=new CroppedBitmap(image,new Int32Rect((image.PixelWidth-edge)/2,(image.PixelHeight-edge)/2,edge,edge));}
        double scale=Math.Min(1,1600d/Math.Max(image.PixelWidth,image.PixelHeight));if(scale<1)image=new TransformedBitmap(image,new ScaleTransform(scale,scale));
        var jpeg=new JpegBitmapEncoder { QualityLevel=92 };jpeg.Frames.Add(BitmapFrame.Create(image));using var output=new MemoryStream();jpeg.Save(output);return output.ToArray();
    }
    private async Task ShowBlockedProfileUsers()
    {
        Api.RequireLogin();var data=await Api.Cloud("getBlockedUsers");PushPage(T("Заблокированные пользователи","Blocked users"));mode="profile-blocked";var panel=new StackPanel { MaxWidth=860 };FeedPanel.Children.Add(panel);var ids=new HashSet<string>();long before=0;
        int Append(JsonNode? items){int added=0;foreach(var item in items.Items()){if(!ids.Add(item.S("objectId")))continue;added++;panel.Children.Add(ProfilePerson(item,true));if(DateTimeOffset.TryParse(item.S("updatedAt"),out var date))before=date.ToUnixTimeMilliseconds();}return added;}
        Append(data);if(panel.Children.Count==0)panel.Children.Add(Empty(T("Нет заблокированных пользователей","No blocked users")));Button? more=null;more=Button(T("Загрузить ещё","Load more"),async()=>{long previous=before;var next=await Api.Cloud("getBlockedUsers",new(){["d"]=before});panel.Children.Remove(more!);int added=Append(next);panel.Children.Add(more!);more!.Visibility=added>0&&before<previous?Visibility.Visible:Visibility.Collapsed;});more.Visibility=before>0?Visibility.Visible:Visibility.Collapsed;panel.Children.Add(more);StatusBar.Visibility=Visibility.Collapsed;
    }
}
