using DungeonPainter.Core;

namespace DungeonPainter.Tests;

public class EncounterTests
{
    // Tokens falsos, só com o nome: duas pastas e os três tamanhos de área.
    private static readonly TokenInfo[] Pool = new[]
    {
        "Adversaries/Undead/Skeletons/Skeleton_A1_Sword_01.png",
        "Adversaries/Undead/Skeletons/Skeleton_Archer_A1_Bow_01.png",
        "Adversaries/Undead/Skeletons/Skeleton_Horse_A1_Large_Undead_01.png",
        "Creatures/Undead/Ghoul_A1_Medium_Undead_01.png",
        "Creatures/Undead/Boneclaw_A1_Large_Undead_01.png",
        "Creatures/Undead/Nightwalker_A1_Huge_Undead_01.png",
    }.Select(TokenNameParser.Parse).ToArray();

    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 50).Select(s => new object[] { s });

    private static IEnumerable<string> Describe(IEnumerable<Encounter> encounters) =>
        from e in encounters
        from c in e.Creatures
        select $"{e.RoomNumber} {e.IsBoss} {c.Token.RelativePath} {c.X},{c.Y}";

    private static IReadOnlyList<Encounter> Generate(int seed, double chance = 1, IReadOnlyList<TokenInfo>? pool = null) =>
        EncounterGenerator.Generate(DungeonGenerator.Generate(seed), pool ?? Pool, new EncounterOptions { Chance = chance });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void MesmaSementeGeraOsMesmosEncontros(int seed)
    {
        Assert.Equal(Describe(Generate(seed, 0.6)), Describe(Generate(seed, 0.6)));
    }

    [Fact]
    public void OrdemDosTokensNaoMudaOResultado()
    {
        Assert.Equal(Describe(Generate(42)), Describe(Generate(42, pool: Pool.Reverse().ToList())));
    }

    [Fact]
    public void SementesDiferentesGeramEncontrosDiferentes()
    {
        Assert.NotEqual(Describe(Generate(1)), Describe(Generate(2)));
    }

    [Fact]
    public void EncontrosNaoMexemNoMapa()
    {
        var dungeon = DungeonGenerator.Generate(42);
        var before = AsciiRenderer.Render(dungeon);

        EncounterGenerator.Generate(dungeon, Pool);

        Assert.Equal(before, AsciiRenderer.Render(dungeon));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void AreaDasCriaturasFicaDentroDaSalaEmPisoLivre(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed);
        var encounters = EncounterGenerator.Generate(dungeon, Pool, new EncounterOptions { Chance = 1 });
        var occupied = new HashSet<Point>();

        Assert.NotEmpty(encounters);
        foreach (var encounter in encounters)
        {
            Assert.Same(dungeon.Rooms[encounter.RoomNumber - 1], encounter.Room);
            foreach (var creature in encounter.Creatures)
            {
                for (var dy = 0; dy < creature.Token.Footprint; dy++)
                {
                    for (var dx = 0; dx < creature.Token.Footprint; dx++)
                    {
                        var cell = new Point(creature.X + dx, creature.Y + dy);
                        Assert.True(encounter.Room.Contains(cell), $"Fora da sala, semente {seed}.");
                        Assert.Equal(Tile.Floor, dungeon[cell]);
                        Assert.True(occupied.Add(cell), $"Criaturas sobrepostas, semente {seed}.");
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void SalaDaEntradaFicaVaziaEAsOutrasTemDeUmAQuatroDaMesmaPasta(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed);
        var encounters = EncounterGenerator.Generate(dungeon, Pool, new EncounterOptions { Chance = 1 });

        // Com chance 1, toda sala menos a da entrada tem encontro.
        Assert.Equal(dungeon.Rooms.Count - 1, encounters.Count);
        foreach (var encounter in encounters)
        {
            Assert.False(encounter.Room.Contains(dungeon.Entrance));
            Assert.InRange(encounter.Creatures.Count, 1, 4);
            Assert.Single(encounter.Creatures.Select(c => c.Token.GroupPath).Distinct());
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void SalaDaSaidaTemOMaiorChefeQueCabe(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed);
        var encounters = EncounterGenerator.Generate(dungeon, Pool, new EncounterOptions { Chance = 0.01 });

        var boss = Assert.Single(encounters, e => e.IsBoss);
        Assert.True(boss.Room.Contains(dungeon.Exit));
        var creature = Assert.Single(boss.Creatures);

        // Maior área livre quadrada da sala, até 3.
        var largest = new[] { 3, 2, 1 }.First(side =>
            Enumerable.Range(boss.Room.X, boss.Room.Width - side + 1).Any(x =>
                Enumerable.Range(boss.Room.Y, boss.Room.Height - side + 1).Any(y =>
                    Enumerable.Range(0, side * side).All(i => dungeon[x + i % side, y + i / side] == Tile.Floor))));
        Assert.Equal(largest, creature.Token.Footprint);
    }

    [Fact]
    public void ChanceZeroNaoGeraNada()
    {
        Assert.Empty(Generate(42, chance: 0));
    }

    [Fact]
    public void ChanceControlaAQuantidadeDeEncontros()
    {
        int Count(double chance) => Enumerable.Range(1, 100).Sum(s => Generate(s, chance).Count(e => !e.IsBoss));

        var half = Count(0.5);
        Assert.InRange(half, Count(1) * 0.45, Count(1) * 0.55);
    }

    [Fact]
    public void PoolSoDeCriaturasQueNaoCabemNaoGeraNada()
    {
        var huge = new[] { TokenNameParser.Parse("Creatures/Undead/Nightwalker_A1_Huge_Undead_01.png") };
        var dungeon = DungeonGenerator.Generate(1, new GeneratorOptions { MinLeafSize = 6, MinRoomSize = 3 });

        var encounters = EncounterGenerator.Generate(dungeon, huge, new EncounterOptions { Chance = 1 });

        Assert.All(encounters, e => Assert.True(e.Room.Width >= 3 && e.Room.Height >= 3));
        Assert.Empty(EncounterGenerator.Generate(dungeon, [], new EncounterOptions { Chance = 1 }));
    }

    [Fact]
    public void MapaDeUmaSalaSoNaoTemEncontro()
    {
        var dungeon = DungeonGenerator.Generate(3, new GeneratorOptions { Width = 12, Height = 12 });

        Assert.Empty(EncounterGenerator.Generate(dungeon, Pool, new EncounterOptions { Chance = 1 }));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public void ChanceForaDoIntervaloEhRecusada(double chance)
    {
        Assert.Throws<ArgumentException>(() => Generate(1, chance));
    }

    [Fact]
    public void RelatorioListaTodasAsSalas()
    {
        var dungeon = DungeonGenerator.Generate(42);
        var report = EncounterReport.Render(dungeon, EncounterGenerator.Generate(dungeon, Pool));

        for (var i = 1; i <= dungeon.Rooms.Count; i++)
            Assert.Contains($"Sala {i}:", report);
        Assert.Contains("[entrada]", report);
        Assert.Contains("CHEFE: 1x ", report);
    }
}
