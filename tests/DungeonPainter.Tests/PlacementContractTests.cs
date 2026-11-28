using System.Globalization;
using DungeonPainter.Core;

namespace DungeonPainter.Tests;

/// <summary>
/// As promessas do motor de encaixe que valem para qualquer tipo de peça: nada some, o resultado é
/// sempre o mesmo, e mexer num canto do mapa não muda o outro.
/// </summary>
public sealed class PlacementContractTests
{
    private static readonly string[] Kinds = MapCatalog.Traps.Select(t => t.Name).ToArray();

    private static PlacementOptions Options(int seed = 7) =>
        PlacementOptions.For(
            new MapStyle { Trap = MapCatalog.JoinTraps(["Lava", "Besta", "Barra com espinhos"]) }, seed, true);

    /// <summary>Salas, corredores e muitos objetos de todo tipo, em lugares sorteados.</summary>
    private static FreeSketch Busy(int seed, int items = 120)
    {
        var random = new Random(seed);
        var sketch = new FreeSketch(60, 40);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(22, 3), new(22, 18), new(3, 18)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(30, 6), new(44, 4), new(56, 16), new(40, 24), new(28, 18)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(6, 24), new(30, 27), new(26, 37), new(8, 36)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(20, 10.5), new(34, 10.5)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(12.5, 16), new(12.5, 28)], 2));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(24, 32), new(45, 20)]));

        var stroke = 0;
        for (var added = 0; added < items;)
        {
            var x = 3 + random.NextDouble() * 53;
            var y = 3 + random.NextDouble() * 34;
            if (!sketch.IsFloor(x, y)) continue;
            var type = random.Next(10) switch
            {
                0 => Tile.Door, 1 => Tile.Treasure, 2 => Tile.Decor, _ => Tile.Trap,
            };
            var kind = type == Tile.Trap && random.Next(5) > 0 ? Kinds[random.Next(Kinds.Length)] : null;
            // Uns sozinhos, outros num arraste de alguns, a 1 quadrado um do outro.
            var length = random.Next(3) == 0 ? 1 + random.Next(6) : 1;
            stroke++;
            var angle = random.NextDouble() * 360;
            for (var i = 0; i < length && added < items; i++)
            {
                var at = new Vec2(x, y) + Vec2.FromAngle(angle) * i;
                var item = new SketchItem(
                    type, at.X, at.Y, kind, Stroke: random.Next(2) == 0 ? stroke : null,
                    Prop: type == Tile.Decor ? "barrel" : null);
                if (sketch.AddItem(item)) added++;
            }
        }
        sketch.AddItem(new SketchItem(Tile.Entrance, 5, 5));
        sketch.AddItem(new SketchItem(Tile.Exit, 20, 33));
        return sketch;
    }

    private static string Describe(Piece piece)
    {
        static string N(double v) => v.ToString("F3", CultureInfo.InvariantCulture);
        var sources = string.Join(";", piece.Sources.Select(s => $"{s.Type}@{N(s.X)},{N(s.Y)}"));
        var flat = string.Join(";", piece.Flat.Select(f =>
            $"{f.Role}:{string.Join(",", f.Contours.SelectMany(c => c).Select(v => N(v.X) + "/" + N(v.Y)))}"));
        return $"{piece.GetType().Name}|{piece.Layer}|{piece.Name}|{sources}|{flat}";
    }

    private static List<string> Describe(MapLayout layout) => layout.Pieces.Select(Describe).ToList();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void NenhumObjetoSomeEOsPassosNaoFalham(int seed)
    {
        var sketch = Busy(seed);

        var layout = PlacementEngine.Arrange(sketch, Options(seed));

        Assert.Empty(layout.Errors);
        Assert.All(sketch.Items, item => Assert.True(
            layout.PiecesOf(item).Any(), $"Sumiu: {item}"));
        Assert.All(layout.Pieces, p => Assert.All(p.Sources, s => Assert.Contains(s, sketch.Items)));
        Assert.All(layout.Pieces, p => Assert.NotEmpty(p.Flat));
        Assert.All(layout.Pieces, p => Assert.False(string.IsNullOrWhiteSpace(p.Name)));
        Assert.All(layout.Pieces.SelectMany(p => p.Flat).SelectMany(f => f.Contours).SelectMany(c => c),
            v => Assert.True(double.IsFinite(v.X) && double.IsFinite(v.Y)));
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    public void OMesmoDesenhoDaSempreAsMesmasPecas(int seed)
    {
        var sketch = Busy(seed);

        var first = Describe(PlacementEngine.Arrange(sketch, Options()));
        var again = Describe(PlacementEngine.Arrange(sketch.Clone(), Options()));
        var reopened = Describe(PlacementEngine.Arrange(FreeSketch.FromJson(sketch.ToJson()), Options()));

        Assert.Equal(first, again);
        Assert.Equal(first, reopened);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Lava")]
    [InlineData("Barra com espinhos")]
    [InlineData("Besta")]
    public void UmObjetoLongeNaoMudaAsOutrasPecas(string? kind)
    {
        // Duas salas bem afastadas; o objeto novo entra na segunda, longe de tudo.
        var sketch = Busy(21, 60);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(48, 30), new(58, 30), new(58, 38), new(48, 38)]));
        var before = PlacementEngine.Arrange(sketch, Options());
        var added = new SketchItem(Tile.Trap, 55, 35, kind, Stroke: sketch.NextStroke());
        Assert.True(sketch.Items.All(i => Vec2.Distance(new(i.X, i.Y), new(added.X, added.Y)) > 3));
        Assert.True(sketch.AddItem(added));

        var after = PlacementEngine.Arrange(sketch, Options());

        var others = after.Pieces.Where(p => !p.Sources.Contains(added)).Select(Describe).ToList();
        Assert.Equal(Describe(before), others);
    }

    [Fact]
    public void CadaArrasteDeSorteadasViraUmTipoSoEOsTiposSeDividem()
    {
        var sketch = new FreeSketch(40, 30);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(38, 2), new(38, 28), new(2, 28)]));
        for (var row = 0; row < 6; row++)
        {
            var stroke = sketch.NextStroke();
            for (var i = 0; i < 4; i++)
                Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, 5 + i, 4 + row * 4, Stroke: stroke)));
        }

        var context = new PlacementContext(sketch, Options());

        var perStroke = context.Traps.GroupBy(t => t.Stroke).ToList();
        Assert.Equal(6, perStroke.Count);
        Assert.All(perStroke, g => Assert.Single(g.Select(t => t.Profile!.Name).Distinct()));
        var uses = perStroke.GroupBy(g => g.First().Profile!.Name).Select(g => g.Count()).ToList();
        Assert.Equal(3, uses.Count);
        Assert.All(uses, n => Assert.Equal(2, n));
        Assert.All(context.Traps, t => Assert.True(t.IsRandom));
    }

    [Fact]
    public void ArrasteAntigoSemNumeroApareceNoEspacamentoDeUm()
    {
        SketchItem Trap(double x, double y, int? stroke = null, string? kind = "Besta") =>
            new(Tile.Trap, x, y, kind, Stroke: stroke);
        SketchItem[] items =
        [
            Trap(1, 1), Trap(2, 1), Trap(2, 2),           // 0..2: um arraste (1 quadrado entre eles)
            Trap(4, 2),                                    // 3: longe demais
            Trap(5, 2, kind: "Lava"),                      // 4: outro tipo
            Trap(7, 7, stroke: 3), Trap(9, 7, stroke: 3),  // 5..6: o número manda, mesmo afastadas
            Trap(10, 7),                                   // 7: sem número não entra no arraste numerado
        ];

        Assert.Equal(new[] { 0, 0, 0, 3, 4, 5, 5, 7 }, PlacementContext.StrokeKeys(items));
    }

    [Fact]
    public void PortaAutomaticaTiradaNaoVoltaEOArquivoLembra()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(14, 4), new(26, 4), new(26, 16), new(14, 16)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 9.5), new(14.5, 9.5)]));
        var door = Assert.IsType<DoorPiece>(
            Assert.Single(PlacementEngine.Arrange(sketch, Options()).Pieces));
        Assert.True(door.Automatic);
        Assert.Empty(door.ItemsToRemoveAt(door.Chord.Middle));

        Assert.True(sketch.SuppressDoor(door.Chord.Middle.ToStrokePoint()));

        Assert.Empty(PlacementEngine.Arrange(sketch, Options()).Pieces);
        var reopened = FreeSketch.FromJson(sketch.ToJson());
        Assert.Single(reopened.NoDoors);
        Assert.Empty(PlacementEngine.Arrange(reopened, Options()).Pieces);
        Assert.Single(sketch.Clone().NoDoors);
    }

    [Fact]
    public void ObjetosNovosGuardamArrasteEPapelNoArquivo()
    {
        var sketch = new FreeSketch(20, 16);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(18, 2), new(18, 14), new(2, 14)]));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Decor, 5, 5, Angle: 30, Prop: "barrel")));
        Assert.True(sketch.Place(new SketchItem(Tile.Trap, 9, 5, "Lava", Stroke: sketch.NextStroke())));
        Assert.False(sketch.AddItem(new SketchItem(Tile.Treasure, 1, 1))); // na rocha

        var json = sketch.ToJson();
        var reopened = FreeSketch.FromJson(json);

        Assert.Equal(sketch.Items, reopened.Items);
        Assert.Equal(2, reopened.NextStroke());
        Assert.DoesNotContain("NoDoors", json);
    }
}
