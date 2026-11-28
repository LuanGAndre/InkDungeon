namespace DungeonPainter.Core;

/// <summary>
/// O acabamento entre trechos: pontas soltas que quase se tocam dividem um poste, uma ponta que
/// passa um pouco de outra cerca para nela (um T), cruzamentos ganham um poste e lados compridos
/// ganham um no meio.
/// </summary>
internal static class BarrierJoints
{
    // Pontas soltas assim perto dividem um poste. Abaixo de 0,6 de propósito: barras sozinhas a 1,6
    // uma da outra deixam pontas a exatamente 0,6, e o arredondamento não pode decidir quem se junta.
    private const double SharedPost = 0.55;
    private const double TeeReach = 0.35;   // uma ponta assim perto de outra cerca encosta nela
    private const double Overshoot = 0.5;   // quanto uma ponta que atravessa outra cerca pode sobrar
    private const double LongSide = 1.6;

    private readonly record struct Tip(BarRun Run, bool Start)
    {
        public BarVertex End => Start ? Run.Points[0] : Run.Points[^1];
        public BarVertex Inner => Start ? Run.Points[1] : Run.Points[^2];
        public Vec2 Outward => (End.At - Inner.At).Unit;
        public void Settle()
        {
            if (Start) Run.FreeStart = false;
            else Run.FreeEnd = false;
        }
    }

    private static List<Tip> FreeTips(IEnumerable<BarRun> runs)
    {
        var tips = new List<Tip>();
        foreach (var run in runs)
        {
            if (run.Hidden || run.Closed || run.Points.Count < 2) continue;
            if (run.FreeStart) tips.Add(new Tip(run, true));
            if (run.FreeEnd) tips.Add(new Tip(run, false));
        }
        return tips;
    }

    public static void JoinLooseEnds(BarrierFloor floor, List<BarRun> runs)
    {
        var segments = new Segments(runs);

        // 1) pontas de cercas diferentes que quase se encontram (de frente ou em quina)
        var tips = FreeTips(runs);
        var grid = new BarrierGrid(2);
        for (var i = 0; i < tips.Count; i++) grid.Add(i, tips[i].End.At);
        var pairs = new List<(double D, int A, int B)>();
        for (var i = 0; i < tips.Count; i++)
            foreach (var j in grid.Near(tips[i].End.At, SharedPost))
            {
                if (j <= i || tips[i].Run.Group == tips[j].Run.Group) continue;
                var d = Vec2.Distance(tips[i].End.At, tips[j].End.At);
                if (d <= SharedPost && BarrierMath.AngleBetween(tips[i].Outward, tips[j].Outward) >= 60)
                    pairs.Add((d, i, j));
            }
        var done = new HashSet<int>();
        foreach (var (_, i, j) in pairs.OrderBy(p => Math.Round(p.D, 4)).ThenBy(p => p.A).ThenBy(p => p.B))
        {
            if (done.Contains(i) || done.Contains(j)) continue;
            bool blockI = tips[i].Run.Block, blockJ = tips[j].Run.Block; // as fileiras de um bloco nunca saem do lugar
            if (blockI && blockJ) continue;
            var middle = blockI ? tips[i].End.At : blockJ ? tips[j].End.At
                : Vec2.Lerp(tips[i].End.At, tips[j].End.At, 0.5);
            if ((!blockI && !CanMove(floor, tips[i], middle)) || (!blockJ && !CanMove(floor, tips[j], middle))) continue;
            tips[i].End.At = middle;
            tips[j].End.At = middle;
            tips[i].Settle();
            tips[j].Settle();
            done.Add(i);
            done.Add(j);
        }

        // 2) uma ponta que passa um pouco de outra cerca, ou chega quase nela, para nela
        segments = new Segments(runs);
        foreach (var tip in FreeTips(runs))
        {
            if (tip.Run.Block) continue; // as fileiras de um bloco nunca saem do lugar
            var inner = tip.Inner.At;
            var end = tip.End.At;
            (Vec2 Point, double Score, int Segment)? best = null;
            foreach (var s in segments.Near(inner, end, TeeReach + 0.05))
            {
                var (run, _, a, b) = segments[s];
                if (run == tip.Run || run.Group == tip.Run.Group) continue;
                if (Geo.SegmentsCross(inner, end, a, b) &&
                    Geo.LineIntersection(inner, end - inner, a, b - a) is { } cross &&
                    Vec2.Distance(cross, end) <= Overshoot && Vec2.Distance(cross, inner) >= 0.2 &&
                    KeepsBar(tip.End, tip.Run.Single, inner, cross))
                {
                    var score = -1 + Vec2.Distance(cross, end);
                    if (best is null || score < best.Value.Score) best = (cross, score, s);
                    continue;
                }
                var foot = Geo.ClosestOnSegment(end, a, b).Point;
                var gap = Vec2.Distance(foot, end);
                if (gap <= TeeReach && CanMove(floor, tip, foot) && (best is null || gap < best.Value.Score))
                    best = (foot, gap, s);
            }
            if (best is not { } hit) continue;
            tip.End.At = hit.Point;
            tip.Settle();
            segments.AddPost(hit.Segment, hit.Point);
        }
        segments.Apply();
    }

    private static bool CanMove(BarrierFloor floor, Tip tip, Vec2 to) =>
        Vec2.Distance(tip.Inner.At, to) >= 0.2 &&
        BarrierMath.AngleBetween(tip.Outward, to - tip.Inner.At) <= 25 &&
        KeepsBar(tip.End, tip.Run.Single, tip.Inner.At, to) &&
        floor.Reaches(tip.Inner.At, to);

    /// <summary>
    /// Se, levando a ponta até <paramref name="to"/>, a barra pintada que estava nela (ou a barra
    /// sozinha) continua dentro do orçamento, ou não fica mais longe do que já estava.
    /// </summary>
    public static bool KeepsBar(BarVertex end, BarNode? single, Vec2 inner, Vec2 to)
    {
        if ((end.Node ?? single) is not { } node) return true;
        var now = Geo.DistanceToSegment(node.Painted, inner, end.At);
        return Geo.DistanceToSegment(node.Painted, inner, to) <= Math.Max(BarrierStraighten.Budget, now) + 0.005;
    }

    /// <summary>Onde dois trechos se cruzam, um poste.</summary>
    public static void CrossingPosts(List<BarRun> runs)
    {
        var segments = new Segments(runs);
        for (var i = 0; i < segments.Count; i++)
        {
            var (run, index, a, b) = segments[i];
            foreach (var j in segments.Near(a, b, 0.05))
            {
                if (j <= i) continue;
                var (other, otherIndex, c, d) = segments[j];
                if (other == run && Math.Abs(otherIndex - index) <= 1) continue;
                if (!Geo.SegmentsCross(a, b, c, d) ||
                    Geo.LineIntersection(a, b - a, c, d - c) is not { } x) continue;
                segments.AddPost(i, x);
                segments.AddPost(j, x);
            }
        }
        segments.Apply();
    }

    /// <summary>Lados compridos ganham postes no meio.</summary>
    public static void SplitLongSides(List<BarRun> runs)
    {
        foreach (var run in runs)
        {
            if (run.Hidden) continue;
            var count = run.Closed ? run.Points.Count : run.Points.Count - 1;
            for (var i = count - 1; i >= 0; i--)
            {
                var a = run.Points[i];
                var b = run.Points[(i + 1) % run.Points.Count];
                var length = Vec2.Distance(a.At, b.At);
                if (length <= LongSide) continue;
                var parts = (int)Math.Ceiling(length / 1.2);
                var posts = Enumerable.Range(1, parts - 1)
                    .Select(k => new BarVertex(
                        Vec2.Lerp(a.At, b.At, (double)k / parts), 2 * k < parts ? a.Style : b.Style, null))
                    .ToList();
                run.Points.InsertRange(i + 1, posts);
            }
        }
    }

    /// <summary>Todos os lados de todos os trechos, e os postes a pôr neles depois.</summary>
    private sealed class Segments
    {
        private readonly List<(BarRun Run, int Index, Vec2 A, Vec2 B)> _all = [];
        private readonly BarrierGrid _grid = new(2);
        private readonly List<(int Segment, double T, Vec2 At)> _posts = [];

        public Segments(List<BarRun> runs)
        {
            foreach (var run in runs)
            {
                if (run.Hidden) continue;
                var count = run.Closed ? run.Points.Count : run.Points.Count - 1;
                for (var i = 0; i < count; i++)
                {
                    var a = run.Points[i].At;
                    var b = run.Points[(i + 1) % run.Points.Count].At;
                    _grid.Add(_all.Count, a, b);
                    _all.Add((run, i, a, b));
                }
            }
        }

        public int Count => _all.Count;
        public (BarRun Run, int Index, Vec2 A, Vec2 B) this[int i] => _all[i];
        public List<int> Near(Vec2 a, Vec2 b, double margin) => _grid.Near(a, b, margin);

        public void AddPost(int segment, Vec2 at)
        {
            var (_, _, a, b) = _all[segment];
            if (Vec2.Distance(at, a) < 0.18 || Vec2.Distance(at, b) < 0.18) return;
            _posts.Add((segment, Geo.ClosestOnSegment(at, a, b).T, at));
        }

        public void Apply()
        {
            // De trás para a frente, para as posições dos lados continuarem valendo.
            foreach (var post in _posts.OrderByDescending(p => _all[p.Segment].Index).ThenByDescending(p => p.T)
                         .ThenBy(p => p.Segment))
            {
                var (run, index, _, _) = _all[post.Segment];
                if (index >= run.Points.Count) continue;
                run.Points.Insert(index + 1, new BarVertex(post.At, run.Points[index].Style, null));
            }
        }
    }
}

/// <summary>
/// Para que lado apontam as estacas de cada trecho de barricada: numa volta, para fora; encostada
/// numa parede, para a sala; senão, para quem vem. A resposta vira o sentido do trecho: as estacas
/// ficam à esquerda de quem anda por ele.
/// </summary>
internal static class BarrierFacing
{
    public static void Orient(BarrierFloor floor, List<BarRun> runs)
    {
        foreach (var run in runs)
        {
            if (run.Hidden || run.Points.Count < 2 || run.Points.All(v => v.Style != FenceStyle.Stakes)) continue;
            run.Side = SideOf(floor, run);
        }
    }

    /// <summary>A esquerda de quem anda de a até b, na tela.</summary>
    public static Vec2 Left(Vec2 a, Vec2 b) => -(b - a).Unit.Perp;

    private static int SideOf(BarrierFloor floor, BarRun run)
    {
        var points = run.Points.Select(v => v.At).ToList();
        var count = run.Closed ? points.Count : points.Count - 1;

        double Score(Func<Vec2, Vec2> desired)
        {
            var (score, total) = (0.0, 0.0);
            for (var i = 0; i < count; i++)
            {
                Vec2 a = points[i], b = points[(i + 1) % points.Count];
                var length = Vec2.Distance(a, b);
                var want = desired(Vec2.Lerp(a, b, 0.5));
                score += Left(a, b).Dot(want.Unit) * length;
                total += length;
            }
            return total > 0 ? score / total : 0;
        }

        if (run.Face is { } face && Score(_ => face) is var known && Math.Abs(known) > 0.05)
            return known > 0 ? 1 : -1;

        if (run.Closed || LooksLikeRing(points))
        {
            var center = BarrierMath.Centroid(points);
            return Score(m => m - center) >= 0 ? 1 : -1;
        }

        // De costas para a parede, se a barricada corre encostada nela.
        var (backed, length, vote) = (0.0, 0.0, Vec2.Zero);
        for (var i = 0; i < count; i++)
        {
            Vec2 a = points[i], b = points[i + 1];
            var side = Vec2.Distance(a, b);
            length += side;
            if (floor.Wall(Vec2.Lerp(a, b, 0.5), 0.9) is not { } wall ||
                Math.Abs(wall.Inward.Perp.Dot((b - a).Unit)) < 0.85) continue;
            backed += side;
            vote += wall.Inward * side;
        }
        if (backed >= 0.5 * length && vote.Length > 0.3 && Score(_ => vote) is var inward && Math.Abs(inward) > 0.2)
            return inward > 0 ? 1 : -1;

        var middle = points[points.Count / 2];
        if (points.Count % 2 == 0) middle = Vec2.Lerp(points[points.Count / 2 - 1], middle, 0.5);
        if (floor.Threat(middle) is { } threat && Score(_ => threat) is var toward && Math.Abs(toward) > 0.25)
            return toward > 0 ? 1 : -1;

        // Num L, para fora da quina: por dentro, as estacas dos dois braços se atravessariam.
        if (Bend(points) >= 60)
        {
            var center = BarrierMath.Centroid(points);
            return Score(m => m - center) >= 0 ? 1 : -1;
        }

        // Sem ninguém à vista: para o lado mais comprido; no empate, para baixo ou para a direita.
        var main = Left(points[0], points[^1] == points[0] ? points[1] : points[^1]);
        var one = floor.Map.Raycast(middle, main, 25)?.Distance ?? 25;
        var other = floor.Map.Raycast(middle, -main, 25)?.Distance ?? 25;
        var chosen = one > other + 0.1 ? main
            : other > one + 0.1 ? -main
            : main.Y > 0.01 || (Math.Abs(main.Y) <= 0.01 && main.X > 0) ? main : -main;
        return Score(_ => chosen) >= 0 ? 1 : -1;
    }

    // Uma volta quase fechada (um U ou um C largo): as estacas para fora.
    private static bool LooksLikeRing(List<Vec2> points) => points.Count >= 5 && Bend(points) >= 200;

    /// <summary>Quanto o trecho vira, ao todo, para um lado.</summary>
    private static double Bend(List<Vec2> points)
    {
        var turning = 0.0;
        for (var i = 1; i + 1 < points.Count; i++) turning += Geo.Turn(points[i - 1], points[i], points[i + 1]);
        return Math.Abs(turning);
    }
}
