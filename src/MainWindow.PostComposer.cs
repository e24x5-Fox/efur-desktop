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
    private readonly Dictionary<Guid, PostDraft> postDrafts = [];
    private readonly Dictionary<Guid, string> savedDraftHashes = [];
    private readonly Dictionary<string, List<PostPreset>> transientPresets = [];
    private PostDraftStore DraftStore => new(SessionStore.DirectoryPath);

    private void SavePostDraft(PostDraft draft)
    {
        if (draft.Id == Guid.Empty) draft.Id = Guid.NewGuid();
        if (savedDraftHashes.TryGetValue(draft.Id, out string? saved) && saved == DraftHash(draft)) return;
        draft.UpdatedAt = DateTimeOffset.UtcNow;
        if (!preferences.Transient) DraftStore.Save(draft);
        postDrafts[draft.Id] = draft;
        savedDraftHashes[draft.Id] = DraftHash(draft);
    }

    private static string DraftHash(PostDraft draft) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(draft)));

    private void ForgetPostDraft(PostDraft draft)
    {
        if (!preferences.Transient) DraftStore.Delete(draft);
        postDrafts.Remove(draft.Id);
        savedDraftHashes.Remove(draft.Id);
    }

    private async Task ShowCreatePost()
    {
        if (!Api.SignedIn) { await ShowLogin(); if (!Api.SignedIn) return; }
        if (Api.SessionPending) await RetrySession();
        Api.RequireLogin();
        string owner = Api.User.S("objectId");
        if (owner.Length == 0)
            throw new ApiException(T("Не удалось подтвердить аккаунт для публикации.", "Could not verify the posting account."), 0);

        if (!preferences.Transient)
            foreach (var saved in DraftStore.LoadAll(owner))
                if (postDrafts.TryAdd(saved.Id, saved)) savedDraftHashes[saved.Id] = DraftHash(saved);
        var drafts = postDrafts.Values.Where(d => d.Owner == owner && !d.ConfirmedPublished)
            .OrderByDescending(d => d.UpdatedAt).ToArray();

        PostDraft? draft = null;
        if (drafts.Length > 0)
        {
            var choices = new List<(string Key, string Label)> { ("new", T("＋ Новый пост", "＋ New post")) };
            foreach (var item in drafts)
            {
                string title = !string.IsNullOrWhiteSpace(item.Title) ? item.Title :
                    !string.IsNullOrWhiteSpace(item.Question) ? item.Question :
                    item.Attachments.Count > 0 ? Path.GetFileName(item.Attachments[0].Path) : T("Без названия", "Untitled");
                if (title.Length > 56) title = title[..56] + "…";
                string date = item.UpdatedAt.ToLocalTime().ToString("g");
                string pending = item.MayHavePublished ? T(" · Проверьте профиль", " · Check profile") : "";
                choices.Add((item.Id.ToString("N"), $"{date} · {title}{pending}"));
            }
            string? selected = await Choice(T("Черновики", "Drafts"), choices, "");
            if (selected is null) return;
            if (selected != "new" && Guid.TryParseExact(selected, "N", out var id))
                draft = drafts.FirstOrDefault(item => item.Id == id);
        }

        if (draft is null)
        {
            string? kind = await Choice(T("Создать", "Create"), new[]
            {
                ("images", T("Изображения / GIF", "Images / GIF")), ("story", T("История", "Story")),
                ("video", T("Видео MP4", "MP4 video")), ("poll", T("Опрос", "Poll")),
                ("comic", T("Страница комикса", "Comic page"))
            }, "");
            if (string.IsNullOrEmpty(kind)) return;
            draft = new() { Owner = owner, Id = Guid.NewGuid(), Comic = kind == "comic",
                Kind = kind switch { "story" => PostKind.Story, "video" => PostKind.Video, "poll" => PostKind.Poll, _ => PostKind.Images } };
        }

        SavePostDraft(draft);
        bool published;
        bool reload;
        do
        {
            reload = false;
            var dialog = CreatePostComposer(draft, () => reload = true);
            published = await dialog.ShowDialog() == true;
        }
        while (reload);

        if (published)
        {
            try { ForgetPostDraft(draft); } catch { /* The confirmed marker prevents resubmission. */ }
            mainFeedPages.Clear();
            await ShowProfile(owner, mode != "profile" || profileId != owner);
            Notify(T("Пост опубликован.", "Post published."), false);
        }
    }

    private InlineDialog CreatePostComposer(PostDraft draft, Action? reload = null)
    {
        var dialog=new InlineDialog { Owner=this,FullScreen=true,CanDismiss=false };bool sending=false,submitting=false,published=false,discarded=false;CancellationTokenSource? transfer=null;Action? leaveSubpage=null;Button upload=null!;TextBlock? subpageStatus=null;
        var host=new Grid { Background=Brush("#171B20") };var root=new DockPanel();host.Children.Add(root);dialog.Content=host;
        var toolbar=new DockPanel { Margin=new(8,4,8,4),LastChildFill=true };DockPanel.SetDock(toolbar,Dock.Top);root.Children.Add(toolbar);
        var status=Text("",14,"#CEB641");status.Margin=new(18,6,18,6);DockPanel.SetDock(status,Dock.Top);root.Children.Add(status);
        var uploadBar = new ProgressBar { Height = 7, Maximum = 100, Margin = new(18, 0, 18, 8), Visibility = Visibility.Collapsed };
        System.Windows.Automation.AutomationProperties.SetAutomationId(uploadBar, "PostUploadProgress");
        DockPanel.SetDock(uploadBar, Dock.Top);
        root.Children.Add(uploadBar);
        var prompt=new StackPanel { Margin=new(14),Visibility=Visibility.Collapsed };DockPanel.SetDock(prompt,Dock.Bottom);root.Children.Add(prompt);
        var form=new StackPanel { Margin=new(16),MaxWidth=780,HorizontalAlignment=HorizontalAlignment.Stretch };
        var scroll=new ScrollViewer { Content=form,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };root.Children.Add(scroll);
        System.Windows.Automation.AutomationProperties.SetAutomationId(form,"PostComposer");
        Button ActionButton(string label,Func<Task> action,string? id=null)
        {
            var b=new Button { Content=label,Padding=new(12,10,12,10) };if(id is not null)System.Windows.Automation.AutomationProperties.SetAutomationId(b,id);
            b.Click+=async(_,_)=>{if(sending||!b.IsEnabled)return;b.IsEnabled=false;try{await action();}catch(Exception ex){status.Text=ex.Message;if(subpageStatus is not null)subpageStatus.Text=ex.Message;}finally{b.IsEnabled=true;}};return b;
        }
        TextBox Field(string label,string value,int max,Action<string> changed,bool multiline=false,bool proofread=true)
        {
            var heading=Text(label,15);heading.Margin=new(0,12,0,4);form.Children.Add(heading);var box=new TextBox { Text=value,MaxLength=max,FontSize=17,Padding=new(12),MinHeight=multiline?130:48,AcceptsReturn=multiline,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            System.Windows.Automation.AutomationProperties.SetName(box,label);if(proofread)Proofread(box);form.Children.Add(box);var count=Text($"{value.Length}/{max}",12,"#DFCEA6");count.HorizontalAlignment=HorizontalAlignment.Right;form.Children.Add(count);
            box.TextChanged+=(_,_)=>{changed(box.Text);count.Text=$"{box.Text.Length}/{max}";};return box;
        }
        void Heading(string value){var text=Text(value,21);text.FontWeight=FontWeights.Bold;text.Margin=new(0,20,0,8);form.Children.Add(text);}
        ToggleButton Switch(string title,bool initial,Action<bool> changed)
        {var row=new DockPanel { Margin=new(0,10,0,10) };var toggle=new ToggleButton { Style=(Style)FindResource("MaterialSwitch"),IsChecked=initial,Margin=new(12,0,0,0) };DockPanel.SetDock(toggle,Dock.Right);row.Children.Add(toggle);row.Children.Add(Text(title,16));toggle.Click+=(_,_)=>changed(toggle.IsChecked==true);form.Children.Add(row);return toggle;}
        void ShowPostPresets()
        {
            List<PostPreset> presets = preferences.Transient
                ? transientPresets.GetValueOrDefault(draft.Owner) ?? []
                : DraftStore.LoadPresets(draft.Owner);
            var panel = new StackPanel { Margin = new(18) };
            var presetName = new TextBox { MaxLength = 60, Margin = new(0, 4, 0, 8), MinHeight = 36 };
            panel.Children.Add(Text(T("Название пресета", "Preset name"), 15));
            System.Windows.Automation.AutomationProperties.SetAutomationId(presetName, "PostPresetName");
            panel.Children.Add(presetName);
            var rows = new StackPanel();
            void SavePresets()
            {
                if (preferences.Transient) transientPresets[draft.Owner] = presets;
                else DraftStore.SavePresets(draft.Owner, presets);
            }
            void RenderPresets()
            {
                rows.Children.Clear();
                foreach (var preset in presets.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var row = new WrapPanel();
                    var title = Text(preset.Name, 15);
                    title.Margin = new(0, 10, 8, 0);
                    row.Children.Add(title);
                    row.Children.Add(ActionButton(T("Применить к полям", "Apply to fields"), () =>
                    {
                        preset.ApplyTo(draft);
                        SavePostDraft(draft);
                        reload?.Invoke();
                        dialog.DialogResult = false;
                        return Task.CompletedTask;
                    }, "ApplyPostPreset"));
                    row.Children.Add(ActionButton(T("Удалить", "Delete"), () =>
                    {
                        presets.Remove(preset);
                        SavePresets();
                        RenderPresets();
                        return Task.CompletedTask;
                    }));
                    rows.Children.Add(ProfileBlock(row));
                }
            }
            panel.Children.Add(ActionButton(T("Сохранить текущие поля", "Save current fields"), () =>
            {
                string name = presetName.Text.Trim();
                if (name.Length == 0) throw new ArgumentException(T("Введите название пресета.", "Enter a preset name."));
                int existing = presets.FindIndex(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
                if (existing >= 0) throw new ArgumentException(T("Пресет с таким названием уже есть.", "A preset with that name already exists."));
                presets.Add(PostPreset.Capture(name, draft));
                SavePresets();
                presetName.Clear();
                RenderPresets();
                return Task.CompletedTask;
            }, "SavePostPreset"));
            panel.Children.Add(Text(T("При применении пресета текущие поля будут заменены. Вложения останутся в черновике.",
                "Applying a preset replaces the current fields and keeps the draft attachments."), 13));
            panel.Children.Add(rows);
            RenderPresets();
            ShowSubpage(T("Пресеты постов", "Post presets"), new ScrollViewer { Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }

        if (reload is not null && !draft.MayHavePublished)
            form.Children.Add(ActionButton(T("Пресеты", "Presets"), () => { ShowPostPresets(); return Task.CompletedTask; }, "PostPresets"));

        var mediaHeader = new StackPanel();
        form.Children.Add(mediaHeader);
        var usageLabel = Text("", 13, "#DFCEA6");
        var cards = new Dictionary<PostAttachment, (string Signature, FrameworkElement Card)>();
        var assets = new StackPanel();
        form.Children.Add(assets);
        var actualSizes = new Dictionary<PostAttachment, (string Signature, long Bytes)>();
        long? actualCoverSize = null;
        long? availableMb = null;
        long FileBytes(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;
        void RefreshUsage()
        {
            if (draft.Kind is not (PostKind.Images or PostKind.Video))
            {
                usageLabel.Text = "";
                return;
            }
            bool estimate = false;
            long bytes = 0;
            foreach (var file in draft.Attachments)
            {
                long original = FileBytes(file.Path);
                if (original == 0) continue;
                if (actualSizes.TryGetValue(file, out var known) && file.Signature() == known.Signature) bytes += known.Bytes;
                else if (file.TargetImageKiB is int target)
                {
                    estimate = true;
                    bytes += target * 1024L;
                }
                else
                {
                    estimate |= file.Crop is not null;
                    bytes += original;
                }
            }
            if (draft.Kind == PostKind.Video && FileBytes(draft.VideoCover) is long coverBytes && coverBytes > 0)
            {
                estimate |= draft.VideoCoverTargetKiB.HasValue && !actualCoverSize.HasValue;
                bytes += actualCoverSize ?? (draft.VideoCoverTargetKiB is int target ? target * 1024L : coverBytes);
            }
            string used = (bytes / 1_000_000d).ToString("0.##");
            string limit = availableMb is long mb ? $" / {mb}" : "";
            usageLabel.Text = estimate
                ? T($"Вложения: примерно {used}{limit} МБ", $"Attachments: about {used}{limit} MB")
                : T($"Вложения: {used}{limit} МБ", $"Attachments: {used}{limit} MB");
        }
        var quotaLabel=Text(T("Квота проверяется перед публикацией.","Quota is checked before publishing."),13,"#DFCEA6");quotaLabel.Margin=new(0,18,0,12);mediaHeader.Children.Add(quotaLabel);
        async Task Quota(){try{var quota=await Api.PostQuota(lifetime.Token);availableMb=quota?["m"] is null?null:quota.L("m");RefreshUsage();long reset=Math.Max(0,quota.L("r")-(quota.L("d")>0?(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-quota.L("d"))/60000:0));quotaLabel.Text=T($"Квота: {quota.L("q")} · до {quota.L("m")} МБ · сброс через {reset} мин",$"Quota: {quota.L("q")} · up to {quota.L("m")} MB · resets in {reset} min");}catch{quotaLabel.Text=T("Не удалось получить квоту. Она будет проверена при отправке.","Could not load quota. It will be checked before publishing.");}}
        _=Quota();
        mediaHeader.Children.Add(usageLabel);
        void ShowSubpage(string title,UIElement body)
        {
            var page=new DockPanel { Background=Brush("#171B20") };var header=new DockPanel { Margin=new(12) };DockPanel.SetDock(header,Dock.Top);page.Children.Add(header);
            var close=ActionButton(T("‹ Назад","‹ Back"),()=>{leaveSubpage?.Invoke();return Task.CompletedTask;});header.Children.Add(close);var text=Text(title,20);text.Margin=new(12,0,0,0);text.VerticalAlignment=VerticalAlignment.Center;header.Children.Add(text);subpageStatus=Text("",14,"#CEB641");subpageStatus.Margin=new(18,4,18,4);DockPanel.SetDock(subpageStatus,Dock.Top);page.Children.Add(subpageStatus);page.Children.Add(body);host.Children.Add(page);leaveSubpage=()=>{host.Children.Remove(page);leaveSubpage=null;subpageStatus=null;};
        }
        void OpenMediaPreview(string label, Func<CancellationToken, Task<RasterFrames>>? image, string? video)
        {
            if (leaveSubpage is not null) return;
            var preview = new DockPanel { Background = Brushes.Black, LastChildFill = true };
            var feedback = Text("", 13);
            feedback.Margin = new(12, 4, 12, 4);
            DockPanel.SetDock(feedback, Dock.Bottom);
            preview.Children.Add(feedback);
            var loading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = loading.Token;
            var controls = new WrapPanel { Margin = new(8) };
            DockPanel.SetDock(controls, Dock.Top);
            preview.Children.Add(controls);
            ImageViewport? viewport = null;
            MediaElement? player = null;
            PostMediaTempFile? compatible = null;
            System.Windows.Threading.DispatcherTimer? animation = null;
            if (video is not null)
            {
                var media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
                    ScrubbingEnabled = true, Stretch = Stretch.Uniform };
                player = media;
                preview.Children.Add(media);
                var position = new Slider { Minimum = 0, Maximum = 1, Width = 190, Margin = new(8), IsEnabled = false, IsMoveToPointEnabled = true };
                controls.Children.Add(ActionButton(T("Смотреть", "Play"), () => { media.Play(); return Task.CompletedTask; }));
                controls.Children.Add(ActionButton(T("Пауза", "Pause"), () => { media.Pause(); return Task.CompletedTask; }));
                controls.Children.Add(position);
                position.ValueChanged += (_, _) => { if (position.IsEnabled) media.Position = TimeSpan.FromSeconds(position.Value); };
                media.Loaded += (_, _) => { media.Source = new Uri(video); media.Play(); };
                media.MediaOpened += (_, _) =>
                {
                    if (!media.NaturalDuration.HasTimeSpan) return;
                    position.Maximum = media.NaturalDuration.TimeSpan.TotalSeconds;
                    position.IsEnabled = true;
                };
                media.MediaFailed += async (_, _) =>
                {
                    if (token.IsCancellationRequested) return;
                    if (compatible is not null)
                    {
                        feedback.Text = T("Не удалось воспроизвести видео.", "Could not play the video.");
                        return;
                    }
                    compatible = new PostMediaTempFile(".mp4");
                    feedback.Text = T("Подготавливаем полноразмерный предпросмотр…", "Preparing a full-resolution preview…");
                    try
                    {
                        await PostMediaCompression.CreatePlaybackPreview(video, compatible.Path, false, token, preserveSize: true);
                        token.ThrowIfCancellationRequested();
                        media.Source = new Uri(compatible.Path);
                        media.Play();
                        feedback.Text = T("Совместимый предпросмотр в исходном разрешении.", "Compatible preview at the source resolution.");
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                    catch (Exception ex) { feedback.Text = ex.Message; }
                };
            }
            else if (image is not null)
            {
                var area = new ImageViewport();
                viewport = area;
                preview.Children.Add(area);
                controls.Children.Add(ActionButton(T("Вписать", "Fit"), () => { area.Reset(); return Task.CompletedTask; }));
                feedback.Text = T("Колесо — масштаб · потяни мышью, чтобы переместить", "Scroll to zoom · drag to pan");
                _ = LoadImage();
                async Task LoadImage()
                {
                    try
                    {
                        var frames = await image(token);
                        token.ThrowIfCancellationRequested();
                        area.Picture.Source = frames.Frames[0];
                        if (frames.Frames.Count < 2) return;
                        int frame = 0, loops = 0;
                        animation = new System.Windows.Threading.DispatcherTimer { Interval = frames.Delays[0] };
                        animation.Tick += (_, _) =>
                        {
                            if (++frame == frames.Frames.Count)
                            {
                                frame = 0;
                                if (frames.Loops > 0 && ++loops >= frames.Loops) { animation.Stop(); return; }
                            }
                            area.Picture.Source = frames.Frames[frame];
                            animation.Interval = frames.Delays[frame];
                        };
                        animation.Start();
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                    catch (Exception ex) { feedback.Text = ex.Message; }
                }
            }

            System.Windows.Automation.AutomationProperties.SetAutomationId(preview, "FullscreenPostMedia");
            ShowSubpage(label, preview);
            var dismiss = leaveSubpage!;
            var oldKeyHandler = dialog.KeyHandler;
            bool enterFullScreen = !fullscreen && !preferences.Transient;
            if (enterFullScreen) ToggleFullscreen();
            bool closed = false;
            void Release()
            {
                if (closed) return;
                closed = true;
                loading.Cancel();
                loading.Dispose();
                animation?.Stop();
                if (player is not null) { player.Close(); player.Source = null; }
                compatible?.Dispose();
                dialog.KeyHandler = oldKeyHandler;
                if (enterFullScreen && fullscreen) ToggleFullscreen();
            }
            void Return()
            {
                Release();
                dismiss();
            }
            leaveSubpage = Return;
            dialog.KeyHandler = e =>
            {
                if (e.Key is Key.Escape or Key.F11 || e.Key == Key.Left && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                {
                    Return();
                    return true;
                }
                return viewport?.HandleKey(e) == true || oldKeyHandler?.Invoke(e) == true;
            };
            preview.Unloaded += (_, _) => Release();
        }

        RasterFrames FullResolutionImage(byte[] bytes)
        {
            return RasterMedia.IsAnimated(bytes) ? RasterMedia.Decode(bytes, 4096) :
                new RasterFrames([RasterMedia.FirstFrame(bytes, 0)], [], 0);
        }

        void Crop(PostAttachment attachment)
        {
            var original=new PostAttachment { Path=attachment.Path };var bitmap=original.Preview(1500);var area=new Grid { Margin=new(16) };area.RowDefinitions.Add(new(){Height=GridLength.Auto});area.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});area.RowDefinitions.Add(new(){Height=GridLength.Auto});
            area.Children.Add(Text(T("Выделите мышью область изображения.","Drag to select an image area."),15));var canvas=new Canvas { Background=Brushes.Black,Margin=new(0,12,0,12),ClipToBounds=true };Grid.SetRow(canvas,1);area.Children.Add(canvas);
            var image=new Image { Source=bitmap,Stretch=Stretch.Fill,IsHitTestVisible=false };canvas.Children.Add(image);var selection=new System.Windows.Shapes.Rectangle { Stroke=Brush("#CEB641"),StrokeThickness=2,Fill=new SolidColorBrush(Color.FromArgb(32,255,255,255)),IsHitTestVisible=false };canvas.Children.Add(selection);
            double[] crop=attachment.Crop?.ToArray()??[0,0,1,1];Point? anchor=null;Rect displayed=Rect.Empty;
            void Layout(){double scale=Math.Min(canvas.ActualWidth/bitmap.PixelWidth,canvas.ActualHeight/bitmap.PixelHeight);if(scale<=0)return;displayed=new((canvas.ActualWidth-bitmap.PixelWidth*scale)/2,(canvas.ActualHeight-bitmap.PixelHeight*scale)/2,bitmap.PixelWidth*scale,bitmap.PixelHeight*scale);image.Width=displayed.Width;image.Height=displayed.Height;Canvas.SetLeft(image,displayed.X);Canvas.SetTop(image,displayed.Y);selection.Width=Math.Max(1,crop[2]*displayed.Width);selection.Height=Math.Max(1,crop[3]*displayed.Height);Canvas.SetLeft(selection,displayed.X+crop[0]*displayed.Width);Canvas.SetTop(selection,displayed.Y+crop[1]*displayed.Height);}
            Point Position(MouseEventArgs e){Point p=e.GetPosition(canvas);return new(Math.Clamp((p.X-displayed.X)/displayed.Width,0,1),Math.Clamp((p.Y-displayed.Y)/displayed.Height,0,1));}
            canvas.SizeChanged+=(_,_)=>Layout();canvas.MouseLeftButtonDown+=(_,e)=>{if(displayed.IsEmpty)return;anchor=Position(e);canvas.CaptureMouse();};
            canvas.MouseMove+=(_,e)=>{if(anchor is not Point start)return;var p=Position(e);crop=[Math.Min(start.X,p.X),Math.Min(start.Y,p.Y),Math.Abs(start.X-p.X),Math.Abs(start.Y-p.Y)];Layout();};canvas.MouseLeftButtonUp+=(_,_)=>{anchor=null;canvas.ReleaseMouseCapture();};
            var buttons=new WrapPanel();buttons.Children.Add(ActionButton(T("Применить","Apply"),async()=>{if(crop[2]<.01||crop[3]<.01)throw new ArgumentException(T("Выделите область побольше.","Select a larger area."));attachment.Crop=crop;attachment.Uploaded=null;leaveSubpage?.Invoke();await RenderAssets();}));buttons.Children.Add(ActionButton(T("Оригинал","Original"),async()=>{attachment.Crop=null;attachment.Uploaded=null;leaveSubpage?.Invoke();await RenderAssets();}));Grid.SetRow(buttons,2);area.Children.Add(buttons);ShowSubpage(T("Обрезать изображение","Crop image"),area);
        }
        FrameworkElement Compression(PostAttachment attachment, FrameworkElement originalView, Action<int?>? saveCover = null)
        {
            bool video = Path.GetExtension(attachment.Path).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
            int maximumMb = video ? 100 : 16;
            long originalSize = new FileInfo(attachment.Path).Length;
            var page = new StackPanel { Margin = new(8, 4, 8, 8) };
            var comparison = new Grid { Margin = new(0, 0, 0, 8) };
            comparison.ColumnDefinitions.Add(new ColumnDefinition());
            var resultColumn = new ColumnDefinition { Width = new GridLength(0) };
            comparison.ColumnDefinitions.Add(resultColumn);
            var original = new StackPanel { Margin = new(0, 0, 8, 0) };
            original.Children.Add(Text(T($"Исходник · {originalSize / 1_000_000d:0.##} МБ",
                $"Original · {originalSize / 1_000_000d:0.##} MB"), 14));
            original.Children.Add(originalView);
            comparison.Children.Add(original);
            var preview = new StackPanel { Margin = new(8, 0, 0, 0), Visibility = Visibility.Collapsed };
            Grid.SetColumn(preview, 1);
            comparison.Children.Add(preview);
            page.Children.Add(comparison);

            var actions = new WrapPanel();
            page.Children.Add(actions);
            var label = Text(T("Лимит, МБ", "Limit, MB"), 14);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new(0, 0, 8, 0);
            actions.Children.Add(label);
            var target = new TextBox { Text = Math.Clamp((int)Math.Round((attachment.TargetImageKiB is int saved
                    ? saved * 1024d : originalSize / 2d) / 1_000_000d), 1, maximumMb).ToString(),
                MaxLength = 3, Width = 64, VerticalContentAlignment = VerticalAlignment.Center, Margin = new(0, 4, 8, 4) };
            System.Windows.Automation.AutomationProperties.SetName(target, T("Лимит размера, МБ", "Size limit, MB"));
            actions.Children.Add(target);
            var info = Text("", 13, "#DFCEA6");
            info.TextWrapping = TextWrapping.Wrap;
            page.Children.Add(info);
            string CurrentSetting() => attachment.TargetImageKiB is int used
                ? T($"К черновику применён лимит {used * 1024d / 1_000_000d:0.##} МБ.",
                    $"Draft limit: {used * 1024d / 1_000_000d:0.##} MB.")
                : T("Сжатие выключено.", "Compression is off.");
            var previewLifetime = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            Action? releasePreview = null;
            int? previewedTarget = null;
            string? previewedSignature = null;
            bool closed = false;
            int revision = 0;

            long? previewBytes = null;
            Task Update(int? size)
            {
                attachment.TargetImageKiB = size;
                attachment.Uploaded = null;
                if (saveCover is null)
                {
                    actualSizes.Remove(attachment);
                    if (size.HasValue && previewBytes is long bytes)
                        actualSizes[attachment] = (attachment.Signature(), bytes);
                }
                else
                {
                    saveCover(size);
                    actualCoverSize = size.HasValue ? previewBytes : null;
                }
                SavePostDraft(draft);
                RefreshUsage();
                return Task.CompletedTask;
            }
            var apply = ActionButton(T("Применить к черновику", "Apply to draft"), async () =>
            {
                if (previewedTarget is not int size) return;
                if (attachment.Signature() != previewedSignature)
                    throw new IOException(T("Файл изменился. Обновите предпросмотр.", "The file changed. Preview it again."));
                await Update(size);
                info.Text = CurrentSetting();
            }, "ApplyPostCompression");

            void ClearPreview()
            {
                releasePreview?.Invoke();
                releasePreview = null;
                preview.Children.Clear();
                previewedTarget = null;
                previewedSignature = null;
                apply.IsEnabled = false;
                previewBytes = null;
                preview.Visibility = Visibility.Collapsed;
                resultColumn.Width = new GridLength(0);
                info.Text = CurrentSetting();
            }

            target.TextChanged += (_, _) => { revision++; ClearPreview(); };
            actions.Children.Add(ActionButton(T("Предпросмотр", "Preview"), async () =>
            {
                if (!int.TryParse(target.Text, out int mb) || mb < 1 || mb > maximumMb)
                    throw new ArgumentException(T($"Введите целое число от 1 до {maximumMb} МБ.", $"Enter a whole number from 1 to {maximumMb} MB."));
                int size = mb * 1_000_000 / 1024;
    
                ClearPreview();
                int request = revision;
                string signature = attachment.Signature();
                info.Text = T("Сжатие…", "Compressing…");
                var cancel = previewLifetime.Token;
                try
                {
                    var media = await PostMediaCompression.Prepare(attachment, size, cancel);
                    if (closed || request != revision) return;
                    if (attachment.Signature() != signature)
                        throw new IOException(T("Файл изменился во время сжатия.", "The file changed during compression."));
                    if (video)
                    {
                        var file = new PostMediaTempFile(".mp4");
                        try { await File.WriteAllBytesAsync(file.Path, media.Bytes, cancel); }
                        catch { file.Dispose(); throw; }
                        if (closed || request != revision) { file.Dispose(); return; }
                        var player = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
                            MaxHeight = 560, Stretch = Stretch.Uniform, ScrubbingEnabled = true };
                        releasePreview = () => { player.Close(); player.Source = null; file.Dispose(); };
                        player.MediaFailed += (_, _) => info.Text += "\n" + T("Windows не смог воспроизвести предпросмотр.", "Windows could not play the preview.");
                        player.MediaEnded += (_, _) => player.Stop();
                        player.Source = new Uri(file.Path);
                        player.MediaOpened += (_, _) => { player.Pause(); player.Position = TimeSpan.FromMilliseconds(1); };
                        player.Loaded += (_, _) => player.Pause();
                        var playback = new WrapPanel();
                        playback.Children.Add(ActionButton(T("Воспроизвести", "Play"), () => { player.Play(); return Task.CompletedTask; }));
                        playback.Children.Add(ActionButton(T("Пауза", "Pause"), () => { player.Pause(); return Task.CompletedTask; }));
                        playback.Children.Add(ActionButton(T("На весь экран", "Full screen"), () =>
                        {
                            player.Pause();
                            OpenMediaPreview(T("После сжатия", "Compressed"), null, file.Path);
                            return Task.CompletedTask;
                        }, "FullscreenCompressedPostMedia"));
                        preview.Children.Add(playback);
                        preview.Children.Add(player);
                        player.Play();
                    }
                    else
                    {
                        var frames = await Task.Run(() => RasterMedia.IsAnimated(media.Bytes)
                            ? RasterMedia.Decode(media.Bytes, 900)
                            : new RasterFrames([RasterMedia.FirstFrame(media.Bytes, 1200)], [], 0), cancel);
                        if (closed || request != revision) return;
                        var picture = new Image { MaxHeight = 600, Stretch = Stretch.Uniform, Source = frames.Frames[0] };
                        preview.Children.Add(picture);
                        preview.Children.Add(ActionButton(T("На весь экран", "Full screen"), () =>
                        {
                            OpenMediaPreview(T("После сжатия", "Compressed"),
                                cancel => Task.Run(() => FullResolutionImage(media.Bytes), cancel), null);
                            return Task.CompletedTask;
                        }, "FullscreenCompressedPostMedia"));
                        if (frames.Frames.Count > 1)
                        {
                            int index = 0, loops = 0;
                            var timer = new System.Windows.Threading.DispatcherTimer { Interval = frames.Delays[0] };
                            timer.Tick += (_, _) =>
                            {
                                if (++index == frames.Frames.Count)
                                {
                                    index = 0;
                                    if (frames.Loops > 0 && ++loops >= frames.Loops) { timer.Stop(); return; }
                                }
                                picture.Source = frames.Frames[index];
                                timer.Interval = frames.Delays[index];
                            };
                            releasePreview = timer.Stop;
                            timer.Start();
                        }
                    }
                    preview.Children.Insert(0, Text(T($"После сжатия · {media.Bytes.Length / 1_000_000d:0.##} МБ",
                        $"Compressed · {media.Bytes.Length / 1_000_000d:0.##} MB"), 14));
                    resultColumn.Width = new GridLength(1, GridUnitType.Star);
                    preview.Visibility = Visibility.Visible;
                    previewBytes = media.Bytes.LongLength;
                    info.Text = attachment.CanEncodeJpeg
                        ? T("JPEG без прозрачности. Примените результат к черновику.", "JPEG has no transparency. Apply the result to the draft.")
                        : T("Примените результат к черновику.", "Apply the result to the draft.");
                    previewedTarget = size;
                    previewedSignature = signature;
                    apply.IsEnabled = true;
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                catch when (closed || request != revision) { }
                catch (Exception ex) { ClearPreview(); info.Text = ex.Message; }
            }, "PreviewPostCompression"));
            actions.Children.Add(apply);
            actions.Children.Add(ActionButton(T("Выключить сжатие", "Turn off compression"), async () =>
            {
                revision++;
                await Update(null);
                ClearPreview();
            }));
            ClearPreview();
            page.Unloaded += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                if (closed || page.IsLoaded) return;
                closed = true;
                previewLifetime.Cancel();
                previewLifetime.Dispose();
                ClearPreview();
            }));
            return page;
        }

        bool isVideo = draft.Kind == PostKind.Video;
        bool hasMedia = draft.Kind is PostKind.Images or PostKind.Video;
        string[] imageExtensions = [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp"];
        int maximumFiles = isVideo ? 1 : 10;
        var previewDecoders = new SemaphoreSlim(2);
        var dropSection = new StackPanel();
        form.Children.Insert(form.Children.IndexOf(assets), dropSection);
        var dropArea = new Border { Background = Brush("#242B33"), BorderBrush = Brush("#425260"), BorderThickness = new(1),
            CornerRadius = new(8), Padding = new(12), Margin = new(0, 6, 0, 10), AllowDrop = true };
        System.Windows.Automation.AutomationProperties.SetAutomationId(dropArea, "PostMediaDrop");
        var dropContent = new StackPanel();
        dropArea.Child = dropContent;
        dropSection.Children.Add(dropArea);
        dropArea.Visibility = hasMedia ? Visibility.Visible : Visibility.Collapsed;
        var dropLabel = Text(isVideo
            ? T("Перетащите сюда MP4", "Drop an MP4 here")
            : T("Перетащите сюда изображения или GIF", "Drop images or GIFs here"), 15);
        dropContent.Children.Add(dropLabel);

        async Task AddFiles(IEnumerable<string> incoming)
        {
            var existing = draft.Attachments.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = incoming.Select(Path.GetFullPath).Where(existing.Add).ToList();
            if (files.Count == 0) return;
            if (files.Any(path => !File.Exists(path) || new FileInfo(path).Length is <= 0 or > 100_000_000))
                throw new ArgumentException(T("Выберите файлы до 100 МБ.", "Choose files up to 100 MB."));
            if (files.Any(path => isVideo ? !Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
                : !imageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException(isVideo ? T("Для видео выберите MP4.", "Choose an MP4 video.")
                    : T("Поддерживаются JPG, PNG, GIF, BMP и WebP.", "JPG, PNG, GIF, BMP, and WebP are supported."));
            if (files.Count + draft.Attachments.Count > maximumFiles)
                throw new ArgumentException(isVideo ? T("В пост можно добавить одно видео. Сначала уберите старое.",
                    "A post can contain one video. Remove the previous video first.") :
                    T("Можно добавить не больше 10 файлов.", "Up to 10 files are allowed."));
            draft.Attachments.AddRange(files.Select(path => new PostAttachment { Path = path }));
            SavePostDraft(draft);
            status.Text = "";
            RefreshUsage();
            await RenderAssets();
        }

        dropContent.Children.Add(ActionButton(T("Выбрать файлы", "Choose files"), async () =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Multiselect = !isVideo,
                Filter = isVideo ? "MP4|*.mp4" : "Images|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.webp" };
            if (picker.ShowDialog(this) == true) await AddFiles(picker.FileNames);
        }, "AddPostMedia"));
        dropArea.DragOver += (_, e) =>
        {
            bool acceptsFiles = !sending && e.Data.GetDataPresent(DataFormats.FileDrop) &&
                (e.AllowedEffects & DragDropEffects.Copy) != 0;
            e.Effects = acceptsFiles ? DragDropEffects.Copy : DragDropEffects.None;
            dropArea.BorderBrush = Brush(acceptsFiles ? "#66B4DA" : "#425260");
            e.Handled = true;
        };
        dropArea.DragLeave += (_, _) => dropArea.BorderBrush = Brush("#425260");
        dropArea.Drop += async (_, e) =>
        {
            e.Handled = true;
            dropArea.BorderBrush = Brush("#425260");
            if (sending || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            try { await AddFiles(files); }
            catch (Exception ex) { status.Text = ex.Message; }
        };

        FrameworkElement OriginalView(PostAttachment attachment, bool video)
        {
            var surface = new StackPanel();
            if (video)
            {
                var player = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
                    ScrubbingEnabled = true, Stretch = Stretch.Uniform, MaxHeight = 330 };
                var poster = new Image { MaxHeight = 330, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
                var note = Text("", 13, "#DFCEA6");
                PostMediaTempFile? playbackFile = null;
                CancellationTokenSource? previewWork = null;
                bool nativeFailed = false;
                bool wantsPlayback = false;
                surface.Children.Add(poster);
                surface.Children.Add(player);
                surface.Children.Add(note);

                player.MediaOpened += (_, _) =>
                {
                    poster.Visibility = Visibility.Collapsed;
                    player.Visibility = Visibility.Visible;
                    if (wantsPlayback) player.Play();
                    else { player.Pause(); player.Position = TimeSpan.FromMilliseconds(1); }
                };
                player.MediaFailed += async (_, _) =>
                {
                    if (previewWork is null || previewWork.IsCancellationRequested) return;
                    if (playbackFile is not null)
                    {
                        note.Text = T("Проигрыватель Windows не смог открыть предпросмотр.",
                            "Windows could not play the preview.");
                        return;
                    }
                    if (nativeFailed) return;
                    nativeFailed = true;
                    note.Text = T("Подготавливаем кадр…", "Preparing a preview frame…");
                    player.Visibility = Visibility.Collapsed;
                    var owner = previewWork;
                    try
                    {
                        using var picture = new PostMediaTempFile(".jpg");
                        await PostMediaCompression.CreatePlaybackPreview(attachment.Path, picture.Path, true, owner.Token);
                        if (owner.IsCancellationRequested || !ReferenceEquals(previewWork, owner) || playbackFile is not null) return;
                        poster.Source = RasterMedia.FirstFrame(await File.ReadAllBytesAsync(picture.Path, owner.Token), 480);
                        poster.Visibility = Visibility.Visible;
                        note.Text = T("Нажми «Смотреть», чтобы подготовить совместимый предпросмотр.",
                            "Click Play to prepare a compatible preview.");
                    }
                    catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
                    catch { if (!owner.IsCancellationRequested) note.Text = T("Кадр не удалось открыть.", "Could not open a preview frame."); }
                };
                player.Loaded += (_, _) =>
                {
                    previewWork ??= CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                    player.Source = new Uri(attachment.Path);
                    player.Pause();
                };
                surface.Unloaded += (_, _) =>
                {
                    previewWork?.Cancel();
                    previewWork?.Dispose();
                    previewWork = null;
                    player.Close();
                    player.Source = null;
                    playbackFile?.Dispose();
                    playbackFile = null;
                    nativeFailed = wantsPlayback = false;
                    note.Text = "";
                };
                var controls = new WrapPanel();
                controls.Children.Add(ActionButton(T("Смотреть", "Play"), async () =>
                {
                    wantsPlayback = true;
                    if (!nativeFailed || playbackFile is not null) { player.Play(); return; }
                    var owner = previewWork;
                    if (owner is null) return;
                    note.Text = T("Подготавливаем видео для предпросмотра…", "Preparing video preview…");
                    var candidate = new PostMediaTempFile(".mp4");
                    try
                    {
                        await PostMediaCompression.CreatePlaybackPreview(attachment.Path, candidate.Path, false, owner.Token);
                        if (owner.IsCancellationRequested || !ReferenceEquals(previewWork, owner)) return;
                        playbackFile = candidate;
                        player.Source = new Uri(candidate.Path);
                        player.Play();
                        note.Text = T("Совместимый предпросмотр", "Compatible preview");
                    }
                    catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
                    catch (Exception ex) { note.Text = T("Не удалось подготовить предпросмотр. ", "Could not prepare the preview. ") + ex.Message; }
                    finally { if (!ReferenceEquals(playbackFile, candidate)) candidate.Dispose(); }
                }));
                controls.Children.Add(ActionButton(T("Пауза", "Pause"), () =>
                {
                    wantsPlayback = false;
                    player.Pause();
                    return Task.CompletedTask;
                }));
                controls.Children.Add(ActionButton(T("На весь экран", "Full screen"), () =>
                {
                    player.Pause();
                    OpenMediaPreview(T("Исходное видео", "Original video"), null, attachment.Path);
                    return Task.CompletedTask;
                }, "FullscreenOriginalPostMedia"));
                surface.Children.Add(controls);
            }
            else
            {
                var image = new Image { MaxHeight = 330, Stretch = Stretch.Uniform };
                surface.Children.Add(image);
                surface.Children.Add(ActionButton(T("На весь экран", "Full screen"), () =>
                {
                    OpenMediaPreview(T("Исходное изображение", "Original image"), cancel => Task.Run(() =>
                    {
                        if (new FileInfo(attachment.Path).Length > 100_000_000)
                            throw new IOException("File exceeds 100 MB.");
                        if (attachment.Crop is null) return FullResolutionImage(File.ReadAllBytes(attachment.Path));
                        return new RasterFrames([attachment.Preview(0)], [], 0);
                    }, cancel), null);
                    return Task.CompletedTask;
                }, "FullscreenOriginalPostMedia"));
                _ = LoadImage();
                async Task LoadImage()
                {
                    try
                    {
                        await previewDecoders.WaitAsync(lifetime.Token);
                        try { image.Source = await Task.Run(() => attachment.Preview(), lifetime.Token); }
                        finally { previewDecoders.Release(); }
                    }
                    catch (OperationCanceledException) { }
                    catch { surface.Children.Add(Text(T("Изображение недоступно.", "Image unavailable."), 13)); }
                }
            }
            return surface;
        }


        string CardSignature(PostAttachment item) => File.Exists(item.Path)
            ? $"{FileBytes(item.Path)}:{File.GetLastWriteTimeUtc(item.Path).Ticks}:{string.Join(',', item.Crop ?? [])}" : "";
        FrameworkElement AttachmentCard(PostAttachment item)
        {
            string signature = CardSignature(item);
            if (cards.TryGetValue(item, out var known) && known.Signature == signature) return known.Card;
            var card = new StackPanel();
            var filename = Text(Path.GetFileName(item.Path), 15, "#DFCEA6");
            filename.Margin = new(8);
            filename.TextWrapping = TextWrapping.Wrap;
            card.Children.Add(filename);
            if (signature.Length > 0)
                card.Children.Add(Compression(item, OriginalView(item, isVideo)));
            else
                card.Children.Add(Text(T("Файл недоступен. Добавьте его заново.", "The file is unavailable. Add it again."), 13));

            var actions = new WrapPanel();
            if (!isVideo && signature.Length > 0 && !Path.GetExtension(item.Path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
                actions.Children.Add(ActionButton(T("Обрезать", "Crop"), () => { Crop(item); return Task.CompletedTask; }, "CropPostImage"));
            actions.Children.Add(ActionButton(T("Удалить", "Remove"), async () =>
            {
                draft.Attachments.Remove(item);
                actualSizes.Remove(item);
                cards.Remove(item);
                SavePostDraft(draft);
                await RenderAssets();
            }));
            if (!isVideo)
            {
                foreach (int offset in new[] { -1, 1 })
                {
                    var move = ActionButton(offset < 0 ? "←" : "→", async () =>
                    {
                        int index = draft.Attachments.IndexOf(item);
                        int other = index + offset;
                        if (other < 0 || other >= draft.Attachments.Count) return;
                        (draft.Attachments[index], draft.Attachments[other]) = (draft.Attachments[other], draft.Attachments[index]);
                        SavePostDraft(draft);
                        await RenderAssets();
                    });
                    System.Windows.Automation.AutomationProperties.SetName(move, offset < 0
                        ? T("Переместить раньше", "Move earlier") : T("Переместить позже", "Move later"));
                    actions.Children.Add(move);
                }
            }
            card.Children.Add(actions);
            return ProfileBlock(card);
        }

        Task RenderAssets()
        {
            if (!hasMedia) return Task.CompletedTask;
            RefreshUsage();
            var desired = new List<FrameworkElement>();
            foreach (var item in draft.Attachments)
            {
                var card = AttachmentCard(item);
                cards[item] = (CardSignature(item), card);
                desired.Add(card);
            }
            if (isVideo)
            {
                var coverPanel = new StackPanel();
                coverPanel.Children.Add(ActionButton(draft.VideoCover.Length == 0
                    ? T("Выбрать обложку видео", "Choose a video cover")
                    : T("Заменить обложку: ", "Replace cover: ") + Path.GetFileName(draft.VideoCover), async () =>
                {
                    var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png" };
                    if (picker.ShowDialog(this) != true) return;
                    if (new FileInfo(picker.FileName).Length is <= 0 or > 100_000_000)
                        throw new ArgumentException(T("Выберите файл до 100 МБ.", "Choose a file up to 100 MB."));
                    draft.VideoCover = picker.FileName;
                    draft.VideoCoverTargetKiB = null;
                    actualCoverSize = null;
                    SavePostDraft(draft);
                    await RenderAssets();
                }));
                if (File.Exists(draft.VideoCover))
                {
                    var cover = new PostAttachment { Path = draft.VideoCover, TargetImageKiB = draft.VideoCoverTargetKiB };
                    coverPanel.Children.Add(Compression(cover, OriginalView(cover, false), value => draft.VideoCoverTargetKiB = value));
                    coverPanel.Children.Add(ActionButton(T("Убрать обложку", "Remove cover"), async () =>
                    {
                        draft.VideoCover = "";
                        draft.VideoCoverTargetKiB = null;
                        actualCoverSize = null;
                        SavePostDraft(draft);
                        await RenderAssets();
                    }));
                }
                desired.Add(ProfileBlock(coverPanel));
            }
            for (int i = assets.Children.Count - 1; i >= 0; i--)
                if (!desired.Contains(assets.Children[i])) assets.Children.RemoveAt(i);
            for (int i = 0; i < desired.Count; i++)
            {
                int current = assets.Children.IndexOf(desired[i]);
                if (current == i) continue;
                if (current >= 0) assets.Children.RemoveAt(current);
                assets.Children.Insert(i, desired[i]);
            }
            return Task.CompletedTask;
        }
        _=RenderAssets();
        if(draft.Kind!=PostKind.Poll)Field(T("Заголовок поста (необязательно)","Post title (optional)"),draft.Title,240,v=>draft.Title=v);
        if(draft.Kind==PostKind.Story)Field(T("Текст истории","Story text"),draft.Story,50000,v=>draft.Story=v,true);
        if(draft.Kind==PostKind.Poll)
        {
            Field(T("Вопрос","Question"),draft.Question,1000,v=>draft.Question=v,true);var optionsPanel=new StackPanel();form.Children.Add(optionsPanel);
            if(draft.Options.Count==0)draft.Options.AddRange(["",""]);
            void Options(){optionsPanel.Children.Clear();foreach(int i in Enumerable.Range(0,draft.Options.Count)){var row=new DockPanel();var remove=ActionButton("×",()=>{draft.Options.RemoveAt(i);Options();return Task.CompletedTask;});DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);var text=new TextBox { Text=draft.Options[i],MaxLength=240,Padding=new(10),MinHeight=44 };Proofread(text);text.TextChanged+=(_,_)=>draft.Options[i]=text.Text;row.Children.Add(text);optionsPanel.Children.Add(row);}if(draft.Options.Count<10)optionsPanel.Children.Add(ActionButton(T("＋ Вариант ответа","＋ Answer option"),()=>{draft.Options.Add("");Options();return Task.CompletedTask;}));}
            Options();Switch(T("Разрешить несколько ответов","Allow multiple answers"),draft.MultipleVotes,v=>draft.MultipleVotes=v);
        }
        Field(T("Описание поста (необязательно)","Post description (optional)"),draft.Description,50000,v=>draft.Description=v,true);
        Heading(T("Подробности поста","Post details"));var ratings=new UniformGrid { Columns=3,Margin=new(0,4,0,8) };var ratingButtons=new List<Button>();
        void RatingStyles(){for(int i=0;i<ratingButtons.Count;i++){ratingButtons[i].Background=i==draft.Rating?Brush("#004B6F"):Brushes.Transparent;ratingButtons[i].Foreground=Brush("#DFCEA6");}}
        foreach(var pair in new[]{(0,T("Безопасное","Safe")),(1,T("Сомнительное","Suggestive")),(2,T("Откровенное","Explicit"))}){var b=ActionButton(pair.Item2,()=>{draft.Rating=pair.Item1;RatingStyles();return Task.CompletedTask;});b.Content=new TextBlock { Text=pair.Item2,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center };ratingButtons.Add(b);ratings.Children.Add(b);}form.Children.Add(ratings);RatingStyles();
        void SelectDefinitions(string title,Func<IEnumerable<(long Id,string Name)>> available,List<long> selected,int max,bool warning=false,string? id=null)
        {
            var label=Text(title,16);label.FontWeight=FontWeights.Bold;label.Margin=new(0,12,0,4);form.Children.Add(label);Button? open=null;
            string Summary(){var names=available().Where(x=>selected.Contains(x.Id)).Select(x=>x.Name);return selected.Count>0?string.Join(", ",names):T("Не выбрано  ✎","Not selected  ✎");}
            open=ActionButton("",()=>{var panel=new DockPanel { Margin=new(18) };var choices=selected.ToHashSet();var footer=new WrapPanel();var error=Text("",14,"#CEB641");DockPanel.SetDock(error,Dock.Top);panel.Children.Add(error);DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);var entries=new StackPanel();
                foreach(var entry in available()){var check=new CheckBox { Content=new TextBlock { Text=entry.Name,TextWrapping=TextWrapping.Wrap },IsChecked=choices.Contains(entry.Id),Foreground=Brush("#E3DCCC"),FontSize=16,Padding=new(8),Margin=new(0,5,0,5) };check.Click+=(_,_)=>{if(check.IsChecked==true){if(choices.Count>=max){check.IsChecked=false;error.Text=T($"Можно выбрать не больше {max}.",$"Select up to {max}.");}else choices.Add(entry.Id);}else choices.Remove(entry.Id);};entries.Children.Add(check);}
                footer.Children.Add(ActionButton(T("Применить","Apply"),()=>{selected.Clear();selected.AddRange(choices.Order());((TextBlock)open!.Content).Text=Summary();leaveSubpage?.Invoke();return Task.CompletedTask;}));panel.Children.Add(new ScrollViewer { Content=entries,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });ShowSubpage(title,panel);return Task.CompletedTask;});
            if(id is not null)System.Windows.Automation.AutomationProperties.SetAutomationId(open,id);open.Content=new TextBlock { Text=Summary(),TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center };open.Background=Brush(warning?"#665000":"#004B6F");open.Foreground=Brush("#DFCEA6");open.HorizontalContentAlignment=HorizontalAlignment.Stretch;form.Children.Add(open);
        }
        SelectDefinitions(T("Категории","Categories"),()=>Api.UploadCategories,draft.Categories,3,false,"PostCategories");
        SelectDefinitions(T("Содержимое / тема","Content / theme"),()=>Api.StandardContent.Select(f=>(f.Id,Locale.Get("post_theme_"+f.Id,f.Name))),draft.Content,int.MaxValue,false,"PostContent");
        SelectDefinitions(T("Деликатное содержимое / предупреждения","Sensitive content / warnings"),()=>Api.SensitiveContent.Select(f=>(f.Id,Locale.Get("post_theme_"+f.Id,f.Name))),draft.Warnings,int.MaxValue,true,"PostWarnings");
        Heading(T("Подробности","Credits"));Field(T("Автор оригинала / художник","Original creator / artist"),draft.Artist,240,v=>draft.Artist=v,proofread:false);Field(T("Ссылка на источник (https://…)","Source link (https://…)"),draft.Source,2048,v=>draft.Source=v,proofread:false);
        Heading(T("Теги", "Tags"));
        form.Children.Add(Text(T("Вставьте список тегов через пробел или точку.",
            "Paste a list of tags separated by spaces or periods."), 13, "#DFCEA6"));
        var tagEntry = new TextBox { MaxLength = 50, Padding = new(12), MinHeight = 48 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(tagEntry, "PostTagInput");
        form.Children.Add(tagEntry);
        var tags = new WrapPanel();
        form.Children.Add(tags);
        var tagCount = Text("", 12, "#DFCEA6");
        form.Children.Add(tagCount);

        void Tags()
        {
            tags.Children.Clear();
            foreach (string tag in draft.Tags)
            {
                var chip = ActionButton("#" + tag + "  ×", () =>
                {
                    draft.Tags.Remove(tag);
                    Tags();
                    return Task.CompletedTask;
                });
                chip.Margin = new(0, 4, 8, 4);
                tags.Children.Add(chip);
            }
            tagCount.Text = $"{draft.Tags.Count}/100";
        }

        void AddTags(IEnumerable<string> input)
        {
            var known = draft.Tags.ToHashSet(StringComparer.Ordinal);
            var newTags = input.Select(PostDraft.Tag).Where(tag => tag.Length > 0 && known.Add(tag)).ToList();
            if (newTags.Any(tag => tag.Length > 50))
                throw new ArgumentException(T("Тег должен быть не длиннее 50 символов.", "A tag can be up to 50 characters."));
            if (draft.Tags.Count + newTags.Count > 100)
                throw new ArgumentException(T("Допустимо до 100 тегов.", "Up to 100 tags are allowed."));
            draft.Tags.AddRange(newTags);
            if (newTags.Count > 0) Tags();
        }

        Task AddTag()
        {
            AddTags([tagEntry.Text]);
            tagEntry.Clear();
            return Task.CompletedTask;
        }

        DataObject.AddPastingHandler(tagEntry, (_, e) =>
        {
            if (e.DataObject.GetData(DataFormats.UnicodeText) is not string pasted) return;
            e.CancelCommand();
            try
            {
                AddTags(System.Text.RegularExpressions.Regex.Split(pasted, @"[.\s]+"));
                status.Text = "";
            }
            catch (ArgumentException ex) { status.Text = ex.Message; }
        });
        form.Children.Add(ActionButton(T("Добавить тег","Add tag"),AddTag,"AddPostTag"));tagEntry.KeyDown+=async(_,e)=>{if(e.Key!=Key.Enter)return;e.Handled=true;try{await AddTag();}catch(Exception ex){status.Text=ex.Message;}};Tags();
        Heading(T("Опции","Options"));var comicToggle=Switch(T("Этот пост является частью комикса","This post is part of a comic"),draft.Comic,v=>draft.Comic=v);
        Button? comicButton=null;comicButton=ActionButton(draft.ComicTitle.Length>0?draft.ComicTitle:T("Выбрать комикс","Choose comic"),async()=>
        {
            var result=await Api.Cloud("getComics");var panel=new StackPanel { Margin=new(18) };
            void Select(string id,string title){draft.Comic=true;comicToggle.IsChecked=true;draft.ComicId=id;draft.ComicTitle=title;comicButton!.Content=title;leaveSubpage?.Invoke();}
            var entries=new StackPanel();panel.Children.Add(entries);long before=0;var comicIds=new HashSet<string>();
            int Append(JsonNode? items){int count=0;foreach(var item in items.Items()){string id=item.S("objectId"),title=item.S("f");if(!comicIds.Add(id))continue;count++;entries.Children.Add(ActionButton(title,()=>{Select(id,title);return Task.CompletedTask;}));if(DateTimeOffset.TryParse(item.S("updatedAt"),out var date))before=date.ToUnixTimeMilliseconds();}return count;}
            Append(result);Button? more=null;more=ActionButton(T("Загрузить ещё","Load more"),async()=>{long previous=before;int added=Append(await Api.Cloud("getComics",new(){["d"]=before}));more!.Visibility=added>0&&before<previous?Visibility.Visible:Visibility.Collapsed;});more.Visibility=before>0?Visibility.Visible:Visibility.Collapsed;panel.Children.Add(more);
            var comicTitle=new TextBox { MaxLength=240,Padding=new(12),Margin=new(0,18,0,8) };Proofread(comicTitle);panel.Children.Add(Text(T("Название нового комикса","New comic title"),16));panel.Children.Add(comicTitle);panel.Children.Add(ActionButton(T("Создать комикс и выбрать","Create comic and select"),async()=>{if(string.IsNullOrWhiteSpace(comicTitle.Text))throw new ArgumentException(T("Введите название комикса.","Enter a comic title."));var created=await Api.Cloud("createComic",new(){["f"]=comicTitle.Text.Trim()});string id=created is JsonValue?created.ToString():created.S("objectId");if(id.Length==0)throw new ApiException(T("Сервер не вернул комикс.","The server did not return a comic."),0);Select(id,comicTitle.Text.Trim());}));ShowSubpage(T("Комикс","Comic"),new ScrollViewer { Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        },"PostComic");form.Children.Add(comicButton);
        Switch(T("Скрыть пост из «Новое»","Hide post from New"),draft.HideFromNew,v=>draft.HideFromNew=v);Switch(T("Отключить комментарии","Disable comments"),draft.DisableComments,v=>draft.DisableComments=v);Switch(T("Запретить скачивания","Prevent downloads"),draft.PreventDownloads,v=>draft.PreventDownloads=v);

        form.Children.Add(ActionButton(T("Сохранить черновик","Save draft"),()=>{SavePostDraft(draft);status.Text=T("Черновик сохранён на этом ПК.","Draft saved on this PC.");return Task.CompletedTask;},"SavePostDraft"));
        form.Children.Add(ActionButton(T("Удалить черновик и закрыть","Delete draft and close"),()=>{Prompt(T("Удалить этот локальный черновик?","Delete this local draft?"),T("Удалить черновик","Delete draft"),()=>{ForgetPostDraft(draft);discarded=true;dialog.DialogResult=false;return Task.CompletedTask;});return Task.CompletedTask;}));
        void Prompt(string title,string positive,Func<Task> action)
        {
            prompt.Children.Clear();prompt.Visibility=Visibility.Visible;prompt.Children.Add(Text(title,16));var buttons=new WrapPanel();prompt.Children.Add(buttons);buttons.Children.Add(ActionButton(positive,async()=>{prompt.Visibility=Visibility.Collapsed;await action();},"ConfirmPostAction"));buttons.Children.Add(ActionButton(T("Отмена","Cancel"),()=>{prompt.Visibility=Visibility.Collapsed;return Task.CompletedTask;}));
        }
        async Task Publish()
        {
            sending=true;form.IsEnabled=false;prompt.Visibility=Visibility.Collapsed;transfer=new CancellationTokenSource();
            uploadBar.Visibility = Visibility.Visible;
            uploadBar.IsIndeterminate = true;
            status.Text = T("Проверка квоты…", "Checking quota…");
            try
            {
                SavePostDraft(draft);
                await Api.PublishPost(draft, SavePostDraft, message =>
                {
                    status.Text = message;
                    uploadBar.IsIndeterminate = true;
                    if (message == "Публикация…")
                    {
                        submitting = true;
                        status.Text = T("Файлы приняты. Ждём подтверждения публикации…",
                            "Files accepted. Waiting for publication confirmation…");
                    }
                }, transfer.Token, (label, sent, total) => Dispatcher.Invoke(() =>
                {
                    if (transfer?.IsCancellationRequested != false) return;
                    uploadBar.IsIndeterminate = total <= 0;
                    uploadBar.Value = total > 0 ? 100d * sent / total : 0;
                    status.Text = total > 0 && sent == total
                        ? T($"{label}: 100% · ждём ответа сервера…", $"{label}: 100% · waiting for server…")
                        : T($"{label}: {uploadBar.Value:0}% · {sent / 1_000_000d:0.##} из {total / 1_000_000d:0.##} МБ",
                            $"{label}: {uploadBar.Value:0}% · {sent / 1_000_000d:0.##} of {total / 1_000_000d:0.##} MB");
                }));
                published = true;
                dialog.DialogResult = true;
            }
            catch (OperationCanceledException) when (transfer.IsCancellationRequested)
            { status.Text = T("Загрузка отменена. Черновик сохранён.", "Upload cancelled. Draft kept."); }
            catch (OperationCanceledException)
            { status.Text = T("Сервер не ответил вовремя. Черновик сохранён.", "The server timed out. Draft kept."); }
            catch(Exception ex){status.Text=ex.Message;}
            finally{uploadBar.Visibility=Visibility.Collapsed;transfer.Dispose();transfer=null;sending=false;submitting=false;form.IsEnabled=true;upload.IsEnabled=!draft.MayHavePublished&&!draft.ConfirmedPublished;}
        }
        void Close()
        {
            if(leaveSubpage is not null){leaveSubpage();return;}
            if(sending){transfer?.Cancel();status.Text=submitting?T("Отмена запроса. Проверьте профиль: публикация могла завершиться.","Cancelling. Check your profile: publication may have completed."):T("Отмена загрузки…","Cancelling upload…");return;}
            try{if(!published&&!discarded)SavePostDraft(draft);dialog.DialogResult=published;}catch(Exception ex){status.Text=ex.Message;Prompt(T("Не удалось сохранить черновик. Закрыть без сохранения?","Could not save the draft. Close without saving?"),T("Закрыть","Close"),()=>{dialog.DialogResult=false;return Task.CompletedTask;});}
        }
        var back=new Button { Style=(Style)FindResource("IconButton"),Content=Glyph("back"),ToolTip=T("Назад · черновик сохранится","Back · keep draft") };System.Windows.Automation.AutomationProperties.SetAutomationId(back,"PostComposerBack");back.Click+=(_,_)=>Close();DockPanel.SetDock(back,Dock.Left);toolbar.Children.Add(back);
        upload=ActionButton(T("Опубликовать","Publish"),()=>{draft.Validate(Api.User.S("objectId"));Prompt(T($"Опубликовать пост? Рейтинг: {new[]{"Безопасное","Сомнительное","Откровенное"}[draft.Rating]}, файлов: {draft.Attachments.Count}.",$"Publish post? Rating: {draft.Rating}, files: {draft.Attachments.Count}."),T("Опубликовать","Publish"),Publish);return Task.CompletedTask;},"PublishPost");DockPanel.SetDock(upload,Dock.Right);toolbar.Children.Add(upload);var heading=Text(T("Создать пост","Create post"),22);heading.VerticalAlignment=VerticalAlignment.Center;toolbar.Children.Add(heading);
        dialog.RequestDismiss=Close;dialog.KeyHandler=e=>{if(e.Key==Key.Escape||e.Key==Key.Left&&Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)){Close();return true;}return false;};
        if(draft.MayHavePublished||draft.ConfirmedPublished){status.Text=T("Этот черновик уже отправлялся. Проверьте профиль. Повторная публикация заблокирована, чтобы не создать дубликат.","This draft was submitted. Check your profile. Resubmission is blocked to prevent duplicates.");upload.IsEnabled=false;}
        var autosave=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle) { Interval=TimeSpan.FromSeconds(3) };autosave.Tick+=(_,_)=>{if(!sending&&!published&&!discarded&&!IsWheelActive)try{SavePostDraft(draft);}catch(Exception ex){status.Text=T("Не удалось сохранить черновик: ","Could not save draft: ")+ex.Message;}};autosave.Start();
        System.ComponentModel.CancelEventHandler saveOnClose=(_,e)=>{try{if(!published&&!discarded)SavePostDraft(draft);}catch{}if(!e.Cancel)autosave.Stop();};Closing+=saveOnClose;dialog.Closed+=(_,_)=>{autosave.Stop();Closing-=saveOnClose;};
        return dialog;
    }
}
