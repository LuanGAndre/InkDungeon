using SkiaSharp;

namespace DungeonPainter.Core.Generation;

/// <summary>
/// Caverna natural: salões de contorno irregular espalhados com folga (amostragem de "ruído azul"),
/// ligados pela árvore mínima do grafo de Gabriel e alguns atalhos, com túneis sinuosos. Tudo é
/// pintado numa malha fina, entortado por ruído, limpo (sem lascas) e vira contornos lisos.
/// </summary>
internal static class CaveLayout
{
    private sealed class Chamber
    {
        public Vec2 C;
        public double R;
        public double Stretch = 1;
        public double Tilt;
        public readonly double[] Amp = new double[4];
        public readonly double[] Phase = new double[4];

        public double Reach => R * Math.Sqrt(Stretch) * (1 + Amp.Sum());

        public double Radius(double angle)
        {
            var k = 1.0;
            for (var i = 0; i < Amp.Length; i++) k += Amp[i] * Math.Cos((i + 2) * angle + Phase[i]);
            return R * k;
        }

        public bool Contains(Vec2 p, double scale = 1)
        {
            var d = p - C;
            double cos = Math.Cos(Tilt), sin = Math.Sin(Tilt);
            var x = (d.X * cos + d.Y * sin) / Math.Sqrt(Stretch);
            var y = (-d.X * sin + d.Y * cos) * Math.Sqrt(Stretch);
            var length = Math.Sqrt(x * x + y * y);
            return length <= Radius(Math.Atan2(y, x)) * scale;
        }

        public Vec2[] Outline(double pad, int points)
        {
            var result = new Vec2[points];
            double cos = Math.Cos(Tilt), sin = Math.Sin(Tilt);
            for (var i = 0; i < points; i++)
            {
                var a = i * 2 * Math.PI / points;
                var r = Radius(a) + pad;
                var x = r * Math.Cos(a) * Math.Sqrt(Stretch);
                var y = r * Math.Sin(a) / Math.Sqrt(Stretch);
                result[i] = new Vec2(C.X + x * cos - y * sin, C.Y + x * sin + y * cos);
            }
            return result;
        }
    }

    private sealed class Tunnel
    {
        public int A, B;
        public bool Tree;
        public List<Vec2> Line = [];
        public List<double> Widths = [];
    }

    public static Layout Build(SketchGeneratorOptions o, GenRng rng)
    {
        var layout = new Layout { Width = o.Width, Height = o.Height, Style = LayoutStyle.Cave, DoorChance = 0 };
        int w = o.Width, h = o.Height;
        var size = Math.Clamp(o.AreaSize, 6, 40);
        var chambers = PlaceChambers(w, h, size, rng);
        var tunnels = Connect(chambers, o.ExtraCorridorChance, rng);
        foreach (var tunnel in tunnels) Shape(tunnel, chambers, w, h, rng);

        var noise = new ValueNoise(rng.NextU64());
        SubGrid grid = null!;
        for (var widen = 0; widen < 3; widen++)
        {
            grid = Paint(w, h, chambers, tunnels, noise, widen * 0.6);
            grid.Close(2.0);
            grid.Open(1.0);
            Border(grid);
            KeepLargest(grid);
            if (chambers.All(c => grid[Sub(c.C.X), Sub(c.C.Y)])) break;
        }
        FillSmallHoles(grid, 3.0);
        AddPillars(grid, chambers, tunnels, noise, rng);

        // Contornos: o chão num todo, e os buracos (pilares de rocha) por cima.
        var (outers, holes) = Split(grid.Contours(2).Select(Smooth).Where(l => l.Count >= 3).ToList(), 0.5);

        // As salas do plano só dizem de quem é cada quadrado (não viram formas).
        foreach (var chamber in chambers)
            layout.AddRoom(RoomRole.Cave, Bounds(chamber, w, h), "gruta").Parts.Add(chamber.Outline(0.95, 40));

        foreach (var tunnel in tunnels)
        {
            var corridor = new GenCorridor { A = tunnel.A, B = tunnel.B, Width = tunnel.Widths.Average() };
            corridor.Path.AddRange(tunnel.Line);
            layout.Corridors.Add(corridor);
        }

        // A caverna toda é um chão só: um contorno (piso de sala) e os pilares de rocha por cima.
        // Formas separadas para cada salão deixariam a união bem mais lenta e arcos visíveis na arte.
        layout.CustomShapes =
        [
            .. outers.Select(l => GenGeometry.ToShape(ShapeKind.Room, l)),
            .. holes.Select(l => GenGeometry.ToShape(ShapeKind.Rock, l)),
        ];
        return layout;
    }

    private static CellRect Bounds(Chamber c, int w, int h)
    {
        var reach = c.R * 0.95;
        return new CellRect(
            Math.Max(0, (int)(c.C.X - reach)), Math.Max(0, (int)(c.C.Y - reach)),
            Math.Min(w, (int)Math.Ceiling(c.C.X + reach)), Math.Min(h, (int)Math.Ceiling(c.C.Y + reach)));
    }

    private static List<Chamber> PlaceChambers(int w, int h, int size, GenRng rng)
    {
        var baseRadius = Math.Max(2.2, size * 0.36);
        var expected = w * h / (Math.PI * (baseRadius + 1.6) * (baseRadius + 1.6));
        var radii = new List<double>();
        for (var i = 0; i < expected * 2 + 4; i++)
        {
            var factor = rng.Weighted<(double, double)>([((0.55, 0.78), 48), ((0.88, 1.15), 36), ((1.4, 1.85), 16)]);
            radii.Add(Math.Max(2.0, baseRadius * rng.Uniform(factor.Item1, factor.Item2)));
        }
        radii.Sort((a, b) => b.CompareTo(a));
        var limit = (Math.Min(w, h) - 5) / 2.0;

        var chambers = new List<Chamber>();
        var failures = 0;
        foreach (var wanted in radii)
        {
            if (failures >= 25) break;
            var radius = Math.Max(2.0, Math.Min(wanted, limit));
            var reach = radius * 1.15 + 1.6;
            if (reach * 2 >= Math.Min(w, h)) reach = Math.Min(w, h) / 2.0 - 0.01;
            Vec2? best = null;
            var bestScore = 1.8; // folga mínima de rocha entre dois salões
            for (var k = 0; k < 24; k++)
            {
                var p = new Vec2(rng.Uniform(reach, w - reach), rng.Uniform(reach, h - reach));
                var score = chambers.Count == 0
                    ? 100
                    : chambers.Min(c => Vec2.Distance(c.C, p) - c.R - radius);
                if (score <= bestScore) continue;
                best = p;
                bestScore = score;
            }
            if (best is null)
            {
                failures++;
                continue;
            }
            chambers.Add(Make(best.Value, radius, rng));
        }

        if (chambers.Count < 2)
        {
            // Mapa apertado: dois salões ao longo do lado comprido.
            chambers.Clear();
            var r = Math.Max(2.0, (Math.Min(w, h) - 6) / 2.4);
            var alongX = w >= h;
            var a = alongX ? new Vec2(w * 0.3, h / 2.0) : new Vec2(w / 2.0, h * 0.3);
            var b = alongX ? new Vec2(w * 0.7, h / 2.0) : new Vec2(w / 2.0, h * 0.7);
            chambers.Add(Make(a, r, rng));
            chambers.Add(Make(b, r, rng));
        }
        return chambers;
    }

    private static Chamber Make(Vec2 center, double radius, GenRng rng)
    {
        var chamber = new Chamber
        {
            C = center, R = radius, Stretch = rng.Uniform(1.0, 1.35), Tilt = rng.Uniform(0, Math.PI),
        };
        for (var i = 0; i < chamber.Amp.Length; i++)
        {
            chamber.Amp[i] = rng.Uniform(0.03, 0.13) / Math.Pow(i + 1, 0.7);
            chamber.Phase[i] = rng.Uniform(0, 2 * Math.PI);
        }
        return chamber;
    }

    private static List<Tunnel> Connect(List<Chamber> chambers, double extra, GenRng rng)
    {
        var n = chambers.Count;
        var near = new List<int>[n];
        for (var i = 0; i < n; i++)
        {
            var from = i;
            near[i] = Enumerable.Range(0, n).Where(j => j != from)
                .OrderBy(j => Vec2.Distance(chambers[from].C, chambers[j].C)).Take(8).ToList();
        }

        // Grafo de Gabriel: sem terceiro salão dentro do círculo que tem a ligação como diâmetro.
        var candidates = new List<(int A, int B, double Weight)>();
        for (var i = 0; i < n; i++)
        {
            foreach (var j in near[i])
            {
                if (j < i && near[j].Contains(i)) continue;
                var a = Math.Min(i, j);
                var b = Math.Max(i, j);
                if (candidates.Any(c => c.A == a && c.B == b)) continue;
                var mid = (chambers[a].C + chambers[b].C) * 0.5;
                var radius = Vec2.Distance(chambers[a].C, chambers[b].C) / 2;
                if (near[a].Concat(near[b]).Any(k => k != a && k != b && Vec2.Distance(chambers[k].C, mid) < radius))
                    continue;
                var gap = Vec2.Distance(chambers[a].C, chambers[b].C) - chambers[a].R - chambers[b].R;
                candidates.Add((a, b, Math.Max(0.5, gap) * rng.Uniform(0.85, 1.25)));
            }
        }

        var parent = Enumerable.Range(0, n).ToArray();
        int Root(int x)
        {
            while (parent[x] != x) x = parent[x] = parent[parent[x]];
            return x;
        }
        var tunnels = new List<Tunnel>();
        var rest = new List<(int A, int B)>();
        foreach (var (a, b, _) in candidates.OrderBy(c => c.Weight))
        {
            if (Root(a) == Root(b))
            {
                rest.Add((a, b));
                continue;
            }
            parent[Root(a)] = Root(b);
            tunnels.Add(new Tunnel { A = a, B = b, Tree = true });
        }
        // Reserva: se sobrarem grupos soltos, liga os mais próximos.
        while (Enumerable.Range(0, n).Select(Root).Distinct().Count() > 1)
        {
            var (a, b) = (from i in Enumerable.Range(0, n)
                          from j in Enumerable.Range(0, n)
                          where Root(i) != Root(j)
                          orderby Vec2.Distance(chambers[i].C, chambers[j].C), i, j
                          select (i, j)).First();
            parent[Root(a)] = Root(b);
            tunnels.Add(new Tunnel { A = a, B = b, Tree = true });
        }
        foreach (var (a, b) in rest)
            if (rng.Chance(extra * 1.3)) tunnels.Add(new Tunnel { A = a, B = b });
        return tunnels;
    }

    private static void Shape(Tunnel t, List<Chamber> chambers, int w, int h, GenRng rng)
    {
        Chamber a = chambers[t.A], b = chambers[t.B];
        var length = Vec2.Distance(a.C, b.C);
        var normal = new Vec2(-(b.C.Y - a.C.Y), b.C.X - a.C.X).Unit;
        var gap = length - a.R - b.R;
        var baseWidth = gap < 3 ? rng.Uniform(2.2, 3.1) : rng.Uniform(1.55, 2.2);
        var noise = new ValueNoise(rng.NextU64());

        var d1 = rng.Uniform(-0.2, 0.2) * length;
        var d2 = rng.Uniform(-0.09, 0.09) * length;
        var d3 = rng.Uniform(-0.09, 0.09) * length;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var scale = attempt switch { 0 => 1.0, 1 => -0.7, _ => 0.0 };
            var middle = (a.C + b.C) * 0.5 + normal * (d1 * scale);
            var points = new List<Vec2>
            {
                a.C, (a.C + middle) * 0.5 + normal * (d2 * scale), middle,
                (middle + b.C) * 0.5 + normal * (d3 * scale), b.C,
            };
            var line = CatmullRom(points, 0.45)
                .Select(p => new Vec2(Math.Clamp(p.X, 3, w - 3), Math.Clamp(p.Y, 3, h - 3))).ToList();
            var crowded = line.Any(p => chambers.Where((_, k) => k != t.A && k != t.B)
                .Any(c => Vec2.Distance(c.C, p) < c.R + baseWidth / 2 + 0.6));
            t.Line = line;
            if (!crowded) break;
        }
        t.Widths = t.Line.Select((_, i) => Math.Clamp(baseWidth + 0.5 * noise.At(i * 0.2, 0.5), 1.45, 3.2)).ToList();
    }

    private static List<Vec2> CatmullRom(List<Vec2> p, double step)
    {
        var line = new List<Vec2> { p[0] };
        for (var i = 0; i + 1 < p.Count; i++)
        {
            Vec2 p0 = p[Math.Max(0, i - 1)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.Min(p.Count - 1, i + 2)];
            var steps = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(p1, p2) / step));
            for (var s = 1; s <= steps; s++)
            {
                var u = (double)s / steps;
                var u2 = u * u;
                var u3 = u2 * u;
                line.Add(
                    (p1 * 2 + (p2 - p0) * u + (p0 * 2 - p1 * 5 + p2 * 4 - p3) * u2 +
                     (p1 * 3 - p0 - p2 * 3 + p3) * u3) * 0.5);
            }
        }
        return line;
    }

    private static int Sub(double v) => (int)(v * SubGrid.S);

    private static SubGrid Paint(
        int w, int h, List<Chamber> chambers, List<Tunnel> tunnels, ValueNoise noise, double widen)
    {
        var grid = new SubGrid(w, h);
        var warpX = new float[grid.Set.Length];
        var warpY = new float[grid.Set.Length];
        var warped = new bool[grid.Set.Length];

        Vec2 Warp(int i, int j)
        {
            var index = j * grid.Cols + i;
            double x = (i + 0.5) / SubGrid.S, y = (j + 0.5) / SubGrid.S;
            if (!warped[index])
            {
                warpX[index] = (float)(0.55 * noise.At(x * 0.42, y * 0.42) + 0.17 * noise.At(x * 1.3 + 7.1, y * 1.3));
                warpY[index] = (float)(0.55 * noise.At(x * 0.42 + 31.7, y * 0.42 + 11.3) +
                                       0.17 * noise.At(x * 1.3, y * 1.3 + 5.9));
                warped[index] = true;
            }
            return new Vec2(x + warpX[index], y + warpY[index]);
        }

        void Area(double minX, double minY, double maxX, double maxY, Func<Vec2, bool> inside)
        {
            for (var j = Math.Max(0, Sub(minY)); j <= Math.Min(grid.Rows - 1, Sub(maxY)); j++)
            {
                for (var i = Math.Max(0, Sub(minX)); i <= Math.Min(grid.Cols - 1, Sub(maxX)); i++)
                {
                    if (grid.Set[j * grid.Cols + i]) continue;
                    if (inside(Warp(i, j))) grid.Set[j * grid.Cols + i] = true;
                }
            }
        }

        foreach (var c in chambers)
        {
            var r = c.Reach + 1;
            Area(c.C.X - r, c.C.Y - r, c.C.X + r, c.C.Y + r, p => c.Contains(p));
        }
        foreach (var t in tunnels)
        {
            for (var k = 1; k < t.Line.Count; k++)
            {
                Vec2 a = t.Line[k - 1], b = t.Line[k];
                var half = (t.Widths[k] + (t.Tree ? widen : 0)) / 2;
                Area(Math.Min(a.X, b.X) - half - 1, Math.Min(a.Y, b.Y) - half - 1,
                    Math.Max(a.X, b.X) + half + 1, Math.Max(a.Y, b.Y) + half + 1,
                    p => GenGeometry.DistanceToSegment(p, a, b) <= half);
            }
        }
        Border(grid);
        return grid;
    }

    /// <summary>Faixa de rocha obrigatória na borda do mapa.</summary>
    private static void Border(SubGrid grid)
    {
        const double Edge = 1.5;
        for (var j = 0; j < grid.Rows; j++)
        {
            for (var i = 0; i < grid.Cols; i++)
            {
                double x = (i + 0.5) / SubGrid.S, y = (j + 0.5) / SubGrid.S;
                if (x < Edge || y < Edge || x > grid.Width - Edge || y > grid.Height - Edge)
                    grid.Set[j * grid.Cols + i] = false;
            }
        }
    }

    private static void KeepLargest(SubGrid grid)
    {
        var parts = grid.Components(true);
        if (parts.Count <= 1) return;
        var largest = parts.MaxBy(p => p.Count)!;
        foreach (var part in parts)
            if (part != largest)
                foreach (var p in part) grid.Set[p] = false;
    }

    /// <summary>Buraquinhos de rocha viram chão: de perto, pareceriam sujeira.</summary>
    private static void FillSmallHoles(SubGrid grid, double minimumCells)
    {
        foreach (var part in grid.Components(false))
        {
            if (part.Count >= minimumCells * SubGrid.S * SubGrid.S) continue;
            foreach (var p in part) grid.Set[p] = true;
        }
    }

    private static void AddPillars(
        SubGrid grid, List<Chamber> chambers, List<Tunnel> tunnels, ValueNoise noise, GenRng rng)
    {
        var anchors = chambers.Select(c => c.C)
            .Concat(tunnels.Select(t => t.Line[t.Line.Count / 2])).ToList();
        var budget = 1 + chambers.Count / 3;
        foreach (var chamber in chambers)
        {
            if (budget <= 0) break;
            if (chamber.R < 3.8 || !rng.Chance(0.5)) continue;
            var angle = rng.Uniform(0, 2 * Math.PI);
            var center = chamber.C + new Vec2(Math.Cos(angle), Math.Sin(angle)) * (chamber.R * rng.Uniform(0.3, 0.55));
            var radius = rng.Uniform(0.75, Math.Min(1.4, chamber.R * 0.28));
            var removed = new List<int>();
            for (var j = Sub(center.Y - radius - 1); j <= Sub(center.Y + radius + 1); j++)
            {
                for (var i = Sub(center.X - radius - 1); i <= Sub(center.X + radius + 1); i++)
                {
                    if (!grid[i, j]) continue;
                    double x = (i + 0.5) / SubGrid.S, y = (j + 0.5) / SubGrid.S;
                    var wobble = radius * (1 + 0.3 * noise.At(x * 1.4 + 3, y * 1.4 + 9));
                    if (Vec2.Distance(new Vec2(x, y), center) > wobble) continue;
                    grid[i, j] = false;
                    removed.Add(j * grid.Cols + i);
                }
            }
            if (removed.Count < 12 || !StillJoined(grid, anchors, center))
            {
                foreach (var p in removed) grid.Set[p] = true;
                continue;
            }
            budget--;
        }
    }

    /// <summary>Depois de um pilar, todos os salões ainda se alcançam por passagens de 1 quadrado ou mais.</summary>
    private static bool StillJoined(SubGrid grid, List<Vec2> anchors, Vec2 pillar)
    {
        var pass = grid.Eroded();
        // Um segundo desgaste: passagens com pelo menos 1,25 quadrado.
        var twice = new SubGrid(grid.Width, grid.Height);
        pass.CopyTo(twice.Set, 0);
        pass = twice.Eroded();
        var targets = anchors.Where(a => Vec2.Distance(a, pillar) > 2.5)
            .Select(a => Sub(a.Y) * grid.Cols + Sub(a.X)).Where(p => pass[p]).ToList();
        if (targets.Count < 2) return true;
        var dist = grid.Distances(targets[0], pass);
        return targets.All(t => dist[t] >= 0);
    }

    /// <summary>
    /// Alisa um contorno da malha: tira o serrilhado, arredonda os cantos e não deixa pedacinhos
    /// minúsculos (que deixam a união de formas lenta e frágil).
    /// </summary>
    private static List<Vec2> Smooth(List<Vec2> loop)
    {
        var round = GenGeometry.Chaikin(GenGeometry.SimplifyClosed(loop, 0.09), 1);
        var spaced = new List<Vec2>(round.Count);
        foreach (var p in round)
            if (spaced.Count == 0 || Vec2.Distance(spaced[^1], p) >= 0.18) spaced.Add(p);
        return GenGeometry.SimplifyClosed(spaced, 0.035);
    }

    /// <summary>Separa contornos de fora e buracos pelo número de contornos que os envolvem.</summary>
    private static (List<List<Vec2>> Outers, List<List<Vec2>> Holes) Split(List<List<Vec2>> loops, double minimumArea)
    {
        var kept = loops.Where(l => l.Count >= 3 && Math.Abs(GenGeometry.SignedArea(l)) >= minimumArea).ToList();
        var boxes = kept.Select(l => (l.Min(p => p.X), l.Min(p => p.Y), l.Max(p => p.X), l.Max(p => p.Y))).ToList();
        var outers = new List<List<Vec2>>();
        var holes = new List<List<Vec2>>();
        for (var i = 0; i < kept.Count; i++)
        {
            var depth = 0;
            var probe = kept[i][0];
            for (var j = 0; j < kept.Count; j++)
            {
                var (x0, y0, x1, y1) = boxes[j];
                if (j != i && probe.X >= x0 && probe.X <= x1 && probe.Y >= y0 && probe.Y <= y1 &&
                    GenGeometry.Contains(kept[j], probe)) depth++;
            }
            (depth % 2 == 0 ? outers : holes).Add(kept[i]);
        }
        return (outers, holes);
    }
}
