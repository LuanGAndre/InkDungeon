namespace DungeonPainter.Core;

/// <summary>
/// O que se alastra ou se junta: poças, fogo, fossos de espinhos, gás, raio, estrepes, teias, redes e as
/// marcas (runas e explosões). As vizinhas do mesmo tipo, com chão no caminho e sem porta nem cerca no
/// meio, viram uma peça só, com o contorno de verdade da área: ondulado, escorrido até a parede quando a
/// folga é pequena e cortado nas portas. Fossos abertos, com escada e alçapões são do passo dos fossos.
/// </summary>
internal static class AreaArranger
{
    internal const string OffFloorNote = " (na rocha)";

    /// <summary>As medidas, em quadrados, de uma área que se alastra.</summary>
    /// <param name="Radius">Em volta de cada armadilha.</param>
    /// <param name="Link">Meia largura da ponte entre duas vizinhas.</param>
    private sealed record Style(
        double Radius, double Link, bool Flows, double Wobble, double FillHoles, int Smoothing, double Halo);

    private static Style StyleOf(TrapBehavior behavior) => behavior switch
    {
        TrapBehavior.Pool => new(0.56, 0.5, true, 0.08, 0.35, 1, 0.18),
        TrapBehavior.Fire => new(0.5, 0.43, true, 0.1, 0.35, 1, 0.45),
        TrapBehavior.Gas => new(0.64, 0.56, true, 0.13, 0.55, 1, 0.35),
        TrapBehavior.Scatter => new(0.5, 0.43, true, 0.08, 0.35, 1, 0.12),
        TrapBehavior.SpikePit => new(0.49, 0.49, true, 0, 0.5, 0, 0.06),
        _ => new(0.43, 0.43, false, 0, 0.35, 1, 0.3),
    };

    public static void Arrange(PlacementContext context)
    {
        var entries = context.UnclaimedTraps().Where(Takes).ToList();
        if (entries.Count == 0) return;

        var scene = new AreaScene(context);
        var groups = AreaGroup.Find(scene, entries);
        var bodies = new Dictionary<AreaGroup, List<AreaPrimitive>>();
        var pits = new Dictionary<AreaGroup, (double Axis, List<Vec2> Spots)>();
        foreach (var group in groups.Where(g => !g.OffFloor && IsSurface(g.Behavior)))
        {
            if (group.Behavior == TrapBehavior.SpikePit) pits[group] = PitFrame(scene, group);
            bodies[group] = Body(scene, group, pits.GetValueOrDefault(group));
        }
        var rivals = new AreaRivals(bodies.Where(b => IsLiquid(b.Key.Behavior)));

        var pieces = new List<(int Rank, int Order, Piece Piece)>();
        foreach (var group in groups)
        {
            if (group.Behavior is TrapBehavior.Mark or TrapBehavior.Net)
            {
                foreach (var mark in AreaMarks.Build(scene, group))
                    pieces.Add((Rank(group.Behavior), group.Order, mark));
                continue;
            }
            var piece = group.OffFloor ? OffFloor(group)
                : group.Behavior == TrapBehavior.Web ? Web(scene, group)
                : group.Behavior == TrapBehavior.Lightning ? Lightning(scene, group)
                : Surface(scene, group, bodies[group], rivals.Of(group, bodies), pits.GetValueOrDefault(group));
            pieces.Add((Rank(group.Behavior), group.Order, piece));
        }

        // Na mesma camada, o raio fica por cima do fogo, e o fogo por cima das poças.
        foreach (var (_, _, piece) in pieces.OrderBy(p => p.Rank).ThenBy(p => p.Order)) context.Add(piece);

        foreach (var group in groups.Where(g => !g.OffFloor &&
                     g.Behavior is TrapBehavior.Pool or TrapBehavior.SpikePit))
            BlockHoles(context, group, pits.TryGetValue(group, out var pit) ? pit.Spots : group.Points);
    }

    /// <summary>
    /// Quem vem depois não põe nada em cima das poças e dos fossos: um círculo em cada um e no meio de
    /// cada ponte comprida entre duas vizinhas.
    /// </summary>
    private static void BlockHoles(PlacementContext context, AreaGroup group, IReadOnlyList<Vec2> spots)
    {
        const double Radius = 0.45;
        foreach (var at in spots) context.BlockHole(at, Radius);
        foreach (var (a, b) in AreaGraph.Pruned(group.Points, group.Links))
            if (Vec2.Distance(spots[a], spots[b]) > 1.05)
                context.BlockHole(Vec2.Lerp(spots[a], spots[b], 0.5), Radius);
    }

    /// <summary>Se a armadilha é deste passo. Fossos abertos, com escada e alçapões não são.</summary>
    private static bool Takes(TrapEntry entry) => entry.Behavior is
        TrapBehavior.Pool or TrapBehavior.SpikePit or TrapBehavior.Fire or TrapBehavior.Gas or
        TrapBehavior.Lightning or TrapBehavior.Stamps or TrapBehavior.Scatter or TrapBehavior.Web or
        TrapBehavior.Mark or TrapBehavior.Net;

    private static bool IsSurface(TrapBehavior behavior) => behavior is
        TrapBehavior.Pool or TrapBehavior.SpikePit or TrapBehavior.Fire or TrapBehavior.Gas or
        TrapBehavior.Scatter or TrapBehavior.Stamps;

    private static bool IsLiquid(TrapBehavior behavior) =>
        behavior is TrapBehavior.Pool or TrapBehavior.SpikePit or TrapBehavior.Fire;

    private static int Rank(TrapBehavior behavior) => behavior switch
    {
        TrapBehavior.Pool => 0,
        TrapBehavior.Stamps => 1,
        TrapBehavior.Scatter => 2,
        TrapBehavior.Fire => 3,
        TrapBehavior.Net => 4,
        TrapBehavior.Lightning => 5,
        TrapBehavior.Gas => 6,
        TrapBehavior.Web => 7,
        _ => 8,
    };

    private static PieceLayer LayerOf(TrapBehavior behavior) => behavior switch
    {
        TrapBehavior.Mark => PieceLayer.Decal,
        TrapBehavior.SpikePit => PieceLayer.Pit,
        TrapBehavior.Gas or TrapBehavior.Web => PieceLayer.Veil,
        _ => PieceLayer.Area,
    };

    // ---------- O miolo ----------

    private static double ShrinkOf(AreaScene scene, TrapBehavior behavior) =>
        behavior == TrapBehavior.Gas ? scene.Veil : scene.Under;

    private static List<AreaPrimitive> Body(AreaScene scene, AreaGroup group, (double Axis, List<Vec2> Spots) pit)
    {
        var links = AreaGraph.Pruned(group.Points, group.Links);
        if (group.Behavior == TrapBehavior.SpikePit) return SpikeBody(scene, links, pit.Axis, pit.Spots);

        var style = StyleOf(group.Behavior);
        var shrink = ShrinkOf(scene, group.Behavior);
        var centers = style.Flows ? group.Points.Select(p => AreaFlow.Belly(scene, p, shrink)).ToList() : [.. group.Points];
        var discs = centers.Distinct().ToList();
        var bridges = Bridges(centers, links);
        var body = discs.Select(p => AreaPrimitive.Disc(p, style.Radius)).ToList();
        body.AddRange(bridges.Select(b => AreaPrimitive.Capsule(b.A, b.B, style.Link)));
        if (!style.Flows) return body;

        var spots = discs.Concat(bridges.Select(b => Vec2.Lerp(b.A, b.B, 0.5))).Select(p => (p, style.Radius));
        body.AddRange(AreaFlow.Round(scene, spots, shrink));
        // Entre o lugar pintado e o meio empurrado, nada fica seco.
        body.AddRange(group.Points.Zip(centers)
            .Distinct()
            .Where(pair => Vec2.Distance(pair.First, pair.Second) > 0.05)
            .Select(pair => AreaPrimitive.Capsule(pair.First, pair.Second, style.Link)));
        return body;
    }

    /// <summary>
    /// As pontas de cada ponte, sem repetir. Armadilhas empilhadas no mesmo lugar (num arquivo estranho,
    /// podem ser centenas) não acrescentam nada ao contorno.
    /// </summary>
    private static List<(Vec2 A, Vec2 B)> Bridges(IReadOnlyList<Vec2> centers, List<(int A, int B)> links) =>
        links.Select(l => (A: centers[l.A], B: centers[l.B]))
            .Where(b => Vec2.DistanceSquared(b.A, b.B) > 1e-4)
            .Distinct()
            .ToList();

    /// <summary>
    /// Um buraco de bordas retas no eixo da sala: um quadrado em cada armadilha e o que há entre duas
    /// vizinhas. As posições quase alinhadas nesse eixo se alinham, para as beiradas ficarem retas.
    /// </summary>
    private static List<AreaPrimitive> SpikeBody(
        AreaScene scene, List<(int A, int B)> links, double axis, List<Vec2> spots)
    {
        var side = 2 * StyleOf(TrapBehavior.SpikePit).Radius;
        var squares = spots.Distinct().ToList();
        var bridges = Bridges(spots, links);
        var body = squares.Select(p => AreaPrimitive.Box(p, side, side, axis)).ToList();
        foreach (var (a, b) in bridges)
        {
            var corners = new OrientedBox(a, side, side, axis).Corners()
                .Concat(new OrientedBox(b, side, side, axis).Corners());
            body.Add(AreaPrimitive.Convex(AreaPrimitive.Hull(corners)));
        }
        var middles = bridges.Select(b => Vec2.Lerp(b.A, b.B, 0.5));
        body.AddRange(AreaFlow.Square(scene, [.. squares, .. middles], side, axis, scene.Under));
        return body;
    }

    /// <summary>
    /// O eixo do fosso (o da sala) e onde fica cada quadrado. Um traço reto vira uma vala reta, no eixo
    /// da sala se estiver a até 12 graus dele, senão no dele; o resto se alinha no eixo da sala. Um
    /// quadrado que passa de uma parede só desliza para dentro.
    /// </summary>
    internal static (double Axis, List<Vec2> Spots) PitFrame(AreaScene scene, AreaGroup group)
    {
        var axis = scene.Axis(group.Centroid);
        IReadOnlyList<Vec2> points = group.Points;
        if (group.Count >= 2)
        {
            var (angle, _, _) = AreaGraph.Axes(points);
            var middle = group.Centroid;
            var across = Vec2.FromAngle(angle).Perp;
            if (points.All(p => Math.Abs((p - middle).Dot(across)) <= 0.3))
            {
                var off = Math.IEEERemainder(angle - axis, 90);
                var line = Math.Abs(off) <= 12 ? angle - off : angle;
                axis = Math.IEEERemainder(line, 90);
                var along = Vec2.FromAngle(line);
                points = points.Select(p => middle + along * (p - middle).Dot(along)).ToList();
            }
        }
        var half = StyleOf(TrapBehavior.SpikePit).Radius + scene.Under;
        // Um quadrado que o alinhamento jogaria na rocha fica onde foi pintado.
        var spots = Aligned(points, axis).Zip(group.Points, (moved, painted) =>
            scene.Map.IsFloor(moved) && scene.Map.Visible(painted, moved) ? moved : painted);
        return (axis, spots.Select(p => SlideIn(scene, p, half, axis)).ToList());
    }

    /// <summary>
    /// Um quadrado que passa de uma parede só (do outro lado há espaço) desliza para dentro, até 0,4,
    /// em vez de sair cortado ao meio.
    /// </summary>
    private static Vec2 SlideIn(AreaScene scene, Vec2 at, double half, double axis)
    {
        Vec2 u = Vec2.FromAngle(axis), v = u.Perp;
        foreach (var direction in new[] { u, v })
        {
            double Free(Vec2 toward) => scene.Map.Raycast(at, toward, half + 0.45)?.Distance ?? half + 0.45;
            double ahead = Free(direction), behind = Free(-direction);
            var (near, room, away) = ahead < behind ? (ahead, behind, -direction) : (behind, ahead, direction);
            if (near >= half - 0.05) continue;
            var step = Math.Min(Math.Min(half - 0.05 - near, room - half), 0.4);
            if (step > 0.02) at += away * step;
        }
        return at;
    }

    /// <summary>No eixo da sala, o que está a até 0,17 de um múltiplo de meio quadrado do primeiro vai para ele.</summary>
    internal static List<Vec2> Aligned(IReadOnlyList<Vec2> points, double axis)
    {
        Vec2 u = Vec2.FromAngle(axis), v = u.Perp;
        var origin = points[0];
        return points.Select(p =>
        {
            double a = (p - origin).Dot(u), b = (p - origin).Dot(v);
            double sa = Math.Round(a * 2) / 2, sb = Math.Round(b * 2) / 2;
            if (Math.Abs(a - sa) <= 0.17) a = sa;
            if (Math.Abs(b - sb) <= 0.17) b = sb;
            return origin + u * a + v * b;
        }).ToList();
    }

    /// <summary>As poças, o fogo e os espinhos de um grupo não passam por cima dos dos outros.</summary>
    private sealed class AreaRivals
    {
        private readonly List<(AreaGroup Group, (double L, double T, double R, double B) Box)> _liquids;

        public AreaRivals(IEnumerable<KeyValuePair<AreaGroup, List<AreaPrimitive>>> liquids) =>
            _liquids = liquids.Select(l => (l.Key, BoxOf(l.Value))).ToList();

        public List<AreaPrimitive> Of(AreaGroup group, Dictionary<AreaGroup, List<AreaPrimitive>> bodies)
        {
            if (!IsLiquid(group.Behavior)) return [];
            var (l, t, r, b) = BoxOf(bodies[group]);
            const double Near = 1.2;
            return _liquids
                .Where(other => other.Group != group && other.Box.L < r + Near && other.Box.R > l - Near &&
                                other.Box.T < b + Near && other.Box.B > t - Near)
                .SelectMany(other => bodies[other.Group])
                .Where(shape => shape.Bounds.Left < r + Near && shape.Bounds.Right > l - Near &&
                                shape.Bounds.Top < b + Near && shape.Bounds.Bottom > t - Near)
                .ToList();
        }

        private static (double, double, double, double) BoxOf(List<AreaPrimitive> body) => (
            body.Min(s => s.Bounds.Left), body.Min(s => s.Bounds.Top),
            body.Max(s => s.Bounds.Right), body.Max(s => s.Bounds.Bottom));
    }

    // ---------- As peças ----------

    private static ulong Salt(AreaScene scene, TrapProfile profile) =>
        PlacementContext.StableHash(scene.Context.Options.Seed, Vec2.Zero, "area|" + profile.Name);

    private static AreaPiece Surface(
        AreaScene scene, AreaGroup group, List<AreaPrimitive> body, List<AreaPrimitive> rivals,
        (double Axis, List<Vec2> Spots) pit)
    {
        var behavior = group.Behavior;
        var style = StyleOf(behavior);
        var forbidden = scene.Barriers.Cuts(group.Points);
        if (behavior is TrapBehavior.Pool or TrapBehavior.SpikePit) forbidden.AddRange(scene.Obstacles);
        var set = AreaField.Build(scene.Map, new AreaSpec
        {
            Body = body,
            Rivals = rivals,
            Forbidden = forbidden,
            Shrink = ShrinkOf(scene, behavior),
            Wobble = style.Wobble,
            Salt = Salt(scene, group.Profile),
            Seeds = group.Points,
            FillHoles = style.FillHoles,
            Smoothing = style.Smoothing,
            Halo = style.Halo,
            Inset = behavior == TrapBehavior.SpikePit ? 0.17 : 0,
        });
        if (set.Shape.IsEmpty) set = Fallback(group.Points);

        var form = AreaGraph.Form(group);
        var flat = new List<FlatPart> { new(FlatRole.Trap, set.Shape.Solid, group.Profile.Name) };
        // O fundo do fosso, mais escuro, para se ler como um buraco.
        if (!set.Inset.IsEmpty)
            flat.Add(new FlatPart(FlatRole.TrapShade, set.Inset.Solid, group.Profile.Name) { Outlined = false });

        return new AreaPiece(
            group.Profile, LayerOf(behavior), Name(AreaName(group, form), group.Count, group.AllRandom), group.Items)
        {
            Flat = flat,
            Outline = set.Shape,
            HaloShape = set.Halo,
            Inner = set.Inset,
            Anchors = group.Points,
            Form = form,
            AxisDeg = pit.Axis,
            PitOrigin = pit.Spots is [var first, ..] ? first : group.Points[0],
            Lines = behavior == TrapBehavior.Fire && form is AreaForm.Line or AreaForm.Ring
                ? [FireLine(group, form)]
                : [],
        };
    }

    private static List<Vec2> FireLine(AreaGroup group, AreaForm form)
    {
        var line = AreaGraph.Walk(group).Select(i => group.Points[i]).ToList();
        if (form == AreaForm.Ring) line.Add(line[0]);
        return line;
    }

    private static AreaPiece Lightning(AreaScene scene, AreaGroup group)
    {
        var lines = AreaLightning.Lines(scene, group);
        var body = group.Points.Select(p => AreaPrimitive.Disc(p, 0.18)).ToList();
        foreach (var line in lines)
            for (var i = 1; i < line.Count; i++)
                body.Add(AreaPrimitive.Capsule(line[i - 1], line[i], 0.17));
        var set = AreaField.Build(scene.Map, new AreaSpec
        {
            Body = body, Forbidden = scene.Barriers.Cuts(group.Points), Shrink = scene.Under, Seeds = group.Points,
            Smoothing = 1, Halo = 0.3, FillHoles = 0.08,
        });
        if (set.Shape.IsEmpty) set = Fallback(group.Points);

        var form = AreaGraph.Form(group);
        var closed = lines.Count == 1 && lines[0].Count > 3 && Vec2.Distance(lines[0][0], lines[0][^1]) < 1e-9;
        var name = group.Count == 1 ? "Raio" : closed ? "Gaiola elétrica" : "Arco elétrico";
        if (group.Profile.Name != "Raio") name = group.Profile.Name;
        return new AreaPiece(
            group.Profile, PieceLayer.Area, Name(name, group.Count, group.AllRandom), group.Items)
        {
            Flat = [new FlatPart(FlatRole.Trap, set.Shape.Solid, group.Profile.Name)],
            Outline = set.Shape,
            HaloShape = set.Halo,
            Anchors = group.Points,
            Form = form,
            Lines = lines,
        };
    }

    private static AreaPiece Web(AreaScene scene, AreaGroup group)
    {
        var webs = AreaWebs.Layout(scene, group);
        var body = webs.SelectMany(w => w.Footprint()).ToList();
        var seeds = webs.Select(w => w.Middle).Concat(group.Points).ToList();
        var set = AreaField.Build(scene.Map, new AreaSpec
        {
            Body = body,
            Forbidden = scene.Barriers.Cuts(group.Points, AreaWebs.DoorMargin),
            Shrink = Math.Max(0.05, scene.Veil - 0.03),
            Seeds = seeds,
            FillHoles = 0.1,
            Halo = 0.12,
        });
        if (set.Shape.IsEmpty) set = Fallback(group.Points);

        var kinds = webs.Select(w => w.Kind).Distinct().ToList();
        var name = kinds is not [var only] ? "Teias de aranha"
            : only switch
            {
                AreaWebKind.Corner => "Teia no canto",
                AreaWebKind.Wall => "Teia na parede",
                AreaWebKind.Curtain => "Teia atravessando o corredor",
                AreaWebKind.Doorway => "Teia na passagem da porta",
                AreaWebKind.Big => "Teia grande",
                _ => "Teia de aranha",
            };
        if (group.Profile.Name != "Teia de aranha") name = group.Profile.Name;
        return new AreaPiece(group.Profile, PieceLayer.Veil, Name(name, group.Count, group.AllRandom), group.Items)
        {
            Flat = [new FlatPart(FlatRole.Trap, set.Shape.Solid, group.Profile.Name)],
            Outline = set.Shape,
            HaloShape = set.Halo,
            Anchors = group.Points,
            Webs = webs,
        };
    }

    /// <summary>Fundo na rocha: a tela mostra (para apagar), mas nada é pintado na rocha.</summary>
    private static AreaPiece OffFloor(AreaGroup group)
    {
        var at = group.Points[0];
        var outline = AreaOutline.Of(FlatShapes.Circle(at, 0.4));
        return new AreaPiece(
            group.Profile, LayerOf(group.Behavior),
            Name(AreaName(group, AreaForm.Single), 1, group.AllRandom) + OffFloorNote, group.Items)
        {
            Flat = [new FlatPart(FlatRole.Trap, outline.Solid, group.Profile.Name)],
            Outline = outline,
            Anchors = group.Points,
            OffFloor = true,
        };
    }

    /// <summary>Sem chão onde se alastrar (uma fresta estreita demais): um pontinho em cada armadilha.</summary>
    private static AreaShapeSet Fallback(IReadOnlyList<Vec2> points)
    {
        var dots = points.Select(p => FlatShapes.Circle(p, 0.28, 16)).ToList();
        var outline = new AreaOutline(dots, dots);
        return new AreaShapeSet(outline);
    }

    private static string AreaName(AreaGroup group, AreaForm form) => (group.Behavior, group.Profile.Name) switch
    {
        (TrapBehavior.Pool, "Lava") => group.Count >= AreaPainter.LakeSize ? "Lago de lava" : "Poça de lava",
        (TrapBehavior.Pool, "Ácido") => group.Count >= AreaPainter.LakeSize ? "Lago de ácido" : "Poça de ácido",
        (TrapBehavior.Fire, "Fogo") => form switch
        {
            AreaForm.Single => "Fogo",
            AreaForm.Line => "Parede de fogo",
            AreaForm.Ring => "Anel de fogo",
            _ => "Área em chamas",
        },
        (TrapBehavior.SpikePit, "Espinhos") => form switch
        {
            AreaForm.Line => "Vala de espinhos",
            AreaForm.Ring => "Anel de espinhos",
            _ => "Fosso de espinhos",
        },
        (TrapBehavior.Gas, "Gás venenoso") => "Nuvem de gás venenoso",
        (TrapBehavior.Lightning, "Raio") => "Raio",
        _ => group.Profile.Name,
    };

    /// <summary>O nome com a contagem, quando junta várias, e o aviso de que veio do sorteio.</summary>
    internal static string Name(string name, int count, bool random)
    {
        if (count > 1) name = $"{name} ({count})";
        return random ? $"Sorteada: {name}" : name;
    }
}
