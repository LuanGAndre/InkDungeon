using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// Desenha o mapa como battlemap em PNG, com grade de uma célula por quadrado.
/// O terreno usa o tileset, se houver, ou cores chapadas; as criaturas usam os tokens.
/// </summary>
public static class PngRenderer
{
    /// <summary>Escala da arte da Forgotten Adventures: 400 pixels de imagem = 1 célula.</summary>
    public const int ArtPixelsPerCell = 400;

    public const int DefaultCellSize = 32;

    /// <summary>Com tokens ou tileset, as células são maiores para a arte continuar legível.</summary>
    public const int DefaultTokenCellSize = 64;

    internal static readonly SKColor Void = new(18, 17, 22);
    private static readonly SKColor Wall = new(58, 54, 62);
    private static readonly SKColor WallEdge = new(40, 37, 44);
    private static readonly SKColor Floor = new(214, 203, 180);
    private static readonly SKColor Corridor = new(190, 180, 160);
    private static readonly SKColor GridLine = new(168, 157, 136);
    private static readonly SKColor Door = new(120, 74, 38);
    private static readonly SKColor Entrance = new(46, 140, 78);
    private static readonly SKColor Exit = new(52, 104, 190);
    private static readonly SKColor Treasure = new(222, 168, 30);
    private static readonly SKColor Trap = new(190, 44, 44);

    /// <param name="creatures">Criaturas a desenhar por cima do mapa; exige <paramref name="images"/>.</param>
    /// <param name="tileset">Arte do terreno. Null desenha tudo em cores chapadas.</param>
    public static void Save(
        Dungeon dungeon, string path, int cellSize = DefaultCellSize,
        IReadOnlyList<PlacedCreature>? creatures = null, ITokenImageSource? images = null,
        Tileset? tileset = null)
    {
        // Desenha tudo antes de criar o arquivo, para um erro não deixar um PNG pela metade.
        using var png = Render(dungeon, cellSize, creatures, images, tileset);
        using var file = File.Create(path);
        png.SaveTo(file);
    }

    /// <inheritdoc cref="Save(Dungeon, string, int, IReadOnlyList{PlacedCreature}?, ITokenImageSource?, Tileset?)"/>
    public static void Save(
        Dungeon dungeon, Stream output, int cellSize = DefaultCellSize,
        IReadOnlyList<PlacedCreature>? creatures = null, ITokenImageSource? images = null,
        Tileset? tileset = null)
    {
        using var png = Render(dungeon, cellSize, creatures, images, tileset);
        png.SaveTo(output);
    }

    private static SKData Render(
        Dungeon dungeon, int cellSize, IReadOnlyList<PlacedCreature>? creatures, ITokenImageSource? images,
        Tileset? tileset)
    {
        if (cellSize < 8) throw new ArgumentOutOfRangeException(nameof(cellSize), "Use pelo menos 8 pixels por célula.");
        if (creatures is { Count: > 0 } && images is null) throw new ArgumentNullException(nameof(images));

        var width = (long)dungeon.Width * cellSize;
        var height = (long)dungeon.Height * cellSize;
        if (width > int.MaxValue / 4 || height > int.MaxValue / 4 || width * height > int.MaxValue / 4)
            throw new ArgumentOutOfRangeException(nameof(cellSize), "A imagem ficaria grande demais; use células menores.");

        using var bitmap = new SKBitmap(new SKImageInfo((int)width, (int)height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            if (tileset is null)
            {
                using var paint = new SKPaint { IsAntialias = false };
                for (var y = 0; y < dungeon.Height; y++)
                    for (var x = 0; x < dungeon.Width; x++)
                        DrawFlatCell(canvas, paint, dungeon, x, y, cellSize);
            }
            else
            {
                using var painter = new TilesetPainter(canvas, dungeon, tileset, cellSize);
                painter.Paint();
            }

            if (creatures is { Count: > 0 }) DrawCreatures(canvas, creatures, images!, cellSize);
        }

        return bitmap.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Não foi possível codificar o PNG.");
    }

    // ---------- Terreno em cores chapadas (também a reserva do tileset) ----------

    private static void DrawFlatCell(SKCanvas canvas, SKPaint paint, Dungeon dungeon, int cx, int cy, int size)
    {
        if (dungeon[cx, cy] == Tile.Wall)
        {
            DrawFlatWall(canvas, paint, dungeon, cx, cy, size);
            return;
        }

        // Piso com a linha da grade nas bordas direita e de baixo.
        int px = cx * size, py = cy * size;
        FillRect(canvas, paint, px, py, size, size, GridLine);
        FillRect(canvas, paint, px, py, size - 1, size - 1, GroundColor(dungeon, cx, cy));

        DrawFlatIcon(canvas, paint, dungeon, cx, cy, size);
    }

    internal static SKColor GroundColor(Dungeon dungeon, int x, int y) =>
        dungeon.IsRoomGround(x, y) ? Floor : Corridor;

    internal static void DrawFlatWall(SKCanvas canvas, SKPaint paint, Dungeon dungeon, int cx, int cy, int size)
    {
        int px = cx * size, py = cy * size;
        if (!dungeon.IsVisibleWall(cx, cy))
        {
            FillRect(canvas, paint, px, py, size, size, Void);
            return;
        }
        FillRect(canvas, paint, px, py, size, size, WallEdge);
        FillRect(canvas, paint, px + 1, py + 1, size - 2, size - 2, Wall);
    }

    /// <summary>A porta atravessa o corredor: deitada se as paredes estão dos lados, em pé se acima e abaixo.</summary>
    internal static bool IsDoorLyingFlat(Dungeon dungeon, int x, int y) =>
        !dungeon.IsWalkable(x - 1, y) && !dungeon.IsWalkable(x + 1, y);

    internal static void DrawFlatIcon(SKCanvas canvas, SKPaint paint, Dungeon dungeon, int cx, int cy, int size)
    {
        int px = cx * size, py = cy * size;
        var tile = dungeon[cx, cy];
        if (tile != Tile.Door)
        {
            DrawMarker(canvas, paint, tile, px + size / 2f, py + size / 2f, size);
            return;
        }

        if (IsDoorLyingFlat(dungeon, cx, cy)) FillRect(canvas, paint, px, py + size / 3, size, size / 3, Door);
        else FillRect(canvas, paint, px + size / 3, py, size / 3, size, Door);
    }

    /// <summary>O ícone de cor chapada de um objeto, centrado num ponto qualquer (em pixels).</summary>
    internal static void DrawMarker(
        SKCanvas canvas, SKPaint paint, Tile tile, float centerX, float centerY, int size)
    {
        int px = (int)Math.Round(centerX - size / 2f), py = (int)Math.Round(centerY - size / 2f);
        var m = size / 5; // margem dos ícones
        switch (tile)
        {
            case Tile.Entrance:
                DrawStairs(canvas, paint, px, py, size, Entrance);
                break;

            case Tile.Exit:
                DrawStairs(canvas, paint, px, py, size, Exit);
                break;

            case Tile.Treasure:
                FillDiamond(canvas, paint, px + size / 2, py + size / 2, size / 2 - m, Treasure);
                break;

            case Tile.Trap:
                DrawCross(canvas, paint, px + m, py + m, size - 2 * m, Math.Max(2, size / 10), Trap);
                break;
        }
    }

    /// <summary>Degraus: faixas horizontais que encurtam de baixo para cima.</summary>
    private static void DrawStairs(SKCanvas canvas, SKPaint paint, int px, int py, int size, SKColor color)
    {
        const int steps = 4;
        var m = size / 6;
        var stepHeight = (size - 2 * m) / steps;
        var fullWidth = size - 2 * m;

        for (var i = 0; i < steps; i++)
        {
            var width = fullWidth * (i + 1) / steps;
            FillRect(canvas, paint, px + m, py + m + i * stepHeight, width, Math.Max(1, stepHeight - 1), color);
        }
    }

    private static void FillRect(SKCanvas canvas, SKPaint paint, int x, int y, int w, int h, SKColor color)
    {
        if (w <= 0 || h <= 0) return;
        paint.Color = color;
        canvas.DrawRect(SKRect.Create(x, y, w, h), paint);
    }

    private static void FillDiamond(SKCanvas canvas, SKPaint paint, int centerX, int centerY, int radius, SKColor color)
    {
        for (var dy = -radius; dy <= radius; dy++)
        {
            var half = radius - Math.Abs(dy);
            FillRect(canvas, paint, centerX - half, centerY + dy, 2 * half + 1, 1, color);
        }
    }

    private static void DrawCross(SKCanvas canvas, SKPaint paint, int x, int y, int size, int thickness, SKColor color)
    {
        for (var i = 0; i < size; i++)
        {
            FillRect(canvas, paint, x + i, y + i, thickness, 1, color);
            FillRect(canvas, paint, x + size - 1 - i, y + i, thickness, 1, color);
        }
    }

    // ---------- Criaturas ----------

    private static void DrawCreatures(
        SKCanvas canvas, IReadOnlyList<PlacedCreature> creatures, ITokenImageSource images, int cellSize)
    {
        // Cada imagem é reduzida uma vez só, mesmo que a criatura apareça várias vezes.
        var scaled = new Dictionary<string, SKImage>(StringComparer.Ordinal);
        try
        {
            foreach (var token in creatures.Select(c => c.Token))
                if (!scaled.ContainsKey(token.RelativePath))
                    scaled[token.RelativePath] = LoadScaled(
                        token.RelativePath, images.ReadImage(token), cellSize, ArtPixelsPerCell);

            // A arte maior vai por baixo, para asas e armas não esconderem os vizinhos menores.
            var backToFront = creatures
                .OrderByDescending(c => (long)scaled[c.Token.RelativePath].Width * scaled[c.Token.RelativePath].Height)
                .ThenBy(c => c.Y)
                .ThenBy(c => c.X);

            foreach (var creature in backToFront)
            {
                var art = scaled[creature.Token.RelativePath];

                // A arte fica centrada na área ocupada e pode passar dela (ScaleNNN no nome).
                var half = creature.Token.Footprint / 2f;
                var left = MathF.Round((creature.X + half) * cellSize - art.Width / 2f);
                var top = MathF.Round((creature.Y + half) * cellSize - art.Height / 2f);
                // A imagem já está no tamanho final e em posição inteira: nada é reamostrado aqui.
                canvas.DrawImage(art, left, top, new SKSamplingOptions(SKFilterMode.Nearest));
            }
        }
        finally
        {
            foreach (var image in scaled.Values) image.Dispose();
        }
    }

    // ---------- Imagens ----------

    /// <summary>
    /// Abre uma imagem e leva para a escala do mapa. Reduzir de uma vez perderia pixels e serrilharia,
    /// então a imagem cai pela metade enquanto dá, e o último passo usa um filtro cúbico.
    /// </summary>
    /// <param name="name">Nome do arquivo, para a mensagem de erro.</param>
    /// <param name="artPixelsPerCell">Quantos pixels da imagem equivalem a uma célula.</param>
    internal static SKImage LoadScaled(string name, byte[] file, int cellSize, int artPixelsPerCell)
    {
        var current = Decode(name, file);
        try
        {
            var width = ScaledLength(current.Width, cellSize, artPixelsPerCell);
            var height = ScaledLength(current.Height, cellSize, artPixelsPerCell);

            while (current.Width / 2 >= width && current.Height / 2 >= height)
                Replace(ref current, current.Width / 2, current.Height / 2, new SKSamplingOptions(SKFilterMode.Linear));

            if (current.Width != width || current.Height != height)
                Replace(ref current, width, height, new SKSamplingOptions(SKCubicResampler.Mitchell));

            return SKImage.FromBitmap(current)
                ?? throw new InvalidOperationException($"Falha ao preparar a imagem {name}.");
        }
        finally
        {
            current.Dispose();
        }
    }

    private static SKBitmap Decode(string name, byte[] file)
    {
        var failure = $"Não consegui abrir a imagem {name}.";
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException(failure);

        // Alfa pré-multiplicado evita franjas escuras ou coloridas nas bordas transparentes.
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        return SKBitmap.Decode(codec, info) ?? throw new InvalidDataException(failure);
    }

    private static int ScaledLength(int artPixels, int cellSize, int artPixelsPerCell) =>
        Math.Max(1, (int)Math.Round(artPixels * (double)cellSize / artPixelsPerCell));

    private static void Replace(ref SKBitmap bitmap, int width, int height, SKSamplingOptions sampling)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var resized = bitmap.Resize(info, sampling)
            ?? throw new InvalidOperationException("Falha ao redimensionar uma imagem.");
        bitmap.Dispose();
        bitmap = resized;
    }
}
