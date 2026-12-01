using System.Drawing.Imaging;
using SkiaSharp;

namespace InkDungeon.App;

/// <summary>
/// Passa os pixels do Skia para a imagem da tela e de volta, sem comprimir no caminho. O mapa é
/// opaco, então a volta é exata.
/// </summary>
internal static class PreviewImage
{
    private const PixelFormat Screen = PixelFormat.Format32bppPArgb; // o que o GDI+ desenha mais rápido

    public static Bitmap ToScreen(SKBitmap pixels)
    {
        var image = new Bitmap(pixels.Width, pixels.Height, Screen);
        var locked = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.WriteOnly, Screen);
        var copied = false;
        try
        {
            using var source = pixels.PeekPixels();
            copied = source.ReadPixels(InfoOf(image.Size), locked.Scan0, locked.Stride);
        }
        finally
        {
            image.UnlockBits(locked);
            if (!copied) image.Dispose();
        }
        return copied ? image : throw new InvalidOperationException("Não foi possível copiar a prévia para a tela.");
    }

    /// <summary>Uma cópia, para comprimir em segundo plano enquanto a janela segue usando a original.</summary>
    public static SKBitmap Copy(Bitmap image)
    {
        var copy = new SKBitmap(InfoOf(image.Size));
        var locked = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, Screen);
        var copied = false;
        try
        {
            using var source = new SKPixmap(copy.Info, locked.Scan0, locked.Stride);
            copied = source.ReadPixels(copy.Info, copy.GetPixels(), copy.RowBytes);
        }
        finally
        {
            image.UnlockBits(locked);
            if (!copied) copy.Dispose();
        }
        return copied ? copy : throw new InvalidOperationException("Não foi possível copiar a prévia.");
    }

    private static SKImageInfo InfoOf(Size size) =>
        new(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
}