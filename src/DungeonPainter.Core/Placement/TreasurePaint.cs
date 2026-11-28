using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>Como a prévia pinta um tesouro.</summary>
internal enum TreasureLook
{
    Art,

    /// <summary>"Losango dourado": cores chapadas mesmo com arte.</summary>
    Diamond,

    /// <summary>Ficou dentro da rocha: aparece só na tela de desenho.</summary>
    Hidden,
}

// A pintura: o ouro vai por baixo das paredes, recortado onde se vê, com uma sombra só; os baús em cima
// delas, cada um com a sua; as joias e os enfeites por último. O que faltar na pasta da arte vira cor
// chapada (o ouro e os baús) ou fica de fora (os enfeites).
public sealed partial class TreasurePiece
{
    private IReadOnlyList<PieceLayer>? _layers;

    internal TreasureLook Look { get; init; }

    /// <summary>Os baús como foram postos, na ordem de <see cref="Chests"/>.</summary>
    internal IReadOnlyList<TreasurePlacedChest> Placed { get; init; } = [];

    /// <summary>As imagens da peça, de baixo para cima.</summary>
    internal IReadOnlyList<TreasureStamp> Stamps { get; init; } = [];

    /// <summary>Contornos que, somados, dizem até onde o ouro pode aparecer.</summary>
    internal IReadOnlyList<IReadOnlyList<Vec2>> GoldArea { get; init; } = [];

    public override IReadOnlyList<PieceLayer> PaintLayers => _layers ??=
        Flat.Select(p => p.Layer ?? Layer).Concat(Stamps.Select(s => s.Layer)).Append(Layer)
            .Distinct().Order().ToList();

    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        if (Look == TreasureLook.Hidden) return;
        if (context.Tileset is null || Look == TreasureLook.Diamond)
        {
            base.Paint(context, layer);
            return;
        }
        if (Stamps.Count == 0)
        {
            PaintPlain(context, layer);
            return;
        }
        switch (layer)
        {
            case PieceLayer.Gold:
                PaintGold(context);
                break;
            case PieceLayer.Chest:
            case PieceLayer.Perched:
                PaintChests(context, layer);
                break;
            case PieceLayer.Ornament:
                foreach (var stamp in Stamps.Where(s => s.Layer == PieceLayer.Ornament))
                    if (context.ArtFile(stamp.Art) is { } file) DrawShadowed(context, file, stamp, 0.8f);
                break;
        }
    }

    private void PaintGold(PaintContext context)
    {
        var gold = Stamps.Where(s => s.Layer == PieceLayer.Gold)
            .Select(s => (Stamp: s, File: context.ArtFile(s.Art))).ToList();
        if (gold.Count == 0) return;
        if (gold.All(g => g.File is null))
        {
            base.Paint(context, PieceLayer.Gold);
            return;
        }

        using var builder = new SKPathBuilder(); // os contornos giram no mesmo sentido: o preenchimento soma
        foreach (var outline in GoldArea) builder.AddPoly(outline.Select(context.Pixels).ToArray(), close: true);
        using var area = builder.Detach();
        var bounds = area.Bounds;
        bounds.Inflate(context.Cell * 0.3f, context.Cell * 0.3f);

        context.Canvas.Save();
        context.Canvas.ClipPath(context.Floor, SKClipOperation.Intersect, antialias: true);
        using (var filter = Shadow(context.Cell, 1))
        using (var paint = new SKPaint { ImageFilter = filter })
        {
            context.Canvas.SaveLayer(bounds, paint);
            context.Canvas.ClipPath(area, SKClipOperation.Intersect, antialias: true);
            foreach (var (stamp, file) in gold)
                if (file is not null) Draw(context, file, stamp);
            context.Canvas.Restore();
        }
        context.Canvas.Restore();
    }

    private void PaintChests(PaintContext context, PieceLayer layer)
    {
        var every = Stamps.Where(s => s.Layer is PieceLayer.Chest or PieceLayer.Perched).ToList();
        var chests = every.Where(s => s.Layer == layer).ToList();
        var files = chests.Select(s => context.ArtFile(s.Art)).ToList();
        if (files.All(f => f is not null))
        {
            for (var i = 0; i < chests.Count; i++) DrawShadowed(context, files[i]!, chests[i], 1.25f);
            return;
        }

        // Sem a arte do estilo: a imagem de baú do tileset, no lugar e no tamanho de cada baú...
        if (context.Tileset!.ImageFor(Tile.Treasure) is not { } custom)
        {
            base.Paint(context, layer); // ...ou, sem nenhuma, as cores chapadas.
            return;
        }
        var image = context.Brush.Image(custom);
        for (var i = 0; i < Chests.Count; i++)
        {
            if (every[i].Layer != layer) continue;
            var box = Chests[i];
            var at = context.Pixels(box.Center);
            context.Canvas.Save();
            if (every[i].ClipToFloor) context.Canvas.ClipPath(context.Floor, SKClipOperation.Intersect, antialias: true);
            context.Canvas.Translate(at.X, at.Y);
            context.Canvas.Scale((float)(box.Width / 0.8)); // um baú sozinho (0,8) sai no tamanho natural
            context.Brush.DrawCentered(image, 0, 0, (float)box.AngleDeg);
            context.Canvas.Restore();
        }
    }

    /// <summary>Uma peça sem arte própria (o que sobrou de um arrumador): o baú do tileset.</summary>
    private void PaintPlain(PaintContext context, PieceLayer layer)
    {
        if (layer != PieceLayer.Chest)
        {
            base.Paint(context, layer);
            return;
        }
        var at = context.Pixels(Center);
        if (context.Tileset!.ImageFor(Tile.Treasure) is { } art)
            context.Brush.DrawCentered(context.Brush.Image(art), at.X, at.Y, 0);
        else
        {
            using var paint = new SKPaint { IsAntialias = false };
            PngRenderer.DrawMarker(context.Canvas, paint, Tile.Treasure, at.X, at.Y, context.Cell);
        }
    }

    private static SKImageFilter Shadow(int cell, float strength) => SKImageFilter.CreateDropShadow(
        0.03f * cell * strength, 0.055f * cell * strength, 0.04f * cell * strength, 0.04f * cell * strength,
        new SKColor(0, 0, 0, 150));

    /// <summary>A sombra sai da camada inteira, já girada: a luz fica sempre do mesmo lado.</summary>
    private static void DrawShadowed(PaintContext context, string file, TreasureStamp stamp, float strength)
    {
        var at = context.Pixels(stamp.At);
        var reach = (float)(stamp.Cells * stamp.Scale * 0.75 + 0.25) * context.Cell; // camada justa: bem mais rápido
        context.Canvas.Save();
        if (stamp.ClipToFloor) context.Canvas.ClipPath(context.Floor, SKClipOperation.Intersect, antialias: true);
        using (var filter = Shadow(context.Cell, strength))
        using (var paint = new SKPaint { ImageFilter = filter })
        {
            context.Canvas.SaveLayer(SKRect.Create(at.X - reach, at.Y - reach, 2 * reach, 2 * reach), paint);
            Draw(context, file, stamp);
            context.Canvas.Restore();
        }
        context.Canvas.Restore();
    }

    /// <summary>
    /// A imagem já preparada no tamanho certo (ampliar na hora borraria). As escalas vão em passos de
    /// 1/16 (no máximo 3% de diferença): cada tamanho novo abre e reduz o arquivo outra vez.
    /// </summary>
    private static void Draw(PaintContext context, string file, TreasureStamp stamp)
    {
        var scale = Math.Max(1.0 / 16, Math.Round(stamp.Scale * 16) / 16);
        var image = context.Brush.Sized(file, (float)(stamp.Cells * scale));
        var at = context.Pixels(stamp.At);
        context.Brush.DrawCentered(image, at.X, at.Y, (float)stamp.AngleDeg);
    }
}
