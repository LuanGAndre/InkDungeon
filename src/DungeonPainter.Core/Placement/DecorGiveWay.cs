namespace DungeonPainter.Core;

/// <summary>
/// O móvel cede a vez. Os móveis são arrumados por último, quando tudo o mais já está posto: se uma
/// porta, cerca, fosso, poça, baú, escada ou armadilha novos caem em cima de um, ou se a borracha puxa
/// a parede para dentro dele, o móvel anda até <see cref="Budget"/> para um lugar livre no chão. Sem
/// lugar, ele deixa de ser pintado (na tela e na prévia), mas continua no desenho: tirando o que o
/// cobriu (ou desfazendo), ele volta. Nada no desenho é alterado.
/// </summary>
/// <remarks>
/// Não cedem: o que é rente ao chão e se pisa (tapetes, manchas), o que é preso na parede e as teias.
/// E ninguém sai da frente de gás nem de marcas rentes ao chão. Só quem está em conflito se mexe, e a
/// decisão de cada um olha apenas o que está em volta dele.
/// </remarks>
internal sealed class DecorGiveWay
{
    /// <summary>Quanto um móvel pode andar para sair da frente.</summary>
    private const double Budget = 0.6;

    private const double Step = 0.05;

    /// <summary>Quanto da menor das duas pegadas pode ficar coberto sem o móvel se mexer.</summary>
    private const double MaxOverlap = 0.15;

    /// <summary>Quem se mexe procura um lugar com folga sobre esse limite.</summary>
    private const double OverlapTarget = 0.12;

    /// <summary>A partir daqui um ponto da pegada na rocha já aparece além da parede pintada.</summary>
    private const double RockTrigger = 0.3;

    /// <summary>Quem se mexe só para num lugar em que quase nada passa da beirada do chão.</summary>
    private const double RockTarget = 0.18;

    /// <summary>Cercas e portas são finas: vale atravessar o miolo do móvel, não a área coberta.</summary>
    private const double CoreInset = 0.12;

    private const double Sample = 0.04;

    private readonly FloorMap _map;
    private readonly List<(Piece Piece, Shape Shape)> _obstacles = [];

    public DecorGiveWay(PlacementContext context)
    {
        _map = context.Map;
        foreach (var piece in context.Pieces)
        {
            // Gás, teias e marcas rentes ao chão convivem com os móveis.
            if (piece.Layer is PieceLayer.Veil or PieceLayer.Decal) continue;
            if (Shape.Of(piece.Flat) is { } shape) _obstacles.Add((piece, shape));
        }
    }

    private static bool MovesAway(DecorPiece piece) =>
        !piece.Buried && piece.Definition is { } role && (role.Solid || !role.Flat) &&
        role.Anchor is not (DecorAnchor.WallMount or DecorAnchor.CornerWeb);

    /// <summary>As mesmas peças, na mesma ordem, com as que estavam em conflito movidas ou escondidas.</summary>
    public IReadOnlyList<DecorPiece> Apply(IReadOnlyList<DecorPiece> pieces)
    {
        var result = pieces.ToArray();
        var conflicted = new List<int>();
        for (var i = 0; i < result.Length; i++)
            if (MovesAway(result[i]) && Conflicts(result[i], RockTrigger, MaxOverlap))
                conflicted.Add(i);
        if (conflicted.Count == 0) return result;

        // Os outros móveis de pé, para quem se mexe não ir parar em cima de um deles.
        var standing = new Shape?[result.Length];
        var waiting = conflicted.ToHashSet();
        for (var i = 0; i < result.Length; i++)
            if (!waiting.Contains(i) && MovesAway(result[i]))
                standing[i] = Shape.Of(result[i].Flat);

        // A ordem é a do lugar, não a da lista.
        foreach (var i in conflicted.OrderBy(i => pieces[i].Center.Y).ThenBy(i => pieces[i].Center.X)
                     .ThenBy(i => pieces[i].Role, StringComparer.Ordinal))
        {
            result[i] = Relocate(result[i], standing) ?? Hidden(result[i]);
            if (!result[i].Buried) standing[i] = Shape.Of(result[i].Flat);
        }
        return result;
    }

    private DecorPiece? Relocate(DecorPiece piece, Shape?[] standing)
    {
        var near = new List<Shape>();
        var reach = Math.Max(piece.Width, piece.Height) + Budget;
        foreach (var other in standing)
            if (other is not null && other.Touches(piece.Center, reach))
                near.Add(other);

        // Primeiro ao longo dos eixos da peça: um móvel de parede escorrega por ela antes de largá-la.
        double[] turns = [0, 180, 90, 270, 45, 135, 225, 315, 22.5, 157.5, 202.5, 337.5, 67.5, 112.5, 247.5, 292.5];
        for (var k = 1; k * Step <= Budget + 1e-9; k++)
            foreach (var turn in turns)
            {
                var offset = Vec2.FromAngle(piece.AngleDeg + turn) * (k * Step);
                var center = piece.Center + offset;
                if (!_map.IsFloor(center) || !_map.Visible(piece.Anchor, center) && _map.IsFloor(piece.Anchor)) continue;
                var moved = At(piece, center, Shift(piece.Flat, offset), false);
                if (Conflicts(moved, RockTarget, OverlapTarget)) continue;
                if (Shape.Of(moved.Flat) is { } shape && near.Any(n => shape.Covers(n, OverlapTarget))) continue;
                return moved;
            }
        return null;
    }

    private bool Conflicts(DecorPiece piece, double rock, double share) =>
        Shape.Of(piece.Flat) is { } shape && (OnRock(piece, shape, rock) || OnObstacle(piece, shape, share));

    private bool OnObstacle(DecorPiece piece, Shape shape, double share)
    {
        var core = new OrientedBox(
            piece.Center, Math.Max(0.1, piece.Width - 2 * CoreInset), Math.Max(0.1, piece.Height - 2 * CoreInset),
            piece.AngleDeg);
        foreach (var (other, theirs) in _obstacles)
        {
            if (!shape.BoundsMeet(theirs)) continue;
            if (shape.Covers(theirs, share)) return true;
            if (other is FencePiece fence && fence.Segments.Any(s => core.Overlaps(Bar(s.A, s.B, 0.2)))) return true;
            // A folha e um palmo de cada lado dela; as pontas, que entram na parede, não contam.
            if (other is DoorPiece { Chord: var chord } &&
                core.Overlaps(new OrientedBox(chord.Middle, Math.Max(0.3, chord.Width - 0.3), 0.8, chord.AngleDeg)))
                return true;
        }
        return false;
    }

    private static OrientedBox Bar(Vec2 a, Vec2 b, double thickness) =>
        new(Vec2.Lerp(a, b, 0.5), Vec2.Distance(a, b), thickness, (b - a).AngleDeg);

    /// <summary>Se algum ponto da pegada está na rocha, a pelo menos <paramref name="depth"/> do chão.</summary>
    private bool OnRock(DecorPiece piece, Shape shape, double depth)
    {
        // O caso normal: o retângulo inteiro no chão.
        if (_map.RectOnFloor(piece.Center, piece.Width, piece.Height, piece.AngleDeg)) return false;
        bool Beyond(Vec2 p) => !_map.IsFloor(p) && _map.DistanceToWall(p, depth) >= depth;

        // A beirada da pegada e, depois, o miolo (um pilar pode ter nascido no meio dela).
        foreach (var contour in shape.Contours)
            for (var i = 0; i < contour.Count; i++)
            {
                Vec2 a = contour[i], b = contour[(i + 1) % contour.Count];
                var steps = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(a, b) / 0.15));
                for (var k = 0; k < steps; k++)
                    if (Beyond(Vec2.Lerp(a, b, k / (double)steps)))
                        return true;
            }
        for (var y = shape.Min.Y + 0.1; y < shape.Max.Y; y += 0.2)
            for (var x = shape.Min.X + 0.1; x < shape.Max.X; x += 0.2)
                if (shape.Contains(new Vec2(x, y)) && Beyond(new Vec2(x, y)))
                    return true;
        return false;
    }

    private static List<FlatPart> Shift(IReadOnlyList<FlatPart> flat, Vec2 offset) =>
        flat.Select(part => part with
        {
            Contours = part.Contours.Select(c => (IReadOnlyList<Vec2>)c.Select(p => p + offset).ToList()).ToList(),
        }).ToList();

    /// <summary>Sem lugar: não aparece, mas o objeto continua no desenho.</summary>
    private static DecorPiece Hidden(DecorPiece piece) => At(piece, piece.Center, [], true);

    private static DecorPiece At(DecorPiece piece, Vec2 center, IReadOnlyList<FlatPart> flat, bool buried) =>
        new(piece.Role, center, piece.Width, piece.Height, piece.AngleDeg, piece.Layer, piece.Name, piece.Sources)
        {
            Definition = piece.Definition, Chosen = piece.Chosen, Anchor = piece.Anchor + (center - piece.Center),
            FrameAngle = piece.FrameAngle, Buried = buried, Flat = flat, GaveWay = true,
        };

    /// <summary>A pegada de uma peça: os contornos, a caixa em volta e a área (só quando alguém pede).</summary>
    private sealed class Shape
    {
        private double _area = -1;

        private Shape(List<IReadOnlyList<Vec2>> contours, Vec2 min, Vec2 max)
        {
            Contours = contours;
            Min = min;
            Max = max;
        }

        public List<IReadOnlyList<Vec2>> Contours { get; }
        public Vec2 Min { get; }
        public Vec2 Max { get; }

        public static Shape? Of(IReadOnlyList<FlatPart> flat)
        {
            var contours = new List<IReadOnlyList<Vec2>>();
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var part in flat)
                foreach (var contour in part.Contours)
                {
                    if (contour.Count < 3) continue;
                    contours.Add(contour);
                    foreach (var p in contour)
                    {
                        x0 = Math.Min(x0, p.X);
                        y0 = Math.Min(y0, p.Y);
                        x1 = Math.Max(x1, p.X);
                        y1 = Math.Max(y1, p.Y);
                    }
                }
            return contours.Count == 0 ? null : new Shape(contours, new Vec2(x0, y0), new Vec2(x1, y1));
        }

        public bool BoundsMeet(Shape other) =>
            Min.X < other.Max.X && other.Min.X < Max.X && Min.Y < other.Max.Y && other.Min.Y < Max.Y;

        public bool Touches(Vec2 at, double reach) =>
            Min.X < at.X + reach && at.X - reach < Max.X && Min.Y < at.Y + reach && at.Y - reach < Max.Y;

        public bool Contains(Vec2 point)
        {
            if (point.X < Min.X || point.X > Max.X || point.Y < Min.Y || point.Y > Max.Y) return false;
            foreach (var contour in Contours)
                if (Geo.PointInPolygon(contour, point))
                    return true;
            return false;
        }

        private double Area => _area >= 0 ? _area : _area = Count(Min, Max, null);

        /// <summary>A área dentro da pegada (e da outra, se houver), contada numa malha.</summary>
        private double Count(Vec2 min, Vec2 max, Shape? other)
        {
            var hits = 0;
            // A malha é fixa no mapa: o resultado não depende de quem pergunta.
            for (var y = (Math.Floor(min.Y / Sample) + 0.5) * Sample; y < max.Y; y += Sample)
                for (var x = (Math.Floor(min.X / Sample) + 0.5) * Sample; x < max.X; x += Sample)
                {
                    var p = new Vec2(x, y);
                    if (Contains(p) && (other is null || other.Contains(p))) hits++;
                }
            return hits * Sample * Sample;
        }

        /// <summary>Se as duas se cobrem em mais que a fração dada da menor.</summary>
        public bool Covers(Shape other, double share)
        {
            if (!BoundsMeet(other)) return false;
            var common = Count(
                new Vec2(Math.Max(Min.X, other.Min.X), Math.Max(Min.Y, other.Min.Y)),
                new Vec2(Math.Min(Max.X, other.Max.X), Math.Min(Max.Y, other.Max.Y)), other);
            if (common <= 0) return false;
            // A área da outra (que pode ser um lago) só é contada se a desta não decidir.
            return common > share * Area || common > share * other.Area;
        }
    }
}
