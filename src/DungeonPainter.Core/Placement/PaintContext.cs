using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>O que cada peça precisa para se pintar com a arte, num mapa de uma imagem.</summary>
internal sealed class PaintContext : IDisposable
{
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);

    public PaintContext(
        SKCanvas canvas, ArtBrush brush, FreeSketch sketch, Tileset? tileset, int cell, PlacementOptions options)
    {
        Canvas = canvas;
        Brush = brush;
        Sketch = sketch;
        Tileset = tileset;
        Cell = cell;
        Options = options;
        Floor = new SKPath();
        sketch.Geometry.Floor.Transform(SKMatrix.CreateScale(cell, cell), Floor);
    }

    public SKCanvas Canvas { get; }
    public ArtBrush Brush { get; }
    public FreeSketch Sketch { get; }

    /// <summary>Null no modo de cores simples.</summary>
    public Tileset? Tileset { get; }

    /// <summary>Pixels por célula.</summary>
    public int Cell { get; }

    public PlacementOptions Options { get; }

    /// <summary>Todo o chão, em pixels.</summary>
    public SKPath Floor { get; }

    /// <summary>Arquivos do catálogo que foram pedidos e não existem na pasta da arte.</summary>
    public IReadOnlyCollection<string> Missing => _missing;

    public SKPoint Pixels(Vec2 at) => new((float)(at.X * Cell), (float)(at.Y * Cell));
    public float Pixels(double cells) => (float)(cells * Cell);

    /// <summary>
    /// O arquivo de um caminho do catálogo ("1|Combat/...", "3|!Effects/..."), na pasta da arte; null
    /// sem arte ou sem o arquivo.
    /// </summary>
    public string? ArtFile(string catalogPath)
    {
        if (Tileset is null) return null;
        var file = Tileset.ArtFile(catalogPath);
        if (file is null && Tileset.HasArtFolder) _missing.Add(catalogPath);
        return file;
    }

    /// <summary>A imagem do catálogo na escala do mapa (200 pixels da arte por célula); null sem ela.</summary>
    public SKImage? Art(string catalogPath) => ArtFile(catalogPath) is { } file ? Brush.Image(file) : null;

    public SKPath ToPixels(IReadOnlyList<Vec2> contour)
    {
        using var builder = new SKPathBuilder();
        builder.AddPoly(contour.Select(Pixels).ToArray(), close: true);
        return builder.Detach();
    }

    private static bool OnFloorOnly(PieceLayer layer) =>
        layer is PieceLayer.Decal or PieceLayer.Area or PieceLayer.Pit or PieceLayer.Gold or PieceLayer.Veil;

    private bool _layerReady;

    /// <summary>
    /// No modo de cores simples, prepara uma camada inteira de uma vez, como a tela de desenho: um
    /// recorte pelo chão só (recortar peça a peça é lento num mapa grande) e, em teia e gás, a camada
    /// toda translúcida (sobreposições não escurecem). Feche com <see cref="EndFlatLayer"/>.
    /// </summary>
    /// <returns>O que <see cref="EndFlatLayer"/> pede.</returns>
    public int BeginFlatLayer(PieceLayer layer)
    {
        var saved = Canvas.Save();
        if (OnFloorOnly(layer)) Canvas.ClipPath(Floor, SKClipOperation.Intersect, antialias: true);
        if (layer == PieceLayer.Veil) SaveVeil();
        _layerReady = true;
        return saved;
    }

    public void EndFlatLayer(int saved)
    {
        _layerReady = false;
        Canvas.RestoreToCount(saved);
    }

    private void SaveVeil()
    {
        using var veil = new SKPaint { Color = SKColors.Black.WithAlpha(FlatPalette.VeilAlpha) };
        Canvas.SaveLayer(veil);
    }

    /// <summary>Pinta as partes chapadas de uma camada da peça.</summary>
    public void PaintFlat(Piece piece, PieceLayer layer)
    {
        var parts = piece.Flat.Where(p => (p.Layer ?? piece.Layer) == layer).ToList();
        if (parts.Count == 0) return;

        var saved = Canvas.Save();
        if (!_layerReady)
        {
            if (OnFloorOnly(layer)) Canvas.ClipPath(Floor, SKClipOperation.Intersect, antialias: true);
            if (layer == PieceLayer.Veil) SaveVeil();
        }
        using var edge = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round,
            StrokeWidth = Math.Max(2f, Cell * 0.12f), Color = FlatPalette.Edge,
        };
        using var fill = new SKPaint { IsAntialias = true };
        foreach (var part in parts)
        {
            fill.Color = FlatPalette.Of(part.Role, part.Kind);
            var paths = part.Contours.Where(c => c.Count >= 3).Select(ToPixels).ToList();
            // O contorno vai primeiro e a cor, opaca, por cima: das linhas sobra só a de fora.
            if (part.Outlined) paths.ForEach(p => Canvas.DrawPath(p, edge));
            paths.ForEach(p => Canvas.DrawPath(p, fill));
            paths.ForEach(p => p.Dispose());
        }
        Canvas.RestoreToCount(saved);
    }

    /// <summary>O X vermelho: um tipo sem arte, num mapa com arte.</summary>
    public void Cross(Vec2 at)
    {
        using var paint = new SKPaint { IsAntialias = false };
        var center = Pixels(at);
        PngRenderer.DrawMarker(Canvas, paint, Tile.Trap, center.X, center.Y, Cell);
    }

    public void Dispose() => Floor.Dispose();
}
