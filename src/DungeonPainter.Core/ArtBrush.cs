using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// Carrega a arte já na escala do mapa e a carimba num ponto qualquer: objetos, texturas e
/// armadilhas. Os pontos são em pixels. Serve ao mapa em grade e ao desenho livre.
/// </summary>
internal sealed partial class ArtBrush : IDisposable
{
    // Posições das cópias, em frações de célula a partir do centro.
    private static readonly SKPoint[] PitSpots = [new(-0.2f, -0.2f), new(0.2f, -0.2f), new(-0.2f, 0.2f), new(0.2f, 0.2f)];

    private static readonly SKPoint[] ScatterSpots =
        [new(-0.24f, -0.18f), new(0.2f, -0.26f), new(0.02f, 0.02f), new(-0.2f, 0.24f), new(0.25f, 0.18f)];

    private readonly SKCanvas _canvas;
    private readonly int _size;
    private readonly int _artPixelsPerCell;
    private readonly Dictionary<string, SKImage> _images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SKPaint> _textures = new(StringComparer.Ordinal);

    public ArtBrush(SKCanvas canvas, int cellSize, int artPixelsPerCell)
    {
        _canvas = canvas;
        _size = cellSize;
        _artPixelsPerCell = artPixelsPerCell;
    }

    /// <summary>A imagem na escala do mapa.</summary>
    public SKImage Image(string file)
    {
        if (!_images.TryGetValue(file, out var image))
            _images[file] = image = PngRenderer.LoadScaled(
                file, File.ReadAllBytes(file), _size, _artPixelsPerCell);
        return image;
    }

    /// <summary>A imagem inteira, no tamanho do arquivo: para recortar pedaços dela.</summary>
    public SKImage Source(string file)
    {
        var key = "src|" + file;
        if (!_images.TryGetValue(key, out var image))
        {
            using var data = SKData.CreateCopy(File.ReadAllBytes(file));
            using var bitmap = SKBitmap.Decode(data)
                ?? throw new InvalidDataException($"Não consegui abrir a imagem {file}.");
            _images[key] = image = SKImage.FromBitmap(bitmap);
        }
        return image;
    }

    /// <summary>A imagem com o lado maior medindo <paramref name="cells"/> células, seja qual for a arte.</summary>
    public SKImage Sized(string file, float cells)
    {
        var key = $"{cells}|{file}";
        if (!_images.TryGetValue(key, out var image))
        {
            var bytes = File.ReadAllBytes(file);
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data)
                ?? throw new InvalidDataException($"Não consegui abrir a imagem {file}.");
            var side = Math.Max(codec.Info.Width, codec.Info.Height);
            _images[key] = image = PngRenderer.LoadScaled(
                file, bytes, _size, Math.Max(1, (int)Math.Round(side / cells)));
        }
        return image;
    }

    /// <summary>
    /// Pintura que repete a textura a partir do canto do mapa, para áreas vizinhas emendarem.
    /// </summary>
    public SKPaint Texture(string file)
    {
        if (!_textures.TryGetValue(file, out var paint))
        {
            using var shader = SKShader.CreateImage(Image(file), SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
            _textures[file] = paint = new SKPaint { IsAntialias = false, Shader = shader };
        }
        return paint;
    }

    public void DrawCentered(SKImage image, float centerX, float centerY, float degrees)
    {
        _canvas.Save();
        _canvas.Translate(centerX, centerY);
        _canvas.RotateDegrees(degrees);
        _canvas.DrawImage(
            image, MathF.Round(-image.Width / 2f), MathF.Round(-image.Height / 2f),
            new SKSamplingOptions(SKFilterMode.Linear));
        _canvas.Restore();
    }

    public void DrawTrap(TrapArt art, float centerX, float centerY)
    {
        switch (art.Layout)
        {
            case TrapLayout.Pool:
                DrawPool(art.File, centerX, centerY);
                break;

            case TrapLayout.Fit:
                DrawCentered(Sized(art.File, 0.95f), centerX, centerY, 0);
                break;

            case TrapLayout.SpikePit:
                var inner = _size * 0.9f;
                using (var pit = new SKPaint { IsAntialias = true, Color = new SKColor(28, 19, 12) })
                    _canvas.DrawRoundRect(
                        SKRect.Create(centerX - inner / 2, centerY - inner / 2, inner, inner),
                        _size * 0.12f, _size * 0.12f, pit);
                // A estaca ocupa só o meio da imagem, por isso cada cópia é maior que um quarto da célula.
                foreach (var spot in PitSpots)
                    DrawCentered(Sized(art.File, 0.8f), centerX + spot.X * _size, centerY + spot.Y * _size, 0);
                break;

            case TrapLayout.Scatter:
                for (var i = 0; i < ScatterSpots.Length; i++)
                    DrawCentered(
                        Image(art.File), centerX + ScatterSpots[i].X * _size,
                        centerY + ScatterSpots[i].Y * _size, i * 67);
                break;

            case TrapLayout.Layered:
                for (var layer = 0; layer < 3; layer++)
                    DrawCentered(Sized(art.File, 1.25f), centerX, centerY, layer * 120);
                break;

            default:
                DrawCentered(Image(art.File), centerX, centerY, 0);
                break;
        }
    }

    /// <summary>Acima disto a arte é só esticada, para uma peça enorme não gastar memória demais.</summary>
    private const float MaxPreparedCells = 6;

    /// <summary>Uma peça só (círculo mágico, explosão, rede) do tamanho do grupo, sem passar do chão.</summary>
    /// <param name="center">Em pixels.</param>
    /// <param name="cells">O lado da peça, em quadrados.</param>
    /// <param name="floor">O chão do mapa, em pixels.</param>
    public void DrawGrown(TrapArt art, SKPoint center, float cells, SKPath floor)
    {
        var image = Sized(art.File, Math.Min(cells, MaxPreparedCells));
        var scale = cells * _size / Math.Max(image.Width, image.Height);
        float width = image.Width * scale, height = image.Height * scale;

        _canvas.Save();
        _canvas.ClipPath(floor, SKClipOperation.Intersect, antialias: true);
        _canvas.DrawImage(
            image, SKRect.Create(center.X - width / 2, center.Y - height / 2, width, height),
            new SKSamplingOptions(SKFilterMode.Linear));
        _canvas.Restore();
    }

    /// <summary>
    /// Desenha de uma vez várias armadilhas do mesmo tipo que se tocam, como uma área contínua.
    /// </summary>
    /// <param name="centers">Os centros, em pixels.</param>
    /// <param name="links">Os pares vizinhos, como posições em <paramref name="centers"/>.</param>
    public void DrawSpread(TrapArt art, IReadOnlyList<SKPoint> centers, IReadOnlyList<(int A, int B)> links)
    {
        if (centers.Count == 1)
        {
            DrawTrap(art, centers[0].X, centers[0].Y);
            return;
        }

        switch (art.Layout)
        {
            case TrapLayout.Pool:
            {
                using var area = Area(centers, links, 0.86f);
                DrawLiquid(art.File, area);
                break;
            }

            case TrapLayout.MetalPit:
            case TrapLayout.WoodPit:
            {
                using var area = Area(centers, links, 0.9f);
                DrawHole(area, art.Layout == TrapLayout.WoodPit
                    ? new SKColor(112, 74, 40)
                    : new SKColor(96, 96, 104));
                break;
            }

            case TrapLayout.SpikePit:
            {
                using var area = Area(centers, links, 0.9f);
                using (var pit = new SKPaint { IsAntialias = true, Color = new SKColor(28, 19, 12) })
                    _canvas.DrawPath(area, pit);

                // Estacas numa malha regular que cobre a área toda.
                var spike = Sized(art.File, 0.8f);
                var step = _size * 0.4f;
                var bounds = area.Bounds;
                var origin = new SKPoint(centers[0].X - _size * 0.2f, centers[0].Y - _size * 0.2f);
                var firstX = origin.X + MathF.Floor((bounds.Left - origin.X) / step) * step;
                var firstY = origin.Y + MathF.Floor((bounds.Top - origin.Y) / step) * step;
                for (var y = firstY; y <= bounds.Bottom; y += step)
                    for (var x = firstX; x <= bounds.Right; x += step)
                        if (WellInside(area, x, y, _size * 0.15f)) DrawCentered(spike, x, y, 0);
                break;
            }

            default:
            {
                // Carimbos em cada ponto e no meio do caminho entre vizinhos, para não sobrar falha.
                var stamps = centers.Concat(links.Select(l => new SKPoint(
                    (centers[l.A].X + centers[l.B].X) / 2, (centers[l.A].Y + centers[l.B].Y) / 2))).ToList();
                for (var i = 0; i < stamps.Count; i++)
                {
                    if (art.Layout == TrapLayout.AsIs)
                        DrawCentered(Image(art.File), stamps[i].X, stamps[i].Y, i * 97 % 360); // sem repetir o desenho
                    else
                        DrawTrap(art, stamps[i].X, stamps[i].Y);
                }
                break;
            }
        }
    }

    /// <summary>Um quadrado arredondado em cada centro, com pontes entre os vizinhos, tudo num contorno só.</summary>
    private SKPath Area(IReadOnlyList<SKPoint> centers, IReadOnlyList<(int A, int B)> links, float cells)
    {
        float side = _size * cells, corner = _size * 0.22f, half = side / 2;
        var area = new SKPath();

        void Add(SKPath piece)
        {
            var joined = area.Op(piece, SKPathOp.Union)
                ?? throw new InvalidOperationException("Não foi possível juntar as armadilhas.");
            area.Dispose();
            area = joined;
        }

        foreach (var c in centers)
        {
            using var builder = new SKPathBuilder();
            builder.AddRoundRect(SKRect.Create(c.X - half, c.Y - half, side, side), corner, corner);
            using var square = builder.Detach();
            Add(square);
        }

        foreach (var (a, b) in links)
        {
            SKPoint from = centers[a], to = centers[b];
            var length = SKPoint.Distance(from, to);
            if (length < 1) continue;
            float acrossX = -(to.Y - from.Y) / length * half, acrossY = (to.X - from.X) / length * half;
            using var builder = new SKPathBuilder();
            builder.AddPoly(
            [
                new(from.X + acrossX, from.Y + acrossY), new(to.X + acrossX, to.Y + acrossY),
                new(to.X - acrossX, to.Y - acrossY), new(from.X - acrossX, from.Y - acrossY),
            ], close: true);
            using var bridge = builder.Detach();
            Add(bridge);
        }
        return area;
    }

    private static bool WellInside(SKPath area, float x, float y, float margin) =>
        area.Contains(x, y) && area.Contains(x - margin, y) && area.Contains(x + margin, y) &&
        area.Contains(x, y - margin) && area.Contains(x, y + margin);

    /// <summary>Um buraco no chão cheio da textura, com cantos arredondados e borda escura.</summary>
    private void DrawPool(string texture, float centerX, float centerY)
    {
        using var area = Area([new SKPoint(centerX, centerY)], [], 0.86f);
        DrawLiquid(texture, area);
    }

    /// <summary>Um buraco fundo, com uma borda da cor do material do alçapão.</summary>
    private void DrawHole(SKPath area, SKColor frame)
    {
        using (var dark = new SKPaint { IsAntialias = true, Color = new SKColor(8, 6, 6) })
            _canvas.DrawPath(area, dark);

        using var rim = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeWidth = Math.Max(2f, _size * 0.18f),
            Color = new SKColor(18, 12, 8),
        };
        _canvas.DrawPath(area, rim);
        rim.StrokeWidth = Math.Max(1f, _size * 0.1f);
        rim.Color = frame;
        _canvas.DrawPath(area, rim);
    }

    private void DrawLiquid(string texture, SKPath area)
    {
        using var fill = Texture(texture).Clone();
        fill.IsAntialias = true;
        _canvas.DrawPath(area, fill);

        using var rim = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1.5f, _size * 0.08f),
            StrokeJoin = SKStrokeJoin.Round,
            Color = new SKColor(20, 14, 10, 235),
        };
        _canvas.DrawPath(area, rim);
    }

    public void Dispose()
    {
        foreach (var paint in _textures.Values) paint.Dispose();
        foreach (var image in _images.Values) image.Dispose();
    }
}
