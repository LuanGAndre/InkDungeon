namespace DungeonPainter.Core;

/// <summary>O segundo passo: o ouro, os baús menores, os enfeites e a peça pronta.</summary>
internal sealed partial class TreasureComposer
{
    private const int ManyChests = 24;     // acima disto os montes se espaçam: o custo cresce com a área
    private const int HugeChests = 600;    // um lago de baús (só pintando sem parar): montes mais ralos
    private const double HeapSpacing = 0.55;
    private const double HugeHeapSpacing = 1.15;

    public TreasurePiece Compose(TreasureCluster g)
    {
        var rng = new TreasureRng(PlacementContext.StableHash(context.Options.Seed, g.Points[0], "tesouro"));
        switch (g.Mode)
        {
            case TreasureMode.Pair:
                g.AddGoldArea(ground.Star(g.Chests[0].Box.Center, 1.3, 72, TreasureAvoid.GoldStops));
                if (family.LooseCoins) LooseCoins(g, rng);
                break;
            case TreasureMode.Trove:
                Trove(g, rng);
                break;
            case TreasureMode.Hoard:
                Hoard(g, rng);
                break;
        }
        return Build(g);
    }

    // ---------- As composições ----------

    /// <summary>Algumas moedas caídas na frente do baú.</summary>
    private void LooseCoins(TreasureCluster g, TreasureRng rng)
    {
        var chest = g.Chests[0];
        foreach (var x in (double[])[-0.42, 0.36, 0.04])
        {
            var at = chest.Local(
                x * chest.Art.Width * chest.Scale + rng.Range(-0.05, 0.05),
                chest.Art.Front * chest.Scale + rng.Range(0.04, 0.16));
            AddGold(g, rng.Pick(TreasureArt.LooseCoins), at, rng.Range(0, 360), 1.15);
        }
    }

    private void Trove(TreasureCluster g, TreasureRng rng)
    {
        var main = g.Chests[0];
        var (center, radius, points) = (g.Center, g.Radius, g.Points);
        var forward = Forward(g.Angle);
        SeeGold(g, points);

        // Moedas soltas na beirada primeiro (ficam por baixo de tudo).
        for (var i = 0; i < 3; i++)
        {
            var at = center + forward.Rotate(rng.Range(-150, 150)) * (radius * 0.72);
            AddGold(g, rng.Pick(TreasureArt.Sprinkles), at, rng.Range(0, 360), 0.9);
        }

        // Montes onde há baús mais afastados, ligados entre si para não sobrar vão.
        foreach (var (a, b) in SpanningTree(points))
        {
            var middle = Vec2.Lerp(points[a], points[b], 0.5);
            if (Vec2.Distance(points[a], points[b]) > 0.8 && Vec2.Distance(middle, center) > radius * 0.45)
                AddGold(g, rng.Pick(TreasureArt.CoinHeaps), middle, rng.Range(0, 360), 0.95);
        }
        foreach (var p in points)
            if (Vec2.Distance(p, center) > radius * 0.55)
                AddGold(g, rng.Pick(TreasureArt.CoinHeaps), p, rng.Range(0, 360), 0.95);

        // A cama de ouro; encostado, um monte de borda reta na parede, atrás do baú.
        var bed = center + forward * (radius * 0.16);
        if (g.Wall is { } wall)
        {
            var scale = Math.Clamp(radius * 1.15, 1, 1.35);
            var onWall = OnWall(wall, center) + wall.Normal * (0.5 * scale - 0.02);
            AddGold(g, TreasureArt.WallPile, onWall + Right(g.Angle) * rng.Range(-0.15, 0.15), g.Angle, scale);
            bed = OnWall(wall, center) + wall.Normal * (0.12 + radius * 0.62);
        }
        AddBed(g, bed, 2 * radius * 0.94, rng.Range(0, 360));

        // O ouro que transborda do baú grande.
        var spill = main.Local(rng.Range(-0.1, 0.1), main.Art.Front * main.Scale + 0.05);
        AddGold(g, TreasureArt.Spill, spill, rng.Range(0, 360), 0.85);

        // Baús menores dos lados quando o tesouro cresce. Encostado, eles ficam quase de costas para a parede.
        for (var i = 0; i < g.Count - 3; i++)
            TryAddBeside(g, family.Sides[i % family.Sides.Count], i % 2 == 0 ? 1 : -1,
                g.Wall is null ? rng.Range(18, 32) : rng.Range(7, 15), 1.05);

        // Enfeites por cima do ouro, longe dos baús.
        AddOrnament(g, rng, TreasureArt.Crown, At(g, -0.52 * radius, 0.5 * radius), g.Angle + rng.Range(-30, 30), 1.2);
        AddOrnament(g, rng, TreasureArt.Chalice, At(g, 0.55 * radius, 0.46 * radius), g.Angle + rng.Range(35, 80), 1.1);
        if (g.Count >= 4)
        {
            AddOrnament(g, rng, TreasureArt.Cup, At(g, -0.08 * radius, 0.86 * radius), g.Angle + rng.Range(-60, 60), 1.1);
            AddIngots(g, rng.Pick(TreasureArt.Ingots), At(g, 0.28 * radius, 0.74 * radius),
                g.Angle + rng.Range(-35, 35), 0.62);
        }
        Gems(g, rng, center, radius * 0.9, 3 + g.Count, null);
    }

    private void Hoard(TreasureCluster g, TreasureRng rng)
    {
        var main = g.Chests[0];
        var (center, radius) = (g.Center, g.Radius);
        var forward = Forward(g.Angle);
        var points = g.Count <= ManyChests
            ? g.Points
            : Net(g.Points, g.Count > HugeChests ? HugeHeapSpacing : HeapSpacing);
        SeeGold(g, points);

        // 1. Moedas espalhadas na beirada.
        for (var i = 0; i < Math.Min(10, 4 + g.Count / 2); i++)
        {
            var p = points[rng.Next(points.Count)];
            var away = Vec2.Distance(p, center) > 1e-6 ? (p - center).Unit : forward.Rotate(rng.Range(0, 360));
            AddGold(g, rng.Pick(TreasureArt.Sprinkles), p + away.Rotate(rng.Range(-45, 45)) * 0.55,
                rng.Range(0, 360), 1);
        }

        // 2. Emendas pela árvore geradora mínima: o ouro segue o formato do grupo.
        foreach (var (a, b) in SpanningTree(points))
            if (g.Count <= ManyChests || Vec2.Distance(points[a], points[b]) > 0.7)
                AddGold(g, rng.Pick(TreasureArt.CoinHeaps), Vec2.Lerp(points[a], points[b], 0.5),
                    rng.Range(0, 360), 1.05);

        // 3. Um monte com joias onde havia cada baú.
        var heaps = rng.Shuffle(TreasureArt.JewelHeaps.Concat(TreasureArt.CoinHeaps));
        for (var i = 0; i < points.Count; i++)
            AddGold(g, heaps[i % heaps.Count], Vec2.Lerp(points[i], center, 0.12), rng.Range(0, 360), 1.12);

        // 4. Camas grandes no meio (várias se o grupo for comprido).
        if (g.Along > 2.6 && g.Along > 1.8 * Math.Max(g.Across, 0.8))
        {
            var along = g.Points.Select(p => p.Dot(g.Axis)).ToList();
            var line = center + g.Axis * ((along.Min() + along.Max()) / 2 - center.Dot(g.Axis));
            var beds = (int)Math.Ceiling(g.Along / 1.9);
            var scale = Math.Clamp((g.Across + 1.55) / TreasureArt.Bed2Size, 0.78, 1.1);
            for (var i = 0; i < beds; i++)
            {
                var t = -g.Along / 2 + 0.55 + (g.Along - 1.1) * (beds == 1 ? 0.5 : i / (beds - 1.0));
                var art = i % 2 == 0 ? TreasureArt.Bed2 : TreasureArt.Coins2;
                AddGold(g, art, line + g.Axis * t, rng.Range(0, 360), scale);
            }
        }
        else AddBed(g, center + forward * 0.12, 2 * radius * 0.96, rng.Range(0, 360));

        // Encostado: montes de borda reta ao longo da parede, do primeiro ao último baú.
        if (g.Wall is { } wall)
        {
            var tangent = Right(g.Angle);
            var spread = g.Points.Select(p => (p - center).Dot(tangent)).ToList();
            double from = Math.Min(spread.Min(), -0.75), to = Math.Max(spread.Max(), 0.75);
            var count = Math.Max(2, (int)Math.Ceiling((to - from) / 1.5) + 1);
            var onWall = OnWall(wall, center) + wall.Normal * (0.5 * 1.15 - 0.02);
            for (var i = 0; i < count; i++)
                AddGold(g, i % 2 == 0 ? TreasureArt.WallPile : TreasureArt.WallPileB,
                    onWall + tangent * (from + (to - from) * i / (count - 1)), g.Angle, 1.15);
        }

        var spill = main.Local(rng.Range(-0.15, 0.15), main.Art.Front * main.Scale + 0.06);
        AddGold(g, TreasureArt.Spill, spill, rng.Range(0, 360), 0.95);

        // 5. Baús menores nos lugares mais afastados: 2 com seis, até 6 com dezoito, mais num monte enorme.
        var wanted = Math.Min(16, Math.Min(6, 2 + (g.Count - 6) / 3) + Math.Max(0, points.Count - 20) / 8);
        var placed = 0;
        foreach (var p in FarthestFirst(points, main.Box.Center))
        {
            if (placed >= wanted) break;
            if (Vec2.Distance(p, main.Box.Center) < 0.85) continue;
            var art = family.Sides[placed % family.Sides.Count];
            var outward = Vec2.Distance(p, center) > 1e-6 ? (p - center).Unit : forward;
            // Perto da parede, de costas para ela; senão de qualquer jeito, mas parecido com o grande.
            var turn = (ground.WallAt(p, WallReach) is { } near
                ? Facing(near.Normal)
                : Leaning(main.AngleDeg, Facing(outward))) + rng.Range(-14, 14);
            var at = Vec2.Lerp(p, center, rng.Range(0, 0.22));
            if (TryAddSide(g, art, at, turn, rng.Range(1.05, 1.2))) placed++;
        }
        // Num cacho bem junto, os lugares afastados ficam embaixo do baú grande: ao menos dois ao lado.
        for (var i = 0; i < 2 && placed < Math.Min(wanted, 2); i++)
            if (TryAddBeside(g, family.Sides[placed % family.Sides.Count], i == 0 ? 1 : -1, rng.Range(18, 32), 1.1))
                placed++;

        // 6. Barras de ouro e enfeites.
        for (var i = 0; i < 2; i++)
            AddIngots(g, TreasureArt.Ingots[(i + rng.Next(3)) % 3],
                At(g, (i == 0 ? 0.5 : -0.62) * radius, (i == 0 ? 0.42 : 0.2) * radius), g.Angle + rng.Range(-60, 60), 0.66);

        AddOrnament(g, rng, TreasureArt.Crown, At(g, -0.34 * radius, 0.58 * radius), g.Angle + rng.Range(-25, 25), 1.35);
        AddOrnament(g, rng, TreasureArt.Chalice, At(g, 0.14 * radius, 0.72 * radius), g.Angle + rng.Range(40, 110), 1.2);
        AddOrnament(g, rng, TreasureArt.Cup, At(g, -0.72 * radius, -0.25 * radius), g.Angle + rng.Range(-90, 90), 1.15);
        AddOrnament(g, rng, TreasureArt.Candelabra, At(g, 0.7 * radius, -0.18 * radius), g.Angle + rng.Range(55, 125), 1.1);
        if (g.Count >= 10)
            AddOrnament(g, rng, TreasureArt.Chalice, Vec2.Lerp(points[rng.Next(points.Count)], center, 0.2),
                rng.Range(0, 360), 1.1);

        var gems = Math.Min(40, Math.Min(18, 6 + g.Count) + Math.Max(0, points.Count - ManyChests) / 3);
        Gems(g, rng, center, Math.Max(radius, g.Along / 2) * 0.9, gems, points);
    }

    // ---------- Ouro ----------

    /// <summary>O ouro vai até onde se vê a partir do meio e de cada baú, sem atravessar nada.</summary>
    private void SeeGold(TreasureCluster g, IReadOnlyList<Vec2> points)
    {
        const double around = 0.8;
        var middle = ground.Star(g.Center, g.Radius + 0.45, 72, TreasureAvoid.GoldStops);
        g.AddGoldArea(middle);
        foreach (var p in points)
        {
            // Um círculo inteiro no meio já cobre o de quem está perto.
            if (middle.Whole && Vec2.Distance(p, g.Center) + around <= middle.Radius) continue;
            var from = ground.Clearance(p, 0.12) >= 0.12 ? p : ground.Map.MoveOntoFloor(p, 0.12, MaxMove) ?? p;
            g.AddGoldArea(ground.Star(from, around, 48, TreasureAvoid.GoldStops));
        }
    }

    private static void AddGold(TreasureCluster g, TreasureGoldArt art, Vec2 at, double angle, double scale)
    {
        g.GoldStamps.Add(new TreasureStamp(art.File, art.Cells, at, angle, scale, PieceLayer.Gold));
        foreach (var (offset, radius) in art.Cover)
            g.AddCover(at + (offset * scale).Rotate(angle), radius * scale);
    }

    /// <summary>A cama de ouro com o diâmetro pedido, de 2 ou de 3 quadrados.</summary>
    private static void AddBed(TreasureCluster g, Vec2 at, double diameter, double angle)
    {
        var (art, size) = diameter <= 2.35
            ? (TreasureArt.Bed2, TreasureArt.Bed2Size)
            : (TreasureArt.Bed3, TreasureArt.Bed3Size);
        AddGold(g, art, at, angle, Math.Min(1.35, diameter / size));
    }

    // ---------- Baús menores e enfeites ----------

    private bool TryAddSide(TreasureCluster g, TreasureChestArt art, Vec2 at, double angle, double scale)
    {
        if (FitSide(g, art, at, angle, scale) is not { } chest) return false;
        Add(g, chest);
        return true;
    }

    /// <summary>
    /// Um baú menor ao lado do grande, virado um pouco para fora. Se do lado pedido não couber (parede,
    /// canto, grade), tenta um pouco à frente, do outro lado e na frente.
    /// </summary>
    private bool TryAddBeside(TreasureCluster g, TreasureChestArt art, int side, double turn, double scale)
    {
        var main = g.Chests[0];
        var half = main.Art.Width * main.Scale / 2;
        var front = main.Art.Front * main.Scale + 0.42;
        Vec2[] spots =
        [
            new(side * (half + 0.42), 0.2), new(side * (half + 0.46), 0.52), new(-side * (half + 0.42), 0.35),
            new(side * (half + 0.15), front), new(-side * (half + 0.3), front + 0.08), new(side * 0.2, front + 0.16),
        ];
        foreach (var spot in spots)
            if (TryAddSide(g, art, main.Local(spot.X, spot.Y), main.AngleDeg + Math.Sign(spot.X) * turn, scale))
                return true;
        return false;
    }

    /// <summary>Um objeto a mais no tesouro: só entra se couber sem encostar nos outros nem sair do ouro.</summary>
    private TreasurePlacedChest? FitSide(TreasureCluster g, TreasureChestArt art, Vec2 at, double angle, double scale)
    {
        foreach (var (turn, shrink) in Upright)
        {
            var s = scale * shrink;
            var box = new OrientedBox(at, art.Width * s, art.Depth * s, Wrap(angle + turn));
            // Com um vão entre eles: um baú pequeno colado em outro vira uma mancha só.
            if (!ground.TryFit(ref box, new TreasureFitRules(at, 0.35, ground.ChestMargin, TreasureAvoid.Everything, 0.05)))
                continue;
            // Do lado certo de parede e grade em relação ao baú pintado mais perto.
            var nearest = g.Points.MinBy(p => Vec2.DistanceSquared(p, box.Center));
            if (!ground.SameSide(nearest, box.Center)) return null;
            if (!double.IsPositiveInfinity(g.CageRadius) &&
                box.Corners().Any(c => Vec2.Distance(c, g.Center) > g.CageRadius + 0.08)) return null;
            if (!g.InGoldArea(box.Center) || g.OrnamentBoxes.Any(o => o.Overlaps(box, -0.05))) return null;
            return TreasurePlacedChest.Of(art, box, s);
        }
        return null;
    }

    private void AddIngots(TreasureCluster g, TreasureChestArt art, Vec2 at, double angle, double scale)
    {
        if (family.Diamond || FitSide(g, art, at, angle, scale) is not { } ingots ||
            !g.OnGold(ingots.Box.Center, 0.05)) return;
        g.OrnamentBoxes.Add(ingots.Box);
        g.OrnamentStamps.Add(new TreasureStamp(
            art.File, 1, ingots.ImageAt, ingots.AngleDeg, ingots.Scale, PieceLayer.Ornament));
    }

    /// <summary>Um enfeite sobre o ouro: tenta o lugar pedido e alguns em volta antes de desistir.</summary>
    private void AddOrnament(TreasureCluster g, TreasureRng rng, string art, Vec2 at, double angle, double scale)
    {
        if (family.Diamond) return;
        for (var i = 0; i < 10; i++)
        {
            var p = i == 0 ? at : at + new Vec2(rng.Range(-0.35, 0.35), rng.Range(-0.35, 0.35));
            if (!FreeForOrnament(g, p, 0.14)) continue;
            g.OrnamentBoxes.Add(new OrientedBox(p, 0.28, 0.28, 0));
            g.OrnamentStamps.Add(new TreasureStamp(art, 1, p, angle, scale, PieceLayer.Ornament));
            return;
        }
    }

    /// <summary>Em cima do ouro, fora dos baús e longe da parede.</summary>
    private bool FreeForOrnament(TreasureCluster g, Vec2 p, double clearance) =>
        g.OnGold(p, 0.08) && ground.Clearance(p, ground.WallHalf + clearance) >= ground.WallHalf + clearance &&
        !ground.OnChest(p, clearance * 0.7) && !g.OrnamentBoxes.Any(b => b.Contains(p, clearance * 0.7));

    private void Gems(
        TreasureCluster g, TreasureRng rng, Vec2 center, double radius, int howMany, IReadOnlyList<Vec2>? near)
    {
        if (family.Diamond) return;
        var placed = new List<Vec2>();
        for (var tries = 0; tries < howMany * 8 && placed.Count < howMany; tries++)
        {
            var around = near is null || tries % 2 == 0;
            var origin = around ? center : near![rng.Next(near.Count)];
            var p = origin + Vec2.FromAngle(rng.Range(0, 360)) * ((around ? radius : 0.42) * Math.Sqrt(rng.Unit()));
            if (placed.Any(q => Vec2.Distance(p, q) < 0.3) || !FreeForOrnament(g, p, 0.12)) continue;
            placed.Add(p);
            g.OrnamentStamps.Add(new TreasureStamp(
                rng.Pick(TreasureArt.Gems), 1, p, rng.Range(0, 360), 1, PieceLayer.Ornament));
        }
    }

    // ---------- Contas do formato ----------

    /// <summary>A árvore geradora mínima (Prim), para o ouro não deixar vão entre os baús.</summary>
    private static IEnumerable<(int A, int B)> SpanningTree(IReadOnlyList<Vec2> points)
    {
        var count = points.Count;
        var best = new double[count];
        var from = new int[count];
        var done = new bool[count];
        if (count == 0) yield break;
        done[0] = true;
        for (var i = 1; i < count; i++) best[i] = Vec2.DistanceSquared(points[0], points[i]);
        for (var step = 1; step < count; step++)
        {
            var next = -1;
            for (var i = 0; i < count; i++)
                if (!done[i] && (next < 0 || best[i] < best[next])) next = i;
            done[next] = true;
            yield return (from[next], next);
            for (var i = 0; i < count; i++)
            {
                if (done[i]) continue;
                var d = Vec2.DistanceSquared(points[next], points[i]);
                if (d < best[i]) (best[i], from[i]) = (d, next);
            }
        }
    }

    /// <summary>Um subconjunto dos pontos, nunca dois mais perto que o passo, cobrindo todos.</summary>
    private static List<Vec2> Net(IReadOnlyList<Vec2> points, double spacing)
    {
        var kept = new List<Vec2>();
        var index = new TreasureBuckets();
        foreach (var p in points)
        {
            if (index.Around(p, spacing).Any(i => Vec2.Distance(kept[i], p) < spacing)) continue;
            index.Add(kept.Count, p.X, p.Y, p.X, p.Y);
            kept.Add(p);
        }
        return kept;
    }

    /// <summary>Espalhados: cada um é o mais longe do começo e dos já escolhidos.</summary>
    private static IEnumerable<Vec2> FarthestFirst(IReadOnlyList<Vec2> points, Vec2 start)
    {
        var distance = points.Select(p => Vec2.Distance(p, start)).ToArray();
        var used = new bool[points.Count];
        for (var step = 0; step < points.Count; step++)
        {
            var next = -1;
            for (var i = 0; i < points.Count; i++)
                if (!used[i] && (next < 0 || distance[i] > distance[next])) next = i;
            used[next] = true;
            yield return points[next];
            for (var i = 0; i < points.Count; i++)
                distance[i] = Math.Min(distance[i], Vec2.Distance(points[i], points[next]));
        }
    }

    private static Vec2 Right(double angle) => Vec2.FromAngle(angle);

    /// <summary>Um ponto a partir do meio do grupo: x para a direita do baú grande, y para a frente.</summary>
    private static Vec2 At(TreasureCluster g, double x, double y) => g.Center + new Vec2(x, y).Rotate(g.Angle);

    /// <summary>O ponto da linha da parede bem atrás do meio.</summary>
    private static Vec2 OnWall(TreasureBacking wall, Vec2 center) =>
        center - wall.Normal * (center - wall.Point).Dot(wall.Normal);

    /// <summary>
    /// Inclina na direção pedida, no máximo 45° do baú grande: virado de lado, um baú pequeno e fechado
    /// parece um barril.
    /// </summary>
    private static double Leaning(double main, double wanted) => main + Math.Clamp(Wrap(wanted - main), -45, 45);

    // ---------- A peça pronta ----------

    private TreasurePiece Build(TreasureCluster g)
    {
        var flat = new List<FlatPart>();
        if (GoldBlob(g) is { Count: > 0 } blob) flat.Add(new FlatPart(FlatRole.Gold, blob) { Layer = PieceLayer.Gold });
        static PieceLayer LayerOf(TreasurePlacedChest c) => c.Tight ? PieceLayer.Perched : PieceLayer.Chest;
        foreach (var chest in g.Chests)
            flat.AddRange(ChestParts(chest.Box).Select(p => p with { Layer = LayerOf(chest) }));

        var stamps = new List<TreasureStamp>();
        if (!family.Diamond)
        {
            stamps.AddRange(g.GoldStamps);
            stamps.AddRange(g.Chests.Select(c =>
                new TreasureStamp(c.Art.File, 1, c.ImageAt, c.AngleDeg, c.Scale, LayerOf(c))
                    { ClipToFloor = c.Tight }));
            stamps.AddRange(g.OrnamentStamps);
        }

        var extent = flat.SelectMany(p => p.Contours).SelectMany(c => c)
            .Select(v => Vec2.Distance(v, g.Center)).DefaultIfEmpty(0.45).Max();
        var sources = g.Members.OrderBy(m => m.Order).Select(m => m.Item).ToList();
        return new TreasurePiece(
            g.Tier, g.Center, extent, g.Chests.Select(c => ChestBoxOf(c.Box)).ToList(), NameOf(g), sources,
            g.Chests.Any(c => c.Tight) ? PieceLayer.Perched : PieceLayer.Chest)
        {
            Flat = flat,
            Placed = g.Chests.ToList(),
            Stamps = stamps,
            GoldArea = g.GoldArea.Select(s => (IReadOnlyList<Vec2>)s.Outline()).ToList(),
            Look = family.Diamond ? TreasureLook.Diamond : TreasureLook.Art,
        };
    }

    /// <summary>A mancha de ouro em cores chapadas: onde há ouro, sem passar de parede, grade nem porta.</summary>
    private List<IReadOnlyList<Vec2>> GoldBlob(TreasureCluster g)
    {
        var blob = new List<IReadOnlyList<Vec2>>();
        var whole = new List<(Vec2 Center, double Radius)>();
        foreach (var (at, size) in g.Cover.Where(d => d.Radius >= 0.18)
                     .OrderByDescending(d => d.Radius).ThenBy(d => d.Center.Y).ThenBy(d => d.Center.X))
        {
            if (whole.Any(w => Vec2.Distance(w.Center, at) + size <= w.Radius + 0.02) || !g.InGoldArea(at) ||
                ground.ClearOfBarriers(at) is not { } center) continue;
            var radius = size - Vec2.Distance(at, center);
            if (radius < 0.18) continue;
            var star = ground.Star(center, radius, radius > 0.8 ? 32 : 20, TreasureAvoid.GoldStops);
            if (star.Whole) whole.Add((center, radius));
            blob.Add(star.Outline());
        }
        return blob;
    }

    private IEnumerable<FlatPart> ChestParts(OrientedBox box) => family.Diamond ? Diamond(box) : Box(box);

    /// <summary>Um baú visto de cima: o tampo e, mais escura, a frente.</summary>
    private static IEnumerable<FlatPart> Box(OrientedBox box)
    {
        var corner = Math.Min(0.07, box.Height * 0.15);
        yield return new FlatPart(
            FlatRole.Chest, FlatShapes.RoundedRect(box.Center, box.Width, box.Height, box.AngleDeg, corner));
        var strip = box.Height * 0.36;
        var front = box.Center + box.Across * ((box.Height - strip) / 2);
        yield return new FlatPart(
            FlatRole.ChestShade,
            FlatShapes.RoundedRect(front, box.Width - 0.05, strip - 0.03, box.AngleDeg, 0.03)) { Outlined = false };
    }

    /// <summary>
    /// O losango dourado, com a metade da frente mais escura. Mais alto que largo: girado de qualquer
    /// jeito, continua um losango e não vira um quadrado.
    /// </summary>
    private static IEnumerable<FlatPart> Diamond(OrientedBox box)
    {
        Vec2 c = box.Center, x = box.Along * (box.Width * 0.39), y = box.Across * (box.Height / 2);
        yield return new FlatPart(FlatRole.Chest, [c + x, c + y, c - x, c - y]);
        yield return new FlatPart(FlatRole.ChestShade, [c + x * 0.72, c + y * 0.72, c - x * 0.72]) { Outlined = false };
    }

    private static ChestBox ChestBoxOf(OrientedBox box) => new(box.Center, box.Width, box.Height, box.AngleDeg);

    private static string NameOf(TreasureCluster g) => g.Mode switch
    {
        TreasureMode.Row => $"Fileira de baús ({g.Count})",
        TreasureMode.Apart => $"Baús ({g.Count})",
        _ => g.Count switch
        {
            1 => "Baú",
            2 => "Baú grande (2)",
            <= 5 => $"Tesouro ({g.Count} baús)",
            _ => $"Monte de tesouro ({g.Count} baús)",
        },
    };

    /// <summary>Um baú fundo na rocha (só em arquivos): aparece na tela de desenho, nunca na prévia.</summary>
    public TreasurePiece Buried(SketchItem item)
    {
        var at = new Vec2(item.X, item.Y);
        var box = new OrientedBox(
            at, family.Single.Width * family.SingleScale, family.Single.Depth * family.SingleScale, 0);
        return new TreasurePiece(TreasureTier.Chest, at, 0.45, [ChestBoxOf(box)], "Baú (dentro da rocha)", [item])
        {
            Flat = ChestParts(box).ToList(),
            Look = TreasureLook.Hidden,
        };
    }
}
