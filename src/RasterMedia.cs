using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace Efur.Desktop;

internal sealed record RasterFrames(IReadOnlyList<BitmapSource> Frames,IReadOnlyList<TimeSpan> Delays,uint Loops);
internal static class RasterMedia
{
    static RasterMedia(){ResourceLimits.Memory=256UL*1024*1024;ResourceLimits.MaxMemoryRequest=256UL*1024*1024;ResourceLimits.Disk=0;ResourceLimits.Thread=2;}
    internal static bool IsAnimated(byte[] data)=>data.Length>=12 && (data.AsSpan(0,3).SequenceEqual("GIF"u8) || data.AsSpan().IndexOf("acTL"u8)>=0 || data.AsSpan().IndexOf("ANIM"u8)>=0 || data.AsSpan(8,4).SequenceEqual("avis"u8));
    internal static bool MayAnimate(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var uri) && new[]{".gif",".webp",".png",".apng",".avif"}.Contains(Path.GetExtension(uri.AbsolutePath).ToLowerInvariant());
    internal static bool FullInFeed(string file)=>new[]{".gif",".webp",".apng",".avif"}.Contains(Path.GetExtension(file).ToLowerInvariant());
    private static bool Supported(byte[] bytes)=>bytes.Length>=12 && (
        bytes.AsSpan(0,3).SequenceEqual("GIF"u8) || bytes.AsSpan(0,4).SequenceEqual(new byte[]{137,80,78,71}) ||
        bytes.AsSpan(0,3).SequenceEqual(new byte[]{255,216,255}) || bytes.AsSpan(0,2).SequenceEqual("BM"u8) ||
        bytes.AsSpan(0,4).SequenceEqual("II*\0"u8) || bytes.AsSpan(0,4).SequenceEqual("MM\0*"u8) ||
        bytes.AsSpan(0,4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8,4).SequenceEqual("WEBP"u8) ||
        bytes.AsSpan(4,4).SequenceEqual("ftyp"u8) && (bytes.AsSpan(8,4).SequenceEqual("avif"u8)||bytes.AsSpan(8,4).SequenceEqual("avis"u8)));
    internal static BitmapSource FirstFrame(byte[] data,int width)
    {
        try {using var stream=new MemoryStream(data,false);var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=width;image.StreamSource=stream;image.EndInit();image.Freeze();return image;}
        catch(Exception ex) when(ex is not OutOfMemoryException) {if(!Supported(data))throw new IOException("Unsupported image",ex);using var image=new MagickImage(data,new MagickReadSettings { FrameCount=1 });image.AutoOrient();return Frame(image,width);}
    }
    private static BitmapSource Frame(IMagickImage<byte> image,int width)
    {
        if((long)image.Width*image.Height>80_000_000)throw new IOException("Image dimensions exceed the limit");
        if(width>0&&image.Width>width)image.Resize((uint)width,0);
        using var pixels=image.GetPixels();var bytes=pixels.ToByteArray(PixelMapping.BGRA)??throw new IOException("Empty image");
        var bitmap=BitmapSource.Create((int)image.Width,(int)image.Height,96,96,PixelFormats.Bgra32,null,bytes,(int)image.Width*4);bitmap.Freeze();return bitmap;
    }
    internal static RasterFrames Decode(byte[] data,int width)
    {
        if(!Supported(data))throw new IOException("Unsupported image");
        using var collection=new MagickImageCollection();collection.Ping(data);
        if(collection.Count<1||collection.Count>600)throw new IOException("Animation has too many frames");
        long pixels=(long)collection.Max(f=>Math.Max(f.Width,f.Page.Width))*collection.Max(f=>Math.Max(f.Height,f.Page.Height))*collection.Count;
        if(pixels>128L*1024*1024)throw new IOException("Animation is too large");
        collection.Read(data);
        if(collection.Count>1)collection.Coalesce();
        var first=collection[0];double ratio=(double)first.Height/Math.Max(1,first.Width);
        int bounded=Math.Min(width,(int)Math.Sqrt(48L*1024*1024/(4d*collection.Count*Math.Max(.01,ratio))));
        var frames=new List<BitmapSource>();var delays=new List<TimeSpan>();uint loops=first.AnimationIterations;
        foreach(var frame in collection){frames.Add(Frame(frame,Math.Max(1,bounded)));delays.Add(TimeSpan.FromMilliseconds(Math.Clamp(1000d*frame.AnimationDelay/Math.Max(1,frame.AnimationTicksPerSecond),20,60000)));}
        return new(frames,delays,loops);
    }
}
