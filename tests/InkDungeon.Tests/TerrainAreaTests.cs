using InkDungeon.Core;
using SkiaSharp;

namespace InkDungeon.Tests;

public sealed class TerrainAreaTests
{
    [Fact]
    public void OTerrenoValeSoNaSalaOuNoCorredorClicado()
    {
        var sketch = Two();

        Assert.True(sketch.SetTerrain(8, 8, "Esgoto"));

        Assert.Equal("Esgoto", sketch.TerrainAt(5, 5));
        Assert.Null(sketch.TerrainAt(18, 8));  // o corredor ao lado
        Assert.Null(sketch.TerrainAt(32, 8));  // a outra sala

        Assert.True(sketch.SetTerrain(18, 8, "Cripta de ardósia"));

        Assert.Equal("Cripta de ardósia", sketch.TerrainAt(22, 8));
        Assert.Equal("Esgoto", sketch.TerrainAt(8, 8));
        Assert.Null(sketch.TerrainAt(32, 8));
    }

    [Fact]
    public void TrocarETirarNaoAcumulaMarcas()
    {
        var sketch = Two();
        sketch.SetTerrain(8, 8, "Esgoto");

        Assert.False(sketch.SetTerrain(6, 6, "Esgoto")); // já era
        Assert.True(sketch.SetTerrain(6, 6, "Templo de arenito"));
        Assert.Equal("Templo de arenito", Assert.Single(sketch.Terrains).Terrain);
        Assert.True(sketch.SetTerrain(9, 9, null));
        Assert.Empty(sketch.Terrains);
        Assert.False(sketch.SetTerrain(9, 9, null));
        Assert.False(sketch.SetTerrain(2, 35, "Esgoto")); // rocha
    }

    [Fact]
    public void OTerrenoVaiNoArquivoNaCopiaESomeComABorracha()
    {
        var sketch = Two();
        sketch.SetTerrain(8, 8, "Esgoto");

        Assert.Equal(sketch.Terrains, FreeSketch.FromJson(sketch.ToJson()).Terrains);
        Assert.Equal(sketch.Terrains, sketch.Clone().Terrains);
        Assert.Equal("Esgoto", sketch.Styled(OutlineStyle.Tidy).TerrainAt(8, 8));

        sketch.Erase([new(8, 8)], 3);

        Assert.Empty(sketch.Terrains);
    }

    [Fact]
    public void UmAnelDeCorredorNaoLevaASalaQueEleCerca()
    {
        var sketch = new FreeSketch(40, 40);
        sketch.Draw([new(5, 5), new(35, 5), new(35, 35), new(5, 35), new(5, 5)], 2, StrokeKind.Corridor);
        sketch.Draw([new(15, 15), new(25, 15), new(25, 25), new(15, 25), new(15, 15.5)], 3, StrokeKind.Room);

        sketch.SetTerrain(20, 5, "Esgoto");

        Assert.Equal("Esgoto", sketch.TerrainAt(35, 20));
        Assert.Null(sketch.TerrainAt(20, 20));
    }

    [Fact]
    public void OMobiliarUsaOAmbienteDoTerrenoDeCadaSala()
    {
        var sketch = Two();
        sketch.SetTerrain(32, 8, "Taverna de madeira");

        var report = Furnisher.Run(sketch, 5, null, FurnishingModels.Named("Cripta de ardósia"));

        Assert.Empty(report.Errors);
        foreach (var (room, theme, _) in report.Rooms)
        {
            var model = FurnishingModels.Named(room.Heart.X > 25 ? "Taverna de madeira" : "Cripta de ardósia")!;
            Assert.True(model.Accepts(theme), $"{model.Name}: {theme}");
        }
        Assert.Contains(report.Rooms, r => r.Room.Heart.X > 25 && r.Theme == DecorTheme.Tavern);
    }

    [Fact]
    public void NaPreviaComArteSoAAreaMarcadaMuda()
    {
        var folder = Directory.CreateTempSubdirectory("ink-terreno-");
        try
        {
            Tileset Flat(string name, SKColor color)
            {
                var file = Path.Combine(folder.FullName, name + ".png");
                using var bitmap = new SKBitmap(64, 64);
                bitmap.Erase(color);
                using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(file, data.ToArray());
                return Tileset.Create(64, new Dictionary<Tile, string?>
                {
                    [Tile.Floor] = file, [Tile.Corridor] = file,
                }, null, 0, false, [], new Dictionary<string, TrapArt?>());
            }
            var sketch = Two();
            sketch.SetTerrain(8, 8, "Esgoto");

            using var map = DrawingRenderer.Paint(sketch, Flat("mapa", SKColors.Red), new DrawingOptions
            {
                CellSize = 20,
                Terrains = new Dictionary<string, Tileset> { ["Esgoto"] = Flat("esgoto", SKColors.Blue) },
            });

            Assert.Equal(SKColors.Blue, map.Pixels.GetPixel(8 * 20, 8 * 20));
            Assert.Equal(SKColors.Red, map.Pixels.GetPixel(32 * 20, 8 * 20));
            Assert.Equal(SKColors.Red, map.Pixels.GetPixel(18 * 20, 8 * 20));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void NoEsgotoNenhumMovelFicaDentroDaAgua()
    {
        var added = 0;
        for (var seed = 1; seed <= 20; seed++)
        {
            var sketch = Two();
            sketch.SetTerrain(8, 8, "Esgoto");
            using var water = FreeSketch.Inset(
                Assert.Single(sketch.TerrainAreas()).Outline, FreeSketch.ChannelMargin(room: true));

            added += Furnisher.Furnish(sketch, seed, FurnishingModels.Named("Masmorra de pedra"));

            Assert.All(
                sketch.Items.Where(i => i.Type == Tile.Decor),
                i => Assert.False(water.Contains((float)i.X, (float)i.Y), $"semente {seed}: {i.Prop} na água"));
        }
        Assert.True(added > 0);
    }

    // Duas salas ligadas por um corredor reto.
    private static FreeSketch Two()
    {
        var sketch = new FreeSketch(45, 40);
        sketch.Draw([new(3, 3), new(14, 3), new(14, 14), new(3, 14), new(3, 3.5)], 3, StrokeKind.Room);
        sketch.Draw([new(27, 3), new(38, 3), new(38, 14), new(27, 14), new(27, 3.5)], 3, StrokeKind.Room);
        sketch.Draw([new(14, 8), new(27, 8)], 2, StrokeKind.Corridor);
        return sketch;
    }
}