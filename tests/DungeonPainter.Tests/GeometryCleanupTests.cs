using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

/// <summary>O conserto do chão: dentes, bolsões, união rápida e o que nunca pode mudar.</summary>
public class GeometryCleanupTests
{
    /// <summary>
    /// Reconstrução (não é arquivo de usuário) de um desenho com os defeitos mais comuns: um corredor
    /// apagado num quadrado de 2x2 e redesenhado por cima em dois riscos um pouco desalinhados.
    /// </summary>
    private const string UserLike = """
        {"Version":2,"Width":30,"Height":40,"Shapes":[
        {"Kind":"Room","Points":[{"X":28.5,"Y":23.75},{"X":26.62,"Y":20.9},{"X":25.26,"Y":19.23},{"X":24.1,"Y":18.1},
        {"X":22.22,"Y":16.79},{"X":11.2,"Y":24.94},{"X":11.93,"Y":26.73},{"X":12.49,"Y":27.69},{"X":13,"Y":28.43},
        {"X":14.21,"Y":29.95},{"X":16.72,"Y":32.88},{"X":19.26,"Y":30.48},{"X":20.9,"Y":29.08},{"X":23.1,"Y":27.41},
        {"X":28.55,"Y":23.88}],"Width":1},
        {"Kind":"Corridor","Points":[{"X":6.33,"Y":8.39},{"X":19,"Y":22.13}],"Width":1},
        {"Kind":"Erase","Points":[{"X":16.9,"Y":20.475}],"Width":2},
        {"Kind":"Corridor","Points":[{"X":15.32,"Y":18.69},{"X":16.9,"Y":20.48}],"Width":1},
        {"Kind":"Corridor","Points":[{"X":17.54,"Y":21.9},{"X":18.45,"Y":23.68}],"Width":3}],
        "Items":[]}
        """;

    private static readonly (double X, double Y)[] Bars =
    [
        (22.07, 23.37), (22.85, 24.02), (23.51, 24.78), (23.28, 25.77), (22.52, 26.37), (21.66, 26.88),
        (20.75, 27.36), (19.99, 26.73), (19.38, 25.92), (19.53, 24.96), (20.40, 24.40), (21.18, 23.79),
        (21.89, 20.72), (22.73, 21.00), (21.41, 21.10), (21.87, 21.43),
    ];

    private static IEnumerable<Vec2> Walls(FloorMap map) => map.Walls.Select(w => w.A);

    private static void AssertClean(FreeSketch sketch) => Assert.Null(sketch.Geometry.CleanupError);

    [Fact]
    public void DentesEBolsaoDoDesenhoSomem()
    {
        var sketch = FreeSketch.FromJson(UserLike);
        var map = sketch.Map;

        AssertClean(sketch);
        Assert.Equal(18, Walls(map).Count());
        Assert.All(map.Walls, w => Assert.True(w.Length >= 0.35, $"Aresta minúscula em {w.A}-{w.B}."));

        // O corredor ficou reto, com 1 de largura do começo ao fim.
        foreach (var t in new[] { 0.2, 0.4, 0.6, 0.8 })
        {
            var section = map.CrossSection(Vec2.Lerp(new(6.33, 8.39), new(19, 22.13), t));
            Assert.NotNull(section);
            Assert.InRange(section.Value.Width, 0.97, 1.03);
        }

        // O quadrado de piso de corredor que sobrava dentro da sala virou sala.
        foreach (var (x, y) in new[] { (17.6, 21.2), (17.2, 21.0), (17.8, 20.9), (17.0, 20.8) })
            Assert.True(sketch.IsRoom(x, y), $"Piso de corredor em ({x}, {y}).");

        var opening = Assert.Single(map.Openings);
        Assert.InRange(opening.Chord.Width, 0.95, 1.2);
        var door = Assert.Single(DrawingRenderer.AutomaticDoorSpots(sketch));
        Assert.True(Vec2.Distance(new Vec2(door.X, door.Y), new Vec2(16.63, 20.12)) < 0.8);
        Assert.True(Math.Abs(Math.IEEERemainder(door.Angle - 138, 180)) < 10, $"Porta a {door.Angle:F0}.");
    }

    [Fact]
    public void EntalhesDeRiscosEmPedacosSomem()
    {
        // Caso 62 do corpus: um corredor riscado em cinco pedaços desalinhados.
        var sketch = new FreeSketch(36, 31);
        foreach (var (ax, ay, bx, by) in new[]
                 {
                     (2.0, 4.5, 6.0, 4.5), (5.5, 4.7, 10.0, 4.7), (9.5, 4.4, 14.0, 4.45), (13.5, 4.75, 18.0, 4.75),
                     (17.5, 4.5, 22.0, 4.5),
                 })
            sketch.Add(new SketchShape(ShapeKind.Corridor, [new(ax, ay), new(bx, by)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(21, 2), new(30, 2), new(30, 10), new(21, 10)]));

        var map = sketch.Map;

        AssertClean(sketch);
        Assert.All(map.Walls, w => Assert.True(w.Length >= 0.35, $"Aresta minúscula em {w.A}-{w.B}."));
        // Uma parede reta de cada lado, com mais ou menos 1 de largura.
        var widths = new[] { 4.0, 8, 12, 16, 20 }.Select(x => map.CrossSection(new(x, 4.55))!.Value.Width).ToList();
        Assert.All(widths, w => Assert.InRange(w, 0.95, 1.35));
        Assert.Equal(8, map.Walls.Count(w => w.Length > 0.5)); // sala (com a boca) e as duas paredes retas
    }

    [Theory]
    [InlineData(2.7, 0.8)] // estreitado para 0,8
    [InlineData(3.1, 0.4)] // e para 0,4
    public void CorredorEstreitadoComABorrachaContinuaEstreito(double eraser, double width)
    {
        var sketch = new FreeSketch(30, 12);
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 3.5), new(28, 3.5)]));
        sketch.Erase([new(10, eraser), new(20, eraser)], 1);

        var map = sketch.Map;

        AssertClean(sketch);
        var narrow = map.CrossSection(new(15, 4 - width / 2))!.Value;
        Assert.Equal(width, narrow.Width, 2);
        Assert.Equal(1, map.CrossSection(new(5, 3.5))!.Value.Width, 2);
        Assert.Contains(map.Walls, w => w.Length > 9 && Math.Abs(w.A.Y - (4 - width)) < 0.01);
    }

    [Fact]
    public void LimpezaNaoDependeNemTiraObjetos()
    {
        var empty = FreeSketch.FromJson(UserLike);
        var sketch = FreeSketch.FromJson(UserLike);
        Assert.True(sketch.Place(new SketchItem(Tile.Door, 16.80, 20.38)));
        foreach (var (x, y) in Bars) Assert.True(sketch.Place(new SketchItem(Tile.Trap, x, y, "Barra")));
        foreach (var (x, y) in new[] { (20.65, 25.20), (21.41, 25.08), (20.92, 25.84) })
            sketch.Place(new SketchItem(Tile.Treasure, x, y));
        var count = sketch.Items.Count;

        Assert.Equal(Walls(empty.Map), Walls(sketch.Map)); // os objetos não mudam o chão
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 36), new(8, 36)]));
        sketch.Erase([new(2, 36)], 1);
        Assert.Equal(count, sketch.Items.Count);
    }

    [Fact]
    public void BorrachaSoLevaOQueEstaNaAreaApagada()
    {
        // Um objeto na rocha, como num arquivo antigo: nenhuma borracha longe dele o leva.
        var json = """
            {"Version":2,"Width":30,"Height":20,"Shapes":[
            {"Kind":"Room","Points":[{"X":4,"Y":4},{"X":16,"Y":4},{"X":16,"Y":14},{"X":4,"Y":14}]}],
            "Items":[{"Type":"Treasure","X":22,"Y":9},{"Type":"Treasure","X":8,"Y":8},{"Type":"Treasure","X":14,"Y":12}]}
            """;
        var sketch = FreeSketch.FromJson(json);

        Assert.True(sketch.Erase([new(8, 8)], 2));

        Assert.Equal(new[] { 14.0, 22.0 }, sketch.Items.Select(i => i.X).Order());
    }

    [Fact]
    public void CurvasSuavesNaoSaoAchatadas()
    {
        var sketch = new FreeSketch(30, 30);
        var circle = Enumerable.Range(0, 64)
            .Select(i => new StrokePoint(15 + 9 * Math.Cos(i * Math.PI / 32), 15 + 9 * Math.Sin(i * Math.PI / 32)))
            .ToList();
        sketch.Add(new SketchShape(ShapeKind.Room, circle));

        var map = sketch.Map;

        AssertClean(sketch);
        Assert.Equal(64, Assert.Single(map.Loops).Count);
        Assert.All(Walls(map), p => Assert.Equal(9, Vec2.Distance(p, new(15, 15)), 3));
    }

    public static IEnumerable<object[]> GridFormats =>
        new[]
        {
            new GeneratorOptions { RoomTrapChance = 0.5, TrapChance = 0.05 },
            new GeneratorOptions { Width = 80, Height = 50, MinLeafSize = 8 },
            new GeneratorOptions { MinLeafSize = 6, ExtraCorridorChance = 1 },
            new GeneratorOptions { Width = 100, Height = 12 },
            new GeneratorOptions { Width = 30, Height = 40 },
        }.Select(o => new object[] { o });

    [Theory]
    [MemberData(nameof(GridFormats))]
    public void MapaEmGradeNaoMudaCelulaAlguma(GeneratorOptions options)
    {
        for (var seed = 1; seed <= 12; seed++)
        {
            var dungeon = DungeonGenerator.Generate(seed, options);
            var sketch = FreeSketch.FromDungeon(dungeon);

            AssertClean(sketch);
            var map = sketch.Map;
            for (var y = 0; y < dungeon.Height; y++)
            {
                for (var x = 0; x < dungeon.Width; x++)
                {
                    var center = new Vec2(x + 0.5, y + 0.5);
                    Assert.True(map.IsFloor(center) == dungeon.IsWalkable(x, y), $"Chão ({x},{y}), semente {seed}.");
                    Assert.True(map.IsRoom(center) == dungeon.IsRoomGround(x, y), $"Sala ({x},{y}), semente {seed}.");
                }
            }
            // Nenhuma parede saiu das linhas da grade, e o piso não ganhou pedaços tortos.
            Assert.All(Walls(map), p => Assert.Equal((Math.Round(p.X), Math.Round(p.Y)), (p.X, p.Y)));
            Assert.All(map.RoomLoops.SelectMany(l => l), p => Assert.Equal(Math.Round(p.X), p.X, 3));
            Assert.All(map.Openings, o => Assert.Equal(1, o.Chord.Width, 3));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void QuadradosContornadosDiretoDaoOMesmoChaoQueAUniao(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed, new GeneratorOptions { MinLeafSize = 7, ExtraCorridorChance = 0.5 });
        var traced = FreeSketch.FromDungeon(dungeon);
        // Um quinto ponto no meio de um lado não muda a forma, mas tira o atalho da grade.
        var merged = new FreeSketch(dungeon.Width, dungeon.Height);
        foreach (var shape in traced.Shapes)
        {
            var p = shape.Points;
            merged.Add(shape with { Points = [p[0], new((p[0].X + p[1].X) / 2, (p[0].Y + p[1].Y) / 2), p[1], p[2], p[3]] });
        }

        static IEnumerable<Vec2> Sorted(IEnumerable<IReadOnlyList<Vec2>> loops) =>
            loops.SelectMany(l => l).OrderBy(p => p.X).ThenBy(p => p.Y);

        Assert.Equal(Sorted(merged.Map.Loops), Sorted(traced.Map.Loops));
        Assert.Equal(Sorted(merged.Map.RoomLoops), Sorted(traced.Map.RoomLoops));
    }

    [Fact]
    public void ApagarEDesenharPorCimaDeUmMapaEmGradeFunciona()
    {
        var dungeon = DungeonGenerator.Generate(5, new GeneratorOptions { Width = 80, Height = 60 });
        var sketch = FreeSketch.FromDungeon(dungeon);

        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(10, 10.5), new(40, 31.2)]));
        sketch.Erase([new(20, 20), new(34, 28)], 3);

        AssertClean(sketch);
        Assert.NotEmpty(sketch.Map.Walls);
        Assert.False(sketch.IsFloor(27, 24));
    }

    /// <summary>Salas, corredores e borracha riscados à toa, sempre iguais por semente.</summary>
    internal static FreeSketch Scribbles(int seed)
    {
        var rng = new Random(seed);
        var sketch = new FreeSketch(40, 30);
        var count = rng.Next(3, 14);
        for (var i = 0; i < count; i++)
        {
            double cx = rng.Next(3, 37) + rng.NextDouble(), cy = rng.Next(3, 27) + rng.NextDouble();
            var kind = rng.NextDouble();
            if (kind < 0.35)
            {
                var r = 2 + rng.NextDouble() * 6;
                var sides = rng.NextDouble() < 0.5 ? rng.Next(3, 9) : 28;
                var phase = rng.NextDouble() * 6.3;
                var corners = Enumerable.Range(0, sides + 2)
                    .Select(k => (cx + r * Math.Cos(phase + k * 2 * Math.PI / sides),
                        cy + r * 0.8 * Math.Sin(phase + k * 2 * Math.PI / sides)))
                    .ToArray();
                sketch.Draw(Draw.Hand(rng.Next(), rng.NextDouble() * 0.35, corners));
            }
            else if (kind < 0.8)
            {
                var corners = new List<(double, double)> { (cx, cy) };
                double x = cx, y = cy;
                for (var k = rng.Next(1, 4); k > 0; k--)
                {
                    var angle = rng.NextDouble() < 0.6 ? rng.Next(0, 4) * Math.PI / 2 : rng.NextDouble() * 2 * Math.PI;
                    var length = 2 + rng.NextDouble() * 12;
                    x = Math.Clamp(x + length * Math.Cos(angle), 1, 39);
                    y = Math.Clamp(y + length * Math.Sin(angle), 1, 29);
                    corners.Add((x, y));
                }
                sketch.Draw(Draw.Hand(rng.Next(), rng.NextDouble() * 0.3, corners.ToArray()),
                    rng.NextDouble() < 0.75 ? 1 : rng.Next(2, 4));
            }
            else
            {
                var stroke = new List<StrokePoint> { new(cx, cy) };
                var heading = rng.NextDouble() * 6.3;
                for (var k = rng.Next(0, 60); k > 0; k--)
                {
                    heading += (rng.NextDouble() - 0.5) * 0.8;
                    stroke.Add(new(stroke[^1].X + 0.15 * Math.Cos(heading), stroke[^1].Y + 0.15 * Math.Sin(heading)));
                }
                sketch.Erase(stroke, rng.Next(1, 4));
            }
        }
        return sketch;
    }

    /// <summary>A união das formas sem conserto nenhum, uma de cada vez.</summary>
    private static List<List<Vec2>> RawLoops(FreeSketch sketch)
    {
        var rooms = new SKPath();
        var corridors = new SKPath();
        foreach (var shape in sketch.Shapes)
        {
            using var outline = GeometryBuilder.Outline(shape);
            if (shape.Kind == ShapeKind.Erase)
            {
                rooms = rooms.Op(outline, SKPathOp.Difference)!;
                corridors = corridors.Op(outline, SKPathOp.Difference)!;
            }
            else if (shape.Kind == ShapeKind.Room) rooms = rooms.Op(outline, SKPathOp.Union)!;
            else corridors = corridors.Op(outline, SKPathOp.Union)!;
        }
        using var border = Contours.ToPath([new List<Vec2>
            { new(1, 1), new(sketch.Width - 1, 1), new(sketch.Width - 1, sketch.Height - 1), new(1, sketch.Height - 1) }]);
        using var floor = rooms.Op(corridors, SKPathOp.Union)!.Op(border, SKPathOp.Intersect)!;
        return Contours.Exact(floor).Select(l => Contours.Tidy(l)).Where(l => Math.Abs(Geo.SignedArea(l)) >= 0.15)
            .ToList();
    }

    [Fact]
    public void RabiscosQuaisquerNaoQuebramNemDeformam()
    {
        for (var seed = 1; seed <= 150; seed++)
        {
            var sketch = Scribbles(seed);
            var map = sketch.Map;

            Assert.True(sketch.Geometry.CleanupError is null, $"Semente {seed}: {sketch.Geometry.CleanupError}");
            // O mesmo chão ao abrir do arquivo.
            var again = FreeSketch.FromJson(sketch.ToJson()).Map;
            Assert.Equal(map.Loops.SelectMany(l => l), again.Loops.SelectMany(l => l));
            Assert.Equal(map.RoomLoops.SelectMany(l => l), again.RoomLoops.SelectMany(l => l));
            Assert.Equal(map.Openings.Select(o => o.Chord), again.Openings.Select(o => o.Chord));

            Assert.All(map.Walls, w => Assert.True(w.Length > 0.015, $"Semente {seed}: aresta {w.Length}."));
            Assert.All(map.Openings, o =>
            {
                Assert.True(map.DistanceToWall(o.Chord.A, 1) < 0.05 && map.DistanceToWall(o.Chord.B, 1) < 0.05,
                    $"Semente {seed}: vão solto {o.Chord}.");
                Assert.True(map.IsFloor(o.Chord.Middle));
            });
            // (os dois contornos são arrumados à parte, cada um com até 0,05 de folga)
            Assert.All(map.RoomLoops.SelectMany(l => l), p =>
                Assert.True(map.IsFloor(p) || map.DistanceToWall(p, 1) < 0.06, $"Semente {seed}: sala fora do chão {p}."));

            // A parede consertada fica perto da original, dos dois lados.
            var raw = RawLoops(sketch);
            static double Distance(Vec2 p, IEnumerable<IReadOnlyList<Vec2>> loops) => loops.Min(l =>
                Enumerable.Range(0, l.Count).Min(i => Geo.DistanceToSegment(p, l[i], l[(i + 1) % l.Count])));
            foreach (var p in raw.SelectMany(l => l))
                Assert.True(Distance(p, map.Loops) < 0.7, $"Semente {seed}: parede sumiu de {p}.");
            foreach (var wall in map.Walls)
                Assert.True(Distance(wall.Middle, raw) < 0.7, $"Semente {seed}: parede nova em {wall.Middle}.");

            // As perguntas ao mapa nunca falham.
            var rng = new Random(seed);
            for (var k = 0; k < 10; k++)
            {
                var p = new Vec2(rng.NextDouble() * 40, rng.NextDouble() * 30);
                _ = map.CrossSection(p);
                _ = map.Alignment(p);
                _ = map.NearestWall(p, 3);
                _ = map.Visible(p, p + new Vec2(rng.NextDouble() * 6 - 3, rng.NextDouble() * 6 - 3));
                _ = map.MoveOntoFloor(p, 0.2, 0.5);
                if (k < 2) _ = map.SnapPassage(p);
            }
            _ = DrawingRenderer.AutomaticDoorSpots(sketch);
        }
    }

    [Fact]
    public void FormasDegeneradasNaoLancamErro()
    {
        var sketch = new FreeSketch(20, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(5, 5)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(5, 5), new(9, 9)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(18, 18), new(18, 2), new(2, 18)])); // gravata
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(10, 10), new(10, 10), new(10, 10)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(3, 3), new(15, 3), new(3, 3)]));
        sketch.Add(new SketchShape(ShapeKind.Erase, [new(10, 10), new(10.001, 10)], 0.5));
        sketch.Add(new SketchShape(ShapeKind.CorridorArea, [new(1, 1), new(1, 1), new(1, 1), new(1, 1)]));

        AssertClean(sketch);
        Assert.NotEmpty(sketch.Map.Walls);
        Assert.True(new FreeSketch(12, 12).Map.Openings.Count == 0);
    }
}
