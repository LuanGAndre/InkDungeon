namespace DungeonPainter.Core;

/// <summary>Como um grupo de baús é montado.</summary>
internal enum TreasureMode
{
    /// <summary>Um baú sozinho.</summary>
    Single,

    /// <summary>Dois: um baú só, bem maior.</summary>
    Pair,

    /// <summary>Três a cinco: um tesouro, com ouro no chão.</summary>
    Trove,

    /// <summary>Seis ou mais: um monte de tesouro.</summary>
    Hoard,

    /// <summary>Uma fileira de propósito (ou a fila de um corredor): cada baú alinhado, sem monte.</summary>
    Row,

    /// <summary>Não cabe um baú maior nem um tesouro: cada baú sozinho, do tamanho que couber.</summary>
    Apart,
}

/// <summary>Um baú posto: a arte, o centro da imagem, o giro, a escala e o retângulo do que se vê.</summary>
internal readonly record struct TreasurePlacedChest(
    TreasureChestArt Art, Vec2 ImageAt, double AngleDeg, double Scale, OrientedBox Box)
{
    /// <summary>Não coube em lugar nenhum: só aparece o que cai no chão.</summary>
    public bool Tight { get; init; }

    public static TreasurePlacedChest Of(TreasureChestArt art, OrientedBox box, double scale) =>
        new(art, box.Center - (art.Offset * scale).Rotate(box.AngleDeg), box.AngleDeg, scale, box);

    /// <summary>Um ponto a partir do centro da imagem: x para a direita do baú, y para a frente.</summary>
    public Vec2 Local(double x, double y) => ImageAt + new Vec2(x, y).Rotate(AngleDeg);
}

/// <summary>Um grupo de baús sendo montado.</summary>
internal sealed class TreasureCluster(IReadOnlyList<TreasureAnchor> members)
{
    public IReadOnlyList<TreasureAnchor> Members { get; } = members;
    public IReadOnlyList<Vec2> Points { get; } = members.Select(m => m.At).ToList();
    public int Count => Members.Count;

    public TreasureTier Tier => Count switch
    {
        1 => TreasureTier.Chest, 2 => TreasureTier.BigChest, <= 5 => TreasureTier.Trove, _ => TreasureTier.Hoard,
    };

    public TreasureMode Mode { get; set; }
    public Vec2 Center { get; set; }
    public double Angle { get; set; }

    /// <summary>O raio do tesouro: o quanto o ouro se espalha.</summary>
    public double Radius { get; set; } = 0.45;

    public double CageRadius { get; set; } = double.PositiveInfinity;
    public TreasureBacking? Wall { get; set; }

    // A forma do grupo: o eixo principal, o comprimento nele, a largura e o mais longe do meio.
    public Vec2 Axis { get; set; } = new(1, 0);
    public double Along { get; set; }
    public double Across { get; set; }
    public double Spread { get; set; }

    public List<TreasurePlacedChest> Chests { get; } = [];
    public List<TreasureStamp> GoldStamps { get; } = [];
    public List<TreasureStamp> OrnamentStamps { get; } = [];
    public List<OrientedBox> OrnamentBoxes { get; } = [];

    private readonly TreasureBuckets _coverIndex = new();
    private readonly TreasureBuckets _areaIndex = new();
    private readonly List<(Vec2 Center, double Radius)> _cover = [];
    private readonly List<TreasureStar> _area = [];

    /// <summary>Onde há ouro de verdade, em discos.</summary>
    public IReadOnlyList<(Vec2 Center, double Radius)> Cover => _cover;

    /// <summary>Até onde o ouro pode ir: o que se vê do meio e de cada baú.</summary>
    public IReadOnlyList<TreasureStar> GoldArea => _area;

    public void AddCover(Vec2 center, double radius)
    {
        _coverIndex.Add(_cover.Count, center.X - radius, center.Y - radius, center.X + radius, center.Y + radius);
        _cover.Add((center, radius));
    }

    public void AddGoldArea(TreasureStar star)
    {
        Vec2 c = star.Center;
        _areaIndex.Add(_area.Count, c.X - star.Radius, c.Y - star.Radius, c.X + star.Radius, c.Y + star.Radius);
        _area.Add(star);
    }

    public bool InGoldArea(Vec2 p)
    {
        foreach (var i in _areaIndex.Around(p, 0))
            if (_area[i].Contains(p)) return true;
        return false;
    }

    /// <summary>Há ouro de verdade debaixo deste ponto, a pelo menos <paramref name="inside"/> da beirada?</summary>
    public bool OnGold(Vec2 p, double inside)
    {
        foreach (var i in _coverIndex.Around(p, 0))
        {
            var (center, radius) = _cover[i];
            if (radius > inside && Vec2.DistanceSquared(center, p) <= (radius - inside) * (radius - inside))
                return InGoldArea(p);
        }
        return false;
    }
}

/// <summary>
/// Monta um grupo de baús com o bom senso de quem mestra: encostado na parede com a frente para a
/// sala; no corredor, de lado ou em fila; juntos, um baú maior ou um tesouro; dentro de uma jaula, no
/// meio dela. Nunca atravessa rocha, grade nem porta, e nada anda mais que 0,6 quadrado.
/// </summary>
internal sealed partial class TreasureComposer(PlacementContext context, TreasureGround ground, TreasureChestFamily family)
{
    private const double WallReach = 0.85;      // do baú até a parede para ele se encostar nela
    private const double MaxMove = 0.6;         // o quanto uma coisa sólida pode andar
    private const double RowPitch = 0.84;       // numa fileira de propósito os baús não se encostam
    private const double RowThickness = 0.5;    // quanto uma fileira pode fugir da reta
    private const double MinPairWidth = 0.98;   // um "baú maior" mais estreito que isto não é maior
    private const double MinCage = 0.5;         // jaula mais apertada que isto: baús separados

    private static readonly (double Turn, double Shrink)[] Upright = [(0, 1), (0, 0.92), (0, 0.84), (0, 0.76)];

    private static readonly (double Turn, double Shrink)[] Squeeze =
    [
        (0, 1), (0, 0.85), (90, 0.85), (-90, 0.85), (45, 0.8), (-45, 0.8), (0, 0.65), (90, 0.65), (-90, 0.65),
        (0, 0.5),
    ];

    // ---------- Primeiro passo: o jeito do grupo e os baús que mandam ----------

    /// <summary>
    /// Decide o jeito do grupo e põe os baús que mandam (o único, o grande, os da fileira). O ouro e os
    /// baús menores vêm depois (<see cref="Compose"/>), quando todos os grupos já puseram os seus.
    /// </summary>
    public TreasureCluster Plan(IReadOnlyList<TreasureAnchor> members)
    {
        var g = new TreasureCluster(members);
        Measure(g);
        switch (g.Count)
        {
            case 1:
                PlanSingle(g);
                break;
            case 2:
                PlanPair(g);
                break;
            default:
                if (!TryPlanRow(g)) PlanHeap(g);
                break;
        }
        return g;
    }

    private void Measure(TreasureCluster g)
    {
        var points = g.Points;
        var mean = new Vec2(points.Average(p => p.X), points.Average(p => p.Y));
        var center = mean;
        // O meio precisa ficar do lado dos baús (num grupo em L, ou em volta de uma grade, não fica).
        // Num grupo enorme, uma amostra espalhada basta.
        var step = Math.Max(1, points.Count / 48);
        var sample = points.Where((_, i) => i % step == 0).ToList();
        if (points.Count > 1 && (!ground.Map.IsFloor(center) ||
                                 sample.Count(p => ground.SameSide(center, p)) * 2 < sample.Count))
            center = sample.MinBy(p => sample.Sum(q => Vec2.Distance(p, q)));
        if (ground.Clearance(center, ground.ChestMargin + 0.15) < ground.ChestMargin + 0.15 &&
            ground.Map.MoveOntoFloor(center, ground.ChestMargin + 0.15, MaxMove) is { } moved &&
            ground.SameSide(center, moved))
            center = moved;
        g.Center = center;

        double xx = 0, yy = 0, xy = 0;
        foreach (var p in points)
        {
            var d = p - mean;
            xx += d.X * d.X;
            yy += d.Y * d.Y;
            xy += d.X * d.Y;
        }
        var theta = 0.5 * Math.Atan2(2 * xy, xx - yy);
        g.Axis = new Vec2(Math.Cos(theta), Math.Sin(theta));
        g.Along = Span(points, g.Axis);
        g.Across = Span(points, g.Axis.Perp);
        g.Spread = points.Max(p => Vec2.Distance(p, center));
    }

    private static double Span(IReadOnlyList<Vec2> points, Vec2 axis) =>
        points.Max(p => p.Dot(axis)) - points.Min(p => p.Dot(axis));

    // ---------- Um baú e dois ----------

    private void PlanSingle(TreasureCluster g)
    {
        g.Mode = TreasureMode.Single;
        Add(g, PlaceLone(g.Members[0]));
        g.Center = g.Chests[0].Box.Center;
        g.Angle = g.Chests[0].AngleDeg;
    }

    /// <summary>
    /// Um baú sozinho: no fundo de um corredor sem saída, de frente para quem chega; perto de uma
    /// parede, de costas para ela; no meio da sala, alinhado com ela e olhando para a entrada.
    /// </summary>
    private TreasurePlacedChest PlaceLone(TreasureAnchor member)
    {
        var anchor = member.At;
        var budget = Budget(member);
        var art = family.Single;
        var scale = family.SingleScale;
        if (DeadEnd([anchor], anchor, art, scale, 0.68) is { } end &&
            PlaceChest(art, anchor, Facing(end.Wall.Normal), end.Scale, end.Wall, anchor, budget) is { } facing)
            return facing;

        var wall = ground.PassageAt(anchor) is { } passage
            ? SideOf(passage, anchor, [anchor])
            : ground.WallAt(anchor, WallReach);
        var angle = wall is { } w
            ? Facing(w.Normal)
            : FreeAngle(anchor) + context.Chance(anchor, "baú: giro") * 10 - 5;
        return PlaceChest(art, anchor, angle, scale, wall, anchor, budget) ?? Tight(art, anchor, angle);
    }

    /// <summary>
    /// Quanto um baú ainda pode andar a partir do ponto em que conta: o limite vale desde o ponto
    /// pintado (um que caiu na beira da rocha já andou um pouco para voltar ao chão).
    /// </summary>
    private static double Budget(TreasureAnchor member) =>
        Math.Max(0.25, MaxMove - Vec2.Distance(member.At, new Vec2(member.Item.X, member.Item.Y)));

    private void PlanPair(TreasureCluster g)
    {
        g.Mode = TreasureMode.Pair;
        g.Radius = 0.7;
        var gap = Vec2.Distance(g.Points[0], g.Points[1]);
        var width = family.Diamond ? 1.12 : Math.Clamp(1.15 + 0.22 * (gap - 0.55), 1.15, 1.35);
        if (ground.TryCage(g.Center, out var middle, out var free))
        {
            (g.Center, g.CageRadius) = (middle, free);
            width = Math.Min(width, Math.Max(0.8, 1.6 * free));
        }

        var chest = PlaceBig(g, family.Pair, width);
        // Onde falta fundo (corredor de 1 quadrado), o baú mais raso e comprido, deixando passagem.
        var floor = ground.PassageAt(g.Center) is { } lane ? lane.Width - 2 * ground.WallHalf : double.PositiveInfinity;
        if (!IsBig(chest) || floor - chest!.Value.Box.Height < 0.18)
        {
            var fits = Math.Min(width, (floor - 0.2) * family.Shallow.Width / family.Shallow.Depth);
            if (PlaceBig(g, family.Shallow, Math.Max(MinPairWidth + 0.02, fits)) is { } shallow && IsBig(shallow) &&
                (!IsBig(chest) || shallow.Box.Height < chest!.Value.Box.Height))
                chest = shallow;
        }

        if (!IsBig(chest))
        {
            // Num corredor estreito, os dois lado a lado ao longo dele antes de cada um por si.
            if (!TryPlanFile(g)) PlanApart(g);
            return;
        }
        Add(g, chest!.Value);
        g.Angle = chest.Value.AngleDeg;

        static bool IsBig(TreasurePlacedChest? c) => c is { Tight: false } big && big.Box.Width >= MinPairWidth;
    }

    /// <summary>O baú grande de um par, no meio dos dois.</summary>
    private TreasurePlacedChest? PlaceBig(TreasureCluster g, TreasureChestArt art, double width)
    {
        var scale = width / art.Width;
        if (DeadEnd(g.Points, g.Center, art, scale, MinPairWidth) is { } end)
        {
            g.Wall = end.Wall;
            return PlaceChest(art, g.Center, Facing(end.Wall.Normal), end.Scale, end.Wall, g.Center, MaxMove);
        }

        var wall = ground.PassageAt(g.Center) is { } passage ? SideOf(passage, g.Center, g.Points) : GroupWall(g);
        if (wall is { } w && !Reaches(w, g.Center, art.Depth * scale)) wall = null;
        g.Wall = wall;
        var angle = wall is { } found ? Facing(found.Normal) : AxisAngle(g);
        return PlaceChest(art, g.Center, angle, scale, wall, g.Center, MaxMove);
    }

    /// <summary>Não cabe um baú maior: cada um sozinho, no lugar dele e do tamanho que couber.</summary>
    private void PlanApart(TreasureCluster g)
    {
        g.Mode = TreasureMode.Apart;
        g.Wall = null;
        foreach (var member in g.Members) Add(g, PlaceLone(member));
        g.Angle = g.Chests[0].AngleDeg;
    }

    // ---------- Fileiras ----------

    /// <summary>
    /// De três em diante, antes do monte: num corredor estreito, em fila de um lado; bem espaçados em
    /// linha reta, uma fileira de propósito; espaçados ao longo de duas paredes, um L de fileiras.
    /// </summary>
    private bool TryPlanRow(TreasureCluster g)
    {
        if (TryPlanFile(g)) return true;
        if (!Spaced(g.Points, RowPitch)) return false;
        if (g.Across <= RowThickness && g.Along >= 3 * Math.Max(g.Across, 0.4)) return TryPlanStraight(g);
        return TryPlanWallRows(g);
    }

    /// <summary>Nenhum par mais junto que o passo.</summary>
    private static bool Spaced(IReadOnlyList<Vec2> points, double pitch)
    {
        var sorted = points.OrderBy(p => p.X).ToList();
        for (var i = 0; i < sorted.Count; i++)
            for (var j = i + 1; j < sorted.Count && sorted[j].X - sorted[i].X < pitch; j++)
                if (Vec2.Distance(sorted[i], sorted[j]) < pitch) return false;
        return true;
    }

    /// <summary>Num corredor estreito não cabe um monte: os baús vão em fila encostados num lado.</summary>
    private bool TryPlanFile(TreasureCluster g)
    {
        if (ground.PassageAt(g.Center) is not { } passage) return false;
        var along = Canonical(passage.Normal);
        // Todos no mesmo trecho reto do corredor.
        if (g.Points.Any(p => Math.Abs((p - passage.Middle).Dot(along.Perp)) > passage.Width / 2 + 0.1)) return false;
        if (SideOf(passage, g.Center, g.Points) is not { } side) return false;

        var depth = passage.Width - ground.BackGap - ground.ChestMargin;
        var scale = Math.Min(family.SingleScale, depth / family.Single.Depth);
        if (scale < 0.6 * family.SingleScale) return false;

        // Cada um encostado no lado escolhido, bem atrás de onde ele vai ficar.
        return TryRow(g, along, g.Center, side.Normal, scale, spot =>
            ground.Map.Raycast(spot, -side.Normal, passage.Width) is { } hit && hit.Inward.Dot(side.Normal) > 0.8
                ? new TreasureBacking(hit.Point, hit.Inward, hit.Distance)
                : null, needsWall: true);
    }

    /// <summary>Uma fileira reta; com uma parede paralela por perto, encostada nela.</summary>
    private bool TryPlanStraight(TreasureCluster g)
    {
        var along = Canonical(g.Axis);
        var walls = new List<TreasureBacking>();
        foreach (var p in g.Points)
            if (ground.WallAt(p, 1.0) is { } hit && Math.Abs(hit.Normal.Dot(along)) < 0.35) walls.Add(hit);
        var mean = new Vec2(g.Points.Average(p => p.X), g.Points.Average(p => p.Y));

        if (walls.Count > 0)
        {
            var first = walls[0].Normal;
            var same = walls.Where(w => w.Normal.Dot(first) >= 0.9).ToList();
            if (same.Count * 2 >= g.Count)
            {
                var normal = (same.Aggregate(Vec2.Zero, (s, w) => s + w.Normal) / same.Count).Unit;
                var line = Median(same.Select(w => w.Point.Dot(normal)));
                TreasureBacking Behind(Vec2 spot) => new(spot + normal * (line - spot.Dot(normal)), normal, 0);
                if (TryRow(g, along, mean, normal, family.SingleScale, spot => Behind(spot), needsWall: true))
                    return true;
            }
        }

        // Solta: a frente fica para o lado de quem chega.
        var view = ground.ViewFrom(g.Center);
        var front = along.Perp.Dot(view) >= -along.Perp.Dot(view) - 1e-9 ? along.Perp : -along.Perp;
        return TryRow(g, along, mean, front, family.SingleScale, _ => null, needsWall: false);
    }

    /// <summary>
    /// Os baús em linha reta, com o mesmo passo e a mesma frente. <paramref name="backing"/> diz a
    /// parede atrás de cada um. Se algum não couber sem andar demais, desfaz tudo.
    /// </summary>
    private bool TryRow(
        TreasureCluster g, Vec2 along, Vec2 origin, Vec2 front, double scale, Func<Vec2, TreasureBacking?> backing,
        bool needsWall)
    {
        var art = family.Single;
        var order = Enumerable.Range(0, g.Count)
            .Select(i => (Index: i, T: (g.Points[i] - origin).Dot(along)))
            .OrderBy(x => x.T).ThenBy(x => x.Index)
            .ToList();
        var first = order[0].T;
        var natural = order[^1].T - first;
        var pitch = Math.Max(natural / (g.Count - 1), art.Width * scale + 0.05);
        if ((pitch * (g.Count - 1) - natural) / 2 > 0.55)
        {
            // Apertado: os baús encolhem um pouco em vez de a fila andar demais.
            pitch = (natural + 1.1) / (g.Count - 1);
            scale = Math.Min(scale, (pitch - 0.05) / art.Width);
            if (scale < 0.75 * family.SingleScale) return false;
        }

        var middle = first + natural / 2;
        var even = order.Select((_, k) => middle + (k - (g.Count - 1) / 2.0) * pitch).ToList();
        // Passo igual, a não ser que isso tire algum do lugar demais.
        if (even.Zip(order).Any(x => Math.Abs(x.First - x.Second.T) > 0.55)) even = order.Select(x => x.T).ToList();

        var mark = ground.ChestMark;
        var placed = new List<TreasurePlacedChest>(g.Count);
        var angle = Facing(front);
        for (var k = 0; k < order.Count; k++)
        {
            var member = g.Members[order[k].Index];
            var spot = origin + along * even[k];
            var wall = backing(spot);
            if ((needsWall && wall is null) ||
                PlaceChest(art, spot, angle, scale, wall, member.At, Budget(member), upright: true) is not
                    { Tight: false } chest)
            {
                ground.RollbackChests(mark);
                return false;
            }
            ground.AddChest(chest.Box);
            placed.Add(chest);
        }
        g.Mode = TreasureMode.Row;
        g.Angle = angle;
        g.Chests.AddRange(placed);
        return true;
    }

    /// <summary>
    /// Espaçados ao longo de paredes (um L, ou a volta da sala): cada lado vira uma fileira encostada
    /// na própria parede. Só vale se cada lado estiver em linha reta.
    /// </summary>
    private bool TryPlanWallRows(TreasureCluster g)
    {
        var walls = new List<TreasureBacking>(g.Count);
        foreach (var p in g.Points)
        {
            if (ground.WallAt(p, 1.0) is not { } hit) return false;
            walls.Add(hit);
        }

        var sides = new List<(Vec2 Normal, List<int> Members)>();
        for (var i = 0; i < g.Count; i++)
        {
            var normal = walls[i].Normal;
            var side = sides.FindIndex(s => s.Normal.Dot(normal) >= 0.9);
            if (side < 0) sides.Add((normal, [i]));
            else sides[side].Members.Add(i);
        }
        // Um L tem dois lados; com três ou quatro, cada um precisa ser mesmo uma fileira.
        if (sides.Count > 4 || (sides.Count > 2 && sides.Any(s => s.Members.Count < 2)) ||
            sides.Any(s => Span(s.Members.Select(i => g.Points[i]).ToList(), s.Normal) > RowThickness))
            return false;

        var mark = ground.ChestMark;
        var placed = new TreasurePlacedChest[g.Count];
        foreach (var (normal, members) in sides)
        {
            var line = Median(members.Select(i => walls[i].Point.Dot(normal)));
            foreach (var i in members)
            {
                var p = g.Points[i];
                var back = new TreasureBacking(p + normal * (line - p.Dot(normal)), normal, 0);
                if (PlaceChest(family.Single, p, Facing(normal), family.SingleScale, back, p, Budget(g.Members[i]), upright: true)
                    is not { Tight: false } chest)
                {
                    ground.RollbackChests(mark);
                    return false;
                }
                ground.AddChest(chest.Box);
                placed[i] = chest;
            }
        }
        g.Mode = TreasureMode.Row;
        g.Angle = placed[0].AngleDeg;
        g.Chests.AddRange(placed);
        return true;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1
            ? sorted[sorted.Count / 2]
            : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    // ---------- Tesouros ----------

    private void PlanHeap(TreasureCluster g)
    {
        g.Mode = g.Count <= 5 ? TreasureMode.Trove : TreasureMode.Hoard;
        g.Wall = ground.PassageAt(g.Center) is { } passage ? SideOf(passage, g.Center, g.Points) : GroupWall(g);
        if (g.Wall is null && ground.TryCage(g.Center, out var middle, out var free))
        {
            if (free < MinCage)
            {
                PlanApart(g);
                return;
            }
            (g.Center, g.CageRadius) = (middle, free);
        }

        g.Radius = g.Mode == TreasureMode.Trove
            ? Math.Clamp(0.98 + 0.1 * (g.Count - 3) + 0.35 * Math.Max(0, g.Spread - 0.7), 0.98, 1.6)
            : Math.Clamp(1.25 + 0.1 * (g.Count - 6) + 0.3 * g.Across, 1.25, 2.2);
        if (!double.IsPositiveInfinity(g.CageRadius)) g.Radius = Math.Max(MinCage, Math.Min(g.Radius, g.CageRadius));

        var width = g.Mode == TreasureMode.Trove
            ? Math.Min(1.05 + 0.08 * (g.Count - 3), 1.55 * g.Radius)
            : Math.Min(1.34, 1.2 + 0.02 * (g.Count - 6));
        if (g.Wall is { } w && !Reaches(w, g.Center, family.Main.Depth * width / family.Main.Width)) g.Wall = null;
        g.Angle = g.Wall is { } found ? Facing(found.Normal) : HeapAngle(g);

        // O baú grande fica um pouco para trás: o ouro se derrama na frente dele.
        var back = g.Mode == TreasureMode.Trove ? 0.24 * g.Radius : 0.3;
        var want = g.Wall is null ? g.Center - Forward(g.Angle) * back : g.Center;
        var main = PlaceChest(family.Main, want, g.Angle, width / family.Main.Width, g.Wall, g.Center, MaxMove);
        if (main is not { Tight: false } || main.Value.Box.Width < 0.85)
        {
            var shallow = PlaceChest(
                family.Shallow, want, g.Angle, width / family.Shallow.Width, g.Wall, g.Center, MaxMove);
            if (shallow is { Tight: false } s && (main is not { Tight: false } m || s.Box.Width > m.Box.Width))
                main = shallow;
        }
        if (main is not { Tight: false } big)
        {
            PlanApart(g);
            return;
        }
        Add(g, big);
    }

    /// <summary>Solto no meio: um grupo comprido segue o próprio eixo; os outros olham para a entrada.</summary>
    private double HeapAngle(TreasureCluster g) =>
        g.Along > 2.4 * Math.Max(g.Across, 0.6) ? AxisAngle(g) : FreeAngle(g.Center);

    /// <summary>A parede em que o grupo se encosta: pelo menos metade dos baús perto dela.</summary>
    private TreasureBacking? GroupWall(TreasureCluster g)
    {
        var hits = new List<TreasureBacking>();
        foreach (var p in g.Points)
            if (ground.WallAt(p, WallReach) is { } hit) hits.Add(hit);
        if (hits.Count == 0 || hits.Count * 2 < g.Count) return null;

        var nearest = hits.OrderBy(h => h.Distance).ThenBy(h => h.Point.Y).ThenBy(h => h.Point.X).First();
        var sum = hits.Aggregate(Vec2.Zero, (s, h) => s + h.Normal) / hits.Count;
        // Num canto as normais discordam: encosta numa parede só, nunca na diagonal.
        var normal = sum.LengthSquared >= 0.8 ? sum.Unit : nearest.Normal;
        // O ponto da parede bem atrás do meio do grupo.
        var point = ground.Map.Raycast(g.Center, -normal, 2.5) is { } behind && behind.Inward.Dot(normal) > 0.85
            ? behind.Point
            : nearest.Point;
        return new TreasureBacking(point, normal, (g.Center - point).Dot(normal));
    }

    /// <summary>
    /// No corredor, o lado em que o grupo foi pintado; no meio, a parede de cima (ou a da esquerda).
    /// </summary>
    private TreasureBacking? SideOf(Chord passage, Vec2 center, IReadOnlyList<Vec2> points)
    {
        var side = passage.Normal.Perp;
        var offset = points.Average(p => (p - passage.Middle).Dot(side));
        if (Math.Abs(offset) <= 0.03)
        {
            if (side.Y > 1e-9 || (Math.Abs(side.Y) <= 1e-9 && side.X > 0)) side = -side;
        }
        else if (offset < 0) side = -side;
        if (ground.Map.Raycast(center, side, passage.Width + 0.2) is not { } hit) return null;
        var normal = hit.Inward.Dot(-side) > 0.9 ? hit.Inward : -side;
        return new TreasureBacking(hit.Point, normal, hit.Distance);
    }

    /// <summary>
    /// No fundo de um corredor sem saída, o baú fica de costas para o fundo, de frente para quem chega.
    /// Null quando não é um fundo, ou quando atravessado ali ele ficaria estreito demais.
    /// </summary>
    private (TreasureBacking Wall, double Scale)? DeadEnd(
        IReadOnlyList<Vec2> points, Vec2 center, TreasureChestArt art, double scale, double minWidth)
    {
        if (ground.PassageAt(center, 2.3) is not { } passage) return null;
        var fit = Math.Min(scale, (passage.Width - 2 * ground.ChestMargin - 0.02) / art.Width);
        if (fit * art.Width < minWidth) return null;
        var along = passage.Normal;
        var halfSpan = points.Max(p => Math.Abs((p - center).Dot(along)));
        foreach (var toCap in new[] { along, -along })
        {
            if (ground.Map.Raycast(center, toCap, halfSpan + WallReach) is not { } cap ||
                cap.Inward.Dot(-toCap) < 0.8) continue;
            if (ground.Map.Raycast(center, -toCap, 3) is { } open && open.Distance < cap.Distance + 1) continue;
            return (new TreasureBacking(cap.Point, cap.Inward, cap.Distance), fit);
        }
        return null;
    }

    // ---------- Giros ----------

    /// <summary>A frente do baú (o lado de baixo da arte) para um ângulo dado.</summary>
    private static Vec2 Forward(double angle) => Vec2.FromAngle(angle + 90);

    /// <summary>O giro que deixa a frente voltada para uma direção.</summary>
    private static double Facing(Vec2 front) => Wrap(front.AngleDeg - 90);

    private static double Wrap(double degrees)
    {
        var angle = Math.IEEERemainder(degrees, 360);
        return angle <= -180 + 1e-9 ? angle + 360 : angle;
    }

    /// <summary>No meio da sala: alinhado com ela, de 90 em 90, olhando para quem chega.</summary>
    private double FreeAngle(Vec2 at)
    {
        var axis = ground.RoomAxis(at);
        var view = ground.ViewFrom(at);
        var best = axis;
        for (var turn = 90.0; turn < 360; turn += 90)
            if (Forward(axis + turn).Dot(view) > Forward(best).Dot(view) + 1e-9) best = axis + turn;
        return Wrap(best);
    }

    /// <summary>Solto: a largura segue o eixo do grupo (de 45 em 45 a partir do eixo da sala).</summary>
    private double AxisAngle(TreasureCluster g)
    {
        var room = ground.RoomAxis(g.Center);
        var snapped = room + Math.Round((g.Axis.AngleDeg - room) / 45) * 45;
        var view = ground.ViewFrom(g.Center);
        return Wrap(Forward(snapped).Dot(view) >= Forward(snapped + 180).Dot(view) - 1e-9 ? snapped : snapped + 180);
    }

    private static Vec2 Canonical(Vec2 axis) =>
        axis.X < -1e-9 || (Math.Abs(axis.X) <= 1e-9 && axis.Y < 0) ? -axis : axis;

    // ---------- Pôr um baú ----------

    /// <summary>Se dá para encostar o baú na parede sem andar mais do que pode.</summary>
    private bool Reaches(TreasureBacking wall, Vec2 center, double depth) =>
        Math.Abs(ground.BackGap + depth / 2 - (center - wall.Point).Dot(wall.Normal)) <= MaxMove + 0.05;

    /// <summary>
    /// Põe um baú: de costas para a parede dada, todo no chão e fora do que estiver no caminho. Num
    /// aperto ele encolhe, gira ou cede às poças (nunca à parede, à grade, à porta, às escadas nem a
    /// outro baú, a partir de
    /// <paramref name="home"/>). Null quando não cabe de jeito nenhum.
    /// </summary>
    private TreasurePlacedChest? PlaceChest(
        TreasureChestArt art, Vec2 want, double angle, double scale, TreasureBacking? wall, Vec2 home, double maxMove,
        bool upright = false)
    {
        if (wall is { } w)
        {
            // Pouco fundo (corredor estreito): o baú encolhe até caber.
            var room = ground.DepthAcross(w) - ground.BackGap - ground.ChestMargin;
            if (art.Depth * scale > room) scale = Math.Max(0.4, room / art.Depth);
            var snapped = want + w.Normal *
                (ground.BackGap + art.Depth * scale / 2 - (want - w.Point).Dot(w.Normal));
            if (Vec2.Distance(snapped, home) <= maxMove) want = snapped;
        }

        const TreasureAvoid solid = TreasureAvoid.Fences | TreasureAvoid.Holes | TreasureAvoid.Solids | TreasureAvoid.Chests;
        var margin = ground.ChestMargin;
        var placed = Try(art, want, angle, scale, home, maxMove, margin, TreasureAvoid.Everything, Upright)
                     ?? Try(art, want, angle, scale, home, maxMove, margin, solid, Upright);
        if (placed is not null || upright) return placed;

        // Num aperto: no tamanho de um baú sozinho, girando, e por último encostando um pouco na arte
        // da parede. Sem andar mais do que pode: se nem assim couber, a regra é que cede.
        var small = Math.Min(scale, family.SingleScale);
        var relaxed = ground.RelaxedMargin;
        return Try(art, want, angle, small, home, maxMove, margin, solid, Squeeze)
               ?? Try(art, want, angle, small, home, maxMove, relaxed, solid & ~TreasureAvoid.Holes, Squeeze)
               ?? Around(art, angle, small, home, maxMove, relaxed, solid & ~TreasureAvoid.Holes);
    }

    /// <summary>
    /// Em volta do ponto, dentro do que pode andar e encolhendo mais um pouco, sem nunca ceder a
    /// escadas, portas nem outros baús (um baú embaixo deles sumiria). A busca é grossa de propósito
    /// (o ajuste fino é do próprio encaixe) para continuar rápida enquanto o mouse se mexe.
    /// </summary>
    private TreasurePlacedChest? Around(
        TreasureChestArt art, double angle, double scale, Vec2 home, double maxMove, double margin, TreasureAvoid avoid)
    {
        foreach (var shrink in (double[])[0.8, 0.6, 0.45])
            foreach (var part in (double[])[0.5, 1])
                for (var k = 0; k < 8; k++)
                    foreach (var turn in (double[])[0, 90])
                    {
                        var s = scale * shrink;
                        var box = new OrientedBox(
                            home + Vec2.FromAngle(angle + 45 * k) * (maxMove * part), art.Width * s, art.Depth * s,
                            Wrap(angle + turn));
                        if (ground.TryFit(ref box, new TreasureFitRules(home, maxMove, margin, avoid)))
                            return TreasurePlacedChest.Of(art, box, s);
                    }
        return null;
    }

    private TreasurePlacedChest? Try(
        TreasureChestArt art, Vec2 want, double angle, double scale, Vec2 home, double maxMove, double margin, TreasureAvoid avoid,
        (double Turn, double Shrink)[] attempts)
    {
        foreach (var (turn, shrink) in attempts)
        {
            var s = scale * shrink;
            var box = new OrientedBox(want, art.Width * s, art.Depth * s, Wrap(angle + turn));
            if (ground.TryFit(ref box, new TreasureFitRules(home, maxMove, margin, avoid)))
                return TreasurePlacedChest.Of(art, box, s);
        }
        return null;
    }

    /// <summary>Não coube em lugar nenhum: pequeno, onde foi pintado, e só o que cair no chão aparece.</summary>
    private TreasurePlacedChest Tight(TreasureChestArt art, Vec2 at, double angle)
    {
        var scale = family.SingleScale * 0.55;
        var box = new OrientedBox(at, art.Width * scale, art.Depth * scale, angle);
        return TreasurePlacedChest.Of(art, box, scale) with { Tight = true };
    }

    private void Add(TreasureCluster g, TreasurePlacedChest chest)
    {
        g.Chests.Add(chest);
        ground.AddChest(chest.Box);
    }
}
