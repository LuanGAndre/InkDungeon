using SkiaSharp;

namespace InkDungeon.Core;

/// <summary>De onde se olha o mapa em 3D.</summary>
/// <param name="Yaw">O giro do mapa, em graus.</param>
/// <param name="Tilt">A inclinação, em graus: 0 é de cima.</param>
/// <param name="Zoom">1 = o mapa inteiro cabe na imagem.</param>
/// <param name="WallHeight">Em quadrados.</param>
public sealed record Camera3D(double Yaw = 25, double Tilt = 48, double Zoom = 1, double WallHeight = 1.4)
{
    public const double MaxTilt = 70, MaxWallHeight = 3;

    public Camera3D Limited() => this with
    {
        Yaw = Math.IEEERemainder(Yaw, 360), Tilt = Math.Clamp(Tilt, 0, MaxTilt),
        Zoom = Math.Clamp(Zoom, 0.4, 6), WallHeight = Math.Clamp(WallHeight, 0, MaxWallHeight),
    };
}

/// <summary>
/// O mapa em perspectiva: o desenho pronto vira o chão, e as paredes sobem pelo contorno dele. Os móveis são
/// parte do desenho do chão, por isso continuam chatos.
/// </summary>
public static class Scene3D
{
    private const double Step = 1.0; // paredes compridas são fatiadas, para a ordem de pintura sair certa

    private readonly record struct Wall(Vec2 From, Vec2 To, double Depth);

    /// <param name="ground">O mapa pintado de cima, com <paramref name="cell"/> pixels por quadrado.</param>
    public static void Draw(
        SKCanvas canvas, int width, int height, SKImage ground, int cell, FreeSketch sketch, SKColor wall,
        Camera3D camera)
    {
        camera = camera.Limited();
        canvas.Clear(new SKColor(16, 16, 20));
        var view = new Projection(sketch.Width, sketch.Height, width, height, camera);

        canvas.Save();
        var matrix = view.Ground.PreConcat(SKMatrix.CreateScale(1f / cell, 1f / cell));
        canvas.Concat(in matrix);
        canvas.DrawImage(ground, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas.Restore();
        if (camera.WallHeight <= 0) return;

        var walls = new List<Wall>();
        foreach (var loop in sketch.Map.Loops)
        {
            if (sketch.IsOpenEdge(loop)) continue;
            for (var i = 0; i < loop.Count; i++)
            {
                Vec2 a = loop[i], b = loop[(i + 1) % loop.Count];
                var pieces = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(a, b) / Step));
                for (var k = 0; k < pieces; k++)
                {
                    Vec2 from = Vec2.Lerp(a, b, (double)k / pieces), to = Vec2.Lerp(a, b, (double)(k + 1) / pieces);
                    walls.Add(new Wall(from, to, view.Depth(Vec2.Lerp(from, to, 0.5))));
                }
            }
        }

        var dark = 1 - 0.6 * Math.Clamp(sketch.Lighting.Darkness, 0, 1);
        using var face = new SKPaint { IsAntialias = true };
        using var line = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = new SKColor(0, 0, 0, 70),
        };
        using var cap = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round,
        };
        foreach (var piece in walls.OrderBy(w => w.Depth)) // as de trás primeiro
        {
            var along = (piece.To - piece.From).Unit;
            // A luz vem de um lado fixo: cada direção de parede tem um tom, o que dá o volume.
            var shade = (0.62 + 0.38 * Math.Abs(along.Rotate(camera.Yaw).Dot(Vec2.FromAngle(20)))) * dark;
            face.Color = Shade(wall, shade);

            // A parede da frente fica meio transparente, para não esconder o que há atrás.
            var up = camera.WallHeight;
            SKPoint a0 = view.At(piece.From, 0), b0 = view.At(piece.To, 0);
            SKPoint a1 = view.At(piece.From, up), b1 = view.At(piece.To, up);
            if (HidesFloor(sketch, view, piece)) face.Color = face.Color.WithAlpha(150);

            using var builder = new SKPathBuilder();
            builder.AddPoly([a0, b0, b1, a1], close: true);
            using var quad = builder.Detach();
            canvas.DrawPath(quad, face);
            foreach (var part in new[] { 0.33, 0.66 })
                canvas.DrawLine(view.At(piece.From, up * part), view.At(piece.To, up * part), line);

            cap.Color = Shade(wall, 0.4 * dark);
            cap.StrokeWidth = Math.Max(1.5f, (float)(view.PixelsPerSquare * 0.12));
            canvas.DrawLine(a1, b1, cap);
        }
    }

    // Uma parede com chão logo atrás dela (visto da câmera) está na frente de uma sala.
    private static bool HidesFloor(FreeSketch sketch, Projection view, Wall piece)
    {
        var middle = Vec2.Lerp(piece.From, piece.To, 0.5);
        var normal = (piece.To - piece.From).Unit.Perp;
        if (view.Depth(middle + normal) > view.Depth(middle)) normal *= -1; // aponta para longe da câmera
        var behind = middle + normal * 0.35;
        var front = middle - normal * 0.35;
        return sketch.IsFloor(behind.X, behind.Y) && !sketch.IsFloor(front.X, front.Y);
    }

    private static SKColor Shade(SKColor color, double by) => new(
        (byte)Math.Clamp(color.Red * by, 0, 255), (byte)Math.Clamp(color.Green * by, 0, 255),
        (byte)Math.Clamp(color.Blue * by, 0, 255));

    /// <summary>A cor das paredes levantadas, pelo estilo de parede escolhido.</summary>
    public static SKColor WallColorFor(MapStyle style)
    {
        var (wall, color) = (style.Wall, style.WallColor);
        if (wall.Contains("Madeira", StringComparison.Ordinal))
            return color == "Escura" ? new SKColor(112, 76, 48) : new SKColor(158, 112, 70);
        if (wall.Contains("Tijolo", StringComparison.Ordinal)) return new SKColor(158, 92, 72);
        if (wall.Contains("Rocha", StringComparison.Ordinal)) return new SKColor(128, 108, 90);
        return color switch
        {
            "Arenito" => new SKColor(188, 160, 110), "Vulcânica" => new SKColor(112, 78, 74),
            "Ardósia" => new SKColor(112, 122, 140), _ => new SKColor(140, 134, 122),
        };
    }

    /// <summary>A conta da câmera: do chão (quadrados) e da altura para os pixels da imagem.</summary>
    private sealed class Projection
    {
        private readonly double _centerX, _centerY, _cos, _sin, _tiltCos, _tiltSin, _distance, _scale, _midX, _midY;

        public Projection(int mapWidth, int mapHeight, int width, int height, Camera3D camera)
        {
            (_centerX, _centerY) = (mapWidth / 2.0, mapHeight / 2.0);
            var yaw = camera.Yaw * Math.PI / 180;
            var tilt = camera.Tilt * Math.PI / 180;
            (_cos, _sin) = (Math.Cos(yaw), Math.Sin(yaw));
            (_tiltCos, _tiltSin) = (Math.Cos(tilt), Math.Sin(tilt));
            var diagonal = Math.Sqrt((double)mapWidth * mapWidth + (double)mapHeight * mapHeight);
            _distance = diagonal * 1.5;
            _scale = Math.Min(width, height * 1.4) / diagonal * camera.Zoom;
            (_midX, _midY) = (width / 2.0, height / 2.0);
        }

        public double PixelsPerSquare => _scale;

        private (double U, double V) Turned(Vec2 at)
        {
            double x = at.X - _centerX, y = at.Y - _centerY;
            return (x * _cos - y * _sin, x * _sin + y * _cos);
        }

        /// <summary>Quanto o ponto está do lado da câmera; maior = mais perto.</summary>
        public double Depth(Vec2 at) => Turned(at).V * _tiltSin;

        public SKPoint At(Vec2 at, double z)
        {
            var (u, v) = Turned(at);
            var near = v * _tiltSin + z * _tiltCos;
            var factor = _scale / Math.Max(0.05, 1 - near / _distance);
            return new SKPoint(
                (float)(_midX + u * factor), (float)(_midY + (v * _tiltCos - z * _tiltSin) * factor));
        }

        /// <summary>A mesma conta, com altura zero, em forma de matriz: serve para deitar a imagem do chão.</summary>
        public SKMatrix Ground
        {
            get
            {
                var k = _tiltSin / _distance;
                var tilted = new SKMatrix(
                    (float)_scale, (float)(-_midX * k), (float)_midX,
                    0, (float)(_scale * _tiltCos - _midY * k), (float)_midY,
                    0, (float)-k, 1);
                var turned = new SKMatrix(
                    (float)_cos, (float)-_sin, 0,
                    (float)_sin, (float)_cos, 0,
                    0, 0, 1);
                return tilted.PreConcat(turned)
                    .PreConcat(SKMatrix.CreateTranslation((float)-_centerX, (float)-_centerY));
            }
        }
    }

    /// <summary>Onde um ponto do chão (em quadrados) vai parar na imagem; para conferir a conta.</summary>
    public static (SKPoint ByPoint, SKPoint ByMatrix) Project(
        Vec2 at, int mapWidth, int mapHeight, int width, int height, Camera3D camera)
    {
        var view = new Projection(mapWidth, mapHeight, width, height, camera.Limited());
        return (view.At(at, 0), view.Ground.MapPoint((float)at.X, (float)at.Y));
    }
}
