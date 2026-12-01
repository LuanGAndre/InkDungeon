using System.Drawing.Drawing2D;
using InkDungeon.Core;
using SkiaSharp;

namespace InkDungeon.App;

/// <summary>
/// As cores da tela de desenho e dos pincéis, para o Windows. No desenho cada coisa é uma cor (a arte
/// aparece só na prévia): as dos objetos são as de <see cref="FlatPalette"/>, as mesmas das peças.
/// </summary>
internal static class DrawingPalette
{
    public static readonly Color Paper = Gdi(CanvasPainter.Paper);
    public static readonly Color Room = Gdi(CanvasPainter.Room);
    public static readonly Color Corridor = Gdi(CanvasPainter.Corridor);
    public static readonly Color Street = Gdi(CanvasPainter.Street);
    public static readonly Color Wall = Gdi(CanvasPainter.Wall);
    public static readonly Color Ink = Gdi(CanvasPainter.Ink);

    public static readonly Color Door = Gdi(FlatPalette.Door);
    public static readonly Color Entrance = Gdi(FlatPalette.Entrance);
    public static readonly Color Exit = Gdi(FlatPalette.Exit);
    public static readonly Color Treasure = Gdi(FlatPalette.Chest);
    public static readonly Color RandomTrap = Gdi(FlatPalette.RandomTrap);

    /// <summary>A cor de um tipo de armadilha. Null = sorteada.</summary>
    public static Color Trap(string? kind) => Gdi(FlatPalette.Trap(kind));

    private static Color Gdi(SKColor color) => Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);

    /// <summary>Um quadradinho da cor, para as listas e os botões. Quem pede é o dono dele.</summary>
    public static Bitmap Swatch(Color color, int size)
    {
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(color);
        using var edge = new Pen(Color.FromArgb(150, 0, 0, 0));
        g.FillRectangle(fill, 1, 1, size - 3, size - 3);
        g.DrawRectangle(edge, 1, 1, size - 3, size - 3);
        return bitmap;
    }
}
