using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// Desenha o terreno com a arte do tileset, em camadas: rocha e piso, grade, paredes e objetos.
/// As paredes são faixas finas sobre as linhas da grade, no limite entre o andável e a rocha,
/// então todo quadrado de piso continua inteiro.
/// </summary>
internal sealed class TilesetPainter : IDisposable
{
    private static readonly SKColor GridOverArt = new(0, 0, 0, 70);

    private readonly SKCanvas _canvas;
    private readonly Dungeon _dungeon;
    private readonly Tileset _tileset;
    private readonly int _size;
    private readonly SKPaint _paint = new() { IsAntialias = false };
    private readonly ArtBrush _brush;

    public TilesetPainter(SKCanvas canvas, Dungeon dungeon, Tileset tileset, int cellSize)
    {
        _canvas = canvas;
        _dungeon = dungeon;
        _tileset = tileset;
        _size = cellSize;
        _brush = new ArtBrush(canvas, cellSize, tileset.PixelsPerCell);
    }

    public void Paint()
    {
        PaintGround();
        if (_tileset.ShowGrid) PaintGrid();
        if (_tileset.Walls is { } walls) PaintWalls(walls);
        PaintProps();
    }

    private void PaintGround()
    {
        for (var y = 0; y < _dungeon.Height; y++)
        {
            for (var x = 0; x < _dungeon.Width; x++)
            {
                var rect = SKRect.Create(x * _size, y * _size, _size, _size);
                var tile = _dungeon[x, y];

                if (tile == Tile.Wall)
                {
                    if (_tileset.ImageFor(Tile.Wall) is { } rock)
                    {
                        _canvas.DrawRect(rect, _brush.Texture(rock));
                        Fill(rect, new SKColor(0, 0, 0, (byte)Math.Round(_tileset.BackgroundShade * 255)));
                    }
                    else if (_tileset.Walls is not null)
                    {
                        Fill(rect, PngRenderer.Void);
                    }
                    else
                    {
                        PngRenderer.DrawFlatWall(_canvas, _paint, _dungeon, x, y, _size);
                    }
                    continue;
                }

                var ground = _dungeon.IsRoomGround(x, y) ? Tile.Floor : Tile.Corridor;
                if (_tileset.ImageFor(ground) is { } floor) _canvas.DrawRect(rect, _brush.Texture(floor));
                else Fill(rect, PngRenderer.GroundColor(_dungeon, x, y));
            }
        }
    }

    private void PaintGrid()
    {
        for (var y = 0; y < _dungeon.Height; y++)
        {
            for (var x = 0; x < _dungeon.Width; x++)
            {
                if (!_dungeon.IsWalkable(x, y)) continue;
                // Linhas nas bordas direita e de baixo.
                Fill(SKRect.Create((x + 1) * _size - 1, y * _size, 1, _size), GridOverArt);
                Fill(SKRect.Create(x * _size, (y + 1) * _size - 1, _size - 1, 1), GridOverArt);
            }
        }
    }

    // ---------- Paredes ----------

    [Flags]
    private enum Arms
    {
        None = 0,
        North = 1,
        East = 2,
        South = 4,
        West = 8,
    }

    /// <summary>
    /// Uma peça em cada cruzamento da grade por onde passa parede. A peça vai até a metade de cada
    /// trecho, então emenda com a vizinha. No contorno de uma área, cada cruzamento tem 0, 2 ou 4
    /// braços: bastam a reta, o canto e o cruzamento.
    /// </summary>
    private void PaintWalls(WallPieces walls)
    {
        for (var y = 0; y <= _dungeon.Height; y++)
        {
            for (var x = 0; x <= _dungeon.Width; x++)
            {
                // As quatro células em volta do cruzamento.
                var nw = _dungeon.IsWalkable(x - 1, y - 1);
                var ne = _dungeon.IsWalkable(x, y - 1);
                var sw = _dungeon.IsWalkable(x - 1, y);
                var se = _dungeon.IsWalkable(x, y);

                var arms = Arms.None;
                if (nw != ne) arms |= Arms.North;
                if (ne != se) arms |= Arms.East;
                if (sw != se) arms |= Arms.South;
                if (nw != sw) arms |= Arms.West;
                if (arms == Arms.None) continue;

                var (file, degrees) = arms switch
                {
                    Arms.East | Arms.West => (walls.Straight, 0),
                    Arms.North | Arms.South => (walls.Straight, 90),
                    // Girando no sentido horário: baixo vira esquerda, direita vira baixo.
                    Arms.East | Arms.South => (walls.Corner, 0),
                    Arms.South | Arms.West => (walls.Corner, 90),
                    Arms.West | Arms.North => (walls.Corner, 180),
                    Arms.North | Arms.East => (walls.Corner, 270),
                    _ => (walls.Cross, 0),
                };

                _brush.DrawCentered(_brush.Image(file), x * _size, y * _size, degrees);
            }
        }
    }

    // ---------- Objetos ----------

    /// <summary>
    /// Reparte os tipos de armadilha pelo mapa em quantidades parecidas. As células são
    /// embaralhadas pela semente, então o mesmo mapa sempre recebe a mesma distribuição.
    /// </summary>
    private Dictionary<Point, TrapArt?> AssignTraps()
    {
        var kinds = _tileset.Traps;
        if (kinds.Count == 0) return [];

        var cells = new List<Point>();
        for (var y = 0; y < _dungeon.Height; y++)
            for (var x = 0; x < _dungeon.Width; x++)
                if (_dungeon[x, y] == Tile.Trap) cells.Add(new Point(x, y));

        var rng = new Random(unchecked((int)((uint)_dungeon.Seed * 2246822519u ^ 0x7A9u)));
        for (var i = cells.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (cells[i], cells[j]) = (cells[j], cells[i]);
        }

        return cells.Select((cell, i) => (cell, art: kinds[i % kinds.Count]))
            .ToDictionary(p => p.cell, p => p.art);
    }

    private void PaintProps()
    {
        var traps = AssignTraps();
        for (var y = 0; y < _dungeon.Height; y++)
        {
            for (var x = 0; x < _dungeon.Width; x++)
            {
                var tile = _dungeon[x, y];
                if (tile is Tile.Wall or Tile.Floor or Tile.Corridor) continue;

                var image = _tileset.ImageFor(tile);
                if (traps.TryGetValue(new Point(x, y), out var trap))
                {
                    if (trap is not null)
                    {
                        _brush.DrawTrap(trap, x * _size + _size / 2f, y * _size + _size / 2f);
                        continue;
                    }
                    image = null; // tipo sem arte: marcador de cor chapada
                }

                if (image is not { } file)
                {
                    PngRenderer.DrawFlatIcon(_canvas, _paint, _dungeon, x, y, _size);
                    continue;
                }

                // A imagem da porta vem deitada; num corredor horizontal ela fica em pé.
                var degrees = tile == Tile.Door && !PngRenderer.IsDoorLyingFlat(_dungeon, x, y) ? 90 : 0;
                _brush.DrawCentered(_brush.Image(file), x * _size + _size / 2f, y * _size + _size / 2f, degrees);
            }
        }
    }

    // ---------- Apoio ----------

    private void Fill(SKRect rect, SKColor color)
    {
        _paint.Color = color;
        _canvas.DrawRect(rect, _paint);
    }

    public void Dispose()
    {
        _brush.Dispose();
        _paint.Dispose();
    }
}
