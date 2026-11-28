using DungeonPainter.Core;

namespace DungeonPainter.Tests;

/// <summary>Traços como os de uma mão: com muitos pontos e um tremor sorteado, sempre igual por semente.</summary>
internal static class Draw
{
    public static List<StrokePoint> Hand(int seed, double shake, params (double X, double Y)[] corners)
    {
        var rng = new Random(seed);
        var points = new List<StrokePoint>();
        for (var i = 1; i < corners.Length; i++)
        {
            var (ax, ay) = corners[i - 1];
            var (bx, by) = corners[i];
            var steps = Math.Max(2, (int)(Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) * 3));
            for (var s = 0; s < steps; s++)
            {
                var t = (double)s / steps;
                points.Add(new StrokePoint(
                    ax + (bx - ax) * t + (rng.NextDouble() - 0.5) * 2 * shake,
                    ay + (by - ay) * t + (rng.NextDouble() - 0.5) * 2 * shake));
            }
        }
        points.Add(new StrokePoint(corners[^1].X, corners[^1].Y));
        return points;
    }

    public static (double, double)[] Circle(double cx, double cy, double r) =>
        Enumerable.Range(0, 41).Select(i => (cx + r * Math.Cos(i * Math.PI / 20), cy + r * Math.Sin(i * Math.PI / 20)))
            .ToArray();
}

public class StrokeRecognitionTests
{
    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 40).Select(s => new object[] { s });

    private static FreeSketch Empty() => new(40, 30);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ContornoQuadradoTremidoViraRetanguloNaGradeDoMapa(int seed)
    {
        var sketch = Empty();

        // A mão não fecha o contorno por completo.
        var kind = sketch.Draw(Draw.Hand(seed, 0.35, (5.1, 5.1), (17.9, 5.1), (17.9, 14.9), (5.1, 14.9), (5.1, 6.4)));

        Assert.Equal(StrokeKind.Room, kind);
        var shape = Assert.Single(sketch.Shapes);
        Assert.Equal(4, shape.Points.Count);
        Assert.All(shape.Points, p => Assert.Equal((Math.Round(p.X), Math.Round(p.Y)), (p.X, p.Y)));
        Assert.True(sketch.IsRoom(11, 10));
        Assert.True(sketch.IsRoom(6.2, 6.2)); // o canto está cheio
        Assert.False(sketch.IsFloor(3.5, 10));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ContornoRedondoContinuaRedondo(int seed)
    {
        var sketch = Empty();

        var kind = sketch.Draw(Draw.Hand(seed, 0.15, Draw.Circle(20, 15, 8)));

        Assert.Equal(StrokeKind.Room, kind);
        Assert.True(Assert.Single(sketch.Shapes).Points.Count > 8, "O círculo virou um polígono pobre.");
        // Em oito direções: chão logo dentro do raio e rocha logo fora.
        for (var i = 0; i < 8; i++)
        {
            double cos = Math.Cos(i * Math.PI / 4), sin = Math.Sin(i * Math.PI / 4);
            Assert.True(sketch.IsRoom(20 + 7.2 * cos, 15 + 7.2 * sin), $"Faltou chão na direção {i}.");
            Assert.False(sketch.IsFloor(20 + 8.8 * cos, 15 + 8.8 * sin), $"Sobrou chão na direção {i}.");
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void SalaDeFormatoQualquerMantemOsRecortes(int seed)
    {
        var sketch = Empty();

        // Uma sala em "L" com um lado inclinado.
        var kind = sketch.Draw(Draw.Hand(
            seed, 0.2, (4, 4), (14, 4), (14, 14), (30, 14), (24, 25), (4, 25), (4, 4.6)));

        Assert.Equal(StrokeKind.Room, kind);
        Assert.True(sketch.IsRoom(8, 8));
        Assert.True(sketch.IsRoom(20, 20));
        Assert.False(sketch.IsFloor(22, 8), "O recorte do L foi preenchido.");
        Assert.False(sketch.IsFloor(29.5, 23), "O lado inclinado virou quadrado.");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void AreaRabiscadaViraSala(int seed)
    {
        var sketch = Empty();
        // Vai e volta, descendo 1,5 célula por vez, como quem pinta uma área.
        var zigzag = Enumerable.Range(0, 7).Select(i => (i % 2 == 0 ? 6.5 : 18.5, 6.5 + i * 1.5)).ToArray();

        var kind = sketch.Draw(Draw.Hand(seed, 0.3, zigzag));

        Assert.Equal(StrokeKind.Room, kind);
        for (var y = 8; y <= 13; y++)
            for (var x = 9; x <= 15; x++)
                Assert.True(sketch.IsRoom(x + 0.5, y + 0.5), $"Buraco em ({x},{y}), semente {seed}.");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RiscoHorizontalTremidoViraCorredorReto(int seed)
    {
        var sketch = Empty();

        var kind = sketch.Draw(Draw.Hand(seed, 0.4, (4.5, 10.5), (30.5, 11.1)));

        Assert.Equal(StrokeKind.Corridor, kind);
        var line = Assert.Single(sketch.Shapes).Points;
        Assert.Equal(2, line.Count);
        Assert.Equal(line[0].Y, line[1].Y);
        Assert.Equal(0.5, line[0].Y % 1, 3); // no meio de uma fileira de quadrados
        Assert.True(sketch.IsFloor(17, line[0].Y));
        Assert.False(sketch.IsRoom(17, line[0].Y));
        Assert.False(sketch.IsFloor(17, line[0].Y + 1));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RiscosEmLEmUEmCobraEDiagonalSaoCorredores(int seed)
    {
        foreach (var corners in new (double, double)[][]
                 {
                     [(4.5, 4.5), (25.5, 4.5), (25.5, 20.5)],                                        // L
                     [(4.5, 4.5), (4.5, 20.5), (14.5, 20.5), (14.5, 4.5)],                           // U
                     [(4.5, 4.5), (30.5, 4.5), (30.5, 12.5), (4.5, 12.5), (4.5, 20.5), (30.5, 20.5)], // cobra
                     [(3.5, 3.5), (30.5, 22.5)],                                                     // diagonal
                 })
        {
            var sketch = Empty();

            var kind = sketch.Draw(Draw.Hand(seed, 0.25, corners));

            Assert.Equal(StrokeKind.Corridor, kind);
            // O chão acompanha o risco do começo ao fim.
            for (var i = 1; i < corners.Length; i++)
            {
                var middle = ((corners[i - 1].Item1 + corners[i].Item1) / 2, (corners[i - 1].Item2 + corners[i].Item2) / 2);
                Assert.True(
                    Enumerable.Range(-2, 5).Any(dx => Enumerable.Range(-2, 5).Any(dy =>
                        sketch.IsFloor(middle.Item1 + dx * 0.4, middle.Item2 + dy * 0.4))),
                    $"Sem chão no trecho {i}, semente {seed}.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RiscoEntreDuasSalasLigaMesmoParandoUmPoucoAntes(int seed)
    {
        var sketch = Empty();
        sketch.Draw(Draw.Hand(seed, 0.1, (3, 8), (10, 8), (10, 16), (3, 16), (3, 8)));
        sketch.Draw(Draw.Hand(seed, 0.1, (24, 8), (33, 8), (33, 16), (24, 16), (24, 8)));

        // Começa e termina a duas células das salas.
        var kind = sketch.Draw(Draw.Hand(seed, 0.15, (12.2, 12.5), (21.8, 12.5)));

        Assert.Equal(StrokeKind.Corridor, kind);
        var y = sketch.Shapes[^1].Points[0].Y;
        for (var x = 9.5; x <= 24.5; x += 0.25) Assert.True(sketch.IsFloor(x, y), $"Interrompido em x={x}.");

        var doors = DrawingRenderer.AutomaticDoorSpots(sketch);
        Assert.Equal(2, doors.Count);
        Assert.Equal(new[] { 10.0, 24.0 }, doors.Select(d => Math.Round(d.X)).Order());
        // Corredor deitado: a barra da porta fica em pé.
        Assert.All(doors, d => Assert.Equal(90, Math.Abs(d.Angle) % 180, 1));
    }

    [Fact]
    public void PontaLongeDeTudoNaoCresceECliqueNaoDesenha()
    {
        var sketch = Empty();

        Assert.Equal(StrokeKind.None, sketch.Draw([new(5.5, 5.5)]));
        Assert.Equal(StrokeKind.None, sketch.Draw([new(5.5, 5.5), new(5.9, 5.8)]));
        Assert.True(sketch.IsEmpty);

        sketch.Draw(Draw.Hand(1, 0, (5.5, 10.5), (15.5, 10.5)));
        Assert.True(sketch.IsFloor(15.7, 10.5));
        Assert.False(sketch.IsFloor(17, 10.5));
    }

    [Fact]
    public void CorredorQuePassaRenteASalaNaoGanhaPorta()
    {
        var sketch = Empty();
        sketch.Add(new SketchShape(ShapeKind.Room, [new(10, 10), new(20, 10), new(20, 18), new(10, 18)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(5, 9.8), new(25, 10.2)]));

        Assert.Empty(DrawingRenderer.AutomaticDoorSpots(sketch));
    }
}

public class FreeSketchTests
{
    private static FreeSketch OneRoom()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(4, 4), new(16, 4), new(16, 14), new(4, 14)]));
        return sketch;
    }

    [Fact]
    public void BorrachaRecortaQualquerFormatoELevaOsObjetos()
    {
        var sketch = OneRoom();
        sketch.Place(new SketchItem(Tile.Treasure, 10.5, 9.5));
        sketch.Place(new SketchItem(Tile.Trap, 5.5, 5.5, "Lava"));

        Assert.False(sketch.Erase([new(25, 17)], 2)); // só rocha ali
        Assert.True(sketch.Erase([new(8, 9.5), new(14, 9.5)], 2));

        Assert.False(sketch.IsFloor(10.5, 9.5));
        Assert.True(sketch.IsFloor(10.5, 6));
        Assert.Equal(Tile.Trap, Assert.Single(sketch.Items).Type);
        Assert.True(sketch.Erase([new(0, 0), new(30, 20)], 80));
        Assert.True(sketch.IsEmpty);
    }

    [Fact]
    public void ObjetosFicamOndeForemPostosEEntradaESaidaSaoUnicas()
    {
        var sketch = OneRoom();

        Assert.False(sketch.Place(new SketchItem(Tile.Treasure, 25, 17))); // rocha
        Assert.True(sketch.Place(new SketchItem(Tile.Entrance, 5.37, 5.81)));
        Assert.True(sketch.Place(new SketchItem(Tile.Entrance, 12, 12)));
        Assert.Equal((12.0, 12.0), (Assert.Single(sketch.Items).X, sketch.Items[0].Y));
        Assert.False(sketch.Place(new SketchItem(Tile.Trap, 12.1, 12))); // não cobre a entrada

        Assert.True(sketch.Place(new SketchItem(Tile.Trap, 6, 6, "Lava")));
        Assert.False(sketch.Place(new SketchItem(Tile.Trap, 6.1, 6, "Lava")));
        Assert.True(sketch.Place(new SketchItem(Tile.Trap, 6.1, 6, "Fogo"))); // repintar troca o tipo
        Assert.Equal("Fogo", sketch.Items.Single(i => i.Type == Tile.Trap).TrapKind);
        Assert.True(sketch.RemoveItems(6, 6));
        Assert.Throws<ArgumentException>(() => sketch.Place(new SketchItem(Tile.Wall, 6, 6)));
    }

    [Fact]
    public void SalvarEAbrirMantemFormasEObjetos()
    {
        var sketch = OneRoom();
        sketch.Draw(Draw.Hand(3, 0.2, Draw.Circle(23, 10, 5)));
        sketch.Place(new SketchItem(Tile.Trap, 6.25, 6.75, "Lava"));
        sketch.Place(new SketchItem(Tile.Door, 16, 9, Angle: 90));
        var json = sketch.ToJson();

        var loaded = FreeSketch.FromJson(json);

        Assert.Equal(json, loaded.ToJson());
        Assert.Equal(sketch.Items, loaded.Items);
        Assert.Equal(sketch.IsRoom(23, 10), loaded.IsRoom(23, 10));
    }

    [Fact]
    public void AbreDesenhoDaVersaoEmGrade()
    {
        var ground = Enumerable.Repeat(new string(' ', 16), 12).ToArray();
        var objects = ground.ToArray();
        for (var y = 2; y <= 6; y++) ground[y] = "  .....         ";
        ground[4] = "  .....::::     ";
        objects[3] = "   <            ";
        objects[4] = "         ^      ";
        var json = $$"""
            { "Ground": [{{string.Join(",", ground.Select(r => $"\"{r}\""))}}],
              "Objects": [{{string.Join(",", objects.Select(r => $"\"{r}\""))}}],
              "TrapKinds": [ { "X": 9, "Y": 4, "Kind": "Fogo" } ] }
            """;

        var sketch = FreeSketch.FromJson(json);

        Assert.Equal((16, 12), (sketch.Width, sketch.Height));
        Assert.True(sketch.IsRoom(4.5, 4.5));
        Assert.True(sketch.IsFloor(8.5, 4.5));
        Assert.False(sketch.IsRoom(8.5, 4.5));
        Assert.False(sketch.IsFloor(8.5, 6.5));
        Assert.Contains(sketch.Items, i => i is { Type: Tile.Entrance, X: 3.5, Y: 3.5 });
        Assert.Contains(sketch.Items, i => i is { Type: Tile.Trap, TrapKind: "Fogo", X: 9.5 });
        Assert.Contains(sketch.Items, i => i is { Type: Tile.Door, X: 7.5, Y: 4.5, Angle: 90 });
    }

    [Theory]
    [InlineData("isto não é json")]
    [InlineData("{}")]
    [InlineData("""{ "Version": 2, "Width": 5, "Height": 20, "Shapes": [] }""")]
    [InlineData("""{ "Version": 2, "Width": 20, "Height": 20, "Shapes": [ { "Kind": "Room", "Points": [] } ] }""")]
    [InlineData("""{ "Ground": ["...."], "Objects": ["    "] }""")]
    public void ArquivoInvalidoEhRecusado(string json)
    {
        Assert.Throws<InvalidDataException>(() => FreeSketch.FromJson(json));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    public void MapaGeradoViraDesenhoComOMesmoChao(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed, new GeneratorOptions { RoomTrapChance = 0.5 });

        var sketch = FreeSketch.FromDungeon(dungeon);

        for (var y = 0; y < dungeon.Height; y++)
        {
            for (var x = 0; x < dungeon.Width; x++)
            {
                Assert.Equal(dungeon.IsWalkable(x, y), sketch.IsFloor(x + 0.5, y + 0.5));
                Assert.Equal(dungeon.IsRoomGround(x, y), sketch.IsRoom(x + 0.5, y + 0.5));
            }
        }
        Assert.Single(sketch.Items, i => i.Type == Tile.Entrance);
        Assert.Single(sketch.Items, i => i.Type == Tile.Exit);
    }

    [Fact]
    public void CopiaERedimensionamentoNaoAlteramOOriginal()
    {
        var sketch = OneRoom();
        var copy = sketch.Clone();
        copy.Erase([new(10, 9)], 40);

        Assert.True(copy.IsEmpty);
        Assert.False(sketch.IsEmpty);
        var small = sketch.Resized(12, 12);
        Assert.True(small.IsFloor(10, 10));
        Assert.False(small.IsFloor(11.5, 10)); // faixa de rocha da borda
        Assert.Throws<ArgumentException>(() => new FreeSketch(11, 20));
    }
}
