namespace InkDungeon.Core;

/// <summary>Uma armadilha do desenho com o tipo já decidido.</summary>
/// <param name="Profile">Null numa sorteada quando nenhum tipo está marcado.</param>
/// <param name="Order">A posição em <see cref="FreeSketch.Items"/>, que é a ordem em que foi pintada.</param>
/// <param name="Stroke">O mesmo número = pintadas no mesmo arraste (ver <see cref="PlacementContext.StrokeKeys"/>).</param>
internal sealed record TrapEntry(SketchItem Item, TrapProfile? Profile, int Order, int Stroke)
{
    public Vec2 At => new(Item.X, Item.Y);

    /// <summary>Pintada com o pincel "Sorteada" (ou com um tipo que ninguém conhece mais).</summary>
    public bool IsRandom { get; init; }

    public TrapBehavior? Behavior => Profile?.Behavior;

    /// <summary>O nome que aparece com o mouse em cima.</summary>
    public string Name => (IsRandom, Profile) switch
    {
        (false, { } p) => p.Name == MapCatalog.CustomTrap ? "Imagem própria" : p.Name,
        (true, { } p) => $"Sorteada: {p.Name}",
        _ => "Armadilha sorteada (marque os tipos)",
    };
}

/// <summary>
/// O que quem arruma as peças enxerga: o desenho, o chão, os tipos já sorteados, o que já foi posto
/// e as medidas que todos usam do mesmo jeito (parede próxima, passagem, eixo da sala...).
/// </summary>
internal sealed class PlacementContext
{
    /// <summary>Quanto a distância entre dois carimbos pode fugir de 1 e ainda ser o mesmo arraste.</summary>
    private const double StrokeTolerance = 0.002;

    private readonly List<Piece> _pieces = [];
    private readonly HashSet<SketchItem> _claimed = new(ReferenceEqualityComparer.Instance);
    private readonly List<OrientedBox> _solids = [];
    private readonly HashSet<int> _low = [];
    private readonly List<(Vec2 Center, double Radius)> _holes = [];

    public PlacementContext(FreeSketch sketch, PlacementOptions options)
    {
        Sketch = sketch;
        Options = options;
        Map = sketch.Map;
        Items = sketch.VisibleItems.ToList(); // uma camada escondida não existe para as peças
        Strokes = StrokeKeys(Items);
        Traps = ResolveTraps();
    }

    public FreeSketch Sketch { get; }
    public PlacementOptions Options { get; }
    public FloorMap Map { get; }
    public IReadOnlyList<SketchItem> Items { get; }

    /// <summary>Para cada item de <see cref="Items"/>, o número do arraste.</summary>
    public IReadOnlyList<int> Strokes { get; }

    /// <summary>Todas as armadilhas, na ordem de pintura.</summary>
    public IReadOnlyList<TrapEntry> Traps { get; }

    public double WallHalf => Options.WallHalf;

    // ---------- O que já foi posto ----------

    public IReadOnlyList<Piece> Pieces => _pieces;
    public IEnumerable<DoorPiece> Doors => _pieces.OfType<DoorPiece>();
    public IEnumerable<(Vec2 A, Vec2 B)> FenceSegments => _pieces.OfType<FencePiece>().SelectMany(f => f.Segments);

    /// <summary>Pegadas de peças sólidas já postas; quem vem depois não deve passar por cima.</summary>
    public IReadOnlyList<OrientedBox> Solids => _solids;

    /// <summary>Buracos (fossos, poças) como círculos.</summary>
    public IReadOnlyList<(Vec2 Center, double Radius)> Holes => _holes;

    /// <param name="low">Uma cerca ou guilhotina: poças e fossos de espinhos passam por baixo.</param>
    public void Block(OrientedBox box, bool low = false)
    {
        if (low) _low.Add(_solids.Count);
        _solids.Add(box);
    }

    /// <summary>Se a pegada de <see cref="Solids"/> nesta posição deixa o chão passar por baixo.</summary>
    public bool IsLow(int solid) => _low.Contains(solid);
    public void BlockHole(Vec2 center, double radius) => _holes.Add((center, radius));

    public bool IsClaimed(SketchItem item) => _claimed.Contains(item);

    public void Add(Piece piece)
    {
        _pieces.Add(piece);
        foreach (var source in piece.Sources) _claimed.Add(source);
    }

    /// <summary>Objetos de um tipo que ninguém pegou ainda, na ordem de pintura.</summary>
    public IEnumerable<SketchItem> Unclaimed(Tile type) => Items.Where(i => i.Type == type && !IsClaimed(i));

    /// <summary>Armadilhas ainda livres com um dos comportamentos dados; sem nenhum, todas as livres.</summary>
    public IEnumerable<TrapEntry> UnclaimedTraps(params TrapBehavior[] behaviors) => Traps.Where(
        t => !IsClaimed(t.Item) &&
             (behaviors.Length == 0 || (t.Behavior is { } b && Array.IndexOf(behaviors, b) >= 0)));

    /// <summary>Para desfazer o que um arrumador fez antes de falhar.</summary>
    internal (int Pieces, int Solids, int Holes) Mark() => (_pieces.Count, _solids.Count, _holes.Count);

    internal void Rollback((int Pieces, int Solids, int Holes) mark)
    {
        _pieces.RemoveRange(mark.Pieces, _pieces.Count - mark.Pieces);
        _solids.RemoveRange(mark.Solids, _solids.Count - mark.Solids);
        _low.RemoveWhere(i => i >= mark.Solids);
        _holes.RemoveRange(mark.Holes, _holes.Count - mark.Holes);
        _claimed.Clear();
        foreach (var piece in _pieces)
            foreach (var source in piece.Sources) _claimed.Add(source);
    }

    // ---------- Arrastes e sorteios ----------

    /// <summary>
    /// Os arrastes: objetos seguidos do mesmo tipo com o mesmo <see cref="SketchItem.Stroke"/>. Em
    /// desenhos antigos, sem o número, o arraste aparece porque os carimbos ficam a exatamente 1
    /// quadrado um do outro. Cada arraste recebe a posição do primeiro item dele.
    /// </summary>
    public static int[] StrokeKeys(IReadOnlyList<SketchItem> items)
    {
        var keys = new int[items.Count];
        for (var i = 1; i < items.Count; i++)
        {
            SketchItem a = items[i - 1], b = items[i];
            var sameKind = a.Type == b.Type && a.TrapKind == b.TrapKind;
            var together = sameKind && (a.Stroke, b.Stroke) switch
            {
                ({ } x, { } y) => x == y,
                (null, null) => Math.Abs(Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) - 1) <
                                StrokeTolerance,
                _ => false,
            };
            keys[i] = together ? keys[i - 1] : i;
        }
        return keys;
    }

    /// <summary>
    /// Armadilha pintada com um tipo fica com ele. Uma sorteada numerada (<see cref="SketchItem.Draw"/>)
    /// tira o tipo só do número dela, da semente e dos tipos marcados, em rodízio: tirar ou pôr outras
    /// não a muda. Em desenhos antigos, sem número, cada arraste vira o tipo menos usado até ali (no
    /// empate, decide a semente com o lugar), na ordem em que foram pintadas.
    /// </summary>
    private List<TrapEntry> ResolveTraps()
    {
        var entries = new List<TrapEntry>();
        var pool = Options.RandomPool;
        var used = new int[pool.Count];
        var chosen = new Dictionary<int, TrapProfile?>(); // arraste -> tipo sorteado
        // A ordem do rodízio: embaralhada pela semente, sem depender do que foi pintado.
        var order = pool
            .OrderBy(p => StableHash(Options.Seed, Vec2.Zero, p.Name))
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToList();

        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            if (item.Type != Tile.Trap) continue;
            var explicitProfile = item.TrapKind is { } kind ? Options.ProfileOf(kind) : null;
            if (explicitProfile is not null)
            {
                entries.Add(new TrapEntry(item, explicitProfile, i, Strokes[i]));
                continue;
            }

            if (item.Draw is { } draw && order.Count > 0)
            {
                var turn = ((draw - 1L) % order.Count + order.Count) % order.Count;
                entries.Add(new TrapEntry(item, order[(int)turn], i, Strokes[i]) { IsRandom = true });
                continue;
            }

            if (!chosen.TryGetValue(Strokes[i], out var profile))
            {
                if (pool.Count > 0)
                {
                    var least = used.Min();
                    var pick = Enumerable.Range(0, pool.Count)
                        .Where(k => used[k] == least)
                        .MinBy(k => StableHash(Options.Seed, new Vec2(item.X, item.Y), pool[k].Name));
                    used[pick]++;
                    profile = pool[pick];
                }
                chosen[Strokes[i]] = profile;
            }
            entries.Add(new TrapEntry(item, profile, i, Strokes[i]) { IsRandom = true });
        }
        return entries;
    }

    /// <summary>Um número fixo para uma semente, um lugar (a cada 0,05) e um motivo.</summary>
    public static ulong StableHash(int seed, Vec2 at, string salt)
    {
        var hash = 14695981039346656037UL;
        void Mix(ulong value)
        {
            for (var shift = 0; shift < 64; shift += 8)
            {
                hash ^= (value >> shift) & 0xFF;
                hash *= 1099511628211UL;
            }
        }
        Mix(unchecked((ulong)seed));
        Mix(unchecked((ulong)(long)Math.Round(at.X * 20)));
        Mix(unchecked((ulong)(long)Math.Round(at.Y * 20)));
        foreach (var c in salt) Mix(c);

        // Mistura final (SplitMix64), para posições vizinhas darem números bem diferentes.
        hash += 0x9E3779B97F4A7C15UL;
        hash = (hash ^ (hash >> 30)) * 0xBF58476D1CE4E5B9UL;
        hash = (hash ^ (hash >> 27)) * 0x94D049BB133111EBUL;
        return hash ^ (hash >> 31);
    }

    /// <summary>Um sorteio fixo em [0, 1) para um lugar e um motivo, que não depende de outros objetos.</summary>
    public double Chance(Vec2 at, string salt) => (StableHash(Options.Seed, at, salt) >> 11) * (1.0 / (1UL << 53));

    // ---------- Medidas comuns ----------

    /// <summary>A parede mais próxima, até a distância dada.</summary>
    public WallHit? WallWithin(Vec2 at, double reach) => Map.NearestWall(at, reach);

    /// <summary>A passagem que contém o ponto (corredor de até <paramref name="maxWidth"/>).</summary>
    public Chord? PassageAt(Vec2 at, double maxWidth = 2.6) => Map.CrossSection(at, maxWidth);

    /// <summary>O vão de sala mais próximo do ponto, até a distância dada.</summary>
    public Opening? MouthNear(Vec2 at, double radius = 0.75) =>
        Map.Openings.Where(o => o.DistanceTo(at) <= radius).MinBy(o => o.DistanceTo(at));

    /// <summary>A direção dominante das paredes em volta, em graus, entre -45 e 45.</summary>
    public double RoomAxis(Vec2 at) => Map.Alignment(at, 4);

    /// <summary>
    /// Duas paredes quase perpendiculares perto do ponto (um canto), a mais próxima primeiro.
    /// </summary>
    public (WallSegment First, WallSegment Second)? CornerAt(Vec2 at, double reach = 1.0)
    {
        var walls = Map.WallsNear(at, reach)
            .Select(i => Map.Walls[i])
            .OrderBy(w => Geo.DistanceToSegment(at, w.A, w.B))
            .ToList();
        for (var i = 0; i < walls.Count; i++)
            for (var j = i + 1; j < walls.Count; j++)
                if (Math.Abs(walls[i].Direction.Dot(walls[j].Direction)) <= 0.5) // 60 graus ou mais
                    return (walls[i], walls[j]);
        return null;
    }

    /// <summary>
    /// Para onde olha quem vigia daqui: a porta ou o vão mais próximo à vista (até 6 quadrados);
    /// sem nenhum, o lado mais aberto.
    /// </summary>
    public Vec2 ThreatDirection(Vec2 at, double reach = 6)
    {
        var targets = Doors.Select(d => d.Chord.Middle)
            .Concat(Map.Openings.Select(o => o.Chord.Middle))
            .Where(p => Vec2.Distance(p, at) is > 0.5 and var d && d <= reach && Map.Visible(at, p))
            .OrderBy(p => Vec2.Distance(p, at))
            .ThenBy(p => p.X)
            .ThenBy(p => p.Y)
            .ToList();
        if (targets.Count > 0) return (targets[0] - at).Unit;

        var open = Vec2.Zero;
        for (var k = 0; k < 24; k++)
        {
            var direction = Vec2.FromAngle(k * 15);
            var distance = Map.Raycast(at, direction, reach)?.Distance ?? reach;
            open += direction * (distance * distance);
        }
        return open.Length > 0.5 ? open.Unit : new Vec2(0, 1);
    }

    /// <summary>
    /// Se dois pontos podem fazer parte do mesmo grupo: chão o caminho todo, sem porta no meio e,
    /// se <paramref name="acrossFences"/> for falso, sem cerca no meio.
    /// </summary>
    public bool Linked(Vec2 a, Vec2 b, bool acrossFences = false)
    {
        if (!Map.Visible(a, b)) return false;
        if (Doors.Any(d => Geo.SegmentsCross(a, b, d.Chord.A, d.Chord.B))) return false;
        return acrossFences || !FenceSegments.Any(s => Geo.SegmentsCross(a, b, s.A, s.B));
    }
}
