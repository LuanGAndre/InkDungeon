using InkDungeon.Core;
using InkDungeon.Core.Generation;

namespace InkDungeon.Tests;

public sealed class FurnishingModelTests
{
    [Fact]
    public void CadaTipoDeTerrenoTemOSeuModelo() => Assert.Equal(
        MapCatalog.Presets.Select(p => (p.Name, p.Layout)), FurnishingModels.All.Select(m => (m.Name, m.Layout)));

    public static IEnumerable<object[]> Names => FurnishingModels.All.Select(m => new object[] { m.Name });

    [Theory]
    [MemberData(nameof(Names))]
    public void NumDesenhoAMaoSoAparecemSalasDoAmbiente(string name)
    {
        var model = FurnishingModels.Named(name)!;
        for (var seed = 1; seed <= 12; seed++)
        {
            var report = Furnisher.Run(Rooms(), seed, null, model);

            Assert.Empty(report.Errors);
            Assert.True(report.Added > 0);
            var themes = report.Rooms.Select(r => r.Theme).ToList();
            Assert.All(themes, t => Assert.True(model.Accepts(t), $"{name}, semente {seed}: {t}"));
            Assert.All(model.Main, m => Assert.Contains(m, themes));
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void NoMapaGeradoOAmbienteTambemVale(string name)
    {
        var model = FurnishingModels.Named(name)!;
        for (var seed = 1; seed <= 6; seed++)
        {
            var options = new SketchGeneratorOptions { Style = model.Layout, Furnish = true, Furnishing = model };
            var map = SketchGenerator.Generate(seed, options);
            Assert.Contains(map.Sketch.Items, i => i.Type == Tile.Decor);

            var bare = SketchGenerator.Generate(seed, options with { Furnish = false });
            var hints = GenFurnishing.Hints(bare.Layout, bare.EntranceRoom, bare.ExitRoom);
            var report = Furnisher.Run(bare.Sketch, seed, hints, model);

            Assert.Empty(report.Errors);
            Assert.All(report.Rooms, r => Assert.True(model.Accepts(r.Theme), $"{name}, semente {seed}: {r.Theme}"));
        }
    }

    [Fact]
    public void TavernaEPoraoMobiliamOMesmoDesenhoDeJeitosDiferentes()
    {
        var tavern = Furnisher.Run(Rooms(), 3, null, FurnishingModels.Named("Taverna de madeira"));
        var cellar = Furnisher.Run(Rooms(), 3, null, FurnishingModels.Named("Porão de tijolos"));

        Assert.Contains(tavern.Rooms, r => r.Theme == DecorTheme.Tavern);
        Assert.DoesNotContain(cellar.Rooms, r => r.Theme is DecorTheme.Tavern or DecorTheme.Bedroom);
    }

    [Fact]
    public void ASalaPrincipalNaoESempreAMaior()
    {
        var tavern = FurnishingModels.Named("Taverna de madeira");
        var halls = new HashSet<int>();
        var different = new HashSet<string>();
        for (var seed = 1; seed <= 40; seed++)
        {
            var sketch = Rooms();
            var report = Furnisher.Run(sketch, seed, null, tavern);
            halls.Add(report.Rooms.First(r => r.Theme == DecorTheme.Tavern).Room.Id);
            different.Add(string.Join('|', sketch.Items.Select(i => $"{i.Prop}@{i.X:0.0},{i.Y:0.0}")));
        }

        Assert.True(halls.Count >= 2, "o salão ficou sempre na mesma sala");
        Assert.Equal(40, different.Count);
    }

    // Quatro salas de tamanhos diferentes, ligadas por corredores.
    private static FreeSketch Rooms()
    {
        var sketch = new FreeSketch(60, 40);
        Room(sketch, 3, 3, 21, 17);
        Room(sketch, 28, 3, 40, 13);
        Room(sketch, 46, 3, 56, 11);
        Room(sketch, 28, 22, 38, 30);
        sketch.Draw([new(21, 8), new(28, 8)], 2, StrokeKind.Corridor);
        sketch.Draw([new(40, 7), new(46, 7)], 2, StrokeKind.Corridor);
        sketch.Draw([new(33, 13), new(33, 22)], 2, StrokeKind.Corridor);
        return sketch;
    }

    private static void Room(FreeSketch sketch, int x0, int y0, int x1, int y1) => sketch.Draw(
        [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1), new(x0, y0 + 0.5)], 3, StrokeKind.Room);
}