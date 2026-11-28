namespace DungeonPainter.Core;

/// <summary>
/// Peças que se orientam sozinhas: a entrada e a saída (<c>FixtureStairs.cs</c>), os buracos
/// (<c>FixturePits.cs</c>), as guilhotinas (<c>FixtureGuillotines.cs</c>) e as armadilhas soltas:
/// bestas (<c>FixtureCrossbows.cs</c>), plantas, covos e ratoeiras (<c>FixtureSmallDevices.cs</c>).
///
/// <para>
/// As regras comuns: tudo se alinha com o corredor, a parede ou o eixo da sala, nunca com a imagem;
/// uma peça sólida anda no máximo 0,6 quadrado do ponto pintado (a entrada e a saída, 0,75), nunca
/// atravessa rocha, porta ou cerca, e não cobre mais de 15% de outra. Quando uma regra pediria mais,
/// a peça encolhe e, no pior caso, fica onde foi pintada (a arte é recortada no chão). O resultado só
/// depende do desenho, das opções e do que está perto.
/// </para>
/// </summary>
internal static partial class FixtureArranger
{
    /// <summary>As peças soltas já postas neste passo, para as próximas desviarem.</summary>
    private sealed class DeviceBoard
    {
        public FixtureGrid<(OrientedBox Box, TrapBehavior Family)> Placed { get; } = new();
        public List<OrientedBox> Blocks { get; } = [];
    }

    /// <summary>
    /// Se o ponto está no mapa (ou quase). Um arquivo estragado pode trazer um objeto a quilômetros:
    /// esse fica para a peça simples, sem derrubar o passo inteiro.
    /// </summary>
    private static bool OnMap(PlacementContext context, Vec2 at) =>
        at.X > -5 && at.Y > -5 && at.X < context.Sketch.Width + 5 && at.Y < context.Sketch.Height + 5;

    public static void ArrangeDevices(PlacementContext context)
    {
        var entries = context.UnclaimedTraps().Where(t => OnMap(context, t.At)).ToList();
        if (entries.Count == 0) return;
        var world = FixtureWorld.AfterDoors(context);
        var board = new DeviceBoard();
        List<TrapEntry> Of(TrapBehavior behavior) => entries.Where(e => e.Behavior == behavior).ToList();

        // As presas na parede primeiro, depois as grandes e as miúdas.
        foreach (var pose in PoseCrossbows(world, Of(TrapBehavior.Crossbow)).OrderBy(p => p.Entry.Order))
            PlaceCrossbow(world, pose, board);
        ArrangePlants(world, Of(TrapBehavior.Plant), board);
        ArrangeFishTraps(world, Of(TrapBehavior.FishTrap), board);
        ArrangeRatTraps(world, Of(TrapBehavior.RatTrap), board);
        ArrangeHuntingTraps(world, Of(TrapBehavior.HuntingTrap), board);

        // O que sobrar (marcadores, imagens, tipos sem regras): quase onde foi pintado.
        foreach (var entry in entries.Where(e => !context.IsClaimed(e.Item))) PlaceOther(world, entry, board);

        foreach (var box in board.Blocks) context.Block(box);
    }

    /// <summary>O fundo da barra de uma porta, o mínimo que uma peça solta deixa livre.</summary>
    private const double DoorBar = 0.3;

    /// <summary>O que uma peça solta não pode cobrir (além da fração permitida).</summary>
    private static List<Obstacle> DeviceObstacles(
        FixtureWorld world, Vec2 anchor, DeviceBoard board, TrapBehavior family, double allowed, double doorDepth)
    {
        // Mais longe que isto nada chega a encostar numa peça solta (ela anda no máximo 0,6).
        const double reach = 2.4;
        var obstacles = new List<Obstacle>();
        foreach (var box in world.SolidsNear(anchor, reach)) obstacles.Add(new(box, FixtureWorld.SolidOverlap));
        foreach (var (box, other) in board.Placed.Near(anchor, reach))
            obstacles.Add(new(box, other == family ? allowed : FixtureWorld.SolidOverlap));
        foreach (var box in world.StairsNear(anchor, reach)) obstacles.Add(new(box, 0));
        foreach (var box in world.PitsNear(anchor, reach)) obstacles.Add(new(box, FixtureWorld.SolidOverlap));
        foreach (var box in world.FenceBoxes(anchor, reach)) obstacles.Add(new(box, FixtureWorld.SolidOverlap));
        foreach (var box in world.DoorZones(anchor, reach, doorDepth)) obstacles.Add(new(box, 0.02));

        // As poças e os fossos de espinhos já estão postos: quem foi pintado fora deles não se ajeita
        // para dentro. Quem foi pintado em cima de um fica lá (a lava não ganha uma ilha seca).
        var holes = world.Context.Holes
            .Where(h => Vec2.Distance(h.Center, anchor) <= reach)
            .ToList();
        if (!holes.Any(h => Vec2.Distance(h.Center, anchor) <= h.Radius + 0.3))
            foreach (var (center, radius) in holes)
                obstacles.Add(new(new OrientedBox(center, 2 * radius, 2 * radius, 0), FixtureWorld.SolidOverlap));

        // Uma armadilha miúda pintada num baú é um baú com armadilha: fica em cima dele.
        if (family is TrapBehavior.RatTrap or TrapBehavior.HuntingTrap)
            foreach (var (_, chest) in world.ChestsNear(anchor, 1.5).Where(c => Vec2.Distance(c.Anchor, anchor) <= 0.35))
                obstacles.RemoveAll(o => Vec2.Distance(o.Box.Center, chest.Center) < 0.3);
        return obstacles;
    }

    /// <summary>
    /// Encaixa a peça perto do desejado, encolhendo um pouco se precisar; sem lugar nenhum, ela fica
    /// onde queria (recortada no chão).
    /// </summary>
    private static void Settle(
        FixtureWorld world, DeviceBoard board, TrapEntry entry, Vec2 desired, double angle,
        Func<double, IReadOnlyList<FitPart>> parts, Func<double, (double Width, double Height)> size, double scale,
        TrapBehavior family, double allowed, double doorDepth, double budget, string name,
        Func<Vec2, double, double, List<FlatPart>> flat)
    {
        var anchor = entry.At;
        Vec2? center = null;
        var used = scale;
        // Sem lugar fora da faixa das portas, vale chegar mais perto delas, mas nunca passar por cima da barra.
        foreach (var depth in (ReadOnlySpan<double>)[doorDepth, Math.Min(doorDepth, DoorBar)])
        {
            var obstacles = DeviceObstacles(world, anchor, board, family, allowed, depth);
            foreach (var factor in (ReadOnlySpan<double>)[1, 0.88, 0.76])
            {
                used = scale * factor;
                var (width, height) = size(used);
                center = world.Settle(desired, angle, parts(used), width, height, anchor, budget, obstacles);
                if (center is not null) break;
            }
            if (center is not null) break;
        }
        if (center is null) used = scale * 0.88;
        var at = center ?? world.Fallback(desired, anchor, budget);
        var (finalWidth, finalHeight) = size(used);
        AddDevice(world, board, entry, at, finalWidth, finalHeight, angle, name, flat(at, angle, used), family);
    }

    private static void AddDevice(
        FixtureWorld world, DeviceBoard board, TrapEntry entry, Vec2 center, double width, double height,
        double angle, string name, List<FlatPart> flat, TrapBehavior family,
        FixtureArtMode art = FixtureArtMode.Fitted, PieceLayer layer = PieceLayer.Object, bool solid = true)
    {
        world.Context.Add(new ObjectPiece(entry.Profile, center, width, height, angle, name, [entry.Item], layer)
        {
            ArtMode = art,
            Flat = flat,
        });
        if (!solid) return;
        var box = new OrientedBox(center, width, height, angle);
        board.Placed.Add((box, family), box.Center, box.Center, FixtureMath.Radius(box));
        board.Blocks.Add(box);
    }

    /// <summary>Onde um X cabe inteiro, a até 0,5 do ponto pintado.</summary>
    private static Vec2 OffTheWall(FixtureWorld world, Vec2 at) =>
        world.Map.MoveOntoFloor(at, world.W + 0.3, 0.5) ??
        world.Map.MoveOntoFloor(at, 0.2, 0.5) ?? world.OnFloor(at);

    private static void PlaceOther(FixtureWorld world, TrapEntry entry, DeviceBoard board)
    {
        var at = entry.At;
        var kind = entry.Profile?.Name;
        switch (entry.Behavior)
        {
            case TrapBehavior.Marker:
            {
                // O X do mestre: nunca gira nem se junta; só sai da parede.
                var center = OffTheWall(world, at);
                AddDevice(
                    world, board, entry, center, 0.7, 0.7, 0, entry.Name,
                    FixtureShapes.Cross(center, 0.7, kind), TrapBehavior.Marker, FixtureArtMode.Marker,
                    PieceLayer.Marker, solid: false);
                break;
            }

            case TrapBehavior.Custom:
            {
                // A imagem do usuário: nunca gira nem muda de tamanho; só entra no chão.
                var center = world.Map.MoveOntoFloor(at, 0.42 + Math.Max(0, world.W - 0.07), 0.5) ??
                             world.Map.MoveOntoFloor(at, 0.2, 0.5) ?? world.OnFloor(at);
                AddDevice(
                    world, board, entry, center, 0.84, 0.84, 0, entry.Name,
                    FixtureShapes.Plain(center, 0.84, 0, kind), TrapBehavior.Custom, FixtureArtMode.Native);
                break;
            }

            case null:
            {
                // Sem tipo marcado, o mesmo X (nas mesmas camadas de uma peça comum).
                var center = OffTheWall(world, at);
                AddDevice(
                    world, board, entry, center, 0.7, 0.7, 0, entry.Name,
                    FixtureShapes.Cross(center, 0.7, kind), TrapBehavior.Marker, FixtureArtMode.Marker);
                break;
            }

            default:
            {
                // Cercas que ninguém juntou ficam no lugar; o resto só sai da rocha.
                var center = entry.Behavior is TrapBehavior.Fence or TrapBehavior.Grate or TrapBehavior.Barricade
                    ? at
                    : world.OnFloor(at);
                AddDevice(
                    world, board, entry, center, 0.84, 0.84, 0, entry.Name,
                    FixtureShapes.Plain(center, 0.84, 0, kind), entry.Behavior ?? TrapBehavior.Single,
                    FixtureArtMode.AsBefore);
                break;
            }
        }
    }
}
