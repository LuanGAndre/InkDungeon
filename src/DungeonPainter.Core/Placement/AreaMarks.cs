namespace DungeonPainter.Core;

/// <summary>Os tamanhos (diâmetros em quadrados) e os nomes de um tipo de marca.</summary>
/// <param name="Single">Uma sozinha.</param>
/// <param name="Cap">A maior que um grupo vira.</param>
/// <param name="Chain">Cada uma de uma fileira comprida.</param>
/// <param name="Smallest">Até quanto uma sozinha encolhe para caber.</param>
internal sealed record MarkStyle(
    double Single, double Cap, double Chain, double Smallest, string Name, string Grown, string ChainName)
{
    public static MarkStyle Of(TrapProfile profile) => profile switch
    {
        { Behavior: TrapBehavior.Net } => new(1.4, 3.5, 1.35, 0.9, "Rede", "Rede grande", "Rede da fileira"),
        { Name: "Explosão" } => new(
            1.4, 4, 1.25, 0.8, "Marca de explosão", "Grande marca de explosão", "Marca do rastro de explosões"),
        { Name: "Runa mágica" } => new(1.5, 6, 1.1, 0.8, "Círculo mágico", "Círculo mágico grande", "Runa da trilha"),
        _ => new(1.5, 6, 1.1, 0.8, profile.Name, profile.Name, profile.Name),
    };
}

/// <summary>Uma marca ainda por encaixar nas paredes.</summary>
/// <param name="Members">As posições, no grupo, das armadilhas que a formam.</param>
/// <param name="Grown">Um grupo que virou uma peça só: o botão direito a apaga inteira.</param>
/// <param name="Around">Em volta de algo (um anel de runas): cerca nenhuma a corta.</param>
internal sealed record MarkPlan(
    Vec2 Center, double Diameter, double AngleDeg, IReadOnlyList<int> Members, bool Grown, bool Chain, bool Around)
{
    /// <summary>Uma rede, quase quadrada.</summary>
    public bool Net { get; init; }
}

/// <summary>
/// Runas, explosões e redes. Um grupo curto (até 3 quadrados de ponta a ponta) vira uma peça só,
/// maior; um anel de runas vira um círculo em volta; uma fileira comprida vira uma trilha de marcas
/// separadas, que não passam de um quadrado das pontas; uma área cheia vira uma peça no tamanho
/// máximo. Cada uma é afastada das paredes (até 0,6) ou encolhida para caber.
/// </summary>
internal static class AreaMarks
{
    private const double GrowSpan = 3.0;
    private const double GrowExtra = 0.95;
    private const double Slack = 0.15;        // uma armadilha até isto fora de uma peça grande conta como coberta
    private const double SameSpot = 0.8;     // numa trilha de runas, mais juntas que isto são uma só
    private const double NetSpacing = 1.5;
    private const double Tuck = 0.07;        // quanto uma marca pode entrar embaixo da parede
    private const double Budget = 0.6;       // quanto uma marca anda para caber
    private const double GrownBudget = 0.9;  // uma grande anda um pouco mais, sem soltar ninguém

    /// <summary>Os lugares de uma trilha num quadriculado, para achar os vizinhos sem comparar todos.</summary>
    private sealed class SpotGrid(double cell)
    {
        private readonly Dictionary<(int, int), List<int>> _cells = [];

        private (int X, int Y) Cell(Vec2 p) => ((int)Math.Floor(p.X / cell), (int)Math.Floor(p.Y / cell));

        public void Add(int index, Vec2 at)
        {
            if (!_cells.TryGetValue(Cell(at), out var list)) _cells[Cell(at)] = list = [];
            list.Add(index);
        }

        /// <summary>Os das 3x3 casas em volta: pega todos a até uma casa de distância.</summary>
        public IEnumerable<int> Around(Vec2 at)
        {
            var (x, y) = Cell(at);
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                    if (_cells.TryGetValue((x + dx, y + dy), out var list))
                        foreach (var index in list)
                            yield return index;
        }
    }

    public static IEnumerable<MarkPiece> Build(AreaScene scene, AreaGroup group)
    {
        var style = MarkStyle.Of(group.Profile);
        if (group.OffFloor)
        {
            yield return OffFloor(group, style);
            yield break;
        }
        var net = group.Behavior == TrapBehavior.Net;
        foreach (var plan in Layout(scene, group, style, Enumerable.Range(0, group.Count).ToList()))
            yield return Piece(scene, group, style, plan with { Net = net });
    }

    private static List<MarkPlan> Layout(
        AreaScene scene, AreaGroup whole, MarkStyle style, IReadOnlyList<int> members)
    {
        var group = whole.Subset(members);
        if (group.Count == 1)
        {
            var at = group.Points[0];
            return [new MarkPlan(at, style.Single, SingleAngle(scene, group, at), members, false, false, false)];
        }

        var span = AreaGraph.Span(group.Points);
        var form = AreaGraph.Form(group);
        var around = form == AreaForm.Ring && span + GrowExtra <= style.Cap;
        if (span <= GrowSpan + 1e-6 || around)
        {
            var grown = Grown(scene, group, style, members, span, around);
            // Num corredor apertado ou dobrando uma quina de rocha, uma peça grande não serve: viram uma
            // fileira. Só um anel pode ter um pilar no meio.
            var serves = FitsPassage(scene, grown, group.Points) &&
                         (around || Sees(scene.Map, grown.Center, group.Points));
            return serves ? [grown] : Trail(scene, whole, style, members);
        }
        if (form is AreaForm.Line or AreaForm.Ring || AreaGraph.PathLike(group))
            return Trail(scene, whole, style, members);

        // Uma área cheia: uma peça no meio; quem fica de fora dela (ou do outro lado da rocha) forma as suas.
        var area = Grown(scene, group, style, members, span, false);
        if (!scene.Map.IsFloor(area.Center)) return Trail(scene, whole, style, members);
        var covered = new List<int>();
        var left = new List<int>();
        for (var i = 0; i < group.Count; i++)
        {
            var at = group.Points[i];
            var inside = Vec2.Distance(at, area.Center) <= area.Diameter / 2 + Slack &&
                         scene.Map.Visible(area.Center, at);
            (inside ? covered : left).Add(members[i]);
        }
        if (left.Count == 0) return [area];
        if (covered.Count == 0) return Trail(scene, whole, style, members);

        var plans = new List<MarkPlan> { area with { Members = covered, Grown = covered.Count > 1 } };
        foreach (var part in whole.Subset(left).Parts())
            plans.AddRange(Layout(scene, whole, style, part.Select(i => left[i]).ToList()));
        return plans;
    }

    private static MarkPlan Grown(
        AreaScene scene, AreaGroup group, MarkStyle style, IReadOnlyList<int> members, double span, bool around)
    {
        double left = group.Points.Min(p => p.X), right = group.Points.Max(p => p.X);
        double top = group.Points.Min(p => p.Y), bottom = group.Points.Max(p => p.Y);
        var center = new Vec2((left + right) / 2, (top + bottom) / 2);
        var diameter = Math.Clamp(span + GrowExtra, style.Single, style.Cap);
        return new MarkPlan(center, diameter, SingleAngle(scene, group, center), members, true, false, around);
    }

    private static double SingleAngle(AreaScene scene, AreaGroup group, Vec2 at)
    {
        if (group.Behavior == TrapBehavior.Net)
            return scene.Axis(at) + (scene.Context.Chance(at, "rede-giro") - 0.5) * 16;
        return group.Profile.Name == "Explosão" ? scene.Context.Chance(at, "explosao-giro") * 360 : 0;
    }

    /// <summary>Se o centro está no chão e de lá se vê cada armadilha.</summary>
    private static bool Sees(FloorMap map, Vec2 center, IReadOnlyList<Vec2> points) =>
        map.IsFloor(center) && points.All(p => map.Visible(center, p));

    private static bool FitsPassage(AreaScene scene, MarkPlan plan, IReadOnlyList<Vec2> points)
    {
        if (scene.Context.PassageAt(plan.Center, 2.6) is not { } chord) return true;
        // A peça precisa caber de largo, ou os pontos não passam muito da largura.
        var across = points.Max(p => Math.Abs((p - plan.Center).Dot(chord.Normal)));
        return chord.Width - 2 * scene.WallHalf + 2 * Tuck >= Math.Min(plan.Diameter, 2 * across + 0.6);
    }

    /// <summary>Uma fileira comprida: marcas separadas ao longo dela.</summary>
    private static List<MarkPlan> Trail(
        AreaScene scene, AreaGroup whole, MarkStyle style, IReadOnlyList<int> members)
    {
        var group = whole.Subset(members);
        var net = group.Behavior == TrapBehavior.Net;
        if (net && AreaGraph.PathLike(group)) return NetRow(scene, group, style, members);

        // Uma em cada armadilha; as quase no mesmo lugar são uma só. Uma vizinha mais longe que o
        // tamanho de uma marca não muda nada: o quadriculado só precisa alcançar até aí.
        var spacing = net ? 1.35 : SameSpot;
        var grid = new SpotGrid(Math.Max(spacing, style.Chain));
        var spots = new List<(Vec2 At, List<int> Members)>();
        for (var i = 0; i < group.Count; i++)
        {
            var at = group.Points[i];
            var near = -1;
            var closest = spacing;
            foreach (var s in grid.Around(at))
            {
                var d = Vec2.Distance(spots[s].At, at);
                if (d < closest || (near >= 0 && d == closest && s < near)) (near, closest) = (s, d);
            }
            if (near >= 0) spots[near].Members.Add(members[i]);
            else
            {
                grid.Add(spots.Count, at);
                spots.Add((at, [members[i]]));
            }
        }

        return spots.Select((spot, s) =>
        {
            var nearest = style.Chain;
            foreach (var other in grid.Around(spot.At))
                if (other != s) nearest = Math.Min(nearest, Vec2.Distance(spots[other].At, spot.At));
            var diameter = Math.Clamp(nearest + 0.05, 0.85, style.Chain);
            var angle = 0.0;
            if (net) angle = SingleAngle(scene, group, spot.At);
            else if (group.Profile.Name == "Explosão")
            {
                diameter *= 0.92 + 0.16 * scene.Context.Chance(spot.At, "explosao-tamanho");
                angle = scene.Context.Chance(spot.At, "explosao-giro") * 360;
            }
            else angle = scene.Context.Chance(spot.At, "runa-giro") * 360;
            return new MarkPlan(spot.At, diameter, angle, spot.Members, false, spots.Count > 1, false);
        }).ToList();
    }

    /// <summary>Redes separadas a cada 1,5 quadrado, ao longo do traço.</summary>
    private static List<MarkPlan> NetRow(AreaScene scene, AreaGroup group, MarkStyle style, IReadOnlyList<int> members)
    {
        var ring = AreaGraph.IsRing(group);
        var line = AreaGraph.Walk(group).Select(i => group.Points[i]).ToList();
        if (ring) line.Add(line[0]);
        var lengths = new double[line.Count];
        for (var i = 1; i < line.Count; i++) lengths[i] = lengths[i - 1] + Vec2.Distance(line[i - 1], line[i]);
        var total = lengths[^1];
        var count = Math.Max(ring ? 3 : 2, (int)Math.Round(total / NetSpacing) + (ring ? 0 : 1));
        var step = ring ? total / count : total / (count - 1);

        var spots = new List<(Vec2 At, double Tangent)>();
        for (var k = 0; k < count; k++)
        {
            var s = Math.Min(total, k * step);
            var i = 1;
            while (i < line.Count - 1 && lengths[i] < s) i++;
            var span = lengths[i] - lengths[i - 1];
            var t = span < 1e-9 ? 0 : (s - lengths[i - 1]) / span;
            spots.Add((Vec2.Lerp(line[i - 1], line[i], t), (line[i] - line[i - 1]).AngleDeg));
        }

        var assigned = spots.Select(_ => new List<int>()).ToList();
        for (var i = 0; i < group.Count; i++)
        {
            var nearest = Enumerable.Range(0, spots.Count)
                .MinBy(s => Vec2.DistanceSquared(spots[s].At, group.Points[i]));
            assigned[nearest].Add(i);
        }

        var diameter = Math.Clamp(step + 0.1, style.Smallest, style.Chain);
        var plans = new List<MarkPlan>();
        foreach (var (spot, covered) in spots.Zip(assigned))
        {
            if (covered.Count == 0) continue;
            var at = spot.At;
            // Um traço que sai do chão e volta passa pela rocha: a rede vai para quem ela cobre.
            if (!scene.Map.IsFloor(at) || !covered.Any(i => scene.Map.Visible(at, group.Points[i])))
                at = covered.Select(i => group.Points[i]).MinBy(p => Vec2.DistanceSquared(p, spot.At));
            var angle = Math.IEEERemainder(spot.Tangent, 90) + (scene.Context.Chance(at, "rede-giro") - 0.5) * 16;
            plans.Add(new MarkPlan(at, diameter, angle, covered.Select(i => members[i]).ToList(), false, true, false));
        }
        return plans;
    }

    /// <summary>Num corredor, no meio e na largura dele; senão, afastada das paredes ou encolhida.</summary>
    /// <param name="smallest">Até quanto pode encolher.</param>
    /// <param name="covered">As armadilhas de uma peça grande: continuam todas dentro dela.</param>
    private static (Vec2 Center, double Diameter) Fit(
        AreaScene scene, MarkStyle style, MarkPlan plan, double smallest, IReadOnlyList<Vec2> covered)
    {
        var map = scene.Map;
        // Uma rede é quase quadrada: o que importa é o canto dela, e a corda não se esconde na parede.
        var net = plan.Net;
        var reach = net ? 0.56 : 0.5;
        var tuck = net ? 0.03 : Tuck;
        double Need(double size) => size * reach - tuck + scene.WallHalf;
        double Room(Vec2 at, double size) => map.IsFloor(at) ? map.DistanceToWall(at, Need(size) + 0.1) : 0;
        if (Room(plan.Center, plan.Diameter) >= Need(plan.Diameter) - 1e-9) return (plan.Center, plan.Diameter);

        // Um anel não encolhe: só se afasta da parede se couber inteiro, e um pilar no meio fica fora
        // do contorno.
        if (plan.Around)
        {
            var moved = Push(map, plan.Center, Need(plan.Diameter), Budget, _ => true);
            return (Room(moved, plan.Diameter) >= Need(plan.Diameter) - 1e-9 ? moved : plan.Center, plan.Diameter);
        }

        if (scene.Context.PassageAt(plan.Center, 3.0) is { } chord &&
            (chord.Width - 2 * scene.WallHalf + 2 * tuck) < plan.Diameter * reach * 2)
        {
            var shift = Math.Clamp((chord.Middle - plan.Center).Dot(chord.Direction), -Budget, Budget);
            var middle = plan.Center + chord.Direction * shift;
            var width = Math.Max(smallest,
                Math.Min(plan.Diameter, (chord.Width - 2 * scene.WallHalf + 2 * tuck) / (2 * reach)));
            return (map.IsFloor(middle) ? middle : plan.Center, width);
        }

        // Do tamanho pedido ao menor: o primeiro que couber depois de empurrado; senão, o menor.
        var budget = covered.Count > 0 ? GrownBudget : Budget;
        var best = (Center: plan.Center, Diameter: plan.Diameter);
        for (var size = plan.Diameter; ; size = Math.Max(smallest, size - 0.15))
        {
            var half = size / 2 + Slack;
            var center = Push(map, plan.Center, Need(size), budget, c => covered.All(p => Vec2.Distance(c, p) <= half));
            best = (center, size);
            if (Room(center, size) >= Need(size) - 1e-9 || size <= smallest + 1e-9) break;
        }
        var room = Room(best.Center, best.Diameter);
        if (covered.Count == 0 && room < Need(best.Diameter))
            best.Diameter = Math.Max(smallest, Math.Min(best.Diameter, (room - scene.WallHalf + tuck) / reach));
        return best;
    }

    /// <summary>
    /// Empurra para longe das paredes (num canto, de uma e depois da outra), sem se afastar mais que o
    /// limite de onde estava.
    /// </summary>
    private static Vec2 Push(FloorMap map, Vec2 from, double need, double budget, Func<Vec2, bool> allowed)
    {
        var center = from;
        for (var pass = 0; pass < 4; pass++)
        {
            if (map.NearestWall(center, need) is not { } hit) break;
            var push = need - hit.Distance + 1e-3;
            while (push > 0.02 &&
                   (Vec2.Distance(from, center + hit.Inward * push) > budget || !allowed(center + hit.Inward * push)))
                push *= 0.85;
            if (push <= 0.02) break;
            var moved = center + hit.Inward * push;
            if (!map.IsFloor(moved) || !map.Visible(center, moved)) break;
            center = moved;
        }
        return center;
    }

    private static MarkPiece Piece(AreaScene scene, AreaGroup whole, MarkStyle style, MarkPlan plan)
    {
        var members = plan.Members.OrderBy(i => whole.Entries[i].Order).ToList();
        var points = members.Select(i => whole.Points[i]).ToList();
        var sources = members.Select(i => whole.Entries[i].Item).ToList();
        // Uma grande nunca encolhe a ponto de deixar alguém de fora.
        var grown = plan.Grown && sources.Count > 1;
        var smallest = grown
            ? Math.Max(style.Smallest, Math.Min(plan.Diameter, AreaGraph.Span(points) + 0.4))
            : style.Smallest;
        var (center, diameter) = Fit(scene, style, plan, smallest, grown && !plan.Around ? points : []);

        var square = whole.Behavior == TrapBehavior.Net;
        var side = diameter * 0.94;
        var cuts = plan.Grown && sources.Count > 1 && !plan.Around ? scene.Barriers.Cuts(points) : [];
        var reach = (square ? side * 0.62 : diameter / 2) + scene.Under;
        AreaOutline outline;
        Lazy<AreaOutline>? clip = null;
        if (cuts.Count == 0 && scene.Map.IsFloor(center) && scene.Map.DistanceToWall(center, reach) >= reach - 1e-9)
        {
            outline = AreaOutline.Of(square
                ? FlatShapes.RoundedRect(center, side, side, plan.AngleDeg, side * 0.18)
                : FlatShapes.Circle(center, diameter / 2));
        }
        else
        {
            var set = AreaField.Build(scene.Map, new AreaSpec
            {
                Body =
                [
                    square
                        ? AreaPrimitive.Box(center, side, side, plan.AngleDeg)
                        : AreaPrimitive.Disc(center, diameter / 2),
                ],
                Forbidden = cuts, Shrink = scene.Under, Seeds = [center, .. points], Halo = 0.15,
            });
            outline = set.Shape.IsEmpty ? AreaOutline.Of(FlatShapes.Circle(center, 0.3)) : set.Shape;
            clip = set.Shape.IsEmpty ? null : set.Halo;
        }

        var name = plan.Grown && sources.Count > 1 ? style.Grown : plan.Chain ? style.ChainName : style.Name;
        var layer = square ? PieceLayer.Area : PieceLayer.Decal;
        return new MarkPiece(
            whole.Profile, center, diameter, plan.AngleDeg, layer,
            AreaArranger.Name(name, sources.Count, members.All(i => whole.Entries[i].IsRandom)), sources)
        {
            RemovesWhole = plan.Grown && sources.Count > 1,
            Flat = [new FlatPart(FlatRole.Trap, outline.Solid, whole.Profile.Name)],
            Outline = outline,
            PaintClip = clip,
            Trail = plan.Chain,
        };
    }

    /// <summary>Fundo na rocha: a tela mostra (para apagar), mas nada é pintado na rocha.</summary>
    private static MarkPiece OffFloor(AreaGroup group, MarkStyle style)
    {
        var at = group.Points[0];
        var outline = AreaOutline.Of(FlatShapes.Circle(at, 0.4));
        return new MarkPiece(
            group.Profile, at, 0.8, 0,
            group.Behavior == TrapBehavior.Net ? PieceLayer.Area : PieceLayer.Decal,
            AreaArranger.Name(style.Name, 1, group.AllRandom) + AreaArranger.OffFloorNote, group.Items)
        {
            Flat = [new FlatPart(FlatRole.Trap, outline.Solid, group.Profile.Name)],
            Outline = outline,
            OffFloor = true,
        };
    }
}
