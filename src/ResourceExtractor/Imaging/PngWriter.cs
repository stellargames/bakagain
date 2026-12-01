namespace ResourceExtractor.Imaging;

using System.IO;

/// <summary>Writes a <see cref="RawImage"/> as an 8-bit RGBA PNG through the engine-free
/// <see cref="ResourceExtraction.Imaging.PngEncoder"/> (replacing the Windows-only <c>System.Drawing</c> save).</summary>
public static class PngWriter {
    public static void Write(string path, RawImage image) {
        using FileStream fs = File.Create(path);
        Write(fs, image);
    }

    public static void Write(Stream output, RawImage image) {
        byte[] png = ResourceExtraction.Imaging.PngEncoder.Rgba(image.Width, image.Height, image.Rgba);
        output.Write(png, 0, png.Length);
    }
}
