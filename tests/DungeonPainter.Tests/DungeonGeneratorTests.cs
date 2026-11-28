using DungeonPainter.Core;

namespace DungeonPainter.Tests;

public class DungeonGeneratorTests
{
    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 50).Select(s => new object[] { s });

    [Fact]
    public void MesmaSementeGeraOMesmoMapa()
    {
        var a = AsciiRenderer.Render(DungeonGenerator.Generate(1234));
        var b = AsciiRenderer.Render(DungeonGenerator.Generate(1234));

        Assert.Equal(a, b);
    }

    [Fact]
    public void SementesDiferentesGeramMapasDiferentes()
    {
        var a = AsciiRenderer.Render(DungeonGenerator.Generate(1));
        var b = AsciiRenderer.Render(DungeonGenerator.Generate(2));

        Assert.NotEqual(a, b);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TodaCelulaAndavelEhAlcancavelDaEntrada(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed);
        var dist = dungeon.DistancesFrom(dungeon.Entrance);

        for (var y = 0; y < dungeon.Height; y++)
            for (var x = 0; x < dungeon.Width; x++)
                if (dungeon.IsWalkable(x, y))
                    Assert.True(dist[x, y] >= 0, $"Célula ({x},{y}) isolada na semente {seed}.");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void SalasFicamDentroDoMapaENaoSeSobrepoem(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed);

        Assert.NotEmpty(dungeon.Rooms);
        foreach (var room in dungeon.Rooms)
        {
            Assert.True(room.X >= 1 && room.Y >= 1, "Sala encostada na borda.");
            Assert.True(room.Right <= dungeon.Width - 2 && room.Bottom <= dungeon.Height - 2, "Sala encostada na borda.");
        }

        for (var i = 0; i < dungeon.Rooms.Count; i++)
        {
            for (var j = i + 1; j < dungeon.Rooms.Count; j++)
            {
                Room a = dungeon.Rooms[i], b = dungeon.Rooms[j];
                var overlap = a.X <= b.Right && b.X <= a.Right && a.Y <= b.Bottom && b.Y <= a.Bottom;
                Assert.False(overlap, $"Salas {i} e {j} se sobrepõem na semente {seed}.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TemEntradaESaidaEmLugaresDiferentes(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed);

        Assert.Equal(Tile.Entrance, dungeon[dungeon.Entrance]);
        Assert.Equal(Tile.Exit, dungeon[dungeon.Exit]);
        Assert.NotEqual(dungeon.Entrance, dungeon.Exit);
    }

    public static IEnumerable<object[]> SementesPorFormato =>
        from seed in Enumerable.Range(1, 50)
        from shape in Enumerable.Range(0, Formatos.Length)
        select new object[] { seed, shape };

    private static readonly GeneratorOptions[] Formatos =
    [
        new(),
        new() { Width = 80, Height = 50, MinLeafSize = 8 },
        new() { MinLeafSize = 6, ExtraCorridorChance = 1 },
        new() { Width = 100, Height = 12 },
    ];

    [Theory]
    [MemberData(nameof(SementesPorFormato))]
    public void NenhumCorredorFormaPassagemComDuasCelulasDeLargura(int seed, int shape)
    {
        var dungeon = DungeonGenerator.Generate(seed, Formatos[shape]);

        // Um bloco 2x2 totalmente andável só pode existir dentro de uma sala.
        for (var y = 0; y < dungeon.Height - 1; y++)
        {
            for (var x = 0; x < dungeon.Width - 1; x++)
            {
                Tile[] block = [dungeon[x, y], dungeon[x + 1, y], dungeon[x, y + 1], dungeon[x + 1, y + 1]];
                if (block.Any(t => t == Tile.Wall)) continue;
                Assert.False(
                    block.Any(t => t is Tile.Corridor or Tile.Door or Tile.Trap),
                    $"Passagem larga em ({x},{y}), semente {seed}, formato {shape}.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(SementesPorFormato))]
    public void DesviosNaoDeixamCelulasIsoladas(int seed, int shape)
    {
        var dungeon = DungeonGenerator.Generate(seed, Formatos[shape]);
        var dist = dungeon.DistancesFrom(dungeon.Entrance);

        for (var y = 0; y < dungeon.Height; y++)
            for (var x = 0; x < dungeon.Width; x++)
                if (dungeon.IsWalkable(x, y))
                    Assert.True(dist[x, y] >= 0, $"Célula ({x},{y}) isolada, semente {seed}, formato {shape}.");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void MapaDeUmaSalaSoTambemTemSaida(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed, new GeneratorOptions { Width = 12, Height = 12 });

        var room = Assert.Single(dungeon.Rooms);
        Assert.NotEqual(dungeon.Entrance, dungeon.Exit);
        Assert.Equal(Tile.Entrance, dungeon[dungeon.Entrance]);
        Assert.Equal(Tile.Exit, dungeon[dungeon.Exit]);
        Assert.InRange(dungeon.Exit.X, room.X, room.Right);
        Assert.InRange(dungeon.Exit.Y, room.Y, room.Bottom);
    }

    [Fact]
    public void OpcoesInvalidasSaoRecusadas()
    {
        Assert.Throws<ArgumentException>(() =>
            DungeonGenerator.Generate(1, new GeneratorOptions { MinLeafSize = 4, MinRoomSize = 4 }));
        Assert.Throws<ArgumentException>(() =>
            DungeonGenerator.Generate(1, new GeneratorOptions { Width = 5 }));
    }

    [Fact]
    public void PngTemAssinaturaETamanhoCertos()
    {
        var dungeon = DungeonGenerator.Generate(7, new GeneratorOptions { Width = 30, Height = 20 });
        using var stream = new MemoryStream();

        PngRenderer.Save(dungeon, stream, cellSize: 16);
        var bytes = stream.ToArray();

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, bytes[..8]);
        Assert.Equal(30 * 16, (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19]);
        Assert.Equal(20 * 16, (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23]);
    }
}
