using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using LfsModCreator.Core;

namespace LfsModCreator.App;

internal sealed record PreparedImageInfo(int Width, int Height, bool HasAlpha, string PixelFormat);

internal static class LfsPreparationImageService
{
    public static PreparedImageInfo InspectPng(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) || decoder.Frames.Count == 0) throw new InvalidDataException("Select a valid PNG image.");
        var frame = decoder.Frames[0];
        return new(frame.PixelWidth, frame.PixelHeight, HasPngAlpha(path), frame.Format.ToString());
    }

    public static void ConvertPngToJpeg(string source, string target, Color background,int quality=95)
    {
        if(quality is <1 or >100)throw new ArgumentOutOfRangeException(nameof(quality));
        using var stream = File.OpenRead(source);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidDataException("The PNG contains no image frame.");
        var frame = decoder.Frames[0];
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, frame.PixelWidth, frame.PixelHeight));
            drawing.DrawImage(frame, new Rect(0, 0, frame.PixelWidth, frame.PixelHeight));
        }
        var flattened = new RenderTargetBitmap(frame.PixelWidth, frame.PixelHeight, frame.DpiX, frame.DpiY, PixelFormats.Pbgra32);
        flattened.Render(visual); flattened.Freeze();
        var encoder = new JpegBitmapEncoder { QualityLevel = quality }; encoder.Frames.Add(BitmapFrame.Create(flattened));
        var temporary=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{using(var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))encoder.Save(output);File.Move(temporary,target,true);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }

    public static void ExportUvReference(SceneModel scene,string target)
    {
        const int size=1024;var visual=new DrawingVisual();using(var drawing=visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White,new Pen(Brushes.Gray,1),new Rect(0,0,size,size));
            var pen=new Pen(Brushes.DarkSlateGray,1);var scale=size-24;
            foreach(var obj in scene.Objects)for(var i=0;i+2<obj.TriangleIndices.Count;i+=3)
            {
                var ids=new[]{obj.TriangleIndices[i],obj.TriangleIndices[i+1],obj.TriangleIndices[i+2]};
                if(ids.Any(index=>index<0||index>=obj.TextureCoordinates.Count||obj.TextureCoordinates[index] is not{Length:>=2} uv||!float.IsFinite(uv[0])||!float.IsFinite(uv[1])))continue;
                Point P(int index){var uv=obj.TextureCoordinates[index]!;return new(12+uv[0]*scale,12+(1-uv[1])*scale);}
                var a=P(ids[0]);var b=P(ids[1]);var c=P(ids[2]);drawing.DrawLine(pen,a,b);drawing.DrawLine(pen,b,c);drawing.DrawLine(pen,c,a);
            }
            var label=new FormattedText("UV REFERENCE ONLY — configure mappings in LFS Editor",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),16,Brushes.DarkOrange,96);drawing.DrawText(label,new Point(16,size-28));
        }
        var bitmap=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(target);encoder.Save(stream);
    }

    private static bool HasPngAlpha(string path)
    {
        using var input=File.OpenRead(path);Span<byte> header=stackalloc byte[26];if(input.Read(header)<header.Length||!header[..8].SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new InvalidDataException("Invalid PNG signature.");
        if(header[25] is 4 or 6)return true;
        while(input.Position+8<=input.Length){var chunkHeader=new byte[8];input.ReadExactly(chunkHeader);var length=System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(chunkHeader.AsSpan(0,4));var type=System.Text.Encoding.ASCII.GetString(chunkHeader,4,4);if(type=="tRNS")return true;if(type=="IEND")break;if(length>input.Length-input.Position-4)throw new InvalidDataException("PNG chunk length is invalid.");input.Seek(length+4,SeekOrigin.Current);}
        return false;
    }
}
