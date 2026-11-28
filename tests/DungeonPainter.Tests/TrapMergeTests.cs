using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

public sealed class TrapMergeTests : IDisposable
{
    private const int Cell = 40;

    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-uniao-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static FreeSketch Room()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(28, 2), new(28, 18), new(2, 18)]));
        return sketch;
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3, 4 })]           // um texto renomeado para .png
    [InlineData(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0 })] // um PNG cortado no começo
    public void ImagemPropriaQueNaoAbreViraOXComAvisoENaoDerrubaAPrevia(byte[] content)
    {
        var broken = Path.Combine(_folder, "quebrada.png");
        File.WriteAllBytes(broken, content);
        var tileset = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null, showGrid: false,
            traps: [new TrapArt(broken, TrapLayout.Fit)], trapNames: [MapCatalog.CustomTrap],
            namedTraps: new Dictionary<string, TrapArt?> { [MapCatalog.CustomTrap] = new TrapArt(broken, TrapLayout.Fit) });
        var sketch = Room();
        Put(sketch, MapCatalog.CustomTrap, (8, 8));
        Assert.True(sketch.Place(new SketchItem(Tile.Trap, 12, 8))); // uma sorteada, do mesmo tipo

        var result = DrawingRenderer.Render(sketch, tileset, new DrawingOptions { CellSize = Cell });

        Assert.NotEmpty(result.Png);
        Assert.Contains(result.Warnings, w => w.Contains("quebrada.png") && w.Contains("abrir"));
    }

    private static void Put(FreeSketch sketch, string kind, params (double X, double Y)[] spots)
    {
        foreach (var (x, y) in spots) Assert.True(sketch.Place(new SketchItem(Tile.Trap, x, y, kind)));
    }

    private static IReadOnlyList<TrapCluster<string>> Clusters(FreeSketch sketch) =>
        TrapClusters.Find(sketch, i => i.TrapKind);

    [Fact]
    public void VizinhasSobrepostasENaDiagonalFormamUmGrupoSo()
    {
        var sketch = Room();
        // Uma trilha: sobreposta (0,6), encostada (1), na diagonal (1,41).
        Put(sketch, "Lava", (5, 5), (5.6, 5), (6.6, 5), (7.6, 6));

        var cluster = Assert.Single(Clusters(sketch));

        Assert.Equal(4, cluster.Items.Count);
    }

    [Fact]
    public void LongesOuDeTiposDiferentesFicamSeparadas()
    {
        var sketch = Room();
        Put(sketch, "Lava", (5, 5), (8, 5));
        Put(sketch, "Ácido", (6, 5));

        var clusters = Clusters(sketch);

        Assert.Equal(3, clusters.Count);
        Assert.All(clusters, c => Assert.Single(c.Items));
    }

    [Fact]
    public void ParedeNoMeioNaoDeixaUnir()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(9.8, 2), new(9.8, 18), new(2, 18)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(10.4, 2), new(20, 2), new(20, 18), new(10.4, 18)]));
        Put(sketch, "Lava", (9.4, 8), (10.8, 8));

        Assert.Equal(2, Clusters(sketch).Count);
    }

    // ---------- Desenho ----------

    private string Solid(string name, SKColor color, int inset = 0)
    {
        var path = Path.Combine(_folder, name + ".png");
        using var bitmap = new SKBitmap(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = color };
            canvas.DrawRect(SKRect.Create(inset, inset, 200 - 2 * inset, 200 - 2 * inset), paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static SKBitmap Render(FreeSketch sketch, string kind, TrapArt art)
    {
        var tiles = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null, showGrid: false,
            namedTraps: new Dictionary<string, TrapArt?> { [kind] = art });
        var result = DrawingRenderer.Render(sketch, tiles, new DrawingOptions { CellSize = Cell });
        return SKBitmap.Decode(result.Png);
    }

    private static SKColor At(SKBitmap image, double x, double y) => image.GetPixel((int)(x * Cell), (int)(y * Cell));

    private static bool IsMagenta(SKColor c) => c is { Red: > 200, Green: < 60, Blue: > 200 };

    [Fact]
    public void PocasVizinhasViramUmaSoSemBordaNoMeio()
    {
        var sketch = Room();
        Put(sketch, "Lava", (5.5, 5.5), (6.5, 5.5), (7.5, 5.5), (8.5, 5.5));
        var art = new TrapArt(Solid("lava", SKColors.Magenta), TrapLayout.Pool, Spreads: true);

        using var image = Render(sketch, "Lava", art);

        // Magenta contínuo de ponta a ponta, no meio e perto das margens da faixa.
        for (var x = 5.4; x <= 8.6; x += 0.05)
            foreach (var y in new[] { 5.2, 5.5, 5.8 })
                Assert.True(IsMagenta(At(image, x, y)), $"Interrompida em ({x:F2},{y}): {At(image, x, y)}.");
    }

    [Fact]
    public void BlocoDeQuatroPocasNaoDeixaBuracoNoCentro()
    {
        var sketch = Room();
        Put(sketch, "Lava", (5.5, 5.5), (6.5, 5.5), (5.5, 6.5), (6.5, 6.5));

        using var image = Render(
            sketch, "Lava", new TrapArt(Solid("lava", SKColors.Magenta), TrapLayout.Pool, Spreads: true));

        for (var x = 5.5; x <= 6.5; x += 0.05)
            for (var y = 5.5; y <= 6.5; y += 0.05)
                Assert.True(IsMagenta(At(image, x, y)), $"Buraco em ({x:F2},{y:F2}).");
    }

    [Fact]
    public void ArmadilhaQueNaoSeAlastraContinuaSeparada()
    {
        var sketch = Room();
        Put(sketch, "baú", (5.5, 5.5), (7, 5.5));

        using var image = Render(sketch, "baú", new TrapArt(Solid("peca", SKColors.Magenta), TrapLayout.Fit));

        Assert.True(IsMagenta(At(image, 5.5, 5.5)));
        Assert.True(IsMagenta(At(image, 7, 5.5)));
        Assert.False(IsMagenta(At(image, 6.25, 5.5))); // há um vão entre elas
    }

    [Theory]
    [InlineData(TrapLayout.AsIs)]
    [InlineData(TrapLayout.Layered)]
    [InlineData(TrapLayout.Scatter)]
    public void FogoGasEEstrepesPreenchemOVaoEntreVizinhas(TrapLayout layout)
    {
        var sketch = Room();
        Put(sketch, "x", (5.5, 5.5), (6.9, 5.5));
        // A arte ocupa só o miolo: sozinhas, sobraria um vão entre as duas.
        var art = new TrapArt(Solid("miolo", SKColors.Magenta, inset: 55), layout, Spreads: true);

        using var merged = Render(sketch, "x", art);
        using var apart = Render(sketch, "x", art with { Spreads = false });

        int Painted(SKBitmap image) => Enumerable.Range(0, 20)
            .Count(i => IsMagenta(At(image, 5.9 + i * 0.03, 5.5)));
        Assert.True(Painted(merged) > Painted(apart), $"{layout}: unidas {Painted(merged)}, separadas {Painted(apart)}.");
    }

    [Fact]
    public void FossoDeEspinhosUnidoViraUmBuracoSoCheioDeEstacas()
    {
        var sketch = Room();
        Put(sketch, "e", (5.5, 5.5), (6.5, 5.5), (7.5, 5.5));
        var art = new TrapArt(Solid("estaca", SKColors.Magenta, inset: 60), TrapLayout.SpikePit, Spreads: true);

        using var image = Render(sketch, "e", art);

        var columns = Enumerable.Range(0, 80).Select(i => 5.5 + i * 0.025).ToList();
        // Entre os centros não aparece o piso claro: é buraco ou estaca.
        Assert.All(columns, x => Assert.True(At(image, x, 5.5).Green < 80, $"Piso aparecendo em x={x:F2}."));
        Assert.Contains(columns, x => IsMagenta(At(image, x, 5.3)));
    }

    [Fact]
    public void CirculosMagicosVizinhosViramUmCirculoMaior()
    {
        var sketch = Room();
        Put(sketch, "runa", (8.5, 8.5), (9.5, 8.5), (10.5, 8.5));
        var art = new TrapArt(Solid("runa", SKColors.Magenta), TrapLayout.Fit, Spreads: true);

        var circle = TrapClusters.Circle(Assert.Single(Clusters(sketch)).Items);
        using var image = Render(sketch, "runa", art);
        using var apart = Render(sketch, "runa", art with { Spreads = false });

        Assert.Equal((9.5, 8.5), (circle.X, circle.Y));
        Assert.Equal(2.95, circle.Diameter, 6);
        // A peça única cresce também para cima e para baixo, onde três peças pequenas não chegavam.
        Assert.True(IsMagenta(At(image, 9.5, 7.2)));
        Assert.True(IsMagenta(At(image, 9.5, 9.8)));
        Assert.False(IsMagenta(At(apart, 9.5, 7.2)));
        Assert.False(IsMagenta(At(image, 9.5, 6.8))); // mas não passa do próprio tamanho
    }

    [Fact]
    public void CirculoCrescidoNaoPintaForaDoChao()
    {
        var sketch = Room(); // o chão começa em y = 2
        Put(sketch, "runa", (6.5, 2.5), (7.5, 2.5), (8.5, 2.5), (9.5, 2.5));

        using var image = Render(
            sketch, "runa", new TrapArt(Solid("runa", SKColors.Magenta), TrapLayout.Fit, Spreads: true));

        Assert.True(IsMagenta(At(image, 8, 3.8)));
        for (var x = 6.0; x <= 10.0; x += 0.2)
            Assert.False(IsMagenta(At(image, x, 1.5)), $"Pintou na rocha em x={x:F1}.");
    }

    /// <summary>
    /// Uma fileira comprida não vira mais uma peça do tamanho da sala: é uma trilha de marcas separadas,
    /// que não passam de um quadrado das pontas (regra J do senso comum de mesa).
    /// </summary>
    [Fact]
    public void FileiraCompridaViraUmaTrilhaDeMarcasQueNaoEstoura()
    {
        var sketch = Room();
        for (var x = 4; x <= 24; x++) Put(sketch, "runa", (x + 0.5, 10.5));

        using var image = Render(
            sketch, "runa", new TrapArt(Solid("runa", SKColors.Magenta), TrapLayout.Fit, Spreads: true));

        for (var x = 4; x <= 24; x++) Assert.True(IsMagenta(At(image, x + 0.5, 10.5)), $"Falta a marca em x={x}.");
        foreach (var (x, y) in new[] { (14.5, 3.0), (14.5, 9.4), (14.5, 11.6), (3.4, 10.5), (25.6, 10.5) })
            Assert.False(IsMagenta(At(image, x, y)), $"Passou da trilha em ({x}, {y}).");
    }

    /// <summary>
    /// Fossos abertos não se alastram como as áreas: são do passo dos fossos
    /// (<c>FixtureArranger.ArrangePits</c>), que junta os vizinhos num buraco só.
    /// </summary>
    [Theory]
    [InlineData(TrapLayout.MetalPit)]
    [InlineData(TrapLayout.WoodPit)]
    public void FossosAbertosNaoSaoAreasEQuandoViramFossoSaoUmSo(TrapLayout layout)
    {
        var sketch = Room();
        Put(sketch, "fosso", (5.5, 5.5), (6.5, 5.5), (5.5, 6.5), (6.5, 6.5));
        var art = new TrapArt(Solid("alcapao", SKColors.Magenta), layout, Spreads: true);
        var tiles = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null,
            namedTraps: new Dictionary<string, TrapArt?> { ["fosso"] = art });

        var layoutFound = PlacementEngine.Arrange(sketch, DrawingRenderer.PlacementFor(tiles, new DrawingOptions()));

        Assert.DoesNotContain(layoutFound.Pieces, p => p is AreaPiece or MarkPiece);
        // Enquanto o passo dos fossos não os pega, cada um fica uma peça solta.
        if (layoutFound.Pieces.OfType<PitPiece>().Any())
            Assert.Equal(4, Assert.Single(layoutFound.Pieces.OfType<PitPiece>()).Sources.Count);
    }

    [Fact]
    public void OCatalogoMarcaQuaisTiposSeAlastram()
    {
        var spreading = MapCatalog.Traps.Where(t => t.Spreads).Select(t => t.Name);

        Assert.Equal(
            new[]
            {
                "Lava", "Ácido", "Fogo", "Espinhos", "Gás venenoso", "Raio", "Runa mágica", "Explosão",
                "Estrepes", "Teia de aranha", "Rede", "Fosso aberto (metal)", "Fosso aberto (madeira)",
            },
            spreading);
    }
}
