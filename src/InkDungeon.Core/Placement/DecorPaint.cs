using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace InkDungeon.Core;

public sealed partial class DecorPiece
{
    /// <summary>O que o móvel é; null num papel que o programa não conhece.</summary>
    internal DecorRole? Definition { get; init; }

    /// <summary>A variação de cada camada de <see cref="Definition"/>; -1 = a camada não aparece.</summary>
    internal IReadOnlyList<int> Chosen { get; init; } = [];

    /// <summary>A origem do referencial da arte (o centro; numa teia, o do que se vê).</summary>
    internal Vec2 Anchor { get; init; }

    /// <summary>O giro do referencial (numa teia, para onde o canto aponta).</summary>
    internal double FrameAngle { get; init; }

    /// <summary>Fundo demais na rocha: continua no desenho (para apagar), mas não é pintado.</summary>
    internal bool Buried { get; init; }

    /// <summary>Saiu da frente de algo: andou, ou (sem lugar) está com <see cref="Buried"/>.</summary>
    internal bool GaveWay { get; init; }

    internal bool Solid => Definition?.Solid ?? false;

    /// <summary>
    /// O objeto com o que está à vista gravado nele: o lugar encostado, o giro e a imagem sorteada. Dali em
    /// diante ele é "à mão": mover ou girar não o faz pular nem trocar de imagem.
    /// </summary>
    public SketchItem Pinned()
    {
        var item = Sources[0];
        if (item.ByHand == true || Definition is not { Anchor: not DecorAnchor.CornerWeb }) return item;
        return item with
        {
            X = Math.Round(Anchor.X, 3), Y = Math.Round(Anchor.Y, 3), Angle = Math.Round(FrameAngle, 2),
            Variant = Chosen.Count > 0 && Chosen[0] >= 0 ? Chosen[0] : item.Variant, ByHand = true,
        };
    }

    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        if (Buried) return;
        if (context.Tileset is null || Definition is not { Parts.Count: > 0 })
        {
            base.Paint(context, layer);
            return;
        }
        if (layer == Layer) DecorPainter.Paint(context, this);
    }
}

/// <summary>
/// Pinta um móvel com a arte, posicionando pela caixa do que se vê (e não pelo centro da imagem,
/// que em vários arquivos fica deslocado). Arte que faltar é pulada sem aviso e sem X.
/// </summary>
internal static class DecorPainter
{
    private const double ShadowX = 0.04, ShadowY = 0.05, ShadowBlur = 0.06;
    private static readonly SKColor ShadowColor = new(0, 0, 0, 105);
    private static readonly string[] StoneColors = ["Slate", "Sandstone", "Redrock", "Volcanic"];

    public static void Paint(PaintContext context, DecorPiece piece)
    {
        var role = piece.Definition!;
        var canvas = context.Canvas;
        canvas.Save();
        if (role.Flat) ClipToFloor(context, piece);
        var item = piece.Sources.Count > 0 ? piece.Sources[0] : null;
        var size = item?.Scaled ?? 1;
        for (var i = 0; i < role.Parts.Count; i++)
        {
            var chosen = i < piece.Chosen.Count ? piece.Chosen[i] : -1;
            if (chosen < 0) continue;
            var part = role.Parts[i];
            if (Resolve(context.Tileset!, role, part, chosen) is not var (art, file)) continue;

            var degrees = piece.FrameAngle + part.Turn + art.Turn + part.Angle;
            var scale = part.Scale * size;
            var content = piece.Anchor + (new Vec2(part.Dx, part.Dy) * size).Rotate(piece.FrameAngle);
            var center = content - (new Vec2(art.OffsetX, art.OffsetY) * scale).Rotate(degrees);
            Draw(context, file, center, degrees, scale, part.Shadow && !role.Flat, item);
        }
        canvas.Restore();
    }

    /// <summary>
    /// O que fica rente ao chão não passa da borda dele. Recortar pelo contorno do chão inteiro é caro
    /// num mapa grande, então só o que chega perto de uma parede é recortado, e só na área em volta.
    /// </summary>
    private static void ClipToFloor(PaintContext context, DecorPiece piece)
    {
        var reach = Math.Sqrt(piece.Width * piece.Width + piece.Height * piece.Height) / 2 + 0.25;
        if (context.Sketch.Map.DistanceToWall(piece.Center, reach) >= reach) return;

        var around = context.Pixels(reach + 1);
        var middle = context.Pixels(piece.Center);
        context.Canvas.ClipRect(new SKRect(middle.X - around, middle.Y - around, middle.X + around, middle.Y + around));
        context.Canvas.ClipPath(context.Floor, SKClipOperation.Intersect, antialias: true);
    }

    /// <summary>
    /// O arquivo da camada: de preferência a variação sorteada na cor de pedra da parede; se essa cor
    /// não existe para ela, outra variação que exista na cor; por último, a original. Null sem arte.
    /// </summary>
    internal static (DecorArt Art, string File)? Resolve(Tileset tileset, DecorRole role, DecorPart part, int chosen)
    {
        var count = part.Art.Count;
        var color = tileset.WallColor?.Id;
        if (role.Recolor && color is not null && StoneColors.Contains(color))
        {
            for (var k = 0; k < count; k++)
            {
                var art = part.Art[(chosen + k) % count];
                if (art.File.Contains("_Earthy_") &&
                    Find(tileset, art.File.Replace("_Earthy_", $"_{color}_")) is { } tinted)
                    return (art, tinted);
            }
        }
        for (var k = 0; k < count; k++)
        {
            var art = part.Art[(chosen + k) % count];
            if (Find(tileset, art.File) is { } file) return (art, file);
        }
        return null;
    }

    // Cada peça pintada perguntaria de novo ao disco; num mapa grande seriam milhares de perguntas.
    private static readonly ConditionalWeakTable<Tileset, ConcurrentDictionary<string, string?>> Known = [];

    /// <summary>
    /// O arquivo do caminho do catálogo, sem registrar o que falta (móvel sem arte é pulado em
    /// silêncio). Nos pacotes antigos em PNG, as peças podem estar na parte 2 e em ".png".
    /// </summary>
    private static string? Find(Tileset tileset, string path) =>
        Known.GetOrCreateValue(tileset).GetOrAdd(path, static (wanted, from) => Search(from, wanted), tileset);

    private static string? Search(Tileset tileset, string path)
    {
        if (path.StartsWith(CustomArt.FileMark, StringComparison.Ordinal))
            return File.Exists(path[CustomArt.FileMark.Length..]) ? path[CustomArt.FileMark.Length..] : null;
        if (tileset.ArtFile(path) is { } file) return file;
        var png = Path.ChangeExtension(path, ".png");
        if (tileset.ArtFile(png) is { } legacy) return legacy;
        return path.StartsWith("1|", StringComparison.Ordinal) ? tileset.ArtFile("2|" + png[2..]) : null;
    }

    private static void Draw(
        PaintContext context, string file, Vec2 center, double degrees, double scale, bool shadow, SketchItem? item)
    {
        var image = context.Brush.Image(file);
        var cell = context.Cell;
        var canvas = context.Canvas;
        canvas.Save();
        canvas.Translate((float)(center.X * cell), (float)(center.Y * cell));
        canvas.RotateDegrees((float)degrees);
        canvas.Scale((float)scale);

        using var paint = new SKPaint { IsAntialias = true };
        if (shadow)
        {
            // A luz vem sempre do mesmo lado: o deslocamento da sombra desfaz o giro da peça.
            var offset = new Vec2(ShadowX, ShadowY).Rotate(-degrees) * (cell / scale);
            var blur = (float)(ShadowBlur * cell / scale);
            paint.ImageFilter = SKImageFilter.CreateDropShadow(
                (float)offset.X, (float)offset.Y, blur, blur, ShadowColor);
        }
        // A cor escolhida multiplica a da arte (o desenho e as sombras dela continuam).
        using var tint = SKColor.TryParse(item?.Tint, out var color)
            ? SKColorFilter.CreateBlendMode(color.WithAlpha(255), SKBlendMode.Modulate)
            : null;
        paint.ColorFilter = tint;
        if (item?.Opacity is { } opacity && double.IsFinite(opacity))
            paint.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(opacity, 0.1, 1)));
        var sampling = Math.Abs(scale - 1) < 1e-6
            ? new SKSamplingOptions(SKFilterMode.Linear)
            : new SKSamplingOptions(SKCubicResampler.Mitchell);
        canvas.DrawImage(image, -image.Width / 2f, -image.Height / 2f, sampling, paint);
        paint.ImageFilter?.Dispose();
        canvas.Restore();
    }
}
