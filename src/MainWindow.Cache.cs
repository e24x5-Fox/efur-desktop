using System.Windows;
using System.Windows.Controls;

namespace Efur.Desktop;

public partial class MainWindow
{
    private ImageAssetCache? imageCacheOverride;
    private AssetCaches? assetCachesOverride;

    private void CacheSettings()
    {
        SettingsHeading(T("Кеш медиа", "Media cache"));
        var panel = new StackPanel { Margin = new Thickness(18, 4, 18, 18) };
        var cache = assetCachesOverride ?? (preferences.Transient ? null : AssetCaches.Shared);
        var summary = InformationText(cache is null
            ? T("Размер кеша доступен при обычном запуске.", "Cache size is available in a normal session.")
            : T("Занято на диске · …", "Disk space used · …"), 16);
        panel.Children.Add(summary);

        string Size(double mib) => mib >= 1024
            ? T($"{mib / 1024:0.##} ГиБ", $"{mib / 1024:0.##} GiB")
            : T($"{mib:0.##} МиБ", $"{mib:0.##} MiB");

        Func<Task> refreshUsage = () => Task.CompletedTask;
        Action<long, string> AddStorage(string title, int limit, int[] options, Action<int> setLimit, Func<Task> clear)
        {
            var content = new StackPanel();
            var heading = InformationText(title, 17);
            heading.FontWeight = FontWeights.SemiBold;
            content.Children.Add(heading);
            var usage = InformationText(T($"Лимит · {Size(limit)}", $"Limit · {Size(limit)}"));
            usage.Margin = new Thickness(0, 5, 0, 0);
            content.Children.Add(usage);
            var progress = new ProgressBar
            {
                Minimum = 0, Maximum = limit, Height = 6, Margin = new Thickness(0, 8, 0, 5)
            };
            progress.SetResourceReference(Control.ForegroundProperty, "Accent");
            progress.SetResourceReference(Control.BackgroundProperty, "Bg");
            content.Children.Add(progress);
            var details = InformationText("", 13);
            content.Children.Add(details);

            var actions = new WrapPanel();
            var change = Button(T("Изменить лимит", "Change limit"), async () =>
            {
                var selected = await Choice(title, options.Select(value => (value.ToString(), Size(value))), limit.ToString());
                if (!int.TryParse(selected, out int value)) return;
                setLimit(value);
                preferences.Save();
                if (cache is not null) await cache.Resize(CacheBudget.From(preferences));
                await ShowWindowsSettings(false);
            }, "InformationButton");
            change.Margin = new Thickness(0, 8, 8, 0);
            actions.Children.Add(change);
            var clearButton = Button(T("Очистить", "Clear"), async () =>
            {
                await clear();
                await refreshUsage();
            }, "InformationButton");
            clearButton.IsEnabled = cache is not null;
            actions.Children.Add(clearButton);
            content.Children.Add(actions);
            AddInformationSection(panel, content);

            return (bytes, info) =>
            {
                double used = bytes / 1048576d;
                usage.Text = T($"{Size(used)} из {Size(limit)}", $"{Size(used)} of {Size(limit)}");
                progress.Value = Math.Min(used, limit);
                details.Text = info;
            };
        }

        var updateImages = AddStorage(T("Изображения на диске", "Images on disk"), preferences.ImageCacheMiB,
            [128, 256, 512, 1024, 2048, 4096, 8192], value => preferences.ImageCacheMiB = value,
            () => cache?.ClearImages() ?? Task.CompletedTask);
        var updateVideo = AddStorage(T("Видео на диске", "Video on disk"), preferences.VideoCacheMiB,
            [256, 512, 1024, 2048, 4096, 8192, 16384, 32768], value => preferences.VideoCacheMiB = value,
            () => cache?.ClearVideo() ?? Task.CompletedTask);
        var updateRam = AddStorage(T("Изображения в памяти", "Images in memory"), preferences.MemoryCacheMiB,
            [64, 128, 256, 512, 1024, 2048], value => preferences.MemoryCacheMiB = value, () =>
            {
                cache?.Images.ClearMemory();
                return Task.CompletedTask;
            });

        var status = InformationText("", 13);
        status.Margin = new Thickness(0, 8, 0, 0);
        status.Visibility = Visibility.Collapsed;
        panel.Children.Add(status);

        async Task Update()
        {
            if (cache is null) return;
            var images = await cache.ImageDisk.Usage();
            var video = await cache.MediaDisk.Usage();
            summary.Text = T($"Занято на диске · {Size((images.Bytes + video.Bytes) / 1048576d)}",
                $"Disk space used · {Size((images.Bytes + video.Bytes) / 1048576d)}");
            updateImages(images.Bytes, T($"Файлов {images.Files:N0} · чтений из кеша {cache.ImageDisk.ReadHits:N0}",
                $"Files {images.Files:N0} · cache reads {cache.ImageDisk.ReadHits:N0}"));
            updateVideo(video.Bytes, T($"Записей {video.Files:N0} · чтений из кеша {cache.MediaDisk.ReadHits:N0}",
                $"Entries {video.Files:N0} · cache reads {cache.MediaDisk.ReadHits:N0}"));
            updateRam(cache.Images.MemoryBytes, T($"Чтений из памяти {cache.Images.MemoryHits:N0}",
                $"Memory reads {cache.Images.MemoryHits:N0}"));
            status.Text = cache.Policy.CleanupError ?? cache.ImageDisk.RemovalError ?? cache.MediaDisk.RemovalError ?? "";
            status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        refreshUsage = Update;
        var tools = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var refresh = Button(T("Обновить размер", "Refresh size"), Update, "InformationButton");
        refresh.Margin = new Thickness(0, 6, 8, 0);
        refresh.IsEnabled = cache is not null;
        tools.Children.Add(refresh);
        var clearAll = Button(T("Очистить кеш", "Clear cache"), async () =>
        {
            if (cache is null) return;
            await cache.Clear();
            await Update();
        }, "InformationButton");
        clearAll.IsEnabled = cache is not null;
        tools.Children.Add(clearAll);
        panel.Children.Add(tools);
        FeedPanel.Children.Add(panel);
        _ = Update();
    }
}
