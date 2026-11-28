using System.Runtime.CompilerServices;
using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>Os pincéis das áreas: figuras ajustadas e torcidas, faixas dobradas por uma linha e brilhos.</summary>
internal sealed partial class ArtBrush
{
    private static readonly SKSamplingOptions Fine = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly ConditionalWeakTable<SKImage, StrongBox<SKRectI>> Visible = [];

    /// <summary>A parte da imagem que tem algo para ver, em pixels dela.</summary>
    public static SKRectI VisiblePart(SKImage image)
    {
        if (Visible.TryGetValue(image, out var cached)) return cached.Value;
        using var bitmap = SKBitmap.FromImage(image);
        var pixels = bitmap.Pixels;
        int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (pixels[y * bitmap.Width + x].Alpha <= 24) continue;
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        }
        var found = right < 0
            ? SKRectI.Create(image.Width, image.Height)
            : new SKRectI(left, top, right + 1, bottom + 1);
        Visible.AddOrUpdate(image, new StrongBox<SKRectI>(found));
        return found;
    }

    /// <summary>Faz um desenho só dentro do contorno.</summary>
    public void Within(SKPath area, Action draw)
    {
        _canvas.Save();
        _canvas.ClipPath(area, SKClipOperation.Intersect, antialias: true);
        draw();
        _canvas.Restore();
    }

    /// <summary>Enche o contorno com a textura, que continua igual de uma área para a outra.</summary>
    public void FillTexture(string file, SKPath area)
    {
        using var paint = Texture(file).Clone();
        paint.IsAntialias = true;
        _canvas.DrawPath(area, paint);
    }

    public void Fill(SKPath area, SKColor color, float blur = 0)
    {
        using var filter = blur > 0.1f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur) : null;
        using var paint = new SKPaint { IsAntialias = true, Color = color, MaskFilter = filter };
        _canvas.DrawPath(area, paint);
    }

    public void Stroke(SKPath path, SKColor color, float width, float blur = 0)
    {
        using var filter = blur > 0.1f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur) : null;
        using var paint = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = color, MaskFilter = filter,
            StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round,
        };
        _canvas.DrawPath(path, paint);
    }

    public void Circle(SKPoint center, float radius, SKColor color, float outline = 0)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        if (outline > 0)
        {
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = outline;
        }
        _canvas.DrawCircle(center, radius, paint);
    }

    /// <summary>Uma luz redonda que some nas bordas.</summary>
    public void Glow(SKPoint center, float radius, SKColor color)
    {
        using var shader = SKShader.CreateRadialGradient(
            center, radius, [color, color.WithAlpha(0)], [0.2f, 1f], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Shader = shader };
        _canvas.DrawCircle(center, radius, paint);
    }

    /// <summary>Um polígono em pixels, preenchido e, se pedido, contornado.</summary>
    public void Polygon(ReadOnlySpan<SKPoint> points, SKColor fill, SKColor? edge = null, float edgeWidth = 1)
    {
        using var builder = new SKPathBuilder();
        builder.AddPoly(points.ToArray(), close: true);
        using var path = builder.Detach();
        using var paint = new SKPaint { IsAntialias = true, Color = fill };
        _canvas.DrawPath(path, paint);
        if (edge is not { } color) return;
        Stroke(path, color, edgeWidth);
    }

    public void Line(SKPoint a, SKPoint b, SKColor color, float width)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true, Color = color, StrokeWidth = width, Style = SKPaintStyle.Stroke,
            StrokeCap = SKStrokeCap.Round,
        };
        _canvas.DrawLine(a, b, paint);
    }

    /// <summary>A sombra de uma figura: ela toda em preto.</summary>
    public static SKColorFilter Silhouette() => SKColorFilter.CreateBlendMode(SKColors.Black, SKBlendMode.SrcIn);

    /// <summary>Clareia uma figura escura puxando para uma cor: cada canal vezes o seu fator.</summary>
    public static SKColorFilter Tinted(float red, float green, float blue) => SKColorFilter.CreateColorMatrix(
    [
        red, 0, 0, 0, 0,
        0, green, 0, 0, 0,
        0, 0, blue, 0, 0,
        0, 0, 0, 1, 0,
    ]);

    /// <summary>Deixa uma figura quase transparente mais visível.</summary>
    public static SKColorFilter Stronger(float alpha) => SKColorFilter.CreateColorMatrix(
    [
        1, 0, 0, 0, 0,
        0, 1, 0, 0, 0,
        0, 0, 1, 0, 0,
        0, 0, 0, alpha, 0,
    ]);

    /// <summary>
    /// Desenha a figura com o meio da parte visível em <paramref name="center"/> e o lado maior dela
    /// medindo <paramref name="size"/> pixels.
    /// </summary>
    public void DrawFitted(
        SKImage image, SKPoint center, float size, float degrees, float alpha = 1, SKColorFilter? filter = null)
    {
        var part = VisiblePart(image);
        var scale = size / Math.Max(1, Math.Max(part.Width, part.Height));
        var matrix = SKMatrix.CreateTranslation(-part.MidX, -part.MidY)
            .PostConcat(SKMatrix.CreateScale(scale, scale))
            .PostConcat(SKMatrix.CreateRotationDegrees(degrees))
            .PostConcat(SKMatrix.CreateTranslation(center.X, center.Y));
        DrawMapped(image, matrix, alpha, filter);
    }

    /// <summary>
    /// A arte carregada no tamanho em que vai aparecer (a parte visível com <paramref name="cells"/>
    /// quadrados), para não perder nitidez ao crescer.
    /// </summary>
    public SKImage ForSize(string file, double cells)
    {
        var plain = Image(file);
        var part = VisiblePart(plain);
        var canvas = Math.Max(plain.Width, plain.Height) / (double)_size;
        var visible = Math.Max(part.Width, part.Height) / (double)_size;
        var wanted = canvas * cells / Math.Max(0.01, visible);
        // Em passos de um quarto, para não carregar a mesma imagem em cada tamanho.
        return Sized(file, (float)Math.Clamp(Math.Ceiling(wanted * 4) / 4, 0.25, MaxPreparedCells));
    }

    /// <summary>Desenha a imagem com os pixels dela levados pela transformação.</summary>
    public void DrawMapped(SKImage image, SKMatrix matrix, float alpha = 1, SKColorFilter? filter = null)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true, ColorFilter = filter,
            Color = SKColors.White.WithAlpha((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1))),
        };
        _canvas.Save();
        _canvas.Concat(matrix);
        _canvas.DrawImage(image, 0, 0, Fine, paint);
        _canvas.Restore();
    }

    /// <summary>
    /// Dobra uma faixa de uma célula de altura (os "Path" da Forgotten Adventures) ao longo de uma
    /// linha, repetindo no comprimento.
    /// </summary>
    /// <param name="offset">Onde a faixa começa, em pixels da imagem.</param>
    public void DrawRibbon(
        SKImage strip, IReadOnlyList<SKPoint> line, float offset, float scale, float alpha = 1,
        SKColorFilter? filter = null)
    {
        if (line.Count < 2) return;
        var positions = new SKPoint[line.Count * 2];
        var textures = new SKPoint[line.Count * 2];
        var half = strip.Height * scale / 2;
        var along = offset;
        for (var i = 0; i < line.Count; i++)
        {
            SKPoint before = line[Math.Max(0, i - 1)], after = line[Math.Min(line.Count - 1, i + 1)];
            float dx = after.X - before.X, dy = after.Y - before.Y;
            var length = MathF.Sqrt(dx * dx + dy * dy);
            var normal = length < 1e-3f ? new SKPoint(0, 1) : new SKPoint(-dy / length, dx / length);
            if (i > 0) along += SKPoint.Distance(line[i - 1], line[i]) / scale;
            positions[2 * i] = new SKPoint(line[i].X - normal.X * half, line[i].Y - normal.Y * half);
            positions[2 * i + 1] = new SKPoint(line[i].X + normal.X * half, line[i].Y + normal.Y * half);
            textures[2 * i] = new SKPoint(along, 0);
            textures[2 * i + 1] = new SKPoint(along, strip.Height);
        }

        using var shader = SKShader.CreateImage(
            strip, SKShaderTileMode.Repeat, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));
        using var paint = new SKPaint
        {
            IsAntialias = true, Shader = shader, ColorFilter = filter,
            Color = SKColors.White.WithAlpha((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1))),
        };
        using var mesh = SKVertices.CreateCopy(SKVertexMode.TriangleStrip, positions, textures, colors: null);
        _canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
    }

    /// <summary>
    /// A rede de pescar da biblioteca sem o cabo: a metade de baixo e o reflexo dela, que se juntam no
    /// nó do meio (de onde saem todas as cordas).
    /// </summary>
    public SKImage Handleless(string file)
    {
        var key = "sem-cabo|" + file;
        if (_images.TryGetValue(key, out var image)) return image;
        var net = Source(file);
        var part = VisiblePart(net);
        var knot = (int)Math.Round(net.Height * 0.581);
        var half = Math.Max(1, part.Bottom - knot);
        using var bitmap = new SKBitmap(new SKImageInfo(net.Width, 2 * half, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            var lower = SKRect.Create(0, knot, net.Width, half);
            canvas.DrawImage(net, lower, SKRect.Create(0, half, net.Width, half), Fine);
            canvas.Scale(1, -1, 0, half);
            canvas.DrawImage(net, lower, SKRect.Create(0, half, net.Width, half), Fine);
        }
        return _images[key] = SKImage.FromBitmap(bitmap);
    }
}
