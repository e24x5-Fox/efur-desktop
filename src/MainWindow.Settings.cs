using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Efur.Desktop;

public partial class MainWindow
{
    private static string T(string ru, string en) => Locale.Language == "ru" ? ru : en;
    private static string S(string key, string fallback = "") => Locale.Get(key, fallback);
    private void SavePreferences() { preferences.Save(); filtersDirty = true; mainFeedPages.Clear(); }
    private void BuildRatings()
    {
        RatingPanel.Children.Clear();
        foreach (var item in new[] { (4, "upload_settings_rating_safe", "Безопасное"), (8, "upload_settings_rating_suggestive", "Сомнительное"), (16, "upload_settings_rating_explicit", "Откровенное") })
        {
            bool selected = item.Item1 == 4 && CurrentAccount.Rating == 0 || (CurrentAccount.Rating & item.Item1) != 0;
            var b = Button((selected ? "✓ " : "") + S(item.Item2, item.Item3), async () =>
            {
                if (item.Item1 != 4) Api.RequireLogin();
                int previous = CurrentAccount.Rating == 0 ? 4 : CurrentAccount.Rating;
                int next = previous ^ item.Item1;
                if (next == 0) { Notify(T("Выберите хотя бы один рейтинг.", "Select at least one rating.")); return; }
                CurrentAccount.Rating = next; Api.RatingMask = next; SavePreferences(); BuildRatings();
                if (mode == "feed") await LoadFeed(true);
            });
            b.Padding = new(2, 8, 2, 8); b.FontSize = 11; b.MinHeight = 40;
            b.Foreground = Brush(selected ? "#DFCEA6" : "#B6A680"); b.Background = selected ? Brush("#22534600") : Brushes.Transparent;
            RatingPanel.Children.Add(b);
        }
    }
    private void UpdateDrawerSelection()
    {
        bool ownProfile=Api.SignedIn&&!string.IsNullOrWhiteSpace(profileId)&&profileId==Api.User.S("objectId");
        string active = mode switch { "profile" or "profile-people" or "profile-comments" => ownProfile?"Мой профиль":"", "discover" or "discovery-list"=>"Поиск", "settings" or "content-settings" or "windows-settings"=>"Настройки", "chats" or "chat"=>"Чаты", "notifications" or "notification-detail"=>"Уведомления", "premium"=>"Премиум", "about"=>"Информация и поддержка", "feed" => feed switch { "getUserGallery2" or "getUserGalleryFav" => ownProfile?"Мой профиль":"", "searchPosts" or "postSearch2"=>"Поиск", "getNewPosts3" => "Новое", "getFollowingPosts2" => "Отслеживаемое", "getTrendingPosts" => "Тренды", "getNewsPosts2" => "Новости", _ => "" }, _ => "" };
        foreach (var button in DrawerItems.Children.OfType<Button>())
        {
            bool selected = button.Tag?.ToString() == active;
            button.Background = selected ? Brush("#004B6F") : Brushes.Transparent;
            button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
        }
    }
    private static readonly object SettingsHeadingTag = new();
    private void SettingsHeading(string text)
    {
        var label = Text(text, 14, "#8BCEFF"); label.FontWeight = FontWeights.Medium; label.Margin = new(72, 25, 14, 12); label.Tag = SettingsHeadingTag; FeedPanel.Children.Add(label);
    }
    private void SettingsDivider() => FeedPanel.Children.Add(new Border { Height = 1, Background = Brush("#334B4739"), Margin = new(0, 10, 0, 0) });
    private Grid SettingContent(string icon, string title, string? summary, UIElement? trailing = null)
    {
        var grid = new Grid { MinHeight = 72, Margin = new(16, 0, 16, 0) };
        grid.ColumnDefinitions.Add(new() { Width = new(40) }); grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        if (trailing is not null) grid.ColumnDefinitions.Add(new() { Width = new(60) });
        var glyph = Glyph(icon, 24, icon == "danger" ? "#D60000" : "#DFCEA6"); glyph.VerticalAlignment = VerticalAlignment.Center; glyph.HorizontalAlignment = HorizontalAlignment.Left; grid.Children.Add(glyph);
        var content = new StackPanel { Margin = new(16, 14, trailing is null ? 0 : 8, 14), VerticalAlignment = VerticalAlignment.Center };
        var heading = Text(title, 16); heading.FontWeight = FontWeights.Medium; content.Children.Add(heading);
        if (!string.IsNullOrWhiteSpace(summary)) { var sub = Text(summary, 14, "#DFCEA6"); sub.Margin = new(0, 3, 0, 0); content.Children.Add(sub); }
        Grid.SetColumn(content, 1); grid.Children.Add(content);
        if (trailing is not null) { Grid.SetColumn(trailing, 2); grid.Children.Add(trailing); }
        return grid;
    }
    private void SettingRow(string icon, string title, string? summary, Func<Task> action, bool enabled = true)
    {
        var b = Button("", action); b.Content = SettingContent(icon, title, summary); b.Padding = new(0); b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.IsEnabled = enabled; if (!enabled) { b.ToolTip = summary ?? T("Пока недоступно в Windows", "Not available on Windows yet"); ToolTipService.SetShowOnDisabled(b, true); }
        FeedPanel.Children.Add(b);
    }
    private void SettingSwitch(string icon, string title, string summary, bool initial, Func<bool,Task> action, bool enabled = true)
    {
        var toggle = new ToggleButton { Style = (Style)FindResource("MaterialSwitch"), IsChecked = initial, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        bool previous = initial;
        toggle.Click += async (_, _) =>
        {
            if (busy) { toggle.IsChecked = previous; return; }
            bool desired = toggle.IsChecked == true;
            await Run(async () =>
            {
                toggle.IsEnabled = false;
                try { await action(desired); previous = desired; }
                finally { toggle.IsChecked = previous; toggle.IsEnabled = enabled; }
            });
        };
        var grid = SettingContent(icon, title, summary, toggle); if (!enabled) grid.Opacity = .55; FeedPanel.Children.Add(grid);
    }
    private Task RenderSettings(bool push = true)
    {
        PushPage(S("settings", "Настройки"), push); mode = "settings"; UpdateDrawerSelection();
        SettingRow("settings",T("Приложение для Windows","Windows application"),T("Автозапуск, трей, скорость колеса и анимации","Startup, tray, wheel speed and animations"),()=>ShowWindowsSettings());
        SettingsHeading(S("settings_ui_title"));
        SettingRow("language", S("settings_language_edit_title"), Locale.Languages.GetValueOrDefault(preferences.Language, "Русский"), async () =>
        {
            string? selected = await Choice(S("settings_language_edit_title"), Locale.Languages.Select(x => (x.Key, x.Value)), preferences.Language);
            if (selected is null) return;
            preferences.Language = selected; postTranslations.Clear();RefreshTranslatedViews();mainFeedPages.Clear(); preferences.Save(); Locale.Language = selected; filtersDirty = true; BuildDrawer(); BuildRatings(); await RenderSettings(false);
        });
        SettingRow("moon", S("settings_ui_change_theme"), ThemeName(preferences.Theme), async () =>
        {
            string? selected = await Choice(S("settings_ui_change_theme"), new[] { ("light", S("settings_ui_theme_item_light")), ("dark", S("settings_ui_theme_item_dark")), ("system", S("settings_ui_theme_item_system")) }, preferences.Theme);
            if (selected is null) return;
            preferences.Theme = selected; preferences.Save(); Palette.Apply(selected); await RenderSettings(false);
        });
        SettingSwitch("delete", S("content_filter_mod_delete_mode_title"), T("Корзина прямо в карточках своих публикаций. Удаление с подтверждением.", "Trash button on your own posts. Deletion requires confirmation."), preferences.QuickDeleteMode, enabled=> { preferences.QuickDeleteMode=enabled;preferences.Save();RefreshQuickDeleteActions();return Task.CompletedTask; });
        SettingsHeading(S("content_filter_title"));
        SettingRow("block", S("content_filter_block_tags_title"), S("content_filter_block_tags_summary"), EditBlockedTags);
        SettingRow("block", S("content_filter_block_content_title"), S("content_filter_block_content_summary"), () => ShowContentSettings());
        SettingsHeading(S("consent_title"));
        SettingSwitch("bug", S("consent_crashlytics_title"), T("Windows-клиент не отправляет отчёты в Firebase Crashlytics.", "The Windows client does not send reports to Firebase Crashlytics."), false, _ => Task.CompletedTask, false);
        SettingRow("approval", S("consent_reopen_title"), T("В Windows-клиенте реклама не подключена.", "The Windows client does not include ads."), () => Task.CompletedTask, false);
        SettingsHeading(S("settings_danger_title"));
        string mobileOnly = T("Пока используйте оригинальное приложение eFur.", "Please use the original eFur app for now.");
        SettingRow("email", S("settings_danger_change_email_title"), mobileOnly, () => Task.CompletedTask, false);
        SettingRow("password", S("settings_danger_reset_password_title"), mobileOnly, () => Task.CompletedTask, false);
        SettingRow("danger", S("settings_danger_delete_account_title"), mobileOnly, () => Task.CompletedTask, false);
        SettingsHeading(T("Аккаунт", "Account"));
        SettingRow("person", Api.SignedIn ? T("Выйти из аккаунта", "Sign out") : S("login", "Войти"), Api.SignedIn ? "@" + Api.User.S("username") : T("Вы не вошли в аккаунт", "You are not signed in"), AccountAction);
        var info = Text(T("Язык, тема и теги сохраняются на этом ПК. Сохранённый вход остаётся без изменений.", "Language, theme and tags are stored on this PC. Your saved sign-in is kept."), 11, "#B6A680"); info.Margin = new(24, 20, 24, 24); FeedPanel.Children.Add(info);
        GroupSettingsSections();
        return Task.CompletedTask;
    }
    private string ThemeName(string theme) => S(theme switch { "light" => "settings_ui_theme_item_light", "system" => "settings_ui_theme_item_system", _ => "settings_ui_theme_item_dark" });
    private InlineDialog MaterialDialog(string title, out StackPanel panel)
    {
        var dialog=new InlineDialog { Owner=this, Width=420, MaxWidth=Math.Max(280,MobileRoot.ActualWidth-32) };
        panel = new StackPanel { Margin = new(24) }; var heading = Text(title, 24); heading.Margin = new(0, 0, 0, 20); panel.Children.Add(heading);
        dialog.Content = new Border { Background = Brush("#282D31"), CornerRadius = new(28), Child = new ScrollViewer { Style = (Style)FindResource("MobileScroll"), Content = panel } };
        return dialog;
    }
    private async Task<string?> Choice(string title, IEnumerable<(string Key,string Label)> choices, string current)
    {
        var dialog = MaterialDialog(title, out var panel); string? selected = null;
        foreach (var choice in choices)
        {
            var row = new DockPanel(); var radio = new RadioButton { IsChecked = current == choice.Key, IsHitTestVisible = false, Focusable = false, Foreground = Brush("#DFCEA6"), VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 26, 0) }; row.Children.Add(radio);
            var label = Text(choice.Label, 17); label.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(label);
            var b = new Button { Content = row, MinHeight = 48, Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            b.Click += (_, _) => { selected = choice.Key; dialog.DialogResult = true; }; panel.Children.Add(b);
        }
        var cancel = new Button { Content = S("cancel", "Отмена"), Foreground = Brush("#CEB641"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 20, 0, 0) }; cancel.Click += (_, _) => dialog.DialogResult = false; panel.Children.Add(cancel);
        await dialog.ShowDialog(); return selected;
    }
    private async Task EditBlockedTags()
    {
        var dialog = MaterialDialog(T("Мои заблокированные теги", "My blocked tags"), out var panel);
        var description = Text(T("Разделяйте теги, которые вы хотите блокировать, пробелом или новой строкой. Посты, содержащие любые из этих тегов, будут скрыты.", "Separate blocked tags with spaces or new lines. Posts containing any of these tags will be hidden.")); description.Margin = new(0, 0, 0, 12); panel.Children.Add(description);
        var input = new TextBox { Text = CurrentAccount.BlockedTags, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 100, MaxHeight = 220, MaxLength = 1000, ToolTip = T("Блокированные теги", "Blocked tags") }; panel.Children.Add(input);
        var count = Text($"{input.Text.Length}/1000", 11, "#B6A680"); count.HorizontalAlignment = HorizontalAlignment.Right; input.TextChanged += (_, _) => count.Text = $"{input.Text.Length}/1000"; panel.Children.Add(count);
        var error = Text("", 12, "#D60000"); panel.Children.Add(error);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 18, 0, 0) };
        var cancel = new Button { Content = S("cancel", "Отмена"), Foreground = Brush("#CEB641") }; cancel.Click += (_, _) => dialog.DialogResult = false; row.Children.Add(cancel);
        var save = new Button { Content = S("save", "Сохранить"), Foreground = Brush("#CEB641") };
        save.Click += (_, _) =>
        {
            string previous = CurrentAccount.BlockedTags;
            try { CurrentAccount.BlockedTags = string.Join(" ", AccountPreferences.NormalizeTags(input.Text)); SavePreferences(); dialog.DialogResult = true; }
            catch (Exception ex) { CurrentAccount.BlockedTags = previous; error.Text = ex.Message; }
        }; row.Children.Add(save); panel.Children.Add(row);
        if (await dialog.ShowDialog() == true) Notify(T("Теги сохранены на этом ПК.", "Blocked tags saved on this PC."));
        return;
    }
    private async Task ShowContentSettings(bool push = true, bool showSensitive = false)
    {
        await Api.LoadContentDefinitions();
        bool ready = !Api.SignedIn; string? error = null;
        if (Api.SignedIn)
        {
            try
            {
                var result = await Api.ContentPreferences();
                if (result is not JsonObject || result["cf"] is not JsonArray || result["cw"] is not JsonArray) throw new ApiException(T("Неожиданный ответ настроек содержания.", "Unexpected content preferences response."), 0);
                CurrentAccount.HiddenFlags = result["cf"].Items().Select(x => long.Parse(x.ToString())).ToHashSet();
                CurrentAccount.EnabledSensitiveFlags = result["cw"].Items().Select(x => long.Parse(x.ToString())).ToHashSet();
                CurrentAccount.HasContentPreferences = true; preferences.Save(); ready = true;
            }
            catch (Exception ex) when (ex is ApiException or System.Net.Http.HttpRequestException or OperationCanceledException) { error = ex is ApiException ? ex.Message : T("Не удалось загрузить настройки с сервера.", "Could not load preferences from the server."); }
        }
        PushPage(S("content_filter_block_content_title", "Настройки содержания"), push); mode = "content-settings";
        if (error is not null)
        {
            var message = Text(error, 13, "#D60000"); message.Margin = new(16); FeedPanel.Children.Add(message);
            FeedPanel.Children.Add(Button(T("Повторить загрузку", "Retry"), () => ShowContentSettings(false, showSensitive), "Outlined"));
        }
        if (!Api.SignedIn) { var local = Text(T("Гостевой режим: фильтры сохраняются только на этом ПК.", "Guest mode: filters are saved only on this PC."), 12, "#B6A680"); local.Margin = new(12); FeedPanel.Children.Add(local); }
        SettingsHeading(S("content_settings_normal"));
        var subtitle = Text(T("Видимо по умолчанию. Снимите флажок, чтобы скрыть.", "Visible by default. Turn off to hide."), 13); subtitle.Margin = new(12, 0, 12, 8); FeedPanel.Children.Add(subtitle);
        foreach (var definition in Api.StandardContent) ContentSwitch(definition, ready);
        SettingsHeading(S("content_settings_sensitive"));
        var sensitiveHelp = Text(T("Скрыто по умолчанию. Установите флажок, чтобы показать.", "Hidden by default. Turn on to show."), 13); sensitiveHelp.Margin = new(12, 0, 12, 10); FeedPanel.Children.Add(sensitiveHelp);
        if (!showSensitive) FeedPanel.Children.Add(Button(S("content_settings_sensitive_click_to_show"), () => ShowContentSettings(false, true), "Outlined"));
        else if (Api.SensitiveContent.Count == 0) { var missing = Text(T("Сервер не предоставил этот список. При необходимости войдите в аккаунт.", "This list was not provided by the server. Sign in if needed."), 13); missing.Margin = new(12); FeedPanel.Children.Add(missing); }
        else foreach (var definition in Api.SensitiveContent) ContentSwitch(definition, ready);
        GroupSettingsSections();
    }
    private void ContentSwitch(ContentDefinition definition, bool ready)
    {
        bool enabled = definition.Sensitive ? CurrentAccount.EnabledSensitiveFlags.Contains(definition.Id) : !CurrentAccount.HiddenFlags.Contains(definition.Id);
        string label = definition.Sensitive ? definition.Name : S("post_theme_" + definition.Id, definition.Name);
        SettingSwitch("help", label, "", enabled, async desired =>
        {
            if (Api.SignedIn) await Api.SetContentPreference(definition.Id, definition.Sensitive, desired);
            var set = definition.Sensitive ? CurrentAccount.EnabledSensitiveFlags : CurrentAccount.HiddenFlags;
            if (definition.Sensitive ? desired : !desired) set.Add(definition.Id); else set.Remove(definition.Id);
            SavePreferences(); Notify(Api.SignedIn ? T("Настройка сохранена на сервере.", "Preference saved on the server.") : T("Фильтр сохранён на этом ПК.", "Filter saved on this PC."));
        }, ready);
    }
    internal async Task SmokeSettings(string path)
    {
        await RenderSettings(); await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render); Snapshot(path + "-dark.png");
        preferences.Theme = "light"; Palette.Apply("light"); await RenderSettings(false); MobileRoot.UpdateLayout();
        if (((SolidColorBrush)MobileRoot.Background).Color != Colors.White) throw new Exception("Light theme did not update the window");
        Snapshot(path + "-light.png");
        preferences.Language = "en"; Locale.Language = "en"; await RenderSettings(false); await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render); Snapshot(path + "-english.png");
        if (PageTitle.Text != "Settings") throw new Exception("Settings language did not update");
        preferences.Language = "ru"; preferences.Theme = "dark"; Locale.Language = "ru"; Palette.Apply("dark"); await RenderSettings(false);
        await ShowContentSettings(); Snapshot(path + "-content.png"); Back(); Back();
    }
}
