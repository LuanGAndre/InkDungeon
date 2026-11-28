using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

/// <summary>
/// Defeitos achados na revisão da geometria, cada um com o desenho que o mostrava: paredes entortadas
/// pela limpeza, entalhes que sobravam, pontas e frestas, vãos perdidos ou tortos, curvas achatadas e
/// buracos na malha das paredes.
/// </summary>
public class GeometryRegressionTests
{
    private static List<StrokePoint> Points(params double[] xy) =>
        Enumerable.Range(0, xy.Length / 2).Select(i => new StrokePoint(xy[2 * i], xy[2 * i + 1])).ToList();

    private static SketchShape Room(params double[] xy) => new(ShapeKind.Room, Points(xy));
    private static SketchShape Corridor(double width, params double[] xy) => new(ShapeKind.Corridor, Points(xy), width);
    private static SketchShape Eraser(double width, params double[] xy) => new(ShapeKind.Erase, Points(xy), width);

    private static FreeSketch Sketch(int width, int height, params SketchShape[] shapes)
    {
        var sketch = new FreeSketch(width, height);
        foreach (var shape in shapes) sketch.Add(shape);
        Assert.Null(sketch.Geometry.CleanupError);
        return sketch;
    }

    private static string Walls(FloorMap map) => string.Join(" ", map.Walls.Select(w => $"{w.A}-{w.B}"));

    private static bool AxisAligned(WallSegment wall, double degrees) =>
        Math.Abs(Math.IEEERemainder(wall.Direction.AngleDeg, 90)) <= degrees;

    private static void AssertStraight(FloorMap map, double minLength = 0, double degrees = 0.01)
    {
        var tilted = map.Walls.Where(w => w.Length >= minLength && !AxisAligned(w, degrees)).ToList();
        Assert.True(tilted.Count == 0, $"Parede inclinada {tilted.FirstOrDefault()}: {Walls(map)}");
    }

    private static double Turned(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 180));

    // ---------- A limpeza nunca inclina uma parede ----------

    [Fact]
    public void CorredorDeDoisPertoDoCantoNaoEntortaAParede()
    {
        var map = Sketch(30, 24, Room(10, 8, 20, 8, 20, 14, 10, 14), Corridor(2, 18.5, 13.5, 18.5, 22)).Map;

        AssertStraight(map);
        Assert.Equal(2, Assert.Single(map.Openings).Chord.Width, 2);
    }

    [Fact]
    public void CorredorDeDoisAoLongoDaParedeNaoEntortaASala()
    {
        var map = Sketch(30, 20, Room(4, 4, 12, 4, 12, 10, 4, 10), Corridor(2, 11, 8.5, 20, 8.5)).Map;

        AssertStraight(map);
        var opening = Assert.Single(map.Openings);
        Assert.Equal(2, opening.Chord.Width, 2);
        Assert.Equal(12, opening.Chord.Middle.X, 2);
        Assert.Equal(8.5, opening.Chord.Middle.Y, 2);
    }

    [Fact]
    public void UmCliqueDeBorrachaDeixaOEntalheESoEle()
    {
        var sketch = Sketch(30, 24, Room(5, 8, 25, 8, 25, 18, 5, 18));

        Assert.True(sketch.Erase([new(15, 7.9)], 1));

        AssertStraight(sketch.Map);
        Assert.False(sketch.Map.IsFloor(new(15, 8.2)));
    }

    [Fact]
    public void SalasEncostadasComDegrauFicamRetas() =>
        AssertStraight(Sketch(40, 20, Room(4, 4, 14, 4, 14, 10, 4, 10), Room(14, 4.5, 24, 4.5, 24, 10.5, 14, 10.5)).Map);

    [Theory]
    [InlineData(3)]
    [InlineData(20)]
    public void DegrauDeSalaNuncaViraDiagonal(double length)
    {
        for (var height = 0.05; height <= 1.0001; height += 0.05)
        {
            var map = Sketch(40, 60, Room(
                10, 5, 20, 5, 20, 5 + length, 20 - height, 5 + length, 20 - height, 5 + 2 * length, 10, 5 + 2 * length)).Map;

            AssertStraight(map);
        }
    }

    /// <summary>Salas de quadrados inteiros e corredores retos no meio de uma fileira, como o reconhecedor deixa.</summary>
    private static FreeSketch AxisDrawing(int seed)
    {
        var rng = new Random(seed);
        var sketch = new FreeSketch(40, 30);
        var rooms = new List<(int X, int Y, int W, int H)>();
        for (var i = rng.Next(2, 5); i > 0; i--)
        {
            int w = rng.Next(4, 11), h = rng.Next(4, 9), x = rng.Next(2, 38 - w), y = rng.Next(2, 28 - h);
            rooms.Add((x, y, w, h));
            sketch.Add(Room(x, y, x + w, y, x + w, y + h, x, y + h));
        }
        for (var i = rng.Next(1, 5); i > 0; i--)
        {
            var r = rooms[rng.Next(rooms.Count)];
            var width = rng.Next(1, 4);
            var side = rng.Next(4);
            double length = rng.Next(3, 12);
            if (side < 2)
            {
                var x = rng.Next(r.X, r.X + r.W) + 0.5;
                var from = side == 0 ? r.Y + 0.5 : r.Y + r.H - 0.5;
                var to = side == 0 ? Math.Max(1.5, from - length) : Math.Min(28.5, from + length);
                sketch.Add(Corridor(width, x, from, x, to));
            }
            else
            {
                var y = rng.Next(r.Y, r.Y + r.H) + 0.5;
                var from = side == 2 ? r.X + 0.5 : r.X + r.W - 0.5;
                var to = side == 2 ? Math.Max(1.5, from - length) : Math.Min(38.5, from + length);
                sketch.Add(Corridor(width, from, y, to, y));
            }
        }
        return sketch;
    }

    [Fact]
    public void DesenhosDeLinhasRetasContinuamRetos()
    {
        for (var seed = 1; seed <= 150; seed++)
        {
            var sketch = AxisDrawing(seed);

            Assert.Null(sketch.Geometry.CleanupError);
            AssertStraight(sketch.Map, minLength: 1.5, degrees: 0.8);
        }
    }

    // ---------- Entalhes que precisam sair ----------

    /// <summary>
    /// Como o desenho do usuário (não é o arquivo dele): borrachas ao longo de um corredor, o corredor
    /// riscado depois, um clique de borracha na boca e dois riscos tortos por cima.
    /// </summary>
    private static FreeSketch NotchedMouth() => Sketch(30, 36,
        Room(22.2, 16.8, 28.5, 23.8, 16.7, 32.9, 11.2, 24.9),
        Eraser(2, 8.07, 8.13, 11.4, 11.77, 14.82, 15.51),
        Eraser(2, 5.92, 10.09, 9.3, 13.78, 12.67, 17.47),
        Corridor(1, 6.32, 8.37, 19.49, 22.77),
        Eraser(2, 16.91, 20.47),
        Corridor(1, 15.35, 18.67, 18.51, 22.24),
        Corridor(1, 16.25, 21.50, 19.16, 20.02));

    [Fact]
    public void EntalhesSomemMesmoAoLadoDoQueABorrachaApagou()
    {
        var sketch = NotchedMouth();
        var map = sketch.Map;

        Assert.All(map.Walls, w => Assert.True(w.Length >= 0.35, $"Entalhe em {w.A}-{w.B}: {Walls(map)}"));
        // As duas paredes do corredor vão retas, na direção do risco, da ponta até a sala.
        var corridor = new Vec2(13.17, 14.40).AngleDeg;
        Assert.Equal(2, map.Walls.Count(w => w.Length > 13 && Turned(w.Direction.AngleDeg, corridor) < 0.2));
        Assert.Equal(1, Assert.Single(map.Openings).Chord.Width, 1);
        Assert.Single(DrawingRenderer.AutomaticDoorSpots(sketch));
    }

    // ---------- Pontas, frestas e curvas ----------

    private static void AssertNoSpikes(FloorMap map)
    {
        foreach (var loop in map.Loops)
        {
            for (var i = 0; i < loop.Count; i++)
            {
                var turn = Math.Abs(Geo.Turn(loop[(i + loop.Count - 1) % loop.Count], loop[i], loop[(i + 1) % loop.Count]));
                Assert.True(turn < 170, $"Ponta de {turn:F1} graus em {loop[i]}: {Walls(map)}");
            }
        }
    }

    [Fact]
    public void ALimpezaNaoCriaPontas() => AssertNoSpikes(Sketch(26, 38,
        Room(13.48, 19.34, 15.35, 15.2, 15.08, 14.53, 21.08, 11.58), Corridor(1, 14.5, 12.8, 14.5, 17.6)).Map);

    [Fact]
    public void FrestaDeMilesimosNaoViraParedeNoMeioDoCaminho()
    {
        var map = Sketch(24, 20, Corridor(1, 4, 11.5, 18, 11.5), Corridor(1, 11.5, 4, 11.5, 10.4976)).Map;

        Assert.True(map.Visible(new(11.5, 9), new(11.5, 11.5)), Walls(map));
        Assert.Equal(map.RegionAt(new(11.5, 9)), map.RegionAt(new(11.5, 11.5)));
    }

    [Fact]
    public void CurvaFeitaDeTrechosCurtosNaoEhDescascada()
    {
        // Um quarto de círculo riscado com 40 trechos de 0,33, menores que as arestas que a limpeza tira.
        var points = Enumerable.Range(0, 41)
            .Select(i => new Vec2(23, 22) + Vec2.FromAngle(180 + i * 2.2) * 8.5)
            .SelectMany(p => new[] { p.X, p.Y })
            .ToArray();
        var sketch = Sketch(32, 24, Corridor(1, points));

        using var raw = GeometryBuilder.Outline(sketch.Shapes[0]);
        var corners = Contours.Tidied(raw).SelectMany(l => l).ToList();

        Assert.All(corners, p => Assert.True(sketch.Map.DistanceToWall(p, 1) < 0.05, $"Curva mexida em {p}."));
    }

    [Fact]
    public void DegrauEntreRiscosParecidosViraUmaParedeSo()
    {
        // Caso 62: um corredor diagonal de 1 que engrossa num trecho de 2, com um degrau de 0,27.
        var map = Sketch(36, 31,
            Corridor(1, 3, 9, 8, 14.2), Corridor(1, 7.2, 13.6, 12, 18.6), Corridor(1, 11.5, 17.7, 16, 22.6),
            Corridor(2, 10, 16, 13, 19), Room(14, 22, 25, 22, 25, 29, 14, 29)).Map;

        Assert.All(map.Walls, w => Assert.True(w.Length >= 0.35, $"Degrau em {w.A}-{w.B}: {Walls(map)}"));
        Assert.Contains(map.Walls, w => w.Length > 17); // a parede de baixo, inteira
    }

    // ---------- Passagens e vãos ----------

    [Theory]
    [InlineData(15)]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(38)]
    [InlineData(41)]
    public void PontaAgudaDeSalaNaoEhPassagem(double tip)
    {
        var half = 22 * Math.Tan(tip / 2 * Math.PI / 180);
        var map = Sketch(60, 60, Room(5, 30, 27, 30 - half, 27, 30 + half)).Map;

        for (var d = 0.5; d < 12; d += 0.5)
        {
            var point = new Vec2(5 + d, 30);
            Assert.True(map.CrossSection(point) is null, $"Passagem no canto em {point}: {map.CrossSection(point)}");
        }
        Assert.Null(map.SnapPassage(new(8, 30)));
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.2)]
    [InlineData(0.35)]
    [InlineData(0.5)]
    [InlineData(0.65)]
    [InlineData(0.8)]
    [InlineData(0.95)]
    public void BocaPertoDoCantoGanhaUmaPorta(double gap)
    {
        var x = 22 - gap - 0.5;
        var sketch = Sketch(40, 30, Room(10, 8, 22, 8, 22, 17, 10, 17), Corridor(1, x, 28, x, 16));

        var door = Assert.Single(DrawingRenderer.AutomaticDoorSpots(sketch));
        Assert.True(Vec2.Distance(new Vec2(door.X, door.Y), new Vec2(x, 17)) < 0.2, $"Porta em ({door.X}, {door.Y}).");
        AssertStraight(sketch.Map);
    }

    [Fact]
    public void CorredorDeDoisRiscadoPertoDoCantoTemVao()
    {
        for (var seed = 1; seed <= 20; seed++)
        {
            var sketch = new FreeSketch(30, 26);
            sketch.Draw(Draw.Hand(seed, 0.15, (10, 8), (20, 8), (20, 14), (10, 14), (10, 8)));
            var x = 18.5 + (new Random(seed).NextDouble() - 0.5) * 0.6;
            sketch.Draw(Draw.Hand(seed + 100, 0.12, (x, 13), (x, 21)), 2);

            Assert.True(sketch.Map.Openings.Count > 0, $"Semente {seed}: {Walls(sketch.Map)}");
        }
    }

    [Fact]
    public void BocaDiagonalRiscadaEmPedacosGanhaPorta()
    {
        // Um fiapo de 0,02 no contorno da sala fazia o vão sumir.
        var sketch = Sketch(40, 34, Room(14, 20, 28, 20, 28, 30, 14, 30),
            Corridor(1, 19.8, 10.9, 17.4, 15.8), Corridor(1, 17.9, 15.3, 15.1, 20.7));

        var door = Assert.Single(DrawingRenderer.AutomaticDoorSpots(sketch));
        Assert.True(Vec2.Distance(new Vec2(door.X, door.Y), new Vec2(15.44, 20.04)) < 0.5, $"({door.X}, {door.Y})");
        Assert.Single(sketch.Map.Openings);
    }

    [Theory]
    [InlineData(4.15, 125.93)]
    [InlineData(7.29, -28.27)]
    [InlineData(7.74, -101.73)]
    [InlineData(4.40, 148.38)]
    public void VaoDeSalaRedondaFicaCentradoEDaLarguraDoCorredor(double radius, double direction)
    {
        var center = new Vec2(20, 20);
        var axis = Vec2.FromAngle(direction);
        var circle = Enumerable.Range(0, 64).Select(i => center + Vec2.FromAngle(360.0 * i / 64) * radius)
            .SelectMany(p => new[] { p.X, p.Y }).ToArray();
        Vec2 from = center + axis * (radius - 1.5), to = center + axis * (radius + 6);
        var map = Sketch(40, 40, Room(circle), Corridor(1, from.X, from.Y, to.X, to.Y)).Map;

        var opening = Assert.Single(map.Openings);

        Assert.InRange(opening.Chord.Width, 0.92, 1.08);
        Assert.True(Math.Abs((opening.Chord.Middle - center).Cross(axis)) < 0.05, $"Fora do eixo: {opening.Chord}.");
    }

    [Fact]
    public void EntroncamentoNaoPintaCorredorDeSala()
    {
        var sketch = Sketch(33, 24, Room(20, 15, 27, 15, 27, 19, 20, 19),
            new SketchShape(ShapeKind.CorridorArea, Points(24, 10, 28, 10, 28, 15, 24, 15)),
            Corridor(2, 19.5, 13.5, 23, 13.5, 25.5, 17.5, 25.5, 20));
        var map = sketch.Map;

        Assert.All(map.Openings, o => Assert.True(Turned(o.Chord.AngleDeg, 0) < 10 || Turned(o.Chord.AngleDeg, 90) < 10,
            $"Vão torto: {o.Chord}."));
        Assert.False(map.IsRoom(new(25.5, 14))); // o entroncamento continua corredor
    }

    // ---------- O mapa ----------

    [Fact]
    public void LinhaQueRaspaUmaQuinaNaoAtravessaARocha()
    {
        var map = Sketch(20, 20, Room(5, 5, 15, 5, 15, 15, 5, 15)).Map;

        Assert.False(map.Visible(new(5, 10), new(4.99996, 2)));
        Assert.False(map.Visible(new(5.00005, 10), new(4.99995, 2)));
        Assert.True(map.Visible(new(5, 10), new(5, 6)));
    }

    [Fact]
    public void ContornosDeSalaNuncaSaemDoAvesso()
    {
        var sketch = Sketch(15, 27, Room(6.27, 5.17, -0.43, 7.81, 1.24, 3.28, 2.45, 2.71, 4.82, 1.51),
            Corridor(1, 2.5, 15.1, 2.5, 2.4));
        // Aqui não há buraco em sala nenhuma: todo contorno de sala é de fora (horário na tela).
        Assert.All(sketch.Map.RoomLoops, l => Assert.True(Geo.SignedArea(l) > 0, string.Join(" ", l)));
    }

    [Fact]
    public void ApagarSemPintarAntesDaOMesmoResultado()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(Room(4, 4, 16, 4, 16, 14, 4, 14));

        Assert.False(sketch.Erase([new(24, 9)], 2)); // só rocha
        Assert.True(sketch.Erase([new(16, 9)], 2));
        Assert.False(sketch.IsFloor(15.5, 9));
    }

    // ---------- Riscos fechados ----------

    private static List<StrokePoint> Walk(params (double X, double Y)[] corners)
    {
        var stroke = new List<StrokePoint>();
        for (var i = 1; i < corners.Length; i++)
        {
            var (a, b) = (corners[i - 1], corners[i]);
            var steps = Math.Max(2, (int)(Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) * 5));
            for (var k = 0; k < steps; k++)
                stroke.Add(new(a.X + (b.X - a.X) * k / steps, a.Y + (b.Y - a.Y) * k / steps));
        }
        stroke.Add(new(corners[^1].X, corners[^1].Y));
        return stroke;
    }

    [Fact]
    public void GargaloCruzadoNaoJogaForaUmaCamara()
    {
        var sketch = new FreeSketch(30, 24);

        var kind = sketch.Draw(Walk(
            (5, 12), (5, 9), (11, 9), (11, 11.8), (13, 12.2), (13, 6), (25, 6), (25, 18), (13, 18), (13, 11.8),
            (11, 12.2), (11, 15), (5, 15), (5, 12.5)));

        Assert.Equal(StrokeKind.Room, kind);
        Assert.True(sketch.IsFloor(8, 12), "A câmara da esquerda sumiu.");
        Assert.True(sketch.IsFloor(19, 12), "A câmara da direita sumiu.");
    }

    [Theory]
    [InlineData(5, 3.5)]    // passa reto do começo
    [InlineData(5.3, 3.8)]  // passa por dentro
    [InlineData(4.2, 3.9)]  // passa por fora
    public void SobraDoFechamentoNaoViraGancho(double x, double y)
    {
        var stroke = Walk((5, 5), (17, 5), (17, 14), (5, 14), (x, y));

        var room = StrokeRecognizer.Recognize(stroke);

        Assert.Equal(StrokeKind.Room, room.Kind);
        var sketch = new FreeSketch(24, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, room.Points));
        var loop = Assert.Single(sketch.Map.Loops);
        Assert.All(Enumerable.Range(0, loop.Count), i => Assert.True(
            Math.Abs(Geo.Turn(loop[(i + loop.Count - 1) % loop.Count], loop[i], loop[(i + 1) % loop.Count])) < 135));
    }

    // ---------- A malha das paredes ----------

    [Fact]
    public void PontaRasaNaoAfinaAParede()
    {
        // Um corredor a 15 graus entrando numa sala deixa uma ponta de rocha muito aguda.
        var start = new Vec2(36, 18.5) - Vec2.FromAngle(15) * 24;
        var map = Sketch(60, 40, Room(30, 18, 45, 18, 45, 30, 30, 30), Corridor(1, start.X, start.Y, 36, 18.5)).Map;

        foreach (var loop in map.Loops)
        {
            var points = loop.Select(p => p * 64).ToList();
            var quads = WallStrip.Quads(points, 8, 8);
            for (var i = 0; i < points.Count; i++)
            {
                Vec2 a = points[i], b = points[(i + 1) % points.Count];
                if (Vec2.Distance(a, b) < 3 * 64) continue;
                var direction = (b - a).Unit;
                var middle = Vec2.Distance(a, b) / 2;
                foreach (var (from, to) in new[]
                         {
                             (quads[i].StartTop, quads[i].EndTop), (quads[i].StartBottom, quads[i].EndBottom),
                         })
                {
                    // A borda passa pelo meio do trecho com a largura inteira.
                    Assert.True((from - a).Dot(direction) < middle && (to - a).Dot(direction) > middle, $"{a}-{b}");
                    Assert.Equal(8, Math.Abs((from - a).Cross(direction)), 3);
                    Assert.Equal(8, Math.Abs((to - a).Cross(direction)), 3);
                }
            }
        }
    }

    [Fact]
    public void AMalhaNaoDeixaBuracosNasQuinas()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(new SKRect(0, 24, 64, 40), paint);
        }
        using var strip = SKImage.FromBitmap(bitmap);

        for (var seed = 1; seed <= 25; seed++)
        {
            var map = GeometryCleanupTests.Scribbles(seed).Map;
            using var image = new SKBitmap(new SKImageInfo(40 * 64, 30 * 64, SKColorType.Rgba8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(image))
            {
                canvas.Clear(SKColors.White);
                foreach (var loop in map.Loops) WallStrip.Draw(canvas, loop.Select(p => p.ToSKPoint()).ToList(), strip, 64);
            }

            // Os pontos a 3 px de cada vértice estão sempre pintados: a faixa tem 8 px para cada lado.
            foreach (var vertex in map.Loops.SelectMany(l => l))
            {
                for (var angle = 0; angle < 360; angle += 45)
                {
                    var q = vertex * 64 + Vec2.FromAngle(angle + 7) * 3;
                    var pixel = image.GetPixel((int)q.X, (int)q.Y);
                    Assert.True(pixel.Green < 200, $"Semente {seed}: buraco na parede em {vertex}.");
                }
            }
        }
    }
}
