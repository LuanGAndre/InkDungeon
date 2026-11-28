namespace DungeonPainter.Core;

// A entrada e a saída: encostadas na parede (ou no fundo do corredor) e alinhadas com ela. Elas
// mandam no resto do mapa: ninguém as move.

internal static partial class FixtureArranger
{
    private const double StairsBudget = 0.75;
    private const double EntranceWidth = 1.2, EntranceDepth = 1.0;
    private const double ExitWidth = 1.5, ExitDepth = 1.15;

    /// <summary>Quanto o fundo e os lados de uma escada podem entrar na faixa da parede.</summary>
    private const double StairsBuiltIn = 0.07;

    public static void ArrangeStairs(PlacementContext context)
    {
        var items = context.Unclaimed(Tile.Entrance).Concat(context.Unclaimed(Tile.Exit))
            .Where(i => OnMap(context, new Vec2(i.X, i.Y)))
            .ToList();
        if (items.Count == 0) return;
        var world = FixtureWorld.BeforeDoors(context, items.Select(i => new Vec2(i.X, i.Y)).ToList());
        foreach (var item in items) PlaceStairs(world, item);
    }

    /// <summary>Onde a escada quer ficar: o fundo (o lado alto) e o centro para um fundo de tamanho dado.</summary>
    /// <param name="InCorridor">A largura é a do corredor: quando não cabe, só o fundo encolhe de verdade.</param>
    private sealed record StairsPose(
        Vec2 Back, double Width, double Depth, Func<double, Vec2> CenterFor, bool InCorridor = false);

    private static void PlaceStairs(FixtureWorld world, SketchItem item)
    {
        var anchor = new Vec2(item.X, item.Y);
        var exit = item.Type == Tile.Exit;
        var pose = PoseStairs(
            world, world.OnFloor(anchor, StairsBudget), exit ? ExitWidth : EntranceWidth,
            exit ? ExitDepth : EntranceDepth);
        var angle = FixtureMath.Turn360(pose.Back.AngleDeg + 90); // o fundo da arte é o lado de cima

        // Outra escada, as passagens das portas e as cercas pintadas: a escada sai da frente.
        var obstacles = world.StairsNear(anchor, 3).Select(b => new Obstacle(b, 0))
            .Concat(world.DoorZones(anchor, 3, 0.9).Select(b => new Obstacle(b, 0.03)))
            .Concat(world.FenceBoxes(anchor, 3).Select(b => new Obstacle(b, FixtureWorld.SolidOverlap)))
            .ToList();

        var (center, width, depth) = SettleStairs(world, pose, angle, anchor, obstacles);

        // Se o encaixe na parede for enterrar algo pintado ao lado, procura outro lugar que o deixe à
        // vista (a escada é pintada por cima de tudo). Sem nenhum, vale o primeiro.
        if (center is { } first)
        {
            var neighbours = PaintedNeighbours(world, anchor);
            var box = new OrientedBox(first, width, depth, angle);
            if (neighbours.Any(n => Buries(box, n)))
            {
                var clear = SettleStairs(
                    world, pose, angle, anchor, [.. obstacles, .. neighbours.Select(n => new Obstacle(n.Box, 0))]);
                if (clear.Center is not null) (center, width, depth) = clear;
            }
        }

        // Sem lugar que caiba perto: fica onde foi pintada (a arte é recortada no chão).
        if (center is null)
        {
            width = pose.Width * 0.8;
            depth = pose.Depth * 0.8;
        }
        var at = center ?? world.Fallback(pose.CenterFor(depth), anchor, StairsBudget);

        var name = exit ? "Saída" : "Entrada";
        if (exit && world.Context.Pieces.OfType<StairsPiece>()
                .Any(s => s.Type == Tile.Entrance && Vec2.Distance(s.Center, at) < 3))
            name = "Saída (muito perto da entrada)";
        world.Context.Add(new StairsPiece(item.Type, at, width, depth, angle, name, [item])
        {
            Flat = FixtureShapes.Stairs(at, width, depth, angle, exit),
        });
        world.Block(new OrientedBox(at, width, depth, angle));
        world.AddStairs(new OrientedBox(at, width, depth, angle));
    }

    /// <summary>O lugar da escada, encolhendo até 70% se precisar; Center null se não houver.</summary>
    private static (Vec2? Center, double Width, double Depth) SettleStairs(
        FixtureWorld world, StairsPose pose, double angle, Vec2 anchor, List<Obstacle> obstacles)
    {
        var margin = Math.Max(-0.02, world.W - StairsBuiltIn);
        double width = pose.Width, depth = pose.Depth;
        foreach (var scale in (ReadOnlySpan<double>)[1, 0.9, 0.8, 0.7])
        {
            width = pose.InCorridor ? Math.Min(pose.Width, pose.Width * scale + 0.1) : pose.Width * scale;
            depth = pose.Depth * scale;
            if (world.Settle(
                    pose.CenterFor(depth), angle, [new FitPart(Vec2.Zero, width, depth, margin)], width, depth,
                    anchor, StairsBudget, obstacles) is { } center)
                return (center, width, depth);
        }
        return (null, width, depth);
    }

    /// <summary>O lugar de um objeto sólido pintado perto de uma escada.</summary>
    /// <param name="At">Onde foi pintado.</param>
    /// <param name="Box">O que ele ocupa, mais ou menos, antes de ser arrumado.</param>
    private readonly record struct StairsNeighbour(Vec2 At, OrientedBox Box, bool Mounted);

    private static List<StairsNeighbour> PaintedNeighbours(FixtureWorld world, Vec2 anchor)
    {
        const double Reach = 2.5, Side = 0.5;
        var found = new List<StairsNeighbour>();
        var context = world.Context;
        var solids = context.Items
            .Where(i => i.Type is Tile.Treasure or Tile.Decor)
            .Select(i => (At: new Vec2(i.X, i.Y), Crossbow: false))
            .Concat(context.Traps
                .Where(t => t.Behavior is TrapBehavior.OpenPit or TrapBehavior.LadderPit or TrapBehavior.Trapdoor or
                    TrapBehavior.Crossbow or TrapBehavior.Guillotine or TrapBehavior.Plant or TrapBehavior.FishTrap or
                    TrapBehavior.RatTrap or TrapBehavior.HuntingTrap or TrapBehavior.Custom)
                .Select(t => (t.At, Crossbow: t.Behavior == TrapBehavior.Crossbow)));
        foreach (var (painted, crossbow) in solids)
        {
            if (Vec2.Distance(painted, anchor) > Reach) continue;
            var at = world.OnFloor(painted);
            // A besta vai se prender na parede ao lado: o lugar dela vai de lá até um pouco à frente.
            if (crossbow && world.Wall(at, 1.2) is { } wall)
            {
                var near = world.W;
                var far = Math.Max(wall.Depth(at) + 0.3, world.W + CrossbowLength);
                found.Add(new StairsNeighbour(
                    at, new OrientedBox(wall.At(at, (near + far) / 2), far - near, 0.7, wall.Normal.AngleDeg), true));
            }
            else found.Add(new StairsNeighbour(at, new OrientedBox(at, Side, Side, 0), false));
        }
        return found;
    }

    private static bool Buries(in OrientedBox stairs, StairsNeighbour neighbour) =>
        stairs.Contains(neighbour.At, 0.15) ||
        (neighbour.Mounted && FixtureMath.OverlapFraction(stairs, neighbour.Box) > 0.3);

    private static StairsPose PoseStairs(FixtureWorld world, Vec2 at, double baseWidth, double depth)
    {
        var w = world.W;
        if (world.Corridor(at, 2.6) is { } corridor)
        {
            // Os lados encostam nas paredes do corredor (até 2 quadrados).
            var width = Math.Clamp(corridor.Width - 2 * (w - 0.05), 0.7, 2.0);
            var middle = corridor.Centred(at);
            var axis = corridor.Axis;
            var (endDistance, endSign) = Enumerable.Range(0, 2)
                .Select(i => i == 0 ? 1 : -1)
                .Select(sign => (Distance: EndDistance(world, corridor, middle, axis * sign), sign))
                .OrderBy(t => t.Distance)
                .First();
            if (endDistance - Math.Max(0, w - StairsBuiltIn) - depth / 2 <= StairsBudget - 0.05)
            {
                // No fundo do corredor: o lado alto na parede do fundo, descendo de volta.
                var back = axis * endSign;
                var end = middle + back * endDistance;
                return new StairsPose(
                    back, width, depth, d => end - back * (Math.Max(0, w - StairsBuiltIn) + d / 2 + 0.005),
                    InCorridor: true);
            }

            var away = axis * (axis.Dot(world.Threat(at)) > 0 ? -1 : 1);
            return new StairsPose(away, Math.Min(width, baseWidth), depth, _ => middle, InCorridor: true);
        }

        if (world.Wall(at, w + depth / 2 + StairsBudget) is { } wall)
            return new StairsPose(
                -wall.Normal, baseWidth, depth, d => wall.At(at, Math.Max(0, w - StairsBuiltIn) + d / 2 + 0.005));

        // Em campo aberto: alinhada com a sala, de costas para quem chega.
        var backDeg = FixtureMath.Closest(world.Axis(at), -world.Threat(at));
        return new StairsPose(Vec2.FromAngle(backDeg), baseWidth, depth, _ => at);
    }

    /// <summary>A distância até o fundo do corredor, medida em três raias.</summary>
    private static double EndDistance(FixtureWorld world, FixtureCorridor corridor, Vec2 middle, Vec2 direction)
    {
        var side = direction.Perp * (corridor.Width * 0.3);
        var best = double.MaxValue;
        foreach (var offset in (ReadOnlySpan<Vec2>)[Vec2.Zero, side, -side])
        {
            var from = middle + offset;
            if (!world.Map.IsFloor(from)) continue;
            best = Math.Min(best, world.Map.Raycast(from, direction, 3)?.Distance ?? 3);
        }
        return best;
    }
}
