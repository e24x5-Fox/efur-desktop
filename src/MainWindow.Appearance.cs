using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

public partial class MainWindow
{
    private const string DesktopCreatorId = "hexuuiZSGE";
    private string? loadedWallpaper;
    private BitmapSource? desktopWallpaper;
    private Border? wallpaperLayer;

    private bool LocalPremium => Api.SignedIn && Api.User.S("objectId") == DesktopCreatorId;

    private bool CanCustomizeDesktop => Api.SignedIn && (LocalPremium ||
        DateTimeOffset.TryParse(Api.User["p"]?.S("iso"), out var expires) && expires > DateTimeOffset.UtcNow);

    private string WallpaperPath(string account)
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(account)))[..24];
        return Path.Combine(SessionStore.DirectoryPath, $"wallpaper-{key}.jpg");
    }

    private void ApplyDesktopAppearance()
    {
        string style = CanCustomizeDesktop ? CurrentAccount.DesktopBackground : "default";
        Color start = Color.FromRgb(24, 29, 36), end = Color.FromRgb(37, 29, 46);
        if (Application.Current.Resources["Bg"] is SolidColorBrush background && background.Color.R > 155)
        {
            start = Color.FromRgb(244, 242, 247);
            end = Color.FromRgb(230, 231, 242);
        }
        if (style == "rose")
        {
            start = Color.FromRgb(30, 21, 32);
            end = Color.FromRgb(66, 34, 54);
        }
        if (style == "night")
        {
            start = Color.FromRgb(18, 28, 44);
            end = Color.FromRgb(25, 45, 57);
        }
        var gradient = new LinearGradientBrush(start, end, 122);
        gradient.Freeze();
        if (style == "image")
        {
            string path = WallpaperPath(Api.User.S("objectId"));
            if (loadedWallpaper != path)
            {
                desktopWallpaper = null;
                loadedWallpaper = path;
                try
                {
                    if (File.Exists(path)) desktopWallpaper = RasterMedia.FirstFrame(File.ReadAllBytes(path), 1600);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            }
        }
        if (style != "image") { loadedWallpaper = null; desktopWallpaper = null; }
        MobileRoot.Background = gradient;
        if (desktopWallpaper is not null)
        {
            if (wallpaperLayer is null)
            {
                wallpaperLayer = new Border { IsHitTestVisible = false };
                Panel.SetZIndex(wallpaperLayer, -1);
                Grid.SetRowSpan(wallpaperLayer, MobileRoot.RowDefinitions.Count);
                Grid.SetColumnSpan(wallpaperLayer, MobileRoot.ColumnDefinitions.Count);
                MobileRoot.Children.Insert(0, wallpaperLayer);
            }
            wallpaperLayer.Background = new ImageBrush(desktopWallpaper) { Stretch = Stretch.UniformToFill };
            wallpaperLayer.Opacity = Math.Clamp(CurrentAccount.WallpaperOpacity, 15, 65) / 100d;
            wallpaperLayer.Visibility = Visibility.Visible;
        }
        else if (wallpaperLayer is not null) wallpaperLayer.Visibility = Visibility.Collapsed;

        string accent = CanCustomizeDesktop ? CurrentAccount.DesktopAccent : "default";
        if (accent == "rose") Resources["Accent"] = Brush("#EEA0C8");
        else if (accent == "blue") Resources["Accent"] = Brush("#8FD3FA");
        else Resources.Remove("Accent");
    }

    private FrameworkElement DesktopAppearanceSettings()
    {
        var panel = new StackPanel { Margin = new(20), MaxWidth = 620 };
        var heading = Text(T("Оформление приложения", "App appearance"), 23);
        heading.FontWeight = FontWeights.Bold;
        panel.Children.Add(heading);
        System.Windows.Automation.AutomationProperties.SetAutomationId(panel, "DesktopAppearanceSettings");
        panel.Children.Add(Text(LocalPremium
            ? T("Premium · локальный статус автора Windows-клиента", "Premium · local Windows client creator status")
            : CanCustomizeDesktop ? T("Premium eFur активен", "eFur Premium is active")
            : T("Для настройки оформления нужен активный eFur Premium.", "Active eFur Premium is required for customization."),
            14, "#DFCEA6"));
        if (!CanCustomizeDesktop) return panel;

        var account = CurrentAccount;
        string owner = Api.User.S("objectId");
        var feedback = Text("", 14, "#DFCEA6");
        var background = new ComboBox { Margin = new(0, 4, 0, 10) };
        var colors = new ComboBox { Margin = new(0, 4, 0, 10) };
        void Add(ComboBox box, string key, string label, string current)
        {
            var option = new ComboBoxItem { Content = label, Tag = key };
            box.Items.Add(option);
            if (key == current) box.SelectedItem = option;
        }
        Add(background, "default", T("Градиент темы", "Theme gradient"), account.DesktopBackground);
        Add(background, "rose", T("Розовый лес", "Rose forest"), account.DesktopBackground);
        Add(background, "night", T("Синяя ночь", "Blue night"), account.DesktopBackground);
        Add(background, "image", T("Своя картинка", "Custom image"), account.DesktopBackground);
        Add(colors, "default", T("Цвет темы", "Theme color"), account.DesktopAccent);
        Add(colors, "rose", T("Розовый", "Rose"), account.DesktopAccent);
        Add(colors, "blue", T("Голубой", "Sky blue"), account.DesktopAccent);
        var opacity = new Slider { Minimum = 15, Maximum = 65, Value = Math.Clamp(account.WallpaperOpacity, 15, 65),
            TickFrequency = 5, IsSnapToTickEnabled = true, Margin = new(0, 4, 0, 12) };

        void Persist()
        {
            preferences.Save();
            ApplyDesktopAppearance();
            feedback.Text = T("Оформление сохранено на этом ПК.", "Appearance saved on this PC.");
        }

        background.SelectionChanged += (_, _) =>
        {
            if (background.SelectedItem is not ComboBoxItem { Tag: string value }) return;
            account.DesktopBackground = value;
            try { Persist(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { feedback.Text = ex.Message; }
        };
        colors.SelectionChanged += (_, _) =>
        {
            if (colors.SelectedItem is not ComboBoxItem { Tag: string value }) return;
            account.DesktopAccent = value;
            try { Persist(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { feedback.Text = ex.Message; }
        };
        opacity.ValueChanged += (_, _) =>
        {
            account.WallpaperOpacity = (int)opacity.Value;
            ApplyDesktopAppearance();
        };
        opacity.PreviewMouseLeftButtonUp += (_, _) =>
        {
            try { Persist(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { feedback.Text = ex.Message; }
        };
        opacity.LostKeyboardFocus += (_, _) =>
        {
            try { Persist(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { feedback.Text = ex.Message; }
        };

        var pick = new Button { Content = T("Выбрать картинку…", "Choose an image…"), Padding = new(12, 7, 12, 7) };
        pick.Click += async (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp" };
            if (picker.ShowDialog(this) != true) return;
            pick.IsEnabled = false;
            try
            {
                var file = new FileInfo(picker.FileName);
                if (file.Length is <= 0 or > 20_000_000) throw new IOException(T("Выбери картинку до 20 МБ.", "Choose an image up to 20 MB."));
                var bitmap = await Task.Run(() => RasterMedia.FirstFrame(File.ReadAllBytes(file.FullName), 1600));
                if (owner != Api.User.S("objectId")) return;
                var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var buffer = new MemoryStream();
                encoder.Save(buffer);
                string path = WallpaperPath(owner);
                Directory.CreateDirectory(SessionStore.DirectoryPath);
                using var temp = new PostMediaTempFile(".jpg", path + "." + Guid.NewGuid().ToString("N") + ".tmp");
                await File.WriteAllBytesAsync(temp.Path, buffer.ToArray(), lifetime.Token);
                File.Move(temp.Path, path, true);
                loadedWallpaper = path;
                desktopWallpaper = bitmap;
                account.DesktopBackground = "image";
                background.SelectedItem = background.Items.OfType<ComboBoxItem>().Last();
                Persist();
            }
            catch (Exception ex) { feedback.Text = T("Не удалось сохранить фон. ", "Could not save the wallpaper. ") + ex.Message; }
            finally { pick.IsEnabled = true; }
        };
        panel.Children.Add(Text(T("Фон", "Background"), 15));
        panel.Children.Add(background);
        panel.Children.Add(pick);
        panel.Children.Add(Text(T("Видимость своей картинки", "Custom image visibility"), 15));
        panel.Children.Add(opacity);
        panel.Children.Add(Text(T("Акцент интерфейса", "Interface accent"), 15));
        panel.Children.Add(colors);
        panel.Children.Add(feedback);
        return panel;
    }
}
