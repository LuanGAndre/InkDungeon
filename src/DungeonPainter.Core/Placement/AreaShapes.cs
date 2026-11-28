using System.Runtime.CompilerServices;
using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>Uma forma simples com a distância com sinal: negativa dentro, positiva fora. Em células.</summary>
internal abstract class AreaPrimitive
{
    public abstract double Distance(double x, double y);

    /// <summary>O retângulo em volta da parte de dentro.</summary>
    public (double Left, double Top, double Right, double Bottom) Bounds { get; private init; }

    public double Distance(Vec2 p) => Distance(p.X, p.Y);

    public static AreaPrimitive Disc(Vec2 center, double radius) => new DiscShape(center, radius)
    {
        Bounds = (center.X - radius, center.Y - radius, center.X + radius, center.Y + radius),
    };

    public static AreaPrimitive Capsule(Vec2 a, Vec2 b, double radius) => new CapsuleShape(a, b, radius)
    {
        Bounds = (Math.Min(a.X, b.X) - radius, Math.Min(a.Y, b.Y) - radius,
            Math.Max(a.X, b.X) + radius, Math.Max(a.Y, b.Y) + radius),
    };

    public static AreaPrimitive Box(Vec2 center, double width, double height, double angleDeg) =>
        new BoxShape(center, width, height, angleDeg)
        {
            Bounds = BoundsOf(new OrientedBox(center, width, height, angleDeg).Corners()),
        };

    /// <summary>Um polígono convexo, em qualquer sentido.</summary>
    public static AreaPrimitive Convex(IReadOnlyList<Vec2> points) =>
        new ConvexShape(points) { Bounds = BoundsOf(points) };

    /// <summary>Um polígono simples qualquer (par-ímpar).</summary>
    public static AreaPrimitive Polygon(IReadOnlyList<Vec2> points) =>
        new PolygonShape(points) { Bounds = BoundsOf(points) };

    /// <summary>O menor polígono convexo em volta dos pontos (cadeia monótona).</summary>
    public static List<Vec2> Hull(IEnumerable<Vec2> points)
    {
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).Distinct().ToList();
        if (sorted.Count < 3) return sorted;
        var hull = new List<Vec2>(2 * sorted.Count);
        foreach (var pass in new[] { sorted, sorted.AsEnumerable().Reverse().ToList() })
        {
            var start = hull.Count;
            foreach (var p in pass)
            {
                while (hull.Count >= start + 2 && (hull[^1] - hull[^2]).Cross(p - hull[^2]) <= 1e-12)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }

    private static (double, double, double, double) BoundsOf(IEnumerable<Vec2> points)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var p in points)
        {
            left = Math.Min(left, p.X);
            top = Math.Min(top, p.Y);
            right = Math.Max(right, p.X);
            bottom = Math.Max(bottom, p.Y);
        }
        return (left, top, right, bottom);
    }

    private sealed class DiscShape(Vec2 center, double radius) : AreaPrimitive
    {
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public override double Distance(double x, double y)
        {
            double dx = x - center.X, dy = y - center.Y;
            return Math.Sqrt(dx * dx + dy * dy) - radius;
        }
    }

    private sealed class CapsuleShape(Vec2 a, Vec2 b, double radius) : AreaPrimitive
    {
        private readonly double _dx = b.X - a.X;
        private readonly double _dy = b.Y - a.Y;

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public override double Distance(double x, double y)
        {
            var lengthSquared = _dx * _dx + _dy * _dy;
            var t = lengthSquared < 1e-18
                ? 0
                : Math.Clamp(((x - a.X) * _dx + (y - a.Y) * _dy) / lengthSquared, 0, 1);
            double ex = x - a.X - _dx * t, ey = y - a.Y - _dy * t;
            return Math.Sqrt(ex * ex + ey * ey) - radius;
        }
    }

    private sealed class BoxShape(Vec2 center, double width, double height, double angleDeg) : AreaPrimitive
    {
        private readonly Vec2 _along = Vec2.FromAngle(angleDeg);

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public override double Distance(double x, double y)
        {
            double dx = x - center.X, dy = y - center.Y;
            var qx = Math.Abs(dx * _along.X + dy * _along.Y) - width / 2;
            var qy = Math.Abs(-dx * _along.Y + dy * _along.X) - height / 2;
            double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
            return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0);
        }
    }

    private sealed class ConvexShape : AreaPrimitive
    {
        private readonly (double X, double Y, double Nx, double Ny)[] _edges;

        public ConvexShape(IReadOnlyList<Vec2> points)
        {
            var turn = Geo.SignedArea(points) >= 0 ? 1 : -1;
            var edges = new List<(double, double, double, double)>();
            for (var i = 0; i < points.Count; i++)
            {
                Vec2 a = points[i], b = points[(i + 1) % points.Count];
                if (Vec2.DistanceSquared(a, b) < 1e-12) continue;
                var normal = (b - a).Unit.Perp * -turn; // para fora
                edges.Add((a.X, a.Y, normal.X, normal.Y));
            }
            _edges = [.. edges];
        }

        // Dentro é exata; fora, nos cantos, fica um pouco menor que a real (o contorno não muda).
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public override double Distance(double x, double y)
        {
            var best = double.MinValue;
            foreach (var (ax, ay, nx, ny) in _edges) best = Math.Max(best, (x - ax) * nx + (y - ay) * ny);
            return _edges.Length == 0 ? 1e6 : best;
        }
    }

    private sealed class PolygonShape(IReadOnlyList<Vec2> points) : AreaPrimitive
    {
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public override double Distance(double x, double y)
        {
            var p = new Vec2(x, y);
            var best = double.MaxValue;
            for (var i = 0; i < points.Count; i++)
                best = Math.Min(best, Geo.DistanceToSegment(p, points[i], points[(i + 1) % points.Count]));
            return Geo.PointInPolygon(points, p) ? -best : best;
        }
    }
}

/// <summary>
/// O contorno de uma área: as bordas (de fora e dos buracos, par-ímpar) e a mesma área cortada em
/// pedaços sem buraco, para as cores chapadas. Em células.
/// </summary>
internal sealed class AreaOutline
{
    public static AreaOutline Empty { get; } = new([], []);

    private RegionIndex? _region;
    private SegmentGrid? _edges;

    public AreaOutline(IReadOnlyList<IReadOnlyList<Vec2>> loops, IReadOnlyList<IReadOnlyList<Vec2>> solid)
    {
        Loops = loops;
        Solid = solid;
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var p in loops.SelectMany(l => l))
        {
            left = Math.Min(left, p.X);
            top = Math.Min(top, p.Y);
            right = Math.Max(right, p.X);
            bottom = Math.Max(bottom, p.Y);
        }
        Bounds = loops.Count == 0 ? (0, 0, 0, 0) : (left, top, right, bottom);
    }

    /// <summary>Formas prontas (sem buracos): a mesma lista vale para as bordas e os pedaços.</summary>
    public static AreaOutline Of(params IReadOnlyList<Vec2>[] polygons) => new(polygons, polygons);

    public IReadOnlyList<IReadOnlyList<Vec2>> Loops { get; }

    /// <summary>A área em polígonos sem buraco (vizinhos podem se sobrepor um pouco).</summary>
    public IReadOnlyList<IReadOnlyList<Vec2>> Solid { get; }

    public (double Left, double Top, double Right, double Bottom) Bounds { get; }

    public bool IsEmpty => Loops.Count == 0;

    public bool Contains(Vec2 p) => !IsEmpty && (_region ??= new RegionIndex(Loops)).Contains(p);

    /// <summary>Se o ponto está dentro, a pelo menos <paramref name="margin"/> da borda.</summary>
    public bool Inside(Vec2 p, double margin)
    {
        if (!Contains(p)) return false;
        if (margin <= 0) return true;
        if (_edges is null)
        {
            var a = new List<Vec2>();
            var b = new List<Vec2>();
            foreach (var loop in Loops)
                for (var i = 0; i < loop.Count; i++)
                {
                    a.Add(loop[i]);
                    b.Add(loop[(i + 1) % loop.Count]);
                }
            _edges = new SegmentGrid([.. a], [.. b], 0.5);
        }
        return !_edges.Nearest(p, margin, out _, out var distance, out _) || distance >= margin;
    }

    /// <summary>O contorno em pixels, com os buracos abertos (par-ímpar).</summary>
    public SKPath ToPath(PaintContext context)
    {
        using var builder = new SKPathBuilder();
        foreach (var loop in Loops)
            if (loop.Count >= 3)
                builder.AddPoly(loop.Select(context.Pixels).ToArray(), close: true);
        var path = builder.Detach();
        path.FillType = SKPathFillType.EvenOdd;
        return path;
    }
}
