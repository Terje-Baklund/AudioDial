using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AudioDial;

public static class IconExporter
{
    public static void Export(string path)
    {
        var icon=(ImageSource)Application.Current.FindResource("AudioDialIcon");
        var frames=new List<(int Size,byte[] Png)>();
        foreach(int size in new[]{16,24,32,48,64,128,256}){
            var visual=new DrawingVisual();
            using(var drawing=visual.RenderOpen())drawing.DrawImage(icon,new Rect(0,0,size,size));
            var bitmap=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var buffer=new MemoryStream();encoder.Save(buffer);frames.Add((size,buffer.ToArray()));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var writer=new BinaryWriter(File.Create(path));
        writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)frames.Count);
        int offset=6+16*frames.Count;
        foreach(var (size,png) in frames){
            writer.Write((byte)(size==256?0:size));writer.Write((byte)(size==256?0:size));
            writer.Write((byte)0);writer.Write((byte)0);writer.Write((ushort)1);writer.Write((ushort)32);
            writer.Write(png.Length);writer.Write(offset);offset+=png.Length;
        }
        foreach(var frame in frames)writer.Write(frame.Png);
    }
}
