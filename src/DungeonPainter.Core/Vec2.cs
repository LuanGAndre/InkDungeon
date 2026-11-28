using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// Um ponto ou vetor no mapa, em células. Os ângulos são em graus, no sentido horário na tela
/// (o y cresce para baixo), como em <see cref="SKCanvas.RotateDegrees(float)"/>.
/// </summary>
public readonly record struct Vec2(double X, double Y)
{
    public static Vec2 Zero => default;

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator -(Vec2 a) => new(-a.X, -a.Y);
    public static Vec2 operator *(Vec2 a, double scale) => new(a.X * scale, a.Y * scale);
    public static Vec2 operator *(double scale, Vec2 a) => new(a.X * scale, a.Y * scale);
    public static Vec2 operator /(Vec2 a, double divisor) => new(a.X / divisor, a.Y / divisor);

    public double Dot(Vec2 other) => X * other.X + Y * other.Y;

    /// <summary>Positivo quando <paramref name="other"/> está no sentido horário (na tela) em relação a este.</summary>
    public double Cross(Vec2 other) => X * other.Y - Y * other.X;

    public double Length => Math.Sqrt(X * X + Y * Y);
    public double LengthSquared => X * X + Y * Y;

    /// <summary>O mesmo sentido com comprimento 1; o vetor nulo continua nulo.</summary>
    public Vec2 Unit
    {
        get
        {
            var length = Length;
            return length < 1e-12 ? default : new Vec2(X / length, Y / length);
        }
    }

    /// <summary>Girado 90 graus no sentido horário na tela: (1, 0) vira (0, 1).</summary>
    public Vec2 Perp => new(-Y, X);

    /// <summary>A direção em graus, entre -180 e 180: 0 é para a direita e 90 é para baixo.</summary>
    public double AngleDeg => Math.Atan2(Y, X) * (180 / Math.PI);

    /// <summary>O vetor de comprimento 1 na direção dada, em graus.</summary>
    public static Vec2 FromAngle(double degrees)
    {
        var radians = degrees * (Math.PI / 180);
        return new Vec2(Math.Cos(radians), Math.Sin(radians));
    }

    /// <summary>Girado pelo ângulo em graus, no sentido horário na tela.</summary>
    public Vec2 Rotate(double degrees)
    {
        var radians = degrees * (Math.PI / 180);
        double cos = Math.Cos(radians), sin = Math.Sin(radians);
        return new Vec2(X * cos - Y * sin, X * sin + Y * cos);
    }

    public static double Distance(Vec2 a, Vec2 b) => Math.Sqrt(DistanceSquared(a, b));

    public static double DistanceSquared(Vec2 a, Vec2 b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    /// <summary>De <paramref name="a"/> (t = 0) até <paramref name="b"/> (t = 1).</summary>
    public static Vec2 Lerp(Vec2 a, Vec2 b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    public static implicit operator Vec2(StrokePoint point) => new(point.X, point.Y);
    public static implicit operator Vec2(SKPoint point) => new(point.X, point.Y);
    public StrokePoint ToStrokePoint() => new(X, Y);
    public SKPoint ToSKPoint() => new((float)X, (float)Y);

    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({X:0.###}, {Y:0.###})");
}
