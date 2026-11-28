namespace DungeonPainter.Core;

/// <summary>Como um tipo de armadilha se comporta: como se une, gira e encaixa.</summary>
public enum TrapBehavior
{
    /// <summary>Uma peça solta, sem regras próprias.</summary>
    Single,

    /// <summary>Poça de líquido (lava, ácido).</summary>
    Pool,
    SpikePit,
    Fire,
    Gas,
    Lightning,

    /// <summary>Outro que se alastra, carimbado ao longo da área.</summary>
    Stamps,

    /// <summary>Peças miúdas espalhadas (estrepes).</summary>
    Scatter,
    Web,

    /// <summary>Marca no chão que cresce com as vizinhas (runa, explosão).</summary>
    Mark,

    /// <summary>Rede: como a marca, mas fica por cima do que é rente ao chão.</summary>
    Net,
    OpenPit,
    LadderPit,
    Trapdoor,

    /// <summary>Barra com espinhos: cerca que segue o desenho.</summary>
    Fence,

    /// <summary>Grade de ferro.</summary>
    Grate,
    Barricade,
    Guillotine,

    /// <summary>Presa na parede, atirando para o lado livre.</summary>
    Crossbow,
    FishTrap,
    RatTrap,
    HuntingTrap,
    Plant,

    /// <summary>Marcador do mestre: nunca gira nem se une.</summary>
    Marker,

    /// <summary>Imagem do usuário: nunca gira, se une ou muda de tamanho.</summary>
    Custom,
}

/// <summary>Um tipo de armadilha: o nome, o comportamento e a arte (null = cores chapadas).</summary>
public sealed record TrapProfile(string Name, TrapBehavior Behavior, TrapArt? Art = null);

public static class TrapProfiles
{
    private static readonly Dictionary<string, TrapBehavior> Catalog = new(StringComparer.Ordinal)
    {
        ["Lava"] = TrapBehavior.Pool,
        ["Ácido"] = TrapBehavior.Pool,
        ["Fogo"] = TrapBehavior.Fire,
        ["Espinhos"] = TrapBehavior.SpikePit,
        ["Gás venenoso"] = TrapBehavior.Gas,
        ["Raio"] = TrapBehavior.Lightning,
        ["Runa mágica"] = TrapBehavior.Mark,
        ["Explosão"] = TrapBehavior.Mark,
        ["Besta"] = TrapBehavior.Crossbow,
        ["Guilhotina"] = TrapBehavior.Guillotine,
        ["Barra com espinhos"] = TrapBehavior.Fence,
        ["Grade de ferro"] = TrapBehavior.Grate,
        ["Barricada de estacas"] = TrapBehavior.Barricade,
        ["Estrepes"] = TrapBehavior.Scatter,
        ["Teia de aranha"] = TrapBehavior.Web,
        ["Planta carnívora"] = TrapBehavior.Plant,
        ["Rede"] = TrapBehavior.Net,
        ["Covo de pesca"] = TrapBehavior.FishTrap,
        ["Ratoeira grande"] = TrapBehavior.RatTrap,
        ["Ratoeira pequena"] = TrapBehavior.RatTrap,
        ["Armadilha de caça"] = TrapBehavior.HuntingTrap,
        ["Armadilha enferrujada"] = TrapBehavior.HuntingTrap,
        ["Alçapão de madeira"] = TrapBehavior.Trapdoor,
        ["Fosso aberto (metal)"] = TrapBehavior.OpenPit,
        ["Fosso aberto (madeira)"] = TrapBehavior.OpenPit,
        ["Fosso com escada"] = TrapBehavior.LadderPit,
        ["X vermelho (bem visível)"] = TrapBehavior.Marker,
        [MapCatalog.CustomTrap] = TrapBehavior.Custom,
    };

    public static bool IsCatalogName(string name) => Catalog.ContainsKey(name);

    /// <summary>Um tipo do catálogo se comporta pelo nome; um desconhecido, pelo jeito da arte.</summary>
    public static TrapBehavior BehaviorOf(string name, TrapArt? art) =>
        Catalog.TryGetValue(name, out var behavior) ? behavior : FromArt(art);

    /// <summary>O tipo do catálogo, sem arte: o que a tela de desenho usa. Null se o nome não existir.</summary>
    public static TrapProfile? Named(string name) =>
        Catalog.TryGetValue(name, out var behavior) ? new TrapProfile(name, behavior) : null;

    private static TrapBehavior FromArt(TrapArt? art) => art switch
    {
        null => TrapBehavior.Single,
        { Layout: TrapLayout.Pool } => TrapBehavior.Pool,
        { Layout: TrapLayout.SpikePit } => TrapBehavior.SpikePit,
        { Layout: TrapLayout.MetalPit or TrapLayout.WoodPit } => TrapBehavior.OpenPit,
        { Spreads: false } => TrapBehavior.Single,
        { Layout: TrapLayout.Fit } => TrapBehavior.Mark,
        { Layout: TrapLayout.Scatter } => TrapBehavior.Scatter,
        _ => TrapBehavior.Stamps,
    };
}
