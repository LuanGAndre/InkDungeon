using DungeonPainter.Core;

namespace DungeonPainter.Tests;

/// <summary>
/// Um desenho do outro lado do mapa não pode mexer em parede, piso ou peça nenhuma. O Skia devolve o
/// mesmo contorno ao contrário, começando em outro vértice ou em outra posição da lista, conforme o
/// resto do desenho: nada pode depender disso.
/// </summary>
public class GeometryLocalityTests
{
    private const double Far = 40; // nos desenhos sorteados, tudo o que é de antes fica à esquerda disto

    private static string Walls(FloorMap map, double right) => string.Join("\n",
        map.Walls.Where(w => w.A.X < right && w.B.X < right).Select(w => $"{w.A}-{w.B}").Order(StringComparer.Ordinal));

    private static string Pieces(FreeSketch sketch, double right)
    {
        var layout = PlacementEngine.Arrange(sketch, new PlacementOptions { Seed = 11 });
        Assert.Empty(layout.Errors);
        var lines = new List<string>();
        foreach (var piece in layout.Pieces)
        {
            var points = piece.Flat.SelectMany(f => f.Contours).SelectMany(c => c).ToList();
            if (points.Count == 0 || points.Max(p => p.X) >= right) continue;
            lines.Add(FormattableString.Invariant(
                $"{piece.Name} {points.Min(p => p.X):F2} {points.Min(p => p.Y):F2} {points.Max(p => p.X):F2} {points.Max(p => p.Y):F2}"));
        }
        return string.Join("\n", lines.Order(StringComparer.Ordinal));
    }

    private static void AssertSameOnTheLeft(FreeSketch before, FreeSketch after, double right = Far)
    {
        Assert.Equal(Walls(before.Map, right), Walls(after.Map, right));
        Assert.Equal(Pieces(before, right), Pieces(after, right));
    }

    private static SketchShape Rectangle(double left, double top, double right, double bottom, bool exact = false) =>
        new(ShapeKind.Room, [new(left, top), new(right, top), new(right, bottom), new(left, bottom)], 1, exact);

    [Fact]
    public void SalaLongeNaoViraAPortaNaQuinaDeUmPilar()
    {
        var before = new FreeSketch(60, 30);
        before.Add(Rectangle(4, 4, 18, 18));
        before.Add(new SketchShape(ShapeKind.Rock, Rectangle(9, 9, 12, 12).Points));
        Assert.True(before.Place(new SketchItem(Tile.Door, 12.85, 8.9, Stroke: 1)));
        var after = before.Clone();
        after.Add(Rectangle(40, 3, 52, 9));

        AssertSameOnTheLeft(before, after, 30);
    }

    [Fact]
    public void ADecisaoEntreDuasParedesEmpatadasNaoDependeDaOrdemDosContornos()
    {
        var sketch = new FreeSketch(30, 24);
        sketch.Add(Rectangle(4, 4, 18, 18));
        sketch.Add(new SketchShape(ShapeKind.Rock, Rectangle(9, 9, 12, 12).Points));
        var loops = sketch.Map.Loops.Select(l => l.ToList()).ToList();
        // Os mesmos contornos, em outra ordem, ao contrário e começando em outro vértice.
        var shuffled = Enumerable.Reverse(loops)
            .Select(l => Enumerable.Reverse(l.Skip(2).Concat(l.Take(2))).ToList())
            .ToList();

        var a = new FloorMap(loops, []);
        var b = new FloorMap(shuffled, []);

        Assert.Equal(a.Walls, b.Walls);
        // Na quina do pilar as duas faces ficam à mesma distância.
        foreach (var corner in new[] { new Vec2(12.6, 8.4), new Vec2(8.4, 8.4), new Vec2(12.6, 12.6) })
        {
            Assert.Equal(a.NearestWall(corner), b.NearestWall(corner));
            Assert.Equal(sketch.Map.NearestWall(corner), a.NearestWall(corner));
        }
    }

    /// <summary>Salas, corredores e borrachas tremidos na metade esquerda, com objetos no chão.</summary>
    private static FreeSketch Drawing(Random random)
    {
        string[] traps = ["Barra com espinhos", "Fosso com escada", "Armadilha de caça", "Besta", "Rede", "Guilhotina"];
        var sketch = new FreeSketch(96, 40);
        var centers = new List<Vec2>();
        var rooms = random.Next(2, 5);
        for (var i = 0; i < rooms; i++)
        {
            var center = new Vec2(random.Next(7, 30), random.Next(7, 32));
            sketch.Draw(Hand(random, center, 2.5 + random.NextDouble() * 4, 2.5 + random.NextDouble() * 4));
            if (centers.Count > 0)
            {
                var from = centers[random.Next(centers.Count)];
                var middle = (from + center) / 2 + new Vec2(random.Next(-4, 5), random.Next(-4, 5));
                sketch.Draw([from.ToStrokePoint(), middle.ToStrokePoint(), center.ToStrokePoint()], random.Next(1, 3));
            }
            centers.Add(center);
        }
        for (var i = random.Next(0, 4); i > 0; i--)
        {
            var p = new Vec2(random.Next(5, 34), random.Next(5, 35));
            sketch.Erase([p.ToStrokePoint(), (p + new Vec2(random.Next(-3, 4), random.Next(-3, 4))).ToStrokePoint()], 1);
        }
        var items = random.Next(8, 22);
        for (var i = 0; i < items * 3 && sketch.Items.Count < items; i++)
        {
            var at = centers[random.Next(centers.Count)] +
                     new Vec2(random.NextDouble() * 10 - 5, random.NextDouble() * 10 - 5);
            var roll = random.Next(10);
            var type = roll < 3 ? Tile.Door : roll < 5 ? Tile.Treasure : roll < 6 ? Tile.Exit : Tile.Trap;
            sketch.Place(new SketchItem(type, at.X, at.Y, type == Tile.Trap ? traps[random.Next(traps.Length)] : null));
        }
        return sketch;
    }

    private static List<StrokePoint> Hand(Random random, Vec2 center, double rx, double ry)
    {
        var tilt = random.NextDouble() < 0.5 ? random.NextDouble() * 40 - 20 : 0;
        Vec2[] corners = [new(-rx, -ry), new(rx, -ry), new(rx, ry), new(-rx, ry)];
        var points = new List<StrokePoint>();
        for (var k = 0; k < 4; k++)
            for (var i = 0; i < 12; i++)
            {
                var p = center + Vec2.Lerp(corners[k], corners[(k + 1) % 4], i / 12.0).Rotate(tilt);
                points.Add(new(p.X + random.NextDouble() * 0.2 - 0.1, p.Y + random.NextDouble() * 0.2 - 0.1));
            }
        points.Add(points[0]);
        return points;
    }

    // Antes da ordem canônica, os desenhos 12, 17, 65, 67, 73, 76 e 92 mudavam.
    [Theory]
    [InlineData(12)]
    [InlineData(17)]
    [InlineData(65)]
    [InlineData(67)]
    [InlineData(73)]
    [InlineData(76)]
    [InlineData(92)]
    [InlineData(113)]
    public void SalaOuBorrachaLongeNaoMudamOQueJaEstavaDesenhado(int seed)
    {
        var random = new Random(seed);
        var before = Drawing(random);

        var withRoom = before.Clone();
        withRoom.Draw(Hand(random, new Vec2(75, 20), 5, 4));
        AssertSameOnTheLeft(before, withRoom);

        var erased = withRoom.Clone();
        Assert.True(erased.Erase([new(75, 16), new(77, 17)], 1));
        AssertSameOnTheLeft(withRoom, erased);
    }

    private static double FloorDifference(FreeSketch a, FreeSketch b, bool rooms, double left, double top, double side)
    {
        var first = new RegionIndex(rooms ? a.Map.RoomLoops : a.Map.Loops);
        var second = new RegionIndex(rooms ? b.Map.RoomLoops : b.Map.Loops);
        var different = 0;
        for (var y = top + 0.025; y < top + side; y += 0.05)
            for (var x = left + 0.025; x < left + side; x += 0.05)
                if (first.Contains(x, y) != second.Contains(x, y)) different++;
        return different * 0.0025;
    }

    /// <summary>
    /// Reduzido do desenho do usuário: um corredor a 8 quadrados cortava a parede comprida do corredor,
    /// a regra de juntar as duas paredes mudava e sobrava um degrau ao lado do vão.
    /// </summary>
    [Fact]
    public void CorredorAOitoQuadradosNaoDeixaDegrauAoLadoDoVao()
    {
        var before = FreeSketch.FromJson("""
            {"Version":2,"Width":30,"Height":40,"Shapes":[
            {"Kind":"Corridor","Points":[{"X":6.323,"Y":8.369},{"X":19.492,"Y":22.769}],"Width":1},
            {"Kind":"Room","Points":[{"X":22.2,"Y":16.779},{"X":11.205,"Y":24.944},{"X":11.655,"Y":26.086},{"X":11.941,"Y":26.718},{"X":12.213,"Y":27.221},{"X":12.521,"Y":27.721},{"X":13.036,"Y":28.467},{"X":14.21,"Y":29.949},{"X":16.703,"Y":32.903},{"X":19.264,"Y":30.503},{"X":20.859,"Y":29.133},{"X":23.082,"Y":27.426},{"X":28.559,"Y":23.795},{"X":26.574,"Y":20.933},{"X":25.78,"Y":19.889},{"X":25.317,"Y":19.322},{"X":24.919,"Y":18.883},{"X":24.488,"Y":18.464},{"X":24.024,"Y":18.064},{"X":23.394,"Y":17.593}],"Width":1},
            {"Kind":"Corridor","Points":[{"X":15.349,"Y":18.667},{"X":18.508,"Y":22.236}],"Width":1}],"Items":[]}
            """);
        var after = before.Clone();
        after.Add(new SketchShape(ShapeKind.Corridor, [new(4.877, 13.5), new(11.064, 13.5)], 1));

        Assert.True(FloorDifference(before, after, rooms: false, 14, 17, 7) < 0.05);
    }

    /// <summary>
    /// Reduzido do desenho do usuário: uma borracha a 50 quadrados fazia o Skia desistir de achar os
    /// bolsões, o passo era pulado calado e sobrava um quadrado de piso de corredor dentro da sala.
    /// </summary>
    [Fact]
    public void BorrachaDoOutroLadoDoMapaNaoDeixaPisoDeCorredorNaSala()
    {
        var after = FreeSketch.FromJson("""
            {"Version":2,"Width":100,"Height":70,"Shapes":[
            {"Kind":"Erase","Points":[{"X":17.072,"Y":21.949},{"X":12.436,"Y":24.738},{"X":18.18,"Y":31.138},{"X":26.59,"Y":23.303}],"Width":2},
            {"Kind":"Room","Points":[{"X":22.2,"Y":16.78},{"X":11.205,"Y":24.944},{"X":13.036,"Y":28.467},{"X":14.21,"Y":29.949},{"X":16.703,"Y":32.903},{"X":19.264,"Y":30.503},{"X":20.859,"Y":29.133},{"X":23.394,"Y":17.593}],"Width":1},
            {"Kind":"Erase","Points":[{"X":16.908,"Y":20.472}],"Width":2},
            {"Kind":"Corridor","Points":[{"X":15.349,"Y":18.667},{"X":18.508,"Y":22.236}],"Width":1},
            {"Kind":"Corridor","Points":[{"X":16.251,"Y":21.497},{"X":19.164,"Y":20.02}],"Width":1},
            {"Kind":"Room","Points":[{"X":83.571,"Y":28.61},{"X":83.667,"Y":28.999},{"X":83.7,"Y":31.172},{"X":66.248,"Y":28.783},{"X":70.426,"Y":24.132},{"X":83.448,"Y":28.212}],"Width":1},
            {"Kind":"Erase","Points":[{"X":70.888,"Y":27.874},{"X":69.937,"Y":26.684}],"Width":1}],"Items":[]}
            """);
        var before = new FreeSketch(100, 70);
        foreach (var shape in after.Shapes.Take(after.Shapes.Count - 1)) before.Add(shape);

        Assert.True(FloorDifference(before, after, rooms: true, 14, 17, 6) < 0.05);
        Assert.Empty(after.Geometry.SkippedSteps);
    }
}
