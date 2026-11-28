namespace DungeonPainter.Core;

/// <summary>
/// A arte de um baú: o arquivo do catálogo (vazio no estilo sem arte) e o que se vê dele, em quadrados
/// a partir do centro da imagem (200 pixels por quadrado). A frente, com a fechadura, é o lado de baixo.
/// </summary>
internal sealed record TreasureChestArt(string File, double Left, double Right, double Back, double Front)
{
    public double Width => Left + Right;
    public double Depth => Back + Front;

    /// <summary>Do centro da imagem até o centro do que se vê, sem girar.</summary>
    public Vec2 Offset => new((Right - Left) / 2, (Front - Back) / 2);
}

/// <summary>O que uma escolha de baú usa em cada papel.</summary>
/// <param name="Single">Um baú sozinho (ou numa fileira).</param>
/// <param name="Pair">Dois baús viram este, bem maior.</param>
/// <param name="Shallow">O baú maior onde falta fundo, como num corredor de 1 quadrado.</param>
/// <param name="Main">De três em diante: o baú aberto no meio do ouro.</param>
/// <param name="Sides">Os baús menores em volta, na ordem em que aparecem.</param>
internal sealed record TreasureChestFamily(
    TreasureChestArt Single, TreasureChestArt Pair, TreasureChestArt Shallow, TreasureChestArt Main, IReadOnlyList<TreasureChestArt> Sides)
{
    /// <summary>"Losango dourado": sem arte, só as cores chapadas.</summary>
    public bool Diamond { get; init; }

    /// <summary>No par, umas moedas caídas na frente (o baú com ouro).</summary>
    public bool LooseCoins { get; init; }

    /// <summary>A largura de um baú sozinho. A arte natural (0,65 a 0,72) some no mapa.</summary>
    public double SingleWidth { get; init; } = 0.8;

    /// <summary>A escala de um baú sozinho sobre o tamanho natural da arte.</summary>
    public double SingleScale => SingleWidth / Single.Width;
}

/// <summary>Uma imagem de ouro: o arquivo, o lado maior em quadrados e onde há ouro nela.</summary>
/// <param name="Cover">Discos (deslocamento, raio) na escala 1, sem girar.</param>
internal sealed record TreasureGoldArt(string File, int Cells, params (Vec2 Offset, double Radius)[] Cover);

/// <summary>
/// Os arquivos da arte dos tesouros, como caminhos do catálogo ("1|" parte de !Core_Settlements). Quem
/// não existir na pasta do usuário é pintado em cor chapada ou fica de fora.
/// </summary>
internal static class TreasureArt
{
    private const string Chests = "1|Decor/Storage/Chests/";
    private const string TreasureChests = Chests + "Treasure_Chests/";
    private const string Treasure = "1|Clutter/Treasure/";
    private const string Piles = Treasure + "Treasure_Piles/";
    private const string Coins = Treasure + "Coins/Coin_Piles/";
    private const string EdgeCoins = Coins + "Coin_Piles_Edge/";

    // ---------- Baús (medidas conferidas no recorte de cada arte) ----------

    private static TreasureChestArt Closed(string file) => new(file, 0.325, 0.325, 0.215, 0.215);
    private static TreasureChestArt Open(string file) => new(file, 0.325, 0.325, 0.315, 0.340);

    private static readonly TreasureChestArt AshenGoldA1 = Open(TreasureChests + "Treasure_Chest_Wood_Ashen_A1_Coins_Gold_1x1.png");
    private static readonly TreasureChestArt AshenGoldA2 = Open(TreasureChests + "Treasure_Chest_Wood_Ashen_A2_Coins_Gold_1x1.png");
    // Os baús fechados: tampa chata, duas ferragens e a fechadura na frente. O abaulado de três aros
    // lia como um barrilzinho, ainda mais virado de lado ou crescido; estes leem como baú em qualquer
    // giro. O comprido é o "baú maior" e, por ser raso, o que cabe num corredor sem tampá-lo.
    private static readonly TreasureChestArt FlatClosed = new(Chests + "Chest_Wood_Ashen_E_1x1.png", 0.385, 0.385, 0.210, 0.200);
    private static readonly TreasureChestArt LongClosed = new(Chests + "Chest_Wood_Ashen_F_1x1.png", 0.480, 0.475, 0.235, 0.230);
    private static readonly TreasureChestArt DarkSmall = new(Chests + "Chest_Wood_Dark_A_1x1.png", 0.360, 0.355, 0.235, 0.235);
    private static readonly TreasureChestArt DarkBig = new(Chests + "Chest_Wood_Dark_B_1x1.png", 0.395, 0.395, 0.225, 0.220);
    private static readonly TreasureChestArt DarkClosed = Closed(TreasureChests + "Treasure_Chest_Wood_Dark_A1_1x1.png");
    private static readonly TreasureChestArt DarkGoldA1 = Open(TreasureChests + "Treasure_Chest_Wood_Dark_A1_Coins_Gold_1x1.png");
    private static readonly TreasureChestArt DarkGoldA2 = Open(TreasureChests + "Treasure_Chest_Wood_Dark_A2_Coins_Gold_1x1.png");

    /// <summary>O losango ocupa um quadrado; é desenhado dentro dele.</summary>
    private static readonly TreasureChestArt Rhombus = new("", 0.35, 0.35, 0.35, 0.35);

    private static readonly TreasureChestFamily Gold =
        new(AshenGoldA1, AshenGoldA2, LongClosed, AshenGoldA2, [AshenGoldA1, FlatClosed]) { LooseCoins = true };

    private static readonly TreasureChestFamily ClosedFamily =
        new(FlatClosed, LongClosed, LongClosed, AshenGoldA2, [FlatClosed, AshenGoldA1]);

    private static readonly TreasureChestFamily Dark =
        new(DarkSmall, DarkBig, DarkBig, DarkGoldA2, [DarkClosed, DarkGoldA1]);

    private static readonly TreasureChestFamily Diamonds =
        new(Rhombus, Rhombus, Rhombus, Rhombus, [Rhombus]) { Diamond = true, SingleWidth = 0.72 };

    /// <summary>A família de um nome de <see cref="MapCatalog.Treasures"/>; um desconhecido vale o primeiro.</summary>
    public static TreasureChestFamily FamilyOf(string style) => style switch
    {
        "Baú fechado" => ClosedFamily,
        "Baú de madeira escura" => Dark,
        "Losango dourado" => Diamonds,
        _ => Gold,
    };

    // ---------- Ouro ----------

    private static (Vec2, double)[] Disc(double radius) => [(Vec2.Zero, radius)];

    // Camas grandes: o lado é o da imagem; o conteúdo mede 1,95 e 2,55.
    public const double Bed2Size = 1.95, Bed3Size = 2.55;
    public static readonly TreasureGoldArt Bed2 = new(Piles + "Treasure_Pile_Gold_A29_2x2.png", 2, Disc(0.86));
    public static readonly TreasureGoldArt Bed3 = new(Piles + "Treasure_Pile_Gold_A30_3x3.png", 3, Disc(1.08));
    public static readonly TreasureGoldArt Coins2 = new(Coins + "Coin_Pile_Gold_A42_2x2.png", 2, Disc(0.86));

    /// <summary>Montes com joias, um onde havia cada baú.</summary>
    public static readonly IReadOnlyList<TreasureGoldArt> JewelHeaps = new[] { "A17", "A19", "A21", "A24", "A26" }
        .Select(n => new TreasureGoldArt(Piles + $"Treasure_Pile_Gold_{n}_1x1.png", 1, Disc(0.4))).ToList();

    /// <summary>Montes densos só de moedas, para o miolo e as emendas.</summary>
    public static readonly IReadOnlyList<TreasureGoldArt> CoinHeaps = new[] { "A33", "A35", "A36", "A39" }
        .Select(n => new TreasureGoldArt(Coins + $"Coin_Pile_Gold_{n}_1x1.png", 1, Disc(0.4))).ToList();

    /// <summary>Moedas espalhadas na beirada (não contam como chão coberto).</summary>
    public static readonly IReadOnlyList<TreasureGoldArt> Sprinkles = new[] { "A22", "A27", "A28", "A29" }
        .Select(n => new TreasureGoldArt(Coins + $"Coin_Pile_Gold_{n}_1x1.png", 1)).ToList();

    /// <summary>Umas poucas moedas caídas na frente de um baú aberto.</summary>
    public static readonly IReadOnlyList<TreasureGoldArt> LooseCoins = new[] { "A13", "A16", "A12", "A6" }
        .Select(n => new TreasureGoldArt(Coins + $"Coin_Pile_Gold_{n}_1x1.png", 1)).ToList();

    /// <summary>O ouro que transborda do baú grande.</summary>
    public static readonly TreasureGoldArt Spill = new(Coins + "Coin_Pile_Gold_A24_1x1.png", 1, Disc(0.2));

    // Montes encostados na parede: a borda reta é o topo da imagem (vai na parede), com pontas finas.
    private static readonly (Vec2, double)[] EdgeCover =
        [(new Vec2(0, -0.22), 0.45), (new Vec2(-0.5, -0.33), 0.24), (new Vec2(0.5, -0.33), 0.24)];

    public static readonly TreasureGoldArt WallPile = new(EdgeCoins + "Coin_Pile_Edge_Gold_A16_2x1.png", 2, EdgeCover);
    public static readonly TreasureGoldArt WallPileB = new(EdgeCoins + "Coin_Pile_Edge_Gold_A17_2x1.png", 2, EdgeCover);

    // ---------- Enfeites ----------

    public static readonly IReadOnlyList<TreasureChestArt> Ingots =
    [
        new(Treasure + "Ingots/Ingot_Piles/Ingot_Pile_Gold_A4_1x1.png", 0.315, 0.320, 0.295, 0.300),
        new(Treasure + "Ingots/Ingot_Piles/Ingot_Pile_Gold_A2_1x1.png", 0.395, 0.390, 0.235, 0.240),
        new(Treasure + "Ingots/Ingot_Piles/Ingot_Pile_Gold_A8_1x1.png", 0.325, 0.325, 0.310, 0.310),
    ];

    public const string Crown = Treasure + "Jewelry/Crowns/Crown_Metal_Gold_E_Red_1x1.png";
    public const string Chalice = Treasure + "Misc/Chalice_Metal_Gold_A_Red_1x1.png";
    public const string Cup = Treasure + "Misc/Cup_Metal_Gold_A_1x1.png";
    public const string Candelabra = Treasure + "Candelabras/Candelabra_Metal_Gold_A1_1x1.png";

    public static readonly IReadOnlyList<string> Gems = new[]
    {
        "Gem_Red_A61", "Gem_Blue1_A25", "Gem_Green_A61", "Gem_Violet_A9", "Gem_Red_A9", "Gem_White_A5",
    }.Select(n => $"{Treasure}Gems/{n}_1x1.png").ToList();

    /// <summary>Todos os arquivos que um tesouro pode pedir, para conferir a pasta da arte.</summary>
    public static IEnumerable<string> Files => new[] { Gold, ClosedFamily, Dark }
        .SelectMany(f => f.Sides.Append(f.Single).Append(f.Pair).Append(f.Shallow).Append(f.Main))
        .Select(a => a.File)
        .Concat(new[] { Bed2, Bed3, Coins2, Spill, WallPile, WallPileB }
            .Concat(JewelHeaps).Concat(CoinHeaps).Concat(Sprinkles).Concat(LooseCoins).Select(g => g.File))
        .Concat(Ingots.Select(i => i.File))
        .Concat([Crown, Chalice, Cup, Candelabra])
        .Concat(Gems)
        .Distinct();
}

/// <summary>Uma imagem de um tesouro: onde, quanto gira, a escala sobre o tamanho natural e a camada.</summary>
/// <param name="Cells">O lado maior da imagem em quadrados, na escala 1.</param>
/// <param name="At">O centro da imagem, em células.</param>
internal readonly record struct TreasureStamp(
    string Art, int Cells, Vec2 At, double AngleDeg, double Scale, PieceLayer Layer)
{
    /// <summary>Posta num aperto: só aparece o que cai no chão.</summary>
    public bool ClipToFloor { get; init; }
}

/// <summary>SplitMix64: o mesmo sorteio em qualquer máquina e em qualquer versão do .NET.</summary>
internal sealed class TreasureRng(ulong seed)
{
    private ulong _state = seed;

    private ulong NextRaw()
    {
        var z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public int Next(int count) => (int)(NextRaw() % (ulong)count);
    public double Unit() => (NextRaw() >> 11) * (1.0 / (1UL << 53));
    public double Range(double min, double max) => min + (max - min) * Unit();
    public T Pick<T>(IReadOnlyList<T> list) => list[Next(list.Count)];

    public List<T> Shuffle<T>(IEnumerable<T> items)
    {
        var list = items.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }
}
