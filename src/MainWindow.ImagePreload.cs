using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Efur.Desktop;

public partial class MainWindow
{
    private sealed record GalleryImageRequest(string Url, int Width);

    private sealed class GalleryPreview(Image image, GalleryImageRequest request)
    {
        internal Image Image { get; } = image;
        internal GalleryImageRequest Request { get; } = request;
        internal bool WarmAttempted;
        internal bool VisibleAttempted;
        internal CancellationTokenSource? Loading;
    }

    private sealed record GalleryPreviews(FrameworkElement Owner, GalleryPreview[] Items, bool Restricted);
    private readonly Dictionary<FrameworkElement, GalleryPreviews> loadedGalleries = [];
    private DispatcherTimer? galleryWarmTimer;

    private void TrackGalleryImages(FrameworkElement owner, IEnumerable<Image> images, bool restricted)
    {
        var gallery = new GalleryPreviews(owner, images.Select(image =>
            new GalleryPreview(image, (GalleryImageRequest)image.DataContext)).ToArray(), restricted);

        void Register()
        {
            loadedGalleries[owner] = gallery;
            ScheduleGalleryWarm();
        }
        owner.Loaded += (_, _) => Register();
        owner.Unloaded += (_, _) =>
        {
            loadedGalleries.Remove(owner);
            foreach (var preview in gallery.Items) ParkGalleryImage(preview, restricted);
        };
        if (owner.IsLoaded) Register();
    }

    private void ScheduleGalleryWarm()
    {
        if (loadedGalleries.Count == 0) return;
        if (galleryWarmTimer is null)
        {
            galleryWarmTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(35) };
            galleryWarmTimer.Tick += (_, _) =>
            {
                galleryWarmTimer.Stop();
                WarmGalleryViewport();
            };
            StateChanged += (_, _) => ScheduleGalleryWarm();
        }
        galleryWarmTimer.Start();
    }

    private static void ParkGalleryImage(GalleryPreview preview, bool restricted)
    {
        preview.Loading?.Cancel();
        preview.Loading = null;
        preview.WarmAttempted = preview.VisibleAttempted = false;
        if (!restricted) return;
        var image = preview.Image;

        image.Source = null;
        image.Tag = null;
        AnimatedRaster.Release(image);
    }

    private void WarmGalleryViewport()
    {
        double height = FeedScroll.ViewportHeight;
        var current = new List<(GalleryPreviews Gallery, Rect Bounds)>();
        foreach (var gallery in loadedGalleries.Values)
        {
            var owner = gallery.Owner;
            if (WindowState == WindowState.Minimized || height <= 0 || !owner.IsVisible || !owner.IsDescendantOf(FeedScroll))
            {
                foreach (var preview in gallery.Items) ParkGalleryImage(preview, gallery.Restricted);
                continue;
            }
            Rect bounds = owner.TransformToAncestor(FeedScroll).TransformBounds(new Rect(owner.RenderSize));
            double preloadBottom = height * (gallery.Restricted ? 5 : 2.5);
            if (bounds.Bottom < -height * .75 || bounds.Top > preloadBottom)
            {
                foreach (var preview in gallery.Items) ParkGalleryImage(preview, gallery.Restricted);
                continue;
            }
            current.Add((gallery, bounds));
        }

        // Nearby protected covers can fetch into RAM using the separate warm queue.
        foreach (var entry in current.OrderBy(entry => entry.Bounds.Bottom < 0 ? -entry.Bounds.Bottom :
            entry.Bounds.Top > height ? entry.Bounds.Top - height : 0))
        {
            bool visible = entry.Bounds.Bottom >= 0 && entry.Bounds.Top <= height;
            foreach (var preview in entry.Gallery.Items.OrderByDescending(item => item.Image.IsDescendantOf(entry.Gallery.Owner)))
            {
                if (preview.Image.Source is not null || preview.Loading is not null) continue;
                if (visible ? preview.VisibleAttempted : preview.WarmAttempted) continue;
                if (visible) preview.VisibleAttempted = true;
                else preview.WarmAttempted = true;
                bool warmRestricted = !visible && entry.Bounds.Top > height && entry.Gallery.Restricted &&
                    preview.Image.IsDescendantOf(entry.Gallery.Owner);
                _ = WarmGalleryImage(preview, !visible, warmRestricted);
            }
        }
    }

    private async Task WarmGalleryImage(GalleryPreview preview, bool cacheOnly, bool warmRestricted)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        preview.Loading = work;
        try
        {
            await LoadImage(preview.Image, preview.Request.Url, preview.Request.Width, cacheOnly, work.Token, warmRestricted);
        }
        finally
        {
            if (ReferenceEquals(preview.Loading, work)) preview.Loading = null;
            if (cacheOnly && preview.Image.Source is null && !work.IsCancellationRequested) ScheduleGalleryWarm();
        }
    }
}
