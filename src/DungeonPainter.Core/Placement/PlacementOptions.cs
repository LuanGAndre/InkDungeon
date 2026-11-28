namespace DungeonPainter.Core;

/// <summary>
/// O que o motor precisa saber além do desenho. A tela de desenho e a prévia usam as mesmas opções,
/// e por isso mostram as mesmas peças.
/// </summary>
public sealed record PlacementOptions
{
    /// <summary>Decide os sorteios: o tipo das armadilhas sorteadas e as pequenas variações.</summary>
    public int Seed { get; init; }

    /// <summary>Porta onde um corredor entra numa sala.</summary>
    public bool AutomaticDoors { get; init; } = true;

    /// <summary>Os tipos que as armadilhas sorteadas usam, na ordem do catálogo.</summary>
    public IReadOnlyList<TrapProfile> RandomPool { get; init; } = [];

    /// <summary>O tipo de um nome pintado. Null, ou resposta null: o tipo do catálogo, sem arte.</summary>
    public Func<string, TrapProfile?>? Profiles { get; init; }

    /// <summary>O estilo de baú, um nome de <see cref="MapCatalog.Treasures"/>.</summary>
    public string TreasureStyle { get; init; } = MapCatalog.Treasures[0].Name;

    /// <summary>Metade da espessura da parede escolhida, em células (<see cref="MapCatalog.WallHalf"/>).</summary>
    public double WallHalf { get; init; } = MapCatalog.DefaultWallHalf;

    /// <summary>As opções de uma aparência, sem arte: o que a tela de desenho usa.</summary>
    public static PlacementOptions For(MapStyle style, int seed, bool automaticDoors) => new()
    {
        Seed = seed,
        AutomaticDoors = automaticDoors,
        RandomPool = MapCatalog.RandomTraps(style.Trap).Select(c => TrapProfiles.Named(c.Name)!).ToList(),
        TreasureStyle = style.Treasure,
        WallHalf = MapCatalog.WallHalf(style.Wall),
    };

    /// <summary>O tipo de um nome pintado; null se ninguém o conhece (a armadilha entra no sorteio).</summary>
    internal TrapProfile? ProfileOf(string name) => Profiles?.Invoke(name) ?? TrapProfiles.Named(name);
}
