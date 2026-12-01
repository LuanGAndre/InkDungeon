using InkDungeon.Core;

namespace InkDungeon.Tests;

public sealed class OutdoorTests
{
    private static readonly string[] Plants = ["plant-pot", "bush", "foliage", "flowers", "fern", "grass-tuft", "tree"];

    [Fact]
    public void CadaPincelDePlantaEDeCidadeTemUmMovelDoCatalogo()
    {
        var brushes = MapCatalog.AllPropBrushes.ToList();

        Assert.Equal(Plants, MapCatalog.PlantBrushes.Select(b => b.Id));
        Assert.Equal(brushes.Count, brushes.Select(b => b.Id).Distinct().Count());
        Assert.All(brushes, b => Assert.Equal(DecorCatalog.Get(b.Id).Name, b.Name));
    }

    [Fact]
    public void AsPecasDoLoteTemVariasImagensEEntramNoMobiliar()
    {
        var batch = DecorCatalog.Batch1().Select(r => r.Id).ToHashSet();
        Assert.All(batch, id => Assert.True(DecorCatalog.Get(id).Parts[0].Art.Count >= 3, id));
        var listed = DecorRoomPainter.ExtraPieces.Values.SelectMany(v => v).ToHashSet();
        Assert.All(listed, id => Assert.NotNull(DecorCatalog.Find(id)));
        Assert.Empty(batch.Except(listed)); // nenhuma peça nova fica só no pincel
        Assert.Equal(
            batch.Concat(DecorCatalog.Batch2().Concat(DecorCatalog.Batch3()).Concat(DecorCatalog.Batch4()).Concat(DecorCatalog.Batch5()).Concat(DecorCatalog.Acervo()).Concat(DecorCatalog.Library()).Select(r => r.Id)).Order(),
            MapCatalog.ExtraBrushGroups.SelectMany(g => g.Brushes).Select(b => b.Id).Order());
        Assert.All(DecorCatalog.Batch2().Concat(DecorCatalog.Batch3()).Concat(DecorCatalog.Batch4()).Concat(DecorCatalog.Batch5()).Concat(DecorCatalog.Acervo()), r => Assert.True(r.Parts[0].Art.Count >= 3, r.Id));

        var appeared = new HashSet<string>();
        foreach (var model in FurnishingModels.All)
            for (var seed = 1; seed <= 25; seed++)
            {
                var sketch = Square();
                var report = Furnisher.Run(sketch, seed, null, model);
                Assert.Empty(report.Errors);
                appeared.UnionWith(sketch.Items.Select(i => i.Prop).OfType<string>().Where(batch.Contains));
            }
        Assert.True(appeared.Count >= 15, $"só {appeared.Count}: {string.Join(' ', appeared.Order())}");
    }

    [Fact]
    public void OAcervoCarregaComNomesUnicosEAcentosInteiros()
    {
        var acervo = DecorCatalog.Acervo();

        Assert.True(acervo.Count >= 1000, $"só {acervo.Count}");
        // "Ã" maiúsculo e U+FFFD são a marca de um arquivo lido com a codificação errada.
        Assert.DoesNotContain(acervo, r => r.Name.Contains('Ã') || r.Name.Contains('�'));
        var byName = DecorCatalog.All.ToLookup(r => r.Name, StringComparer.OrdinalIgnoreCase);
        Assert.All(acervo, r => Assert.Single(byName[r.Name]));
        Assert.All(DecorCatalog.AcervoThemes.SelectMany(t => t), id => Assert.NotNull(DecorCatalog.Find(id)));
    }

    [Fact]
    public void ABibliotecaCompletaEntraSoComoPincelECadaImagemUmaVez()
    {
        var library = DecorCatalog.Library();
        var art = library.SelectMany(r => r.Parts[0].Art).Select(a => a.File).ToList();

        Assert.True(art.Count > 60_000, $"só {art.Count}");
        Assert.Equal(art.Count, art.Distinct().Count());
        var listed = DecorRoomPainter.ExtraPieces.Values.SelectMany(v => v).ToHashSet();
        Assert.DoesNotContain(library, r => r.Solid || listed.Contains(r.Id));
        var byName = DecorCatalog.All.ToLookup(r => r.Name, StringComparer.OrdinalIgnoreCase);
        Assert.All(library, r => Assert.Single(byName[r.Name]));
    }

    [Fact]
    public void PlantaSaiVerdeNasCoresChapadas()
    {
        var sketch = Square();
        sketch.AddItem(new SketchItem(Tile.Decor, 8, 8, Prop: "bush"));
        sketch.AddItem(new SketchItem(Tile.Decor, 14, 14, Prop: "market-stall"));

        var pieces = PlacementEngine.Arrange(sketch, new PlacementOptions()).Pieces.OfType<DecorPiece>().ToList();

        Assert.All(pieces.Single(p => p.Sources[0].Prop == "bush").Flat,
            f => Assert.True(f.Role is FlatRole.Plant or FlatRole.PlantShade));
        Assert.DoesNotContain(pieces.Single(p => p.Sources[0].Prop == "market-stall").Flat,
            f => f.Role is FlatRole.Plant or FlatRole.PlantShade);
    }

    [Fact]
    public void NoJardimOMobiliarPlanta()
    {
        for (var seed = 1; seed <= 10; seed++)
        {
            var sketch = Square();

            Furnisher.Furnish(sketch, seed, FurnishingModels.Named("Jardim"));

            var props = sketch.Items.Where(i => i.Type == Tile.Decor).Select(i => i.Prop!).ToList();
            Assert.True(props.Count(Plants.Contains) >= 8, $"semente {seed}: {string.Join(' ', props)}");
            Assert.DoesNotContain(props, p => p is "wall-torch" or "cobweb" or "rubble" or "bed");
        }
    }

    [Fact]
    public void NaCidadeHaPracaFeiraEEstandartesNaRuaSemTochas()
    {
        var all = new HashSet<string>();
        for (var seed = 1; seed <= 10; seed++)
        {
            var sketch = new FreeSketch(60, 30);
            sketch.Draw([new(3, 3), new(21, 3), new(21, 19), new(3, 19), new(3, 3.5)], 3, StrokeKind.Room);
            sketch.Draw([new(40, 3), new(56, 3), new(56, 17), new(40, 17), new(40, 3.5)], 3, StrokeKind.Room);
            sketch.Draw([new(21, 10), new(40, 10)], 3, StrokeKind.Corridor);

            var report = Furnisher.Run(sketch, seed, null, FurnishingModels.Named("Cidade"));

            Assert.Empty(report.Errors);
            Assert.Contains(report.Rooms, r => r.Theme == DecorTheme.Plaza);
            Assert.Contains(report.Rooms, r => r.Theme == DecorTheme.Market);
            Assert.DoesNotContain(sketch.Items, i => i.Prop is "wall-torch" or "sconce" or "cobweb");
            all.UnionWith(sketch.Items.Select(i => i.Prop).OfType<string>());
        }
        Assert.Superset(new HashSet<string> { "city-banner", "pennant", "bunting", "market-stall", "lamp-post", "bench-park" }, all);
    }

    private static FreeSketch Square()
    {
        var sketch = new FreeSketch(24, 24);
        sketch.Draw([new(3, 3), new(20, 3), new(20, 20), new(3, 20), new(3, 3.5)], 3, StrokeKind.Room);
        return sketch;
    }
}