using InkDungeon.Core;
using SkiaSharp;

namespace InkDungeon.Tests;

public sealed class EditingExtrasTests
{
    private static FreeSketch Room()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.AddFigure(new(3, 3), new(25, 17), round: false, free: true);
        return sketch;
    }

    [Fact]
    public void UmaPecaMexidaAMaoFicaOndeFoiPostaEComAImagemQueTinha()
    {
        var sketch = Room();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Decor, 3.4, 8, Prop: "fancy-bench")));
        var piece = Assert.IsType<DecorPiece>(Assert.Single(PlacementEngine.Arrange(sketch).Pieces));
        var pinned = piece.Pinned();

        var moved = pinned with { X = pinned.X + 6, Size = 2, Angle = 33 };
        Assert.True(sketch.Replace(sketch.Items[0], moved));
        var after = Assert.IsType<DecorPiece>(Assert.Single(PlacementEngine.Arrange(sketch).Pieces));

        Assert.Equal(moved.X, after.Center.X, 2);
        Assert.Equal(moved.Y, after.Center.Y, 2);
        Assert.Equal(33, after.AngleDeg, 2);
        Assert.Equal(piece.Width * 2, after.Width, 2);
        Assert.Equal(piece.Chosen[0], after.Chosen[0]);
    }

    [Fact]
    public void TextosLuzesCamadasEClimaVoltamDoArquivo()
    {
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Treasure, 8, 8, Layer: "Segredos", Tint: "#E0736A", Opacity: 0.5));
        Assert.True(sketch.AddLabel(new MapLabel(10, 10, "Salão", 2)));
        Assert.True(sketch.AddLight(new MapLight(12, 9, 5)));
        Assert.False(sketch.AddLabel(new MapLabel(10, 10, "   ")));
        Assert.False(sketch.AddLight(new MapLight(90, 9)));
        sketch.ShowLayer("Segredos", false);
        sketch.Lighting = MapLighting.Presets[^1].Lighting;

        var back = FreeSketch.FromJson(sketch.ToJson());

        Assert.Equal(sketch.Labels, back.Labels);
        Assert.Equal(sketch.Lights, back.Lights);
        Assert.Equal(sketch.Lighting, back.Lighting);
        Assert.Equal(["Segredos"], back.Layers);
        Assert.Equal(sketch.Items, back.Items);
        Assert.Equal(sketch.Labels, sketch.Clone().Labels);
    }

    [Fact]
    public void CamadaEscondidaNaoApareceNasPecas()
    {
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Treasure, 8, 8, Layer: "Segredos"));
        sketch.AddItem(new SketchItem(Tile.Treasure, 18, 12));
        Assert.Equal(2, PlacementEngine.Arrange(sketch).Pieces.Count);

        sketch.ShowLayer("Segredos", false);

        Assert.Single(PlacementEngine.Arrange(sketch).Pieces);
        Assert.Equal(2, sketch.Items.Count);
    }

    [Fact]
    public void ANoiteEscureceOMapaEALuzAbreUmClarao()
    {
        var day = Pixels(Room());
        var sketch = Room();
        sketch.Lighting = new MapLighting(Darkness: 0.8);
        sketch.AddLight(new MapLight(10, 10, 4));
        var night = Pixels(sketch);

        int Bright(SKBitmap map, int x, int y) =>
            map.GetPixel(x * 20 + 7, y * 20 + 7) is var c ? c.Red + c.Green + c.Blue : 0;

        Assert.True(Bright(night, 21, 10) < Bright(day, 21, 10) / 2, "longe da luz fica escuro");
        Assert.True(Bright(night, 10, 10) > Bright(night, 21, 10) * 2, "debaixo da luz fica claro");
    }

    [Fact]
    public void ArteDoUsuarioViraPecaSoDeArquivoDoProprioComputador()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ink-arte-{Guid.NewGuid():N}.png");
        try
        {
            using (var bitmap = new SKBitmap(400, 200))
            using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 100))
            using (var stream = File.Create(file))
                data.SaveTo(stream);
            var sketch = Room();
            Assert.True(sketch.AddItem(new SketchItem(Tile.Decor, 12, 10, Prop: CustomArt.IdOf(file))));

            var piece = Assert.IsType<DecorPiece>(Assert.Single(PlacementEngine.Arrange(sketch).Pieces));

            Assert.Equal(2, piece.Width, 2);
            Assert.Equal(1, piece.Height, 2);
            Assert.Equal(CustomArt.NameOf(file), piece.Name);
        }
        finally
        {
            File.Delete(file);
        }
        Assert.False(CustomArt.Accepts(@"\\servidor\pasta\a.png"));
        Assert.False(CustomArt.Accepts("a.png"));
        Assert.False(CustomArt.Accepts(@"C:\pasta\a.exe"));
    }

    [Fact]
    public void AGradeHexagonalVaiParaOArquivoEMudaOMapa()
    {
        var sketch = Room();
        var squares = DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = 20 }).Png;
        sketch.HexGrid = true;

        Assert.True(FreeSketch.FromJson(sketch.ToJson()).HexGrid);
        Assert.NotEqual(squares, DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = 20 }).Png);
        Assert.All(HexGridShape.Cells(10, 10), hex => Assert.Equal(1, hex[1].X - hex[5].X, 6));
    }

    [Fact]
    public void AParedeFazSombraNaSalaNoCorredorEAoArLivre()
    {
        // Um pátio só, com uma parede no meio que não vai de ponta a ponta.
        foreach (var kind in new[] { ShapeKind.Room, ShapeKind.CorridorArea })
        {
            var sketch = new FreeSketch(30, 20);
            sketch.Add(new SketchShape(kind, [new(2, 2), new(28, 2), new(28, 18), new(2, 18)], Exact: true));
            sketch.Add(new SketchShape(ShapeKind.Wall, [new(14, 5), new(14, 15)], 0.3, Exact: true));
            var dark = new MapLighting(Darkness: 0.85, FiresShine: false);
            sketch.Lighting = dark;
            var without = Pixels(sketch);
            sketch.AddLight(new MapLight(11, 10, 9));
            var with = Pixels(sketch);

            int Gain(int x, int y)
            {
                var (a, b) = (with.GetPixel(x * 20 + 7, y * 20 + 7), without.GetPixel(x * 20 + 7, y * 20 + 7));
                return a.Red + a.Green + a.Blue - (b.Red + b.Green + b.Blue);
            }

            Assert.True(Gain(9, 10) > 60, $"{kind}: o lado da luz clareia ({Gain(9, 10)})");
            Assert.True(Gain(16, 10) <= 2, $"{kind}: atrás da parede fica na sombra ({Gain(16, 10)})");
            Assert.True(Gain(14, 3) > 10, $"{kind}: pela ponta da parede a luz passa ({Gain(14, 3)})");
        }
    }

    private static SKBitmap Pixels(FreeSketch sketch) =>
        SKBitmap.Decode(DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = 20 }).Png);
}
