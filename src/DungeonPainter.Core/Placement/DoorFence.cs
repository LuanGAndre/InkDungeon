namespace DungeonPainter.Core;

/// <summary>
/// O portão numa cerca: uma porta pintada num vão entre barras (de uma cerca, uma grade ou uma jaula)
/// não fica solta nem pula para a parede ao lado; fica de um poste ao outro, na linha deles. Só vale
/// para a porta que as paredes não prenderam numa passagem. Só olha as barras perto do clique.
/// </summary>
internal sealed class DoorFence
{
    private const double Reach = 2.1;           // as barras dos dois lados, a até isto do clique
    private const double Beside = 0.3;          // uma barra mais perto que isto está embaixo da porta
    private const double MinGap = 0.98;         // duas barras de um arraste ficam a 1
    private const double MaxGap = 3.2;
    private const double PostRoom = 0.4;        // quanto o vão é maior que a porta (a cerca completa o resto)
    private const double MinWidth = 1.0;
    private const double StraightTurn = 140;    // dos dois lados do clique, quase em linha
    private const double CornerTurn = 90;       // ou nos dois lados de uma quina da jaula
    private const double OffLine = 0.6;         // o clique a até isto da linha entre as barras
    private const double OffCorner = 0.9;       // numa quina a linha corta por dentro dela
    private const double OffByWall = 0.3;       // uma porta de parede só sai dela se o clique foi na cerca
    private const double Neighbour = 1.6;       // até onde está a barra seguinte da mesma cerca
    private const double Continues = 70;        // a cerca segue para fora do vão a até isto da linha dele

    private readonly FloorMap _map;
    private readonly BarrierGrid _grid = new(2);
    private readonly List<Vec2> _bars = [];

    private DoorFence(FloorMap map) => _map = map;

    public static DoorFence Of(PlacementContext context)
    {
        var fences = new DoorFence(context.Map);
        foreach (var trap in context.Traps)
        {
            if (trap.Behavior is not (TrapBehavior.Fence or TrapBehavior.Grate or TrapBehavior.Barricade) ||
                !context.Map.IsFloor(trap.At)) continue;
            fences._grid.Add(fences._bars.Count, trap.At);
            fences._bars.Add(trap.At);
        }
        return fences;
    }

    /// <summary>
    /// O portão, se o clique caiu num vão de cerca; senão o encaixe como veio.
    /// </summary>
    public DoorFit Apply(DoorFit fit, Vec2 click)
    {
        if (_bars.Count < 2 || fit.Place is not (DoorPlace.Loose or DoorPlace.InWall)) return fit;

        var near = _grid.Near(click, Reach)
            .Select(i => _bars[i])
            .Where(p => Vec2.Distance(p, click) is >= Beside and <= Reach && _map.Visible(click, p))
            .OrderBy(p => Vec2.Distance(p, click))
            .ThenBy(p => p.X)
            .ThenBy(p => p.Y)
            .ToList();
        // O quanto o clique está da parede, numa porta que iria para dentro dela.
        var wall = fit.Place == DoorPlace.InWall ? _map.DistanceToWall(click, 2) : double.PositiveInfinity;

        (Vec2 A, Vec2 B)? best = null;
        var bestScore = double.PositiveInfinity;
        for (var i = 0; i < near.Count; i++)
        {
            for (var j = i + 1; j < near.Count; j++)
            {
                Vec2 a = near[i], b = near[j];
                var gap = Vec2.Distance(a, b);
                if (gap is < MinGap or > MaxGap) continue;
                var turn = BarrierMath.AngleBetween(a - click, b - click);
                if (turn < CornerTurn) continue;
                var off = Geo.DistanceToSegment(click, a, b);
                if (off > (turn >= StraightTurn ? OffLine : OffCorner)) continue;
                if (fit.Place == DoorPlace.InWall && (off > OffByWall || off >= wall)) continue;

                var score = Vec2.Distance(a, click) + Vec2.Distance(b, click) + 2 * off;
                if (score >= bestScore - 1e-9) continue;
                if (!_map.Visible(a, b) || Occupied(a, b) || !SameFence(a, b)) continue;
                best = (a, b);
                bestScore = score;
            }
        }
        if (best is not var (from, to)) return fit;

        // Sempre no mesmo sentido, para a mesma cerca dar sempre a mesma porta.
        if (to.X < from.X || (to.X == from.X && to.Y < from.Y)) (from, to) = (to, from);
        var middle = Vec2.Lerp(from, to, 0.5);
        var width = Math.Clamp(Vec2.Distance(from, to) - PostRoom, MinWidth, DoorSnapper.DoubleMax);
        var half = (to - from).Unit * (width / 2);
        var chord = new Chord(middle - half, middle + half);
        return _map.IsFloor(chord.A) && _map.IsFloor(chord.B) && _map.IsFloor(middle)
            ? new DoorFit(chord, DoorSnapper.FormFor(width), DoorPlace.Fence)
            : fit;
    }

    /// <summary>Se há uma barra no meio do caminho: aí as duas não são as beiradas do vão.</summary>
    private bool Occupied(Vec2 a, Vec2 b) => _grid.Near(a, b, 0.4).Any(i =>
    {
        var (foot, t) = Geo.ClosestOnSegment(_bars[i], a, b);
        var along = t * Vec2.Distance(a, b);
        return along > 0.35 && along < Vec2.Distance(a, b) - 0.35 && Vec2.Distance(foot, _bars[i]) < 0.35;
    });

    /// <summary>
    /// Se as duas são beiradas de um vão. Em nenhuma a cerca segue para dentro dele; e, quando as duas
    /// têm vizinhas, ao menos de um lado ela segue para fora (numa quina, em diagonal): assim duas cercas
    /// paralelas, uma de cada lado do clique, não fazem um vão.
    /// </summary>
    private bool SameFence(Vec2 a, Vec2 b)
    {
        var first = Around(a, b);
        var second = Around(b, a);
        return !first.Inward && !second.Inward && (!first.Any || !second.Any || first.Outward || second.Outward);
    }

    private (bool Any, bool Outward, bool Inward) Around(Vec2 post, Vec2 other)
    {
        bool any = false, outward = false, inward = false;
        foreach (var i in _grid.Near(post, Neighbour))
        {
            var next = _bars[i];
            if (Vec2.Distance(next, post) is < 0.3 or > Neighbour || Vec2.Distance(next, other) < 0.3) continue;
            any = true;
            outward |= BarrierMath.AngleBetween(next - post, post - other) <= Continues;
            inward |= BarrierMath.AngleBetween(next - post, other - post) < Continues;
        }
        return (any, outward, inward);
    }
}
