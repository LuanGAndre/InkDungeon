namespace DungeonPainter.Core;

// Plantas carnívoras, covos de pesca, ratoeiras e armadilhas de caça: encostadas ou alinhadas como
// uma pessoa as armaria, com um giro fixo onde o natural é ficar um pouco torto.

internal static partial class FixtureArranger
{
    // A pegada visível de cada arte, em células, no tamanho em que vai para o mapa.
    private const double PlantWidth = 1.12, PlantHeight = 1.03;

    /// <summary>A direção, na arte, do caule de onde saem as folhas (graus, 0 = direita).</summary>
    private const double PlantStem = 18;

    private const double FishWidth = 0.60, FishLength = 1.16;
    private const double RatWidth = 0.40, RatLength = 0.78;
    private const double MouseWidth = 0.29, MouseLength = 0.45;
    private const double HuntWidth = 0.78, HuntHeight = 0.44;

    /// <summary>Na arte da armadilha de caça, a corrente sai para cima e para a direita.</summary>
    private const double HuntChain = -30;

    private static void ArrangePlants(FixtureWorld world, IReadOnlyList<TrapEntry> entries, DeviceBoard board)
    {
        foreach (var cluster in FixtureCluster.Find(entries, 1.5, (a, b) => world.Linked(a.At, b.At)))
        {
            var thicket = cluster.Members.Count >= 3;
            foreach (var entry in cluster.Members)
            {
                var at = world.OnFloor(entry.At);
                var w = world.W;
                var scale = 0.92 + 0.16 * world.Context.Chance(at, "planta-tamanho");
                var angle = 360 * world.Context.Chance(at, "planta-giro");
                var center = at;
                var corridor = world.Corridor(at, 2.6);
                if (corridor is { } narrow)
                    scale = Math.Clamp((narrow.Width - 2 * w + 0.2) / PlantWidth, 0.55, scale);
                if (world.Wall(at, w + 0.56 * scale + 0.3) is { } wall &&
                    (corridor is not { } c || Math.Abs(c.Offset(at)) > 0.15) &&
                    world.Backed(wall.At(at, w + 0.46 * scale), wall.Normal, w + 0.46 * scale + 0.2, 0.25))
                {
                    // Contra a parede: o caule nela e a folhagem para a sala (pode se apoiar nela).
                    angle = (-wall.Normal).AngleDeg - PlantStem + 40 * world.Context.Chance(at, "planta-parede") - 20;
                    center = wall.At(at, w + 0.46 * scale);
                }
                else if (corridor is { } middle) center = middle.Centred(at);

                var margin = Math.Max(0, w - 0.05);
                Settle(
                    world, board, entry, center, FixtureMath.Turn360(angle),
                    s => [new FitPart(Vec2.Zero, 0.74 * s, 0.74 * s, margin)],
                    s => (PlantWidth * s, PlantHeight * s), scale, TrapBehavior.Plant,
                    thicket ? 0.3 : FixtureWorld.SolidOverlap, 0.55, SolidBudget,
                    thicket ? $"{entry.Name} (moita)" : entry.Name,
                    (p, a, s) => FixtureShapes.Plant(p, 0.5 * s, a + PlantStem, entry.Profile?.Name));
            }
        }
    }

    private static void ArrangeFishTraps(FixtureWorld world, IReadOnlyList<TrapEntry> entries, DeviceBoard board)
    {
        foreach (var cluster in FixtureCluster.Find(entries, 1.5, (a, b) => world.Linked(a.At, b.At)))
        {
            var points = cluster.Members.Select(m => world.OnFloor(m.At)).ToList();
            var line = cluster.Members.Count >= 2 ? LineDirection(points) : null;
            for (var i = 0; i < cluster.Members.Count; i++)
            {
                var entry = cluster.Members[i];
                var at = points[i];
                var w = world.W;
                var side = Math.Max(0, w - 0.05) + FishWidth / 2;
                double angle;
                var center = at;
                if (line is { } direction)
                {
                    // Em fileira: todos paralelos, deitados atravessados na fileira.
                    angle = FixtureMath.Snap(direction.AngleDeg, world.Axis(at), 12);
                }
                else if (world.Corridor(at, 2.6) is { } corridor)
                {
                    angle = corridor.Axis.AngleDeg - 90; // o comprido ao longo do corredor
                    var offset = corridor.Offset(at);
                    center = corridor.Centred(at);
                    if (Math.Abs(offset) > 0.15)
                        center += corridor.Chord.Direction * Math.Sign(offset) *
                                  Math.Max(0, corridor.Width / 2 - side);
                }
                else if (world.Wall(at, w + FishLength / 2 + 0.35) is { } wall &&
                         world.Backed(wall.At(at, side), wall.Normal, side + 0.2, 0.25))
                {
                    var along = wall;
                    if (world.Corner(at, w + FishLength / 2 + 0.35) is var (first, second))
                    {
                        // No canto, ao longo da parede mais comprida.
                        var a = Math.Max(world.WallRun(first, first.Normal.Perp), world.WallRun(first, -first.Normal.Perp));
                        var b = Math.Max(world.WallRun(second, second.Normal.Perp), world.WallRun(second, -second.Normal.Perp));
                        along = a >= b ? first : second;
                    }
                    angle = (-along.Normal).AngleDeg; // o comprido paralelo à parede
                    center = along.At(at, side);
                }
                else angle = world.Axis(at);

                var margin = Math.Max(0, w - 0.05);
                Settle(
                    world, board, entry, center, FixtureMath.Turn360(angle),
                    s => [new FitPart(Vec2.Zero, FishWidth * s, FishLength * s, margin)],
                    s => (FishWidth * s, FishLength * s), 1, TrapBehavior.FishTrap, FixtureWorld.SolidOverlap, 0.55,
                    SolidBudget, entry.Name,
                    (p, a, s) => FixtureShapes.FishTrap(p, FishWidth * s, FishLength * s, a, entry.Profile?.Name));
            }
        }
    }

    /// <summary>A direção de uma fileira (os pontos quase em linha reta); null num amontoado.</summary>
    private static Vec2? LineDirection(IReadOnlyList<Vec2> points)
    {
        if (points.Count < 2) return null;
        var middle = Middle(points);
        double xx = 0, xy = 0, yy = 0;
        foreach (var p in points)
        {
            var d = p - middle;
            xx += d.X * d.X;
            xy += d.X * d.Y;
            yy += d.Y * d.Y;
        }
        var angle = Math.Atan2(2 * xy, xx - yy) / 2;
        var direction = new Vec2(Math.Cos(angle), Math.Sin(angle));
        var spread = points.Max(p => Math.Abs((p - middle).Dot(direction.Perp)));
        var length = points.Max(p => (p - middle).Dot(direction)) - points.Min(p => (p - middle).Dot(direction));
        return length > 0.5 && spread <= Math.Max(0.3, 0.2 * length) ? direction : null;
    }

    /// <summary>
    /// Em campo aberto, as armadilhas vizinhas viram a isca (ou a corrente) para o mesmo lado: o
    /// sorteio é um por grupo, no lugar da primeira pintada dele. Em graus: 0 ou 180.
    /// </summary>
    private static Dictionary<TrapEntry, double> NeighbourHalves(
        FixtureWorld world, IReadOnlyList<TrapEntry> entries, string salt)
    {
        var halves = new Dictionary<TrapEntry, double>(ReferenceEqualityComparer.Instance);
        foreach (var cluster in FixtureCluster.Find(entries, 1.5, (a, b) => world.Linked(a.At, b.At)))
        {
            var half = world.Context.Chance(world.OnFloor(cluster.Members[0].At), salt) < 0.5 ? 0 : 180;
            foreach (var entry in cluster.Members) halves[entry] = half;
        }
        return halves;
    }

    private static void ArrangeRatTraps(FixtureWorld world, IReadOnlyList<TrapEntry> entries, DeviceBoard board)
    {
        var halves = NeighbourHalves(world, entries, "ratoeira-lado");
        foreach (var entry in entries)
        {
            var at = world.OnFloor(entry.At);
            var w = world.W;
            var small = entry.Profile!.Name == "Ratoeira pequena";
            double width = small ? MouseWidth : RatWidth, length = small ? MouseLength : RatLength;
            var flush = Math.Max(0, w - 0.03) + length / 2;
            double angle;
            var center = at;

            if (world.Corridor(at, 2.6) is { } corridor)
            {
                // Encostada numa parede do corredor, com a isca nela.
                var offset = corridor.Offset(at);
                var side = Math.Abs(offset) > 0.1 ? Math.Sign(offset)
                    : world.Context.Chance(at, "ratoeira-lado") < 0.5 ? 1 : -1;
                var toWall = corridor.Chord.Direction * side;
                angle = toWall.AngleDeg - 90;
                center = corridor.Centred(at) + toWall * Math.Max(0, corridor.Width / 2 - flush);
            }
            else if (world.Corner(at, w + length / 2 + 0.3) is var (first, second) &&
                     Geo.LineIntersection(first.Point, first.Normal.Perp, second.Point, second.Normal.Perp) is { } vertex)
            {
                // No canto: na bissetriz, com a isca no canto.
                var bisector = (first.Normal + second.Normal).Unit;
                angle = (-bisector).AngleDeg - 90;
                center = vertex + bisector * (w / Math.Max(0.35, bisector.Dot(first.Normal)) + length / 2);
            }
            else if (world.Wall(at, w + length / 2 + 0.35) is { } wall &&
                     world.Backed(wall.At(at, flush), wall.Normal, flush + 0.2, width * 0.4))
            {
                angle = (-wall.Normal).AngleDeg - 90; // a isca (embaixo, na arte) na parede
                center = wall.At(at, flush);
            }
            else
            {
                // No eixo da sala, um pouco tortas; a isca virada para um lado ou o outro.
                var half = halves[entry];
                angle = world.Axis(at) + half + 30 * world.Context.Chance(at, "ratoeira-giro") - 15;
            }

            var margin = Math.Max(0, w - 0.04);
            Settle(
                world, board, entry, center, FixtureMath.Turn360(angle),
                s => [new FitPart(Vec2.Zero, width * s, length * s, margin)], s => (width * s, length * s), 1,
                TrapBehavior.RatTrap, 0.0, 0.4, SolidBudget, entry.Name,
                (p, a, s) => FixtureShapes.RatTrap(p, width * s, length * s, a, entry.Profile?.Name));
        }
    }

    private static void ArrangeHuntingTraps(FixtureWorld world, IReadOnlyList<TrapEntry> entries, DeviceBoard board)
    {
        var halves = NeighbourHalves(world, entries, "caca-lado");
        foreach (var entry in entries)
        {
            var at = world.OnFloor(entry.At);
            var w = world.W;
            var jitter = 40 * world.Context.Chance(at, "caca-giro") - 20;

            // Bem em frente de uma porta, vai para o meio dela.
            foreach (var chord in world.DoorwaysNear(at, 1.5))
            {
                var offset = (at - chord.Middle).Dot(chord.Direction);
                if (Math.Abs(offset) <= 0.3 && Math.Abs((at - chord.Middle).Dot(chord.Normal)) <= 1.0)
                {
                    at -= chord.Direction * offset;
                    break;
                }
            }

            double angle;
            var center = at;
            if (world.Corridor(at, 2.6) is { } corridor)
            {
                angle = corridor.Axis.AngleDeg + 90 + jitter * 0.5; // os dentes atravessados no caminho
                if (Math.Abs(corridor.Offset(at)) <= 0.3) center = corridor.Centred(at);
            }
            else if (world.Wall(at, w + HuntWidth / 2 + 0.35) is { } wall &&
                     world.Backed(
                         wall.At(at, w + HuntHeight / 2 + 0.05), wall.Normal, w + HuntHeight / 2 + 0.25, 0.25))
            {
                angle = (-wall.Normal).AngleDeg - HuntChain + jitter * 0.5; // a corrente na parede
                var depth = w + HuntHeight / 2 + 0.05;
                if (wall.Depth(at) < depth + 0.12) center = wall.At(at, depth);
            }
            else
            {
                var half = halves[entry];
                angle = world.Axis(at) + half + jitter;
            }

            var margin = Math.Max(0, w - 0.04);
            Settle(
                world, board, entry, center, FixtureMath.Turn360(angle),
                s => [new FitPart(Vec2.Zero, HuntWidth * s, HuntHeight * s, margin)],
                s => (HuntWidth * s, HuntHeight * s), 1, TrapBehavior.HuntingTrap, 0.05, 0.4, SolidBudget,
                entry.Name, (p, a, s) => FixtureShapes.HuntingTrap(p, s * HuntWidth / 0.74, a, entry.Profile?.Name));
        }
    }
}
