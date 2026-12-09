using System.Diagnostics;
using System.IO;
using ImageMagick;

namespace Efur.Desktop;

internal sealed record CompressedPostMedia(byte[] Bytes, string Extension, string Mime);

internal static class PostMediaCompression
{
    internal static async Task<CompressedPostMedia> Prepare(PostAttachment attachment, int targetKiB, CancellationToken cancel)
    {
        string extension = Path.GetExtension(attachment.Path).ToLowerInvariant();
        int maximum = extension == ".mp4" ? 97656 : 16384;
        if (targetKiB < 16 || targetKiB > maximum)
            throw new ArgumentException($"Choose a target between 16 and {maximum} KiB.");

        var file = new FileInfo(attachment.Path);
        if (file.Length is <= 0 or > 100_000_000)
            throw new IOException("Media must be between 1 byte and 100 MB.");

        int limit = targetKiB * 1024;
        if (extension == ".mp4")
            return new(await Video(file, limit, cancel), ".mp4", "video/mp4");

        return await Task.Run(() => extension switch
        {
            ".gif" => new CompressedPostMedia(Raster(file, limit, MagickFormat.Gif, attachment.Crop, cancel), ".gif", "image/gif"),
            ".webp" => new CompressedPostMedia(Raster(file, limit, MagickFormat.WebP, attachment.Crop, cancel), ".webp", "image/webp"),
            _ => new CompressedPostMedia(attachment.CompressImage(targetKiB, cancel), ".jpg", "image/jpeg")
        }, cancel);
    }

    private static byte[] Raster(FileInfo file, int limit, MagickFormat format, double[]? crop, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (file.Length <= limit && crop is null)
            return File.ReadAllBytes(file.FullName);

        var settings = new MagickReadSettings { FrameCount = 601 };
        using var source = new MagickImageCollection(file.FullName, settings);
        if (source.Count is < 1 or > 600 ||
            (long)source.Count * Math.Max(source[0].Page.Width, source[0].Width) * Math.Max(source[0].Page.Height, source[0].Height) > 100_000_000)
            throw new IOException("The animation is too large to compress safely.");

        source.Coalesce();
        if (crop is { Length: 4 })
        {
            foreach (var frame in source)
            {
                cancel.ThrowIfCancellationRequested();
                int x = Math.Clamp((int)(crop[0] * frame.Width), 0, (int)frame.Width - 1);
                int y = Math.Clamp((int)(crop[1] * frame.Height), 0, (int)frame.Height - 1);
                int width = Math.Clamp((int)(crop[2] * frame.Width), 1, (int)frame.Width - x);
                int height = Math.Clamp((int)(crop[3] * frame.Height), 1, (int)frame.Height - y);
                frame.Crop(new MagickGeometry(x, y, (uint)width, (uint)height));
                frame.ResetPage();
            }
        }

        foreach (int percentage in new[] { 100, 80, 64, 50, 38, 27, 18, 10, 5, 2 })
        {
            foreach (uint quality in new uint[] { 85, 65, 45, 25 })
            {
                cancel.ThrowIfCancellationRequested();
                using var candidate = new MagickImageCollection();
                foreach (var original in source)
                {
                    cancel.ThrowIfCancellationRequested();
                    var frame = original.Clone();
                    candidate.Add(frame);
                    if (percentage < 100)
                    {
                        frame.Resize(Math.Max(1, frame.Width * (uint)percentage / 100),
                                     Math.Max(1, frame.Height * (uint)percentage / 100));
                        frame.ResetPage();
                    }
                    frame.Strip();
                    frame.Quality = quality;
                }
                if (format == MagickFormat.Gif)
                {
                    candidate.Quantize(new QuantizeSettings { Colors = quality switch { 85 => 256, 65 => 128, 45 => 64, _ => 32 } });
                    candidate.Optimize();
                }
                using var output = new MemoryStream();
                candidate.Write(output, format);
                if (output.Length <= limit) return output.ToArray();
            }
        }
        throw new IOException("The animation does not fit the selected size. Choose a larger target.");
    }

    private static string FindFfmpeg()
    {
        var directories = new[] { AppContext.BaseDirectory }.Concat(
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        foreach (string directory in directories)
        {
            if (!Path.IsPathFullyQualified(directory)) continue;
            string candidate = Path.Combine(directory, "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }
        throw new IOException("FFmpeg is required for MP4 compression. Install FFmpeg or place ffmpeg.exe next to eFur Desktop.exe.");
    }

    private static async Task<(int ExitCode, string Output)> RunEncoder(string ffmpeg, CancellationToken token, params string[] args)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("FFmpeg could not start.");
        Task<string> errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            throw;
        }
        return (process.ExitCode, (await errors).Trim());
    }


    internal static async Task CreatePlaybackPreview(string input, string output, bool still, CancellationToken cancel, bool preserveSize = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        string[] args = still
            ? ["-map", "0:v:0", "-frames:v", "1", "-vf", "scale=480:-2", "-update", "1"]
            : ["-map", "0:v:0", "-map", "0:a:0?", "-vf", preserveSize ? "pad=ceil(iw/2)*2:ceil(ih/2)*2" : "scale=640:-2",
                "-c:v", "libx264", "-preset", preserveSize ? "veryfast" : "ultrafast", "-crf", preserveSize ? "16" : "26", "-threads:v", "4", "-pix_fmt", "yuv420p",
                "-c:a", "aac", "-movflags", "+faststart"];
        try
        {
            var result = await RunEncoder(FindFfmpeg(), timeout.Token, ["-hide_banner", "-loglevel", "error",
                "-nostdin", "-y", "-protocol_whitelist", "file", "-f", "mov", "-i", input, ..args, output]);
            if (result.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
                throw new IOException("FFmpeg could not decode the video. " + result.Output);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("Video preview took too long to prepare.");
        }
    }

    private static async Task<byte[]> Video(FileInfo file, int limit, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();

        string ffmpeg = FindFfmpeg();
        using var temp = new PostMediaTempFile(".mp4");
        using var stats = new PostMediaTempFile("-0.log");
        using var mbtree = new PostMediaTempFile("-0.log.mbtree", stats.Path + ".mbtree");
        string logPrefix = stats.Path[..^"-0.log".Length];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var token = timeout.Token;

        Task<(int ExitCode, string Output)> Run(params string[] args) => RunEncoder(ffmpeg, token, args);

        string[] Input(string level) => ["-hide_banner", "-loglevel", level, "-nostdin", "-y",
            "-protocol_whitelist", "file", "-f", "mov", "-i", file.FullName];
        string[] Encode(int edge) => ["-map", "0:v:0", "-map_metadata", "-1", "-map_chapters", "-1",
            "-vf", $"scale=w='max(2,trunc(iw*min(1,{edge}/max(iw,ih))/2)*2)':h='max(2,trunc(ih*min(1,{edge}/max(iw,ih))/2)*2)'",
            "-c:v", "libx264", "-threads:v", "4", "-preset", "fast", "-pix_fmt", "yuv420p"];
        string[] Audio(int kbps) => ["-map", "0:a:0?", "-c:a", "aac", "-b:a", $"{kbps}k"];
        async Task EncodeOrThrow(string[] args)
        {
            var result = await Run(args);
            if (result.ExitCode != 0) throw new IOException("FFmpeg could not compress this MP4. " + result.Output);
        }

        try
        {
            // FFmpeg prints input metadata even when invoked without an output.
            var probe = await Run(Input("info"));
            if (file.Length <= limit && System.Text.RegularExpressions.Regex.IsMatch(probe.Output, @"Video:\s*h264\b"))
                return await File.ReadAllBytesAsync(file.FullName, token);
            var durationText = System.Text.RegularExpressions.Regex.Match(probe.Output, @"Duration:\s*(\d+:\d{2}:\d{2}(?:\.\d+)?)");
            if (durationText.Success && TimeSpan.TryParse(durationText.Groups[1].Value,
                System.Globalization.CultureInfo.InvariantCulture, out var duration) && duration.TotalSeconds > 0)
            {
                double totalKbps = (limit * 0.985 - 4096) * 8 / duration.TotalSeconds / 1000;
                bool hasAudio = probe.Output.Contains("Audio:", StringComparison.Ordinal);
                int audio = hasAudio ? (int)Math.Clamp(totalKbps / 8, 24, 128) : 0;
                int bitrate = (int)Math.Min(totalKbps - audio, 200000);
                if (bitrate >= 48)
                {
                    int edge = bitrate switch { < 140 => 426, < 330 => 640, < 700 => 854, < 1500 => 1280, _ => 4096 };
                    for (int attempt = 0; attempt < 2 && bitrate >= 48; attempt++)
                    {
                        string[] common = [..Input("error"), ..Encode(edge), "-b:v", $"{bitrate}k", "-passlogfile", logPrefix];
                        await EncodeOrThrow([..common, "-pass", "1", "-an", "-f", "null", "NUL"]);
                        await EncodeOrThrow([..common, "-pass", "2", ..Audio(Math.Max(24, audio)), "-movflags", "+faststart", temp.Path]);
                        long size = new FileInfo(temp.Path).Length;
                        if (size > 0 && size <= limit)
                            return await File.ReadAllBytesAsync(temp.Path, token);
                        bitrate = (int)(bitrate * Math.Min(0.95, limit * 0.97 / Math.Max(1, size)));
                    }
                }
            }

            foreach (var (edge, quality, audio) in new[] { (1920, 26, 96), (1280, 32, 72), (854, 38, 48), (640, 42, 32), (426, 46, 24), (256, 50, 16) })
            {
                await EncodeOrThrow([..Input("error"), ..Encode(edge), "-crf", quality.ToString(),
                    ..Audio(audio), "-movflags", "+faststart", temp.Path]);
                long size = new FileInfo(temp.Path).Length;
                if (size > 0 && size <= limit)
                    return await File.ReadAllBytesAsync(temp.Path, token);
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("Video compression timed out. Try a larger target or a shorter clip.");
        }
        throw new IOException("The video does not fit the selected size. Choose a larger target.");
    }
}

internal sealed class PostMediaTempFile(string extension, string? path = null) : IDisposable
{
    internal string Path { get; } = path ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "efur-post-" + Guid.NewGuid().ToString("N") + extension);

    public void Dispose()
    {
        try { File.Delete(Path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
