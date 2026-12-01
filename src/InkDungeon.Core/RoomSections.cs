namespace InkDungeon.Core;

/// <summary>
/// Paredes por dentro de uma sala: ela continua uma só, repartida em seções ligadas por passagens. A parede é
/// uma faixa fina que volta a ser rocha (<see cref="SketchShape.Partition"/>); o contorno do chão a desenha
/// sozinho, e tirar a forma devolve a sala inteira.
/// </summary>
public sealed partial class FreeSketch
{
    public const int MaxRoomSections = 6;

    private const double PartitionThickness = 0.3;
    private const double PassageWidth = 1.4;
    private const double MinSectionLength = 3;
    private const double MinSectionSide = 2.4; // o menor lado que um corte pode deixar
    private const double WallOverlap = 0.15;   // a parede entra um pouco na de fora, para não sobrar fresta
    private const double PassageClearance = 0.6; // quanto um corte fica longe de uma passagem já feita

    /// <summary>Um pedaço retangular da caixa da sala, ainda por cortar.</summary>
    private readonly record struct Block(double Left, double Top, double Right, double Bottom)
    {
        public double Width => Right - Left;
        public double Height => Bottom - Top;
    }

    /// <summary>A passagem de uma parede: em pé ou deitada, a linha dela e o trecho aberto.</summary>
    private readonly record struct Passage(bool Upright, double Line, double From, double To);

    /// <summary>Em quantas seções a sala do ponto pode ser dividida; 1 = não dá (ou não é sala).</summary>
    public int MaxSections(double x, double y)
    {
        if (!IsRoom(x, y)) return 1;
        // A conta é da sala inteira, como se ainda não tivesse paredes.
        var whole = this;
        if (HasSections(x, y))
        {
            whole = Clone();
            whole.ClearSections(x, y);
        }
        using var area = whole.AreaAt(x, y);
        if (area is null) return 1;
        var box = area.TightBounds;
        if (Math.Min(box.Width, box.Height) < PassageWidth + 1) return 1;
        return Math.Clamp((int)(Math.Max(box.Width, box.Height) / MinSectionLength), 1, MaxRoomSections);
    }

    /// <summary>A sala do ponto tem paredes de seção.</summary>
    public bool HasSections(double x, double y) => PartitionsOf(x, y).Count > 0;

    /// <summary>
    /// Tira as paredes de seção da sala do ponto, junto com o que estava preso nelas. False se não havia.
    /// </summary>
    public bool ClearSections(double x, double y)
    {
        var walls = PartitionsOf(x, y);
        if (walls.Count == 0) return false;

        // Tocha, estandarte ou estante presos numa parede que sai ficariam soltos no ar.
        var along = walls.SelectMany(Along).ToList();
        _items.RemoveAll(i => i.Type == Tile.Decor &&
                              DecorCatalog.Find(i.Prop)?.Anchor is DecorAnchor.Wall or DecorAnchor.WallMount &&
                              along.Any(p => Vec2.Distance(p, new Vec2(i.X, i.Y)) < 0.75));
        _shapes.RemoveAll(walls.Contains);
        _geometry = null;
        return true;
    }

    private List<SketchShape> PartitionsOf(double x, double y)
    {
        if (!_shapes.Any(s => s.Partition)) return [];
        using var area = AreaAt(x, y);
        if (area is null || !IsRoom(x, y)) return [];
        using var pen = new SkiaSharp.SKPaint { Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = 0.7f };
        using var rim = pen.GetFillPath(area);
        bool Beside(double px, double py) => rim?.Contains((float)px, (float)py) == true;
        // Uma parede riscada pode ser curva: o meio dela cairia no chão. Basta um trecho encostar na sala.
        return _shapes
            .Where(s => s.Partition && (s.Kind == ShapeKind.Wall
                ? Along(s).Any(p => Beside(p.X, p.Y))
                : Beside(s.Points.Average(p => p.X), s.Points.Average(p => p.Y))))
            .ToList();
    }

    /// <summary>Pontos ao longo da linha de uma parede (ou da volta dela), a cada 0,2 quadrado.</summary>
    private static IEnumerable<Vec2> Along(SketchShape shape)
    {
        var count = shape.Points.Count;
        var last = shape.Kind == ShapeKind.Wall ? count - 1 : count;
        for (var i = 0; i < last; i++)
        {
            Vec2 a = shape.Points[i], b = shape.Points[(i + 1) % count];
            var steps = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(a, b) / 0.2));
            for (var k = 0; k <= steps; k++) yield return Vec2.Lerp(a, b, (double)k / steps);
        }
    }

    /// <summary>
    /// Risca uma parede por onde o traço passou. Entra e sai com as paredes de seção. False se foi curto demais
    /// ou se não passou por chão nenhum.
    /// </summary>
    public bool PaintWall(IReadOnlyList<StrokePoint> stroke)
    {
        if (stroke.Count < 2) return false;
        var points = stroke.Count > 2 ? StrokeRecognizer.Simplify(stroke, PaintTolerance) : stroke;
        var wall = new SketchShape(
            ShapeKind.Wall, points.ToList(), PartitionThickness,
            Exact: _shapes.All(s => s.Exact), Partition: true, Brush: true);
        var length = 0.0;
        for (var i = 1; i < points.Count; i++) length += Vec2.Distance(points[i - 1], points[i]);
        // Um clique sem arraste deixaria só um pontinho de pedra.
        if (length < 0.5 || !Along(wall).Any(p => IsFloor(p.X, p.Y))) return false;

        var marks = _terrains.ToList();
        Add(wall);
        KeepMarks(marks);
        return true;
    }

    /// <summary>A marca de terreno que ficou debaixo de uma parede passa para o lado, na mesma sala.</summary>
    private void KeepMarks(List<TerrainMark> before)
    {
        foreach (var lost in before.Except(_terrains).ToList())
            foreach (var (dx, dy) in new[] { (0.6, 0.0), (-0.6, 0.0), (0.0, 0.6), (0.0, -0.6) })
            {
                if (!IsRoom(lost.X + dx, lost.Y + dy)) continue;
                _terrains.Add(lost with { X = lost.X + dx, Y = lost.Y + dy });
                break;
            }
    }

    /// <summary>
    /// Divide a sala do ponto em seções irregulares, cada parede com uma passagem. Uma sala já dividida é
    /// dividida de novo. A semente escolhe o arranjo. False se a sala não comporta tantas.
    /// </summary>
    public bool Divide(double x, double y, int sections, int seed)
    {
        if (sections < 2 || sections > MaxSections(x, y)) return false;

        var whole = Clone();
        whole.ClearSections(x, y);
        var random = new Random(seed);
        List<StrokePoint[]> walls = [];
        using (var area = whole.AreaAt(x, y)!)
        {
            // Um sorteio pode se encurralar antes de chegar às seções pedidas: vale o que chegar mais longe.
            var best = 0;
            for (var attempt = 0; attempt < 12 && best < sections; attempt++)
            {
                var (made, found) = whole.Layout(area, sections, random);
                if (made > best) (best, walls) = (made, found);
            }
        }
        if (walls.Count == 0) return false;

        ClearSections(x, y);
        var marks = _terrains.ToList();
        // Num mapa gerado, a parede também é geometria pronta: a limpeza de traços não mexe no resto.
        var exact = _shapes.All(s => s.Exact);
        foreach (var wall in walls)
            Add(new SketchShape(ShapeKind.Rock, wall, Exact: exact, Partition: true));
        KeepMarks(marks);
        return true;
    }

    /// <summary>Corta sempre o maior pedaço; devolve quantas seções saíram e as paredes.</summary>
    private (int Sections, List<StrokePoint[]> Walls) Layout(SkiaSharp.SKPath area, int wanted, Random random)
    {
        var box = area.TightBounds;
        var blocks = new List<Block> { new(box.Left, box.Top, box.Right, box.Bottom) };
        var passages = new List<Passage>();
        var walls = new List<StrokePoint[]>();
        while (blocks.Count < wanted)
        {
            var cut = false;
            foreach (var block in blocks.OrderByDescending(b => b.Width * b.Height * (0.7 + random.NextDouble() * 0.6))
                         .ToList())
            {
                for (var attempt = 0; attempt < 16 && !cut; attempt++)
                {
                    // Quase sempre atravessa o lado comprido; às vezes o outro, para não virar uma fileira.
                    var upright = (block.Width >= block.Height) != (random.NextDouble() < 0.25);
                    var length = upright ? block.Width : block.Height;
                    if (length < MinSectionSide * 2) continue;
                    var line = (upright ? block.Left : block.Top) + MinSectionSide +
                               random.NextDouble() * (length - MinSectionSide * 2);
                    if (HitsPassage(passages, block, upright, line)) continue;
                    if (Wall(area, block, upright, line, random) is not { } made) continue;

                    walls.AddRange(made.Walls);
                    passages.AddRange(made.Passages);
                    blocks.Remove(block);
                    blocks.Add(upright ? block with { Right = line } : block with { Bottom = line });
                    blocks.Add(upright ? block with { Left = line } : block with { Top = line });
                    cut = true;
                }
                if (cut) break;
            }
            if (!cut) break;
        }
        return (blocks.Count, walls);
    }

    // Uma parede que encostasse numa passagem já feita a fecharia pela metade.
    private static bool HitsPassage(List<Passage> passages, Block block, bool upright, double line) =>
        passages.Any(p => p.Upright != upright &&
                          line > p.From - PassageClearance && line < p.To + PassageClearance &&
                          (upright
                              ? (Near(p.Line, block.Top) || Near(p.Line, block.Bottom)) &&
                                p.To > block.Left && p.From < block.Right
                              : (Near(p.Line, block.Left) || Near(p.Line, block.Right)) &&
                                p.To > block.Top && p.From < block.Bottom));

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.01;

    /// <summary>A parede de um corte: um trecho por vão de chão, cada um com a sua passagem.</summary>
    private (List<StrokePoint[]> Walls, List<Passage> Passages)? Wall(
        SkiaSharp.SKPath area, Block block, bool upright, double line, Random random)
    {
        StrokePoint At(double along, double across) =>
            upright ? new StrokePoint(along, across) : new StrokePoint(across, along);
        bool Inside(double across)
        {
            var p = At(line, across);
            return area.Contains((float)p.X, (float)p.Y);
        }

        double from = upright ? block.Top : block.Left, to = upright ? block.Bottom : block.Right;
        var walls = new List<StrokePoint[]>();
        var passages = new List<Passage>();
        double? entered = null;
        const double step = 0.05;
        for (var v = from + step / 2; ; v += step)
        {
            if (v < to && Inside(v))
            {
                entered ??= v;
                continue;
            }
            if (entered is { } a)
            {
                entered = null;
                var b = Math.Min(v, to);
                if (b - a >= PassageWidth + 1) // trecho curto fica aberto
                {
                    // A ponta que chega à parede de fora não pode cair na boca de um corredor.
                    if (Mouth(a - 0.35) || Mouth(b + 0.35)) return null;
                    var gap = a + 0.3 + random.NextDouble() * (b - a - PassageWidth - 0.6);
                    foreach (var (first, last) in new[] { (a - WallOverlap, gap), (gap + PassageWidth, b + WallOverlap) })
                        walls.Add(
                        [
                            At(line - PartitionThickness / 2, first), At(line + PartitionThickness / 2, first),
                            At(line + PartitionThickness / 2, last), At(line - PartitionThickness / 2, last),
                        ]);
                    passages.Add(new Passage(upright, line, gap, gap + PassageWidth));
                }
            }
            if (v >= to) break;
        }
        return walls.Count == 0 ? null : (walls, passages);

        // Chão logo depois da ponta, fora desta sala: é um corredor entrando.
        bool Mouth(double across)
        {
            foreach (var side in new[] { -0.5, 0, 0.5 })
            {
                var p = At(line + side, across);
                if (IsFloor(p.X, p.Y) && !area.Contains((float)p.X, (float)p.Y)) return true;
            }
            return false;
        }
    }
}
