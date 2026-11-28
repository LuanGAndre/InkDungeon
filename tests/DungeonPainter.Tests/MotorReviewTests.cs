using DungeonPainter.App;
using DungeonPainter.Core;

namespace DungeonPainter.Tests;

/// <summary>Regressões dos achados de revisão do motor: cliques, portões em cercas, sorteios e o mouse.</summary>
public sealed class MotorReviewTests
{
    private static SketchShape Room(double left, double top, double right, double bottom) =>
        new(ShapeKind.Room, [new(left, top), new(right, top), new(right, bottom), new(left, bottom)]);

    private static FreeSketch OneRoom(double right = 15, double bottom = 15)
    {
        var sketch = new FreeSketch(60, 40);
        sketch.Add(Room(1, 1, right, bottom));
        return sketch;
    }

    private static PlacementOptions Options(int seed = 3, params string[] pool) => new()
    {
        Seed = seed, WallHalf = 0.11, RandomPool = pool.Select(n => TrapProfiles.Named(n)!).ToList(),
    };

    private static MapLayout Arrange(FreeSketch sketch, PlacementOptions? options = null)
    {
        var layout = PlacementEngine.Arrange(sketch, options ?? Options());
        Assert.Empty(layout.Errors);
        return layout;
    }

    private static bool Click(FreeSketch sketch, SketchTool tool, string? kind, double x, double y) =>
        CanvasRules.Candidate(sketch, tool, kind, new Vec2(x, y), sketch.NextStroke()) is { } item &&
        sketch.Place(item);

    // ---------- Um clique não destrói o que já está ali ----------

    [Theory]
    [InlineData(null)]
    [InlineData("Barra com espinhos")]
    public void UmCliqueNoMeioDeVariosIguaisNaoTiraNenhum(string? kind)
    {
        var tool = kind is null ? SketchTool.Treasure : SketchTool.Trap;
        var sketch = OneRoom();
        foreach (var (x, y) in new[] { (7.0, 7.0), (7.7, 7.0), (7.35, 7.6) })
            Assert.True(Click(sketch, tool, kind, x, y));
        var before = sketch.Items.ToList();

        // Varre o miolo e a volta do monte: nenhum clique tira um dos que já estavam.
        for (var x = 6.5; x <= 8.2; x += 0.05)
        for (var y = 6.5; y <= 8.1; y += 0.05)
        {
            var copy = sketch.Clone();
            Click(copy, tool, kind, x, y);
            Assert.All(before, item => Assert.Contains(item, copy.Items));
        }
    }

    [Fact]
    public void BausClicadosBemPertoAumentamOTesouro()
    {
        var sketch = OneRoom();
        Assert.True(Click(sketch, SketchTool.Treasure, null, 7, 7));
        Assert.True(Click(sketch, SketchTool.Treasure, null, 7.45, 7)); // antes era engolido
        Assert.True(Click(sketch, SketchTool.Treasure, null, 7.22, 7.4));
        Assert.Equal(3, sketch.Items.Count);
        Assert.Equal(3, Assert.Single(Arrange(sketch).Pieces.OfType<TreasurePiece>()).Sources.Count);
        // Em cima do mesmo ponto continua sendo o mesmo baú.
        Assert.False(Click(sketch, SketchTool.Treasure, null, 7.05, 7.05));
    }

    [Fact]
    public void UmBauPostoNumMonteNaoApagaOQueEstaEncostado()
    {
        var sketch = OneRoom();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Treasure, 7, 7)));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, 7.7, 7, "Barra com espinhos")));
        Assert.True(Click(sketch, SketchTool.Treasure, null, 7.35, 7));
        Assert.Equal(3, sketch.Items.Count);
    }

    [Fact]
    public void OFantasmaEsmaeceAPecaQuePerdeUmObjeto()
    {
        var sketch = OneRoom();
        Assert.True(Click(sketch, SketchTool.Treasure, null, 7, 7));
        Assert.True(Click(sketch, SketchTool.Treasure, null, 8.4, 7));
        var current = Arrange(sketch);
        var candidate = CanvasRules.Candidate(sketch, SketchTool.Trap, "Lava", new Vec2(7.1, 7), sketch.NextStroke())!;

        var ghost = CanvasRules.GhostFor(sketch, current, candidate, Options())!;

        var lost = Assert.Single(ghost.Replaced);
        Assert.Contains(current.PiecesOf(lost).Single(), ghost.Superseded);
    }

    // ---------- Portão na cerca ----------

    private static List<(Vec2 A, Vec2 B)> Fences(MapLayout layout) =>
        layout.Pieces.OfType<FencePiece>().SelectMany(f => f.Segments).ToList();

    private static void AssertFenceReaches(MapLayout layout, Vec2 jamb) => Assert.True(
        Fences(layout).Any(s => Vec2.Distance(s.A, jamb) < 0.06 || Vec2.Distance(s.B, jamb) < 0.06),
        $"A cerca não chega ao batente {jamb}.");

    private static void Drag(FreeSketch sketch, string kind, Vec2 from, Vec2 to)
    {
        var stroke = sketch.NextStroke();
        var steps = (int)Math.Floor(Vec2.Distance(from, to) + 1e-6);
        for (var k = 0; k <= steps; k++)
        {
            var at = from + (to - from).Unit * k;
            Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, at.X, at.Y, kind, Stroke: stroke)));
        }
    }

    [Theory]
    [InlineData("Barra com espinhos", 0)]
    [InlineData("Barra com espinhos", 90)]
    [InlineData("Grade de ferro", 90)]
    [InlineData("Barricada de estacas", 90)]
    [InlineData("Grade de ferro", 35)]
    public void PortaNumVaoDaCercaViraOPortaoDela(string kind, double angle)
    {
        var sketch = OneRoom();
        var along = Vec2.FromAngle(angle);
        var middle = new Vec2(8, 8);
        Drag(sketch, kind, middle - along * 4.5, middle - along * 1.5);
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, middle.X, middle.Y, Stroke: sketch.NextStroke())));
        Drag(sketch, kind, middle + along * 1.5, middle + along * 4.5);

        var layout = Arrange(sketch);

        var door = Assert.Single(layout.Pieces.OfType<DoorPiece>());
        Assert.Equal("Portão na cerca", door.Name);
        Assert.NotEqual(DoorForm.Loose, door.Form);
        Assert.True(Math.Abs(Math.IEEERemainder(door.Chord.AngleDeg - angle, 180)) < 5, $"Torto: {door.Chord.AngleDeg}");
        Assert.InRange(door.Chord.Width, 1.0, 2.65);
        AssertFenceReaches(layout, door.Chord.A);
        AssertFenceReaches(layout, door.Chord.B);
    }

    [Fact]
    public void PortaoNaJaulaJuntoDaParedeNaoPulaParaAParede()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(Room(2, 2, 16, 12));
        Drag(sketch, "Grade de ferro", new(4.5, 2.45), new(6.5, 2.45));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, 8, 2.45)));
        Drag(sketch, "Grade de ferro", new(9.5, 2.45), new(11.5, 2.45));

        var door = Assert.Single(Arrange(sketch).Pieces.OfType<DoorPiece>());

        Assert.Equal("Portão na cerca", door.Name);
        Assert.True(Math.Abs(door.Chord.Middle.Y - 2.45) < 0.05, $"Pulou para {door.Chord.Middle}.");
    }

    [Fact]
    public void PortaDeVerdadeNaParedeContinuaNelaMesmoComBarrasPerto()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(Room(2, 2, 16, 12));
        Drag(sketch, "Grade de ferro", new(4.5, 2.5), new(6.5, 2.5));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, 8, 2.02)));
        Drag(sketch, "Grade de ferro", new(9.5, 2.5), new(11.5, 2.5));

        Assert.Equal("Porta na parede", Assert.Single(Arrange(sketch).Pieces.OfType<DoorPiece>()).Name);
    }

    [Fact]
    public void PortaEntreDuasCercasParalelasNaoViraPonteEntreElas()
    {
        var sketch = OneRoom();
        Drag(sketch, "Grade de ferro", new(7, 5), new(7, 11));
        Drag(sketch, "Grade de ferro", new(9.2, 5), new(9.2, 11));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, 8.1, 8)));

        Assert.NotEqual("Portão na cerca", Assert.Single(Arrange(sketch).Pieces.OfType<DoorPiece>()).Name);
    }

    /// <summary>Uma jaula de 12 barras; cada uma, trocada por uma porta, vira o portão fechado dos dois lados.</summary>
    [Fact]
    public void QualquerBarraDeUmaJaulaTrocadaPorPortaViraPortaoFechado()
    {
        var posts = Enumerable.Range(0, 12)
            .Select(k => new Vec2(8, 8) + Vec2.FromAngle(k * 30 + 7) * 2.1).ToList();
        for (var gap = 0; gap < posts.Count; gap++)
        {
            var sketch = OneRoom();
            for (var k = 0; k < posts.Count; k++)
                if (k != gap)
                    Assert.True(sketch.AddItem(
                        new SketchItem(Tile.Trap, posts[k].X, posts[k].Y, "Barra com espinhos")));
            Assert.True(sketch.AddItem(new SketchItem(Tile.Door, posts[gap].X, posts[gap].Y)));
            // Três baús dentro: o portão não os aperta, continuam um tesouro só.
            foreach (var (x, y) in new[] { (7.6, 7.8), (8.4, 7.7), (8.0, 8.4) })
                Assert.True(sketch.AddItem(new SketchItem(Tile.Treasure, x, y)));

            var layout = Arrange(sketch);

            var door = Assert.Single(layout.Pieces.OfType<DoorPiece>());
            Assert.Equal("Portão na cerca", door.Name);
            var tangent = (posts[gap] - new Vec2(8, 8)).AngleDeg + 90;
            Assert.True(Math.Abs(Math.IEEERemainder(door.Chord.AngleDeg - tangent, 180)) < 8,
                $"Vão {gap}: torto {door.Chord.AngleDeg} x {tangent}");
            AssertFenceReaches(layout, door.Chord.A);
            AssertFenceReaches(layout, door.Chord.B);
            Assert.StartsWith("Tesouro", Assert.Single(layout.Pieces.OfType<TreasurePiece>()).Name);
        }
    }

    // ---------- Portas automáticas ----------

    [Theory]
    [InlineData(15.0, 10.35)] // solta, em frente ao vão e de lado
    [InlineData(14.6, 10.55)] // na parede, ao lado do batente
    public void PortaSoltaOuNaParedeAoLadoNaoTiraAAutomaticaDoVao(double x, double y)
    {
        var sketch = new FreeSketch(40, 24);
        sketch.Add(Room(14, 4, 26, 18));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 9.5), new(14.5, 9.5)]));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, x, y)));

        var doors = Arrange(sketch).Pieces.OfType<DoorPiece>().ToList();

        Assert.Single(doors, d => !d.Automatic && d.Place is DoorPlace.Loose or DoorPlace.InWall);
        var automatic = Assert.Single(doors, d => d.Automatic);
        Assert.True(Vec2.Distance(automatic.Chord.Middle, new Vec2(14, 9.5)) < 0.4);
    }

    // ---------- Sorteadas ----------

    private static Dictionary<(double, double), string> Kinds(FreeSketch sketch, PlacementOptions options) =>
        new PlacementContext(sketch, options).Traps.ToDictionary(t => (t.Item.X, t.Item.Y), t => t.Profile!.Name);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(9)]
    public void TirarUmaSorteadaNaoMudaOTipoDeNenhumaOutra(int seed)
    {
        var options = Options(seed, "Lava", "Besta", "Barra com espinhos", "Armadilha de caça", "Rede");
        var sketch = new FreeSketch(60, 40);
        sketch.Add(Room(1, 1, 55, 30));
        var drag = sketch.NextStroke();
        for (var i = 0; i < 6; i++)
            Assert.True(sketch.Place(new SketchItem(Tile.Trap, 4 + i, 5, Stroke: drag)));
        for (var i = 0; i < 8; i++)
            Assert.True(sketch.Place(new SketchItem(Tile.Trap, 4 + 6 * i, 20, Stroke: sketch.NextStroke())));
        var before = Kinds(sketch, options);
        Assert.Single(before.Where(p => p.Key.Item2 == 5).Select(p => p.Value).Distinct()); // um tipo por arraste
        Assert.Equal(5, before.Values.Distinct().Count()); // em rodízio

        foreach (var removed in sketch.Items)
        {
            var copy = FreeSketch.FromJson(sketch.ToJson());
            Assert.True(copy.Remove([removed]));
            Assert.All(Kinds(copy, options), p => Assert.Equal(before[p.Key], p.Value));
        }
    }

    [Fact]
    public void SorteadaDeArquivoAntigoSemNumeroContinuaValendo()
    {
        var sketch = OneRoom();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, 5, 5)));
        Assert.Null(sketch.Items[0].Draw);
        Assert.DoesNotContain("Draw", sketch.ToJson());
        Assert.Single(Kinds(sketch, Options(1, "Lava", "Besta")));
    }

    [Fact]
    public void ASementeVaiComODesenhoNoArquivoENasCopias()
    {
        var sketch = OneRoom();
        Assert.DoesNotContain("Seed", sketch.ToJson());
        sketch.Seed = -12345;

        var loaded = FreeSketch.FromJson(sketch.ToJson());

        Assert.Equal(-12345, loaded.Seed);
        Assert.Equal(-12345, loaded.Clone().Seed);
        Assert.Equal(-12345, loaded.Resized(30, 20).Seed);
    }

    // ---------- O mouse pega o que aparece por cima ----------

    [Theory]
    [InlineData("Besta")]
    [InlineData("Ratoeira grande")]
    [InlineData("Planta carnívora")]
    [InlineData("Armadilha de caça")]
    [InlineData("Covo de pesca")]
    public void OBotaoDireitoPegaAArmadilhaPorCimaDoOuro(string kind)
    {
        var sketch = new FreeSketch(30, 24);
        sketch.Add(Room(2, 2, 26, 22));
        foreach (var (x, y) in new[] { (13.6, 12.0), (14.4, 12.0), (14.0, 12.7) })
            Assert.True(sketch.AddItem(new SketchItem(Tile.Treasure, x, y)));

        var checkedPoints = 0;
        for (var k = 0; k < 24; k++)
        {
            var copy = sketch.Clone();
            var spot = new Vec2(14, 12.23) + Vec2.FromAngle(k * 15) * 0.9;
            Assert.True(copy.AddItem(new SketchItem(Tile.Trap, spot.X, spot.Y, kind)));
            var layout = Arrange(copy);
            var trap = layout.Pieces.Single(p => p.Sources.Any(s => s.Type == Tile.Trap));
            var center = Assert.IsType<ObjectPiece>(trap).Center;
            var gold = layout.Pieces.OfType<TreasurePiece>().Single();
            // Só vale onde, ali, o tesouro tem no máximo ouro (que fica por baixo).
            if (gold.TopLayerAt(center, 0) is { } over && over > PieceLayer.Gold) continue;
            if (trap.TopLayerAt(center, 0) is null) continue;
            checkedPoints++;
            var target = CanvasRules.RemovalAt(layout, copy.Map, center)!;
            Assert.Same(trap, target.Piece);
        }
        Assert.True(checkedPoints > 5);
    }

    // ---------- Arquivos estranhos ----------

    [Fact]
    public void ObjetosEmCoordenadasAbsurdasFicamDeForaAoAbrir()
    {
        var json = """
            {"Version":2,"Width":30,"Height":20,"Shapes":[{"Kind":"Room","Points":[{"X":2,"Y":2},{"X":16,"Y":2},{"X":16,"Y":12},{"X":2,"Y":12}],"Width":1}],
             "Items":[{"Type":"Door","X":5,"Y":1e10},{"Type":"Trap","X":-1e300,"Y":5,"TrapKind":"Lava"},{"Type":"Treasure","X":5,"Y":5},{"Type":"Door","X":8,"Y":28}],
             "NoDoors":[{"X":1e12,"Y":3}]}
            """;

        var sketch = FreeSketch.FromJson(json);

        Assert.Equal(Tile.Treasure, Assert.Single(sketch.Items).Type);
        Assert.Empty(sketch.NoDoors);
        Arrange(sketch);
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("-1e400")]
    [InlineData("100000")]
    public void LarguraImpossivelEhRecusadaAoAbrir(string width)
    {
        var json = """{"Version":2,"Width":30,"Height":20,"Shapes":[{"Kind":"Corridor","Points":[{"X":2,"Y":2},{"X":16,"Y":2}],"Width":W}]}"""
            .Replace("W}]}", width + "}]}");
        Assert.Throws<InvalidDataException>(() => FreeSketch.FromJson(json));
    }

    [Fact]
    public void TipoDeArmadilhaNuloNoFormatoAntigoNaoDerruba()
    {
        var ground = Enumerable.Repeat("  ............  ", 12).ToArray();
        var objects = Enumerable.Repeat(new string(' ', 16), 12).ToArray();
        objects[4] = "     ^          ";
        var json = $$"""
            { "Ground": [{{string.Join(",", ground.Select(r => $"\"{r}\""))}}],
              "Objects": [{{string.Join(",", objects.Select(r => $"\"{r}\""))}}], "TrapKinds": [null] }
            """;

        Assert.Contains(FreeSketch.FromJson(json).Items, i => i.Type == Tile.Trap);
    }

    // ---------- Vãos e peças na boca ----------

    [Fact]
    public void DoisCorredoresQueSeJuntamEmVAntesDaSalaGanhamUmaPortaSo()
    {
        var sketch = new FreeSketch(36, 34);
        sketch.Add(Room(14, 3, 28, 31));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(4, 21), new(15, 24)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(4, 27), new(15, 24)]));

        var door = Assert.Single(Arrange(sketch).Pieces.OfType<DoorPiece>());

        Assert.True(door.Automatic);
        Assert.True(Vec2.Distance(door.Chord.Middle, new Vec2(14, 24)) < 0.3, $"Em {door.Chord.Middle}.");
        Assert.InRange(door.Chord.Width, 1.2, 2.2);
    }

    [Theory]
    [InlineData("Planta carnívora")]
    [InlineData("Covo de pesca")]
    [InlineData("Guilhotina")]
    [InlineData("Besta")]
    public void PecaPintadaNaBocaNaoCobreABarraDaPortaAutomatica(string kind)
    {
        foreach (var x in new[] { 8.7, 8.9, 9.0, 9.2 })
        {
            var sketch = new FreeSketch(22, 14);
            sketch.Add(Room(1, 3, 5, 11));
            sketch.Add(Room(9, 3, 17, 11));
            sketch.Add(new SketchShape(ShapeKind.Corridor, [new(4.5, 7), new(9.5, 7)]));
            Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, x, 7, kind)));

            var layout = Arrange(sketch);

            var trap = layout.Pieces.Single(p => p.Sources.Count > 0);
            foreach (var door in layout.Pieces.OfType<DoorPiece>())
                for (var along = 0.1; along < 0.91; along += 0.05)
                    Assert.False(
                        trap.Contains(Vec2.Lerp(door.Chord.A, door.Chord.B, along), 0),
                        $"{kind} em x={x} cobre a porta.");
        }
    }

    // ---------- Botão direito na porta pintada ----------

    [Fact]
    public void TirarAPortaPintadaDoVaoNaoTrazAAutomaticaDeVolta()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(Room(14, 4, 26, 16));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 6.5), new(14.5, 6.5)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 13.5), new(14.5, 13.5)]));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, 14.3, 6.5)));
        var before = Arrange(sketch);
        var target = CanvasRules.RemovalAt(before, sketch.Map, new Vec2(14, 6.5))!;
        var painted = Assert.IsType<DoorPiece>(target.Piece);
        Assert.False(painted.Automatic);

        Assert.True(CanvasRules.Remove(sketch, target));
        Assert.True(CanvasRules.SuppressReturningDoor(sketch, before, painted, Options()));

        // Só a do outro corredor continua.
        var left = Assert.Single(Arrange(sketch).Pieces.OfType<DoorPiece>());
        Assert.True(left.Chord.Middle.Y > 12);
    }

    [Fact]
    public void UmaMarcaNoFundoDaRochaApareceNaTelaEPodeSerApagada()
    {
        const string json = """
            {"Version":2,"Width":30,"Height":20,"Shapes":[{"Kind":"Room","Points":[{"X":2,"Y":2},{"X":12,"Y":2},{"X":12,"Y":12},{"X":2,"Y":12}],"Width":1}],
             "Items":[{"Type":"Trap","X":22,"Y":8,"TrapKind":"Runa mágica"},{"Type":"Trap","X":22,"Y":14,"TrapKind":"Lava"}]}
            """;
        var sketch = FreeSketch.FromJson(json);
        var layout = Arrange(sketch);
        using var bitmap = new SkiaSharp.SKBitmap(600, 400);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        using var empty = new SkiaSharp.SKBitmap(600, 400);
        using var blank = new SkiaSharp.SKCanvas(empty);

        CanvasPainter.PaintMap(canvas, sketch, layout, new CanvasView(20, 0, 0), grid: false);
        CanvasPainter.PaintMap(blank, sketch, MapLayout.Empty, new CanvasView(20, 0, 0), grid: false);

        foreach (var y in new[] { 8, 14 })
        {
            Assert.NotEqual(empty.GetPixel(440, y * 20), bitmap.GetPixel(440, y * 20));
            Assert.NotNull(CanvasRules.RemovalAt(layout, sketch.Map, new Vec2(22, y)));
        }
    }
}
