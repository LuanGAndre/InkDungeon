using DungeonPainter.Core;

namespace DungeonPainter.Tests;

/// <summary>Perguntas ao <see cref="FloorMap"/>: paredes, vãos, passagens e o que cabe onde.</summary>
public class FloorMapTests
{
    private static SketchShape Room(params (double X, double Y)[] points) =>
        new(ShapeKind.Room, points.Select(p => new StrokePoint(p.X, p.Y)).ToList());

    private static SketchShape Corridor(double width, params (double X, double Y)[] points) =>
        new(ShapeKind.Corridor, points.Select(p => new StrokePoint(p.X, p.Y)).ToList(), width);

    private static SketchShape Circle(double cx, double cy, double r, int sides = 64) =>
        Room(Enumerable.Range(0, sides)
            .Select(i => (cx + r * Math.Cos(i * 2 * Math.PI / sides), cy + r * Math.Sin(i * 2 * Math.PI / sides)))
            .ToArray());

    private static FreeSketch Sketch(int width, int height, params SketchShape[] shapes)
    {
        var sketch = new FreeSketch(width, height);
        foreach (var shape in shapes) sketch.Add(shape);
        return sketch;
    }

    /// <summary>A diferença entre duas direções de barra, em graus (0 a 90).</summary>
    private static double Turned(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 180));

    private static void AssertOnWalls(FloorMap map, Chord chord)
    {
        Assert.True(map.DistanceToWall(chord.A, 1) < 0.05, $"Ponta {chord.A} fora da parede.");
        Assert.True(map.DistanceToWall(chord.B, 1) < 0.05, $"Ponta {chord.B} fora da parede.");
    }

    // ---------- Vetores ----------

    [Fact]
    public void AngulosGiramNoSentidoHorarioDaTela()
    {
        Assert.Equal(0, Vec2.FromAngle(90).X, 9);
        Assert.Equal(1, Vec2.FromAngle(90).Y, 9); // para baixo
        Assert.Equal(new Vec2(0, 1), new Vec2(1, 0).Perp);
        Assert.Equal(45, new Vec2(2, 2).AngleDeg, 9);
        Assert.True(new Vec2(1, 0).Cross(new Vec2(0, 1)) > 0);
        Assert.Equal(0, Vec2.Distance(new Vec2(1, 0).Rotate(90), new Vec2(0, 1)), 9);
        StrokePoint point = new Vec2(3, 4).ToStrokePoint();
        Vec2 back = point;
        Assert.Equal(5, back.Length, 9);
    }

    // ---------- Paredes ----------

    [Fact]
    public void ContornosTemOsVerticesExatosEOChaoADireita()
    {
        var sketch = Sketch(30, 20, Room((4, 4), (16, 4), (16, 14), (4, 14)));
        sketch.Erase([new(10, 9)], 2);

        var map = sketch.Map;

        Assert.Equal(2, map.Loops.Count);
        var outer = map.Loops.Single(l => l.Any(p => p.X == 4));
        Assert.Equal(
            new[] { new Vec2(4, 4), new Vec2(4, 14), new Vec2(16, 4), new Vec2(16, 14) },
            outer.OrderBy(p => p.X).ThenBy(p => p.Y));
        Assert.All(map.Walls, wall =>
        {
            Assert.True(map.IsFloor(wall.Middle + wall.Inward * 0.05), $"Normal para fora em {wall.Middle}.");
            Assert.False(map.IsFloor(wall.Middle - wall.Inward * 0.05));
            Assert.Equal(0, Vec2.Distance(wall.Inward, wall.Direction.Perp), 9);
        });
    }

    [Fact]
    public void RaioParedeProximaEVisao()
    {
        var map = Sketch(30, 20,
            Room((2, 2), (12, 2), (12, 12), (2, 12)),
            Room((13, 2), (22, 2), (22, 12), (13, 12))).Map;

        var hit = map.Raycast(new(7, 7), new(1, 0), 20)!.Value;
        Assert.Equal(5, hit.Distance, 6);
        Assert.Equal(-1, hit.Inward.X, 6);

        var near = map.NearestWall(new(7, 3), 2)!.Value;
        Assert.Equal(1, near.Distance, 6);
        Assert.Equal(1, near.Inward.Y, 6);
        Assert.Null(map.NearestWall(new(7, 7), 2));
        Assert.Equal(2, map.DistanceToWall(new(7, 7), 2));

        Assert.True(map.Visible(new(3, 3), new(11, 11)));
        Assert.False(map.Visible(new(11, 7), new(14, 7))); // há rocha no meio
        Assert.True(map.Visible(new(2, 7), new(7, 7)));    // encostado na parede ainda vê
        Assert.NotEqual(map.RegionAt(new(7, 7)), map.RegionAt(new(17, 7)));
        Assert.Equal(-1, map.RegionAt(new(12.5, 7)));
    }

    [Fact]
    public void EixoDaSalaSegueAsParedes()
    {
        var center = new Vec2(15, 15);
        var corners = new (double, double)[] { (-7, -5), (7, -5), (7, 5), (-7, 5) }
            .Select(c => center + new Vec2(c.Item1, c.Item2).Rotate(30))
            .Select(p => (p.X, p.Y))
            .ToArray();
        var tilted = Sketch(30, 30, Room(corners)).Map;
        var straight = Sketch(30, 30, Room((4, 4), (20, 4), (20, 20), (4, 20))).Map;

        Assert.Equal(30, tilted.Alignment(center, 6), 1);
        Assert.Equal(30, tilted.Alignment(center + new Vec2(5.5, 0).Rotate(30)), 1); // junto da parede do fundo
        Assert.Equal(0, straight.Alignment(new(5, 5)), 6);
        Assert.Equal(0, straight.Alignment(new(12, 12))); // longe de toda parede
    }

    [Fact]
    public void SabeOQueCabeNoChao()
    {
        var sketch = Sketch(30, 20, Room((4, 4), (16, 4), (16, 14), (4, 14)));
        sketch.Erase([new(10, 9)], 1); // uma pilastra de 1 x 1
        var map = sketch.Map;

        Assert.True(map.RectOnFloor(new(7, 7), 2, 1, 30));
        Assert.True(map.RectOnFloor(new(5, 7), 2, 1, 0)); // encostado na parede
        Assert.False(map.RectOnFloor(new(5, 7), 2, 1, 0, margin: 0.05));
        Assert.False(map.RectOnFloor(new(4.5, 4.5), 1, 1, 45)); // as pontas saem
        Assert.False(map.RectOnFloor(new(10, 9), 4, 4, 0));     // a pilastra fica no meio
        Assert.True(map.DiscOnFloor(new(6, 6), 2));
        Assert.False(map.DiscOnFloor(new(6, 6), 2.1));

        var pushed = map.MoveOntoFloor(new(3.7, 9), 0.2, 0.6)!.Value;
        Assert.Equal(4.2, pushed.X, 2);
        Assert.Equal(9, pushed.Y, 2);
        Assert.Null(map.MoveOntoFloor(new(2, 9), 0.2, 0.6));
        Assert.Equal(-0.3, map.Clearance(new(3.7, 9)), 6);
    }

    // ---------- Passagens ----------

    private static FreeSketch Corridors() => Sketch(40, 30,
        Corridor(1, (3, 4.5), (20, 4.5)),
        Corridor(3, (3, 10.5), (20, 10.5)),
        Corridor(1, (24, 3), (36, 15)),
        Room((3, 16), (20, 16), (20, 28), (3, 28)));

    [Theory]
    [InlineData(10, 4.6, 1, 90)]
    [InlineData(10, 11.4, 3, 90)]
    [InlineData(30.2, 9, 1, 135)]
    [InlineData(19.8, 4.5, 1, 90)] // no fundo do corredor
    public void LarguraDaPassagem(double x, double y, double width, double angle)
    {
        var map = Corridors().Map;

        var section = map.CrossSection(new(x, y));

        Assert.NotNull(section);
        Assert.Equal(width, section.Value.Width, 2);
        Assert.True(Turned(section.Value.AngleDeg, angle) < 3, $"Torta: {section.Value.AngleDeg}.");
        AssertOnWalls(map, section.Value);
    }

    [Theory]
    [InlineData(3.4, 16.4)]  // canto de sala
    [InlineData(19.6, 27.6)] // outro canto
    [InlineData(11, 22)]     // meio de uma sala grande
    [InlineData(11, 27.6)]   // junto de uma parede lisa
    public void CantoDeSalaESalaAbertaNaoSaoPassagem(double x, double y) =>
        Assert.Null(Corridors().Map.CrossSection(new(x, y)));

    [Fact]
    public void CliqueSeEncaixaNaPassagemMaisProxima()
    {
        var map = Corridors().Map;

        var snapped = map.SnapPassage(new(10.3, 4.9));

        Assert.NotNull(snapped);
        Assert.Equal(1, snapped.Value.Width, 2);
        Assert.Equal(4.5, snapped.Value.Middle.Y, 2);
        Assert.Null(map.SnapPassage(new(11, 22)));
    }

    [Fact]
    public void VaoCurtoNumaParedeGrossaEhPassagem()
    {
        // Duas salas a 0,3 uma da outra, ligadas por um corredor curtíssimo.
        var map = Sketch(30, 20,
            Room((2, 5), (9, 5), (9, 10), (2, 10)),
            Room((9.3, 5), (16, 5), (16, 10), (9.3, 10)),
            Corridor(1, (8.5, 7.5), (9.8, 7.5))).Map;

        var section = map.CrossSection(new(9.15, 7.5));

        Assert.NotNull(section);
        Assert.Equal(1, section.Value.Width, 2);
    }

    // ---------- Vãos ----------

    private static FreeSketch Mouths() => Sketch(40, 30,
        Room((10, 8), (26, 8), (26, 20), (10, 20)),
        Corridor(1, (2, 11.5), (10.5, 11.5)),
        Corridor(2, (2, 17), (10.5, 17)),
        Corridor(3, (33, 11), (25.5, 11)),
        Corridor(1, (35, 28), (23, 19.5)),
        Corridor(5, (18, 2), (18, 8.5)),
        Corridor(1, (2, 22.5), (20, 22.5), (20, 19.5)));

    [Theory]
    [InlineData(10, 11.5, 1, 90)]
    [InlineData(10, 17, 2, 90)]
    [InlineData(26, 11, 3, 90)]
    [InlineData(18, 8, 5, 0)]
    [InlineData(20, 20, 1, 0)]
    public void VaosDeUmaATresECincoQuadrados(double x, double y, double width, double angle)
    {
        var sketch = Mouths();
        var map = sketch.Map;

        var opening = Assert.Single(map.Openings, o => Vec2.Distance(o.Chord.Middle, new(x, y)) < 0.3);

        Assert.Equal(width, opening.Chord.Width, 1);
        Assert.Equal(width, opening.CorridorWidth, 1);
        Assert.True(Turned(opening.Chord.AngleDeg, angle) < 2, $"Torta: {opening.Chord.AngleDeg}.");
        AssertDoorway(map, opening);
    }

    [Fact]
    public void VaoDiagonalFicaAtravessadoNoCorredorLogoForaDaSala()
    {
        var map = Mouths().Map;

        var opening = Assert.Single(map.Openings, o => Vec2.Distance(o.Chord.Middle, new(24, 20.4)) < 1.2);

        // O corredor desce a 35 graus: a porta fica atravessada nele, não deitada na parede da sala.
        var corridor = new Vec2(12, 8.5).AngleDeg;
        Assert.True(Turned(opening.Chord.AngleDeg, corridor + 90) < 3, $"Torta: {opening.Chord.AngleDeg}.");
        Assert.Equal(1, opening.Chord.Width, 1);
        AssertDoorway(map, opening);
        Assert.Equal(6, map.Openings.Count);
    }

    /// <summary>Pontas na parede, corredor do lado indicado e o piso mudando embaixo da porta.</summary>
    private static void AssertDoorway(FloorMap map, Opening opening)
    {
        AssertOnWalls(map, opening.Chord);
        Assert.True(opening.HandDrawn);
        Assert.Equal(0, Vec2.Distance(opening.TowardCorridor, opening.Chord.Normal), 6);
        var into = opening.Chord.Middle + opening.TowardCorridor * 0.3;
        var back = opening.Chord.Middle - opening.TowardCorridor * 0.2;
        Assert.True(map.IsFloor(into) && !map.IsRoom(into), $"Sem corredor depois do vão em {into}.");
        Assert.True(map.IsRoom(back), $"O piso não muda embaixo da porta em {back}.");
        Assert.Equal(0, opening.DistanceTo(opening.Chord.Middle), 6);
    }

    [Fact]
    public void PortasAutomaticasSoEmCorredoresEstreitos()
    {
        var doors = DrawingRenderer.AutomaticDoorSpots(Mouths());

        Assert.Equal(3, doors.Count); // os de 1 quadrado: pela esquerda, diagonal e por baixo
    }

    [Fact]
    public void SalasProximasLevamUmaPortaSoNoCorredorCurto()
    {
        var sketch = Sketch(30, 20,
            Room((2, 5), (9, 5), (9, 10), (2, 10)),
            Room((10, 5), (17, 5), (17, 10), (10, 10)),
            Corridor(1, (8.5, 7.5), (10.5, 7.5)));

        Assert.Single(DrawingRenderer.AutomaticDoorSpots(sketch));
    }

    [Fact]
    public void CorredoresLadoALadoGanhamUmaPortaCadaUm()
    {
        var sketch = Sketch(30, 20,
            Room((14, 4), (26, 4), (26, 16), (14, 16)),
            Corridor(1, (2, 9.5), (14.5, 9.5)),
            Corridor(1, (2, 10.7), (14.5, 10.7))); // 0,2 de rocha entre eles

        Assert.Equal(2, DrawingRenderer.AutomaticDoorSpots(sketch).Count);
    }

    [Fact]
    public void BocaEncostadaNumCantoGanhaPorta()
    {
        var sketch = Sketch(30, 20,
            Room((10, 6), (22, 6), (22, 14), (10, 14)),
            Corridor(1, (2, 13.5), (10.5, 13.5)));

        var door = Assert.Single(DrawingRenderer.AutomaticDoorSpots(sketch));
        Assert.Equal((10.0, 13.5), (Math.Round(door.X, 2), Math.Round(door.Y, 2)));
    }

    [Theory]
    [InlineData(9.8, 10.2)]   // por cima da parede, metade para dentro
    [InlineData(9.6, 9.6)]    // quase todo para fora
    [InlineData(10.4, 10.4)]  // quase todo para dentro
    [InlineData(18.4, 18.4)]  // rente à parede de baixo
    public void CorredorDeRaspaoNaoTemVao(double fromY, double toY)
    {
        var sketch = Sketch(40, 30,
            Room((10, 10), (20, 10), (20, 18), (10, 18)),
            Corridor(1, (5, fromY), (25, toY)));

        Assert.Empty(DrawingRenderer.AutomaticDoorSpots(sketch));
    }

    [Fact]
    public void RaspaoEmSalaRedondaECorteDeCantoNaoTemPorta()
    {
        // Caso 43 do corpus: corredores que só passam pelas salas.
        var sketch = Sketch(34, 26,
            Room((6, 7), (18, 7), (18, 15), (6, 15)),
            Corridor(1, (2, 7.2), (22, 7.2)),
            Corridor(1, (2, 15.4), (22, 15.4)),
            Circle(27, 16.5, 4),
            Corridor(1, (19.5, 20.9), (33, 20.9)),
            Room((23, 3), (31, 3), (31, 9), (23, 9)),
            Corridor(1, (19.5, 8.5), (26.5, 1.5)),
            Room((6, 18), (16, 18), (16, 24), (6, 24)),
            Corridor(1, (3, 17.4), (19, 17.4)));

        Assert.Empty(DrawingRenderer.AutomaticDoorSpots(sketch));
    }

    /// <summary>Uma porta em cada boca, onde há parede dos dois lados, atravessada no corredor.</summary>
    private static void AssertDoors(FreeSketch sketch, params (double X, double Y, double Angle)[] expected)
    {
        var doors = DrawingRenderer.AutomaticDoorSpots(sketch);

        foreach (var (x, y, angle) in expected)
        {
            var door = doors.SingleOrDefault(d => Vec2.Distance(new Vec2(d.X, d.Y), new Vec2(x, y)) < 0.8);
            Assert.True(door is not null, $"Sem porta perto de ({x}, {y}).");
            Assert.True(Turned(door!.Angle, angle) <= 10, $"Porta em ({x}, {y}) a {door.Angle:F0} graus.");
        }
        Assert.Equal(expected.Length, doors.Count);
    }

    [Fact]
    public void PortasNumaSalaRedonda()
    {
        // Caso 38 do corpus.
        var sketch = Sketch(32, 32,
            Circle(16, 16, 7),
            Corridor(1, (30, 16), (22, 16)),
            Corridor(1, (25.9, 25.9), (19.9, 19.9)),
            Corridor(1, (16, 30), (16, 21.5)),
            Corridor(1, (3.8, 11.55), (11.3, 14.3)),
            Corridor(1, (2, 11), (13, 11)),
            Corridor(1, (20.5, 2), (20.5, 11.8)));

        AssertDoors(sketch,
            (22.98, 16, 90), (20.94, 20.94, 135), (16, 22.98, 0), (9.44, 13.62, 110), (10.54, 11, 90),
            (20.5, 10.17, 0));
    }

    [Fact]
    public void PortasNumaSalaSerrilhada()
    {
        // Caso 40 do corpus: bocas em dentes, vales e paredes retas.
        var sketch = Sketch(32, 26,
            Room((6, 7), (8, 5), (10, 7), (12, 5), (14, 7), (16, 5), (18, 7), (20, 5), (22, 7), (24, 5), (26, 7),
                (26, 18), (24, 20), (22, 18), (20, 20), (18, 18), (16, 20), (14, 18), (12, 20), (10, 18), (8, 20),
                (6, 18)),
            Corridor(1, (12, 1.5), (12, 7.5)),
            Corridor(1, (18, 1.5), (18, 9)),
            Corridor(1, (16, 24.5), (16, 18)),
            Corridor(1, (10, 24.5), (10, 16.5)),
            Corridor(1, (1.5, 12.5), (7.5, 12.5)),
            Corridor(1, (30.5, 9.5), (25, 9.5)));

        AssertDoors(sketch,
            (12, 5.57, 0), (18, 6.37, 0), (16, 19.43, 0), (10, 18.62, 0), (5.99, 12.5, 90), (26.01, 9.5, 90));
    }

    [Fact]
    public void MapaEmGradeTemVaosMasSemPortasAutomaticas()
    {
        var sketch = FreeSketch.FromDungeon(DungeonGenerator.Generate(3));

        Assert.NotEmpty(sketch.Map.Openings);
        Assert.All(sketch.Map.Openings, o => Assert.False(o.HandDrawn));
        Assert.Empty(DrawingRenderer.AutomaticDoorSpots(sketch));
    }

    [Fact]
    public void PortaPostaAMaoPertoDoVaoTomaOLugarDaAutomatica()
    {
        var sketch = Sketch(30, 20,
            Room((14, 4), (26, 4), (26, 16), (14, 16)),
            Corridor(1, (2, 9.5), (14.5, 9.5)));
        var spot = Assert.Single(DrawingRenderer.AutomaticDoorSpots(sketch));
        sketch.Place(new SketchItem(Tile.Door, spot.X - 1.5, spot.Y, Angle: 90));

        var result = DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = 32 });
        using var image = SkiaSharp.SKBitmap.Decode(result.Png);

        var wood = new SkiaSharp.SKColor(120, 74, 38);
        Assert.Equal(wood, image.GetPixel((int)((spot.X - 1.5) * 32), (int)(spot.Y * 32)));
        Assert.NotEqual(wood, image.GetPixel((int)(spot.X * 32) + 1, (int)(spot.Y * 32)));
    }
}
