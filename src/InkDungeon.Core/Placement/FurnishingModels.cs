using InkDungeon.Core.Generation;

namespace InkDungeon.Core;

/// <summary>
/// O ambiente que o mobiliador deve entender: que salas existem ali e, com isso, que móveis.
/// Para um ambiente novo, acrescente um item em <see cref="FurnishingModels.All"/>.
/// </summary>
/// <param name="Name">O mesmo nome do tipo de terreno em <see cref="MapCatalog.Presets"/>.</param>
/// <param name="Layout">Decide o desgaste, as luzes e os limites de repetição.</param>
/// <param name="Summary">As salas típicas, para mostrar na janela.</param>
public sealed record FurnishingModel(string Name, LayoutStyle Layout, string Summary)
{
    /// <summary>Salas que não podem faltar: vão para as maiores que comportam, nesta ordem.</summary>
    internal DecorTheme[] Main { get; init; } = [];

    /// <summary>O sorteio das outras salas, com o peso de cada uma.</summary>
    internal (DecorTheme Theme, double Weight)[] Rooms { get; init; } = [];

    /// <summary>Fora do sorteio, mas aceitas quando o gerador planejou a sala para isso.</summary>
    internal DecorTheme[] Also { get; init; } = [];

    /// <summary>
    /// Só ao ar livre: o móvel que enfeita as ruas e alamedas no lugar das tochas. As salas ali não
    /// têm desgaste nem luz de parede.
    /// </summary>
    internal string? HallDecor { get; init; }

    /// <summary>Salas de contorno irregular continuam sendo toca ou gruta; em construções, não.</summary>
    internal bool KeepsNaturalRooms =>
        HallDecor is null && Layout is LayoutStyle.Dungeon or LayoutStyle.Ruins or LayoutStyle.Cave;

    // O que vem da forma do mapa (pátio, cruzamento, nave...) ou do desenho (monte de baús) vale em todos.
    private static readonly DecorTheme[] Anywhere =
    [
        DecorTheme.None, DecorTheme.Courtyard, DecorTheme.Crossroads, DecorTheme.Vestibule, DecorTheme.Nave,
        DecorTheme.Rotunda, DecorTheme.TreasureVault,
    ];

    internal bool Accepts(DecorTheme theme) =>
        Anywhere.Contains(theme) || Main.Contains(theme) || Also.Contains(theme) || Rooms.Any(r => r.Theme == theme);

    public override string ToString() => Name;
}

/// <summary>Um modelo para cada tipo de terreno que o programa já tem.</summary>
public static class FurnishingModels
{
    private static readonly (DecorTheme, double)[] DungeonRooms =
    [
        (DecorTheme.Storeroom, 20), (DecorTheme.Quarters, 20), (DecorTheme.Prison, 15), (DecorTheme.Armory, 10),
        (DecorTheme.Library, 8), (DecorTheme.GreatHall, 10), (DecorTheme.Crypt, 6), (DecorTheme.GuardPost, 5),
        (DecorTheme.None, 8),
    ];

    private static readonly DecorTheme[] DungeonExtras =
        [DecorTheme.Chapel, DecorTheme.Ritual, DecorTheme.Barracks, DecorTheme.Kitchen];

    public static IReadOnlyList<FurnishingModel> All { get; } =
    [
        new("Masmorra de pedra", LayoutStyle.Dungeon, "celas, alojamentos, depósitos, arsenal e salões")
        {
            Rooms = DungeonRooms, Also = DungeonExtras,
        },
        new("Cripta de ardósia", LayoutStyle.Crypt, "câmaras funerárias, ossários, capela e o túmulo do senhor")
        {
            Main = [DecorTheme.LordTomb],
            Rooms =
            [
                (DecorTheme.Crypt, 55), (DecorTheme.None, 14), (DecorTheme.Ossuary, 14), (DecorTheme.Chapel, 9),
                (DecorTheme.Prison, 5), (DecorTheme.Storeroom, 5),
            ],
        },
        new("Ruínas com musgo", LayoutStyle.Ruins, "o que sobrou de uma masmorra: móveis quebrados e entulho")
        {
            Rooms = DungeonRooms, Also = DungeonExtras,
        },
        new("Templo de arenito", LayoutStyle.Temple, "santuário, capelas, salões, bibliotecas e celas dos monges")
        {
            Main = [DecorTheme.Sanctuary],
            Rooms =
            [
                (DecorTheme.GreatHall, 18), (DecorTheme.Library, 18), (DecorTheme.Quarters, 15),
                (DecorTheme.Storeroom, 17), (DecorTheme.Chapel, 12), (DecorTheme.Crypt, 10), (DecorTheme.None, 8),
            ],
            Also = [DecorTheme.ThroneRoom],
        },
        new("Fortaleza vulcânica", LayoutStyle.Fortress, "salão, arsenal, alojamentos, guarda, cozinha e prisão")
        {
            Main = [DecorTheme.GreatHall, DecorTheme.Armory],
            Rooms =
            [
                (DecorTheme.Quarters, 30), (DecorTheme.Storeroom, 25), (DecorTheme.Armory, 15),
                (DecorTheme.Kitchen, 10), (DecorTheme.GuardPost, 10), (DecorTheme.Library, 6), (DecorTheme.Prison, 8),
            ],
            Also = [DecorTheme.Barracks, DecorTheme.ThroneRoom, DecorTheme.Chapel],
        },
        new("Porão de tijolos", LayoutStyle.Building, "adegas e depósitos, com cozinha, guarda ou cela")
        {
            Main = [DecorTheme.Storeroom],
            Rooms =
            [
                (DecorTheme.Storeroom, 65), (DecorTheme.Kitchen, 10), (DecorTheme.GuardPost, 8),
                (DecorTheme.Prison, 7), (DecorTheme.None, 10),
            ],
        },
        new("Taverna de madeira", LayoutStyle.Building, "salão da taverna, cozinha, quartos e depósito")
        {
            Main = [DecorTheme.Tavern, DecorTheme.Kitchen],
            Rooms = [(DecorTheme.Bedroom, 55), (DecorTheme.Storeroom, 25), (DecorTheme.Quarters, 12)],
            Also = [DecorTheme.Library],
        },
        new("Caverna natural", LayoutStyle.Cave, "tocas de criaturas e grutas de cogumelos")
        {
            Rooms = [(DecorTheme.CaveLair, 55), (DecorTheme.FungalGrotto, 35), (DecorTheme.None, 10)],
        },
        new("Esgoto", LayoutStyle.Dungeon, "passagens vazias, com depósitos, vigias e celas esquecidas")
        {
            Rooms =
            [
                (DecorTheme.None, 55), (DecorTheme.Storeroom, 25), (DecorTheme.GuardPost, 10), (DecorTheme.Prison, 10),
            ],
        },
        new("Cidade", LayoutStyle.Dungeon, "praças com fonte e flâmulas, feiras com barracas e jardins")
        {
            HallDecor = "city-banner", Main = [DecorTheme.Plaza, DecorTheme.Market],
            Rooms = [(DecorTheme.Market, 35), (DecorTheme.Plaza, 25), (DecorTheme.Garden, 25)],
        },
        new("Vila", LayoutStyle.Village, "dentro das casas: quartos, cozinhas, depósitos e uma ou outra taverna")
        {
            Rooms =
            [
                (DecorTheme.Bedroom, 40), (DecorTheme.Kitchen, 20), (DecorTheme.Storeroom, 12),
                (DecorTheme.Quarters, 12), (DecorTheme.Tavern, 9), (DecorTheme.Library, 7),
            ],
        },
        new("Jardim", LayoutStyle.Dungeon, "árvores, arbustos, flores, bancos e fonte nos maiores")
        {
            HallDecor = "foliage", Main = [DecorTheme.Garden], Rooms = [(DecorTheme.Garden, 1)],
        },
    ];

    /// <summary>O modelo com este nome; null se não houver (terreno personalizado ou cores simples).</summary>
    public static FurnishingModel? Named(string? name) => All.FirstOrDefault(m => m.Name == name);
}
