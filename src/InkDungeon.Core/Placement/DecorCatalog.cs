namespace InkDungeon.Core;

/// <summary>Onde um móvel se apoia; decide como ele é encaixado e girado.</summary>
internal enum DecorAnchor
{
    /// <summary>Solto: valem o centro e o giro do objeto.</summary>
    Free,

    /// <summary>As costas na face de dentro da parede.</summary>
    Wall,

    /// <summary>Preso na parede, por cima dela (tocha, estandarte).</summary>
    WallMount,

    /// <summary>Teia: o canto da imagem no canto da sala. O giro do objeto aponta para fora do canto.</summary>
    CornerWeb,
}

/// <summary>O jeito da pegada em cores chapadas.</summary>
internal enum DecorShape
{
    Box, Rounded, Round, Octagon, Blob, Scatter, Web, Torch, Chains, Rug, Bed, Chair, Pew, Shelf,
    Sarcophagus, Altar, Statue, Throne, Cage, Fire, Well, Rack, Banner,
}

/// <summary>
/// Uma imagem da biblioteca e a caixa do que se vê nela (alfa acima de 16), em quadrados e na escala 1:
/// o tamanho e quanto o centro dela foge do centro da imagem.
/// </summary>
internal readonly record struct DecorArt(
    string File, double Width, double Height, double OffsetX = 0, double OffsetY = 0)
{
    /// <summary>Quanto esta variação gira a mais que as outras (as teias têm cantos diferentes).</summary>
    public double Turn { get; init; }

    /// <summary>Tamanho da imagem inteira em quadrados, tirado do nome ("..._2x3.webp").</summary>
    public (double W, double H) Canvas
    {
        get
        {
            var name = Path.GetFileNameWithoutExtension(File);
            var at = name.LastIndexOf('_');
            var parts = at < 0 ? [] : name[(at + 1)..].Split('x');
            return parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h)
                ? (w, h)
                : (1, 1);
        }
    }
}

/// <summary>
/// Uma camada de um móvel: a imagem principal, ou o que vai embaixo (o pedestal de uma estátua) ou em
/// cima (a comida de uma mesa). Variações da mesma camada têm tamanhos parecidos.
/// </summary>
internal sealed record DecorPart(IReadOnlyList<DecorArt> Art)
{
    public double Scale { get; init; } = 1;

    /// <summary>O giro que põe as costas da arte em cima (para a parede).</summary>
    public double Turn { get; init; }

    /// <summary>Um giro a mais só desta camada.</summary>
    public double Angle { get; init; }

    /// <summary>O centro desta camada, no referencial da peça (quadrados; -Y é para as costas).</summary>
    public double Dx { get; init; }

    public double Dy { get; init; }

    /// <summary>Com que frequência a camada aparece (a comida em cima da mesa).</summary>
    public double Chance { get; init; } = 1;

    /// <summary>Peças de pé ganham uma sombra suave.</summary>
    public bool Shadow { get; init; }
}

/// <summary>Um papel de móvel: o que se guarda em <see cref="SketchItem.Prop"/>.</summary>
internal sealed class DecorRole
{
    public required string Id { get; init; }

    /// <summary>O nome que aparece com o mouse em cima.</summary>
    public required string Name { get; init; }

    public required IReadOnlyList<DecorPart> Parts { get; init; }
    public DecorAnchor Anchor { get; init; } = DecorAnchor.Free;
    public PieceLayer Layer { get; init; } = PieceLayer.Object;

    /// <summary>Não dá para atravessar (conta no teste de passagem do mobiliador).</summary>
    public bool Solid { get; init; }

    /// <summary>O mesmo papel pintado em outra camada.</summary>
    public DecorRole In(PieceLayer layer) => new()
    {
        Id = Id, Name = Name, Parts = Parts, Anchor = Anchor, Layer = layer, Solid = Solid, Overlap = Overlap,
        Shape = Shape, Recolor = Recolor, Green = Green,
    };

    /// <summary>Quanto as costas entram na parede, além da face de dentro (quadrados).</summary>
    public double Overlap { get; init; } = 0.03;

    public DecorShape Shape { get; init; } = DecorShape.Box;

    /// <summary>Pedra "Earthy" troca para a cor da parede quando existe o arquivo.</summary>
    public bool Recolor { get; init; }

    /// <summary>Planta: nas cores chapadas sai em verde.</summary>
    public bool Green { get; init; }

    /// <summary>Arte rente ao chão: aparece em baixo das paredes.</summary>
    public bool Flat => Layer == PieceLayer.Decal;

    private (double W, double H)? _max;

    /// <summary>A maior pegada entre as variações, no referencial da peça: é com ela que o mobiliador conta.</summary>
    public (double Width, double Height) MaxSize
    {
        get
        {
            if (_max is { } known) return known;
            double halfW = 0, halfH = 0;
            foreach (var part in Parts)
                foreach (var art in part.Art)
                {
                    var (w, h) = DecorCatalog.PartExtent(part, art);
                    halfW = Math.Max(halfW, Math.Abs(part.Dx) + w / 2);
                    halfH = Math.Max(halfH, Math.Abs(part.Dy) + h / 2);
                }
            _max = (2 * halfW, 2 * halfH);
            return _max.Value;
        }
    }
}

/// <summary>
/// O catálogo de móveis: para cada papel, a arte conferida da biblioteca (só os caminhos; a arte fica
/// na pasta do usuário), o jeito de se apoiar e a camada em que é pintado.
/// </summary>
internal static partial class DecorCatalog
{
    /// <summary>Um papel que o programa não conhece (desenho de uma versão mais nova): um quadrado.</summary>
    public static DecorRole Unknown { get; } = new()
    {
        Id = "", Name = "Móvel", Parts = [], Solid = false,
    };

    private static readonly Dictionary<string, DecorRole> ById = Build().Concat(Outdoor()).Concat(Batch1()).Concat(Batch2()).Concat(Batch3()).Concat(Batch4()).Concat(Batch5()).Concat(Acervo()).Concat(Library()).ToDictionary(r => r.Id, StringComparer.Ordinal);

    public static IReadOnlyCollection<DecorRole> All => ById.Values;

    public static DecorRole? Find(string? id) =>
        id is null ? null
        : id.StartsWith(CustomArt.Prefix, StringComparison.Ordinal) ? CustomArt.Role(id)
        : ById.GetValueOrDefault(id);

    public static DecorRole Get(string id) => ById[id];

    /// <summary>O tamanho de uma camada no referencial da peça (girada, a largura troca com a altura).</summary>
    public static (double Width, double Height) PartExtent(DecorPart part, DecorArt art)
    {
        double w = art.Width * part.Scale, h = art.Height * part.Scale;
        var turn = Math.Abs(Math.IEEERemainder(part.Turn, 180));
        return turn > 45 ? (h, w) : (w, h);
    }

    // ---------- Pastas ----------

    private const string Furniture = "1|Furniture/";
    private const string Storage = "1|Decor/Storage/";
    private const string Lights = "1|Lightsources/";
    private const string Stone = "1|Structures/";
    private const string Burial = "1|Burial_and_Graves/";
    private const string Torture = "1|Decor/Restraints_and_Torture/";
    private const string Rugs = "1|Decor/Rugs_and_Carpets/Rugs/Rectangle/";
    private const string Meals = "1|Clutter/!Arranged_Clutter/Table_Arrangements/";
    private const string Racks = "1|Combat/Weapons/Weapon_Racks/";
    private const string Webs = "3|!Effects/Webs/Cobwebs/";
    private const string Rocks = "3|Mountain/!Wilderness/Decor/Rocks/";
    private const string Fungi = "3|Underdark/!Wilderness/Flora/Mushrooms/";
    private const string Underdark = "3|Underdark/!Wilderness/Decor/";
    private const string Gore = "3|Horror/!Wilderness/";

    private static DecorArt A(string file, double w, double h, double ox = 0, double oy = 0) => new(file, w, h, ox, oy);

    /// <summary>Uma teia: <paramref name="turn"/> leva o canto nativo da imagem para a direção "para fora".</summary>
    private static DecorArt Web(string file, double w, double h, double ox, double oy, double turn) =>
        new(file, w, h, ox, oy) { Turn = turn };

    private const double TopLeft = 135, TopRight = 45, BottomRight = -45, BottomLeft = -135;

    private static DecorPart P(params DecorArt[] art) => new(art);

    private static DecorPart Standing(params DecorArt[] art) => new(art) { Shadow = true };

    private static DecorRole Role(
        string id, string name, DecorShape shape, DecorPart part, bool solid = false,
        DecorAnchor anchor = DecorAnchor.Free, PieceLayer layer = PieceLayer.Object, double overlap = 0.03,
        bool recolor = false) => new()
    {
        Id = id, Name = name, Shape = shape, Parts = [part], Solid = solid, Anchor = anchor, Layer = layer,
        Overlap = overlap, Recolor = recolor,
    };

    private static DecorRole Composite(
        string id, string name, DecorShape shape, DecorPart[] parts, bool solid = true,
        DecorAnchor anchor = DecorAnchor.Free, double overlap = 0.03, bool recolor = false) => new()
    {
        Id = id, Name = name, Shape = shape, Parts = parts, Solid = solid, Anchor = anchor, Overlap = overlap,
        Recolor = recolor,
    };

    private static IEnumerable<DecorRole> Build()
    {
        const PieceLayer Decal = PieceLayer.Decal, Clutter = PieceLayer.Clutter, Veil = PieceLayer.Veil;
        const DecorAnchor Wall = DecorAnchor.Wall, Mount = DecorAnchor.WallMount;

        // ---------- Pedra e ruína ----------
        yield return Role("pillar", "Coluna de pedra", DecorShape.Octagon, Standing(
            A(Stone + "Building/Pillars/Stone/Pillar_Stone_Earthy_C1_1x1.webp", 0.64, 0.64),
            A(Stone + "Building/Pillars/Stone/Pillar_Stone_Earthy_E1_1x1.webp", 0.63, 0.64)),
            solid: true, recolor: true);
        yield return Role("pillar-fallen", "Coluna caída", DecorShape.Rounded, P(
            A(Stone + "Building/Pillars/Stone/Broken/Pillar_Broken_Stone_Earthy_A22_1x3.webp", 0.27, 2.175, 0, -0.013)),
            solid: true, recolor: true);
        yield return Role("rubble", "Entulho", DecorShape.Blob, new DecorPart([
            A(Stone + "Rubble/Rubble_Piles/Stone/Rubble_Pile_Stone_Earthy_A1_1x1.webp", 0.94, 0.89),
            A(Stone + "Rubble/Rubble_Piles/Stone/Rubble_Pile_Stone_Earthy_A2_1x1.webp", 0.83, 0.89)]) { Scale = 0.9 },
            solid: true, layer: Clutter, recolor: true);
        yield return Role("rubble-spill", "Cascalho caído", DecorShape.Scatter, P(
            A(Stone + "Rubble/Rubble_Piles/Stone/Rubble_Pile_Stone_Earthy_E2_2x1.webp", 1.63, 0.76),
            A(Stone + "Rubble/Rubble_Piles/Stone/Rubble_Pile_Stone_Earthy_E11_2x1.webp", 1.77, 0.895, 0, 0.002)),
            anchor: Wall, layer: Clutter, overlap: 0.1, recolor: true);
        yield return Role("pebbles", "Pedregulhos", DecorShape.Scatter, P(
            A(Rocks + "Pebbles/Pebble_Stone_Earthy_A12_2x2.webp", 1.76, 1.69, 0.065, -0.01),
            A(Rocks + "Pebbles/Pebble_Stone_Earthy_A13_2x2.webp", 1.845, 1.54, -0.062, 0.04)),
            layer: Decal, recolor: true);
        yield return Role("pebbles-small", "Pedriscos", DecorShape.Scatter, P(
            A(Rocks + "Pebbles/Pebble_Stone_Earthy_A11_1x1.webp", 0.82, 0.83, 0.025, -0.005)),
            layer: Decal, recolor: true);

        // ---------- Teias ----------
        yield return Role("cobweb", "Teia de canto", DecorShape.Web, P(
            Web(Webs + "Cobweb_White_A4_1x1.webp", 0.49, 0.645, -0.235, -0.168, TopLeft),
            Web(Webs + "Cobweb_White_A2_1x1.webp", 0.63, 0.515, -0.17, -0.222, TopLeft),
            Web(Webs + "Cobweb_White_A6_1x1.webp", 0.56, 0.84, -0.205, -0.075, TopLeft),
            Web(Webs + "Cobweb_White_A8_1x1.webp", 0.86, 0.96, -0.06, 0.02, BottomLeft),
            Web(Webs + "Cobweb_White_A1_1x1.webp", 0.395, 0.845, 0.287, -0.068, TopRight)),
            anchor: DecorAnchor.CornerWeb, layer: Veil);
        yield return Role("cobweb-large", "Teia grande de canto", DecorShape.Web, new DecorPart([
            Web(Webs + "Cobweb_White_A10_2x2.webp", 1.98, 1.855, 0.01, -0.052, TopRight),
            Web(Webs + "Cobweb_White_A9_2x2.webp", 1.985, 1.91, 0.007, -0.025, BottomRight)]) { Scale = 0.8 },
            anchor: DecorAnchor.CornerWeb, layer: Veil);

        // ---------- Luz ----------
        yield return Role("wall-torch", "Tocha na parede", DecorShape.Torch, new DecorPart([
            A(Lights + "Torches_and_Sconces/Lit/Wall_Torch_01_A_Lit_1x1.webp", 0.565, 0.38, 0.087, -0.01)]) { Turn = -90 },
            anchor: Mount, overlap: 0.04);
        yield return Role("sconce", "Arandela acesa", DecorShape.Torch, new DecorPart([
            A(Lights + "Torches_and_Sconces/Lit/Sconce_Orange_A_Lit_1x1.webp", 0.46, 0.405, 0.14, -0.018),
            A(Lights + "Torches_and_Sconces/Lit/Sconce_Orange_B_Lit_1x1.webp", 0.54, 0.485, 0.1, -0.007)]) { Turn = -90 },
            anchor: Mount, overlap: 0.04);
        yield return Role("brazier", "Braseiro", DecorShape.Fire, Standing(
            A(Lights + "Braziers/Lit/Brazier_Metal_Black_C1_Lit_1x1.webp", 0.585, 0.605, 0.002, 0.002)), solid: true);
        yield return Role("brazier-large", "Braseiro grande", DecorShape.Fire, Standing(
            A(Lights + "Braziers/Lit/Brazier_Orange_A_Lit_1x1.webp", 0.92, 0.935, 0, -0.002)) with { Scale = 0.75 },
            solid: true);
        yield return Role("brazier-blue", "Braseiro de fogo azul", DecorShape.Fire, Standing(
            A(Lights + "Braziers/Lit/Brazier_Blue_A_Lit_1x1.webp", 0.92, 0.935, 0, -0.002)) with { Scale = 0.75 },
            solid: true);
        yield return Role("candles", "Velas", DecorShape.Scatter, new DecorPart([
            A(Lights + "Candles/Arranged_Candles/Candles_Yellow_Arranged_A10_1x1.webp", 0.53, 0.61, -0.01, 0.04),
            A(Lights + "Candles/Arranged_Candles/Candles_Yellow_Arranged_A15_1x1.webp", 0.645, 0.415, -0.018, 0.027),
            A(Lights + "Candles/Arranged_Candles/Candles_Yellow_Arranged_A20_1x1.webp", 0.79, 0.305, -0.025, 0.038)])
            { Scale = 0.7 }, layer: Clutter);
        yield return Role("campfire", "Fogueira", DecorShape.Fire, new DecorPart([
            A(Lights + "Campfires_and_Firepits/Campfire_Wood_Dark_Stone_Sandstone_Lit_A1_1x1.webp", 0.97, 0.9)])
            { Scale = 0.85 }, solid: true);

        // ---------- Sepulturas ----------
        DecorArt Lid(string name, double h = 1.965) =>
            A(Burial + $"Sarcophagi/Sarcophagus_Stone_Earthy_{name}_2x3.webp", 0.97, h, 0, h > 1.967 ? 0 : 0.002);
        yield return Role("sarcophagus", "Sarcófago", DecorShape.Sarcophagus, Standing(
            Lid("Lid_D"), Lid("Lid_G"), Lid("Lid_C", 1.97), Lid("Lid_F", 1.97)), solid: true, recolor: true);
        yield return Role("sarcophagus-cracked", "Sarcófago rachado", DecorShape.Sarcophagus, Standing(
            Lid("Lid_Cracked_A1")), solid: true, recolor: true);
        yield return Composite("sarcophagus-open", "Sarcófago aberto", DecorShape.Sarcophagus,
        [
            Standing(A(Burial + "Sarcophagi/Sarcophagus_Stone_Earthy_A1_2x3.webp", 0.955, 1.955, 0.002, 0.002)),
            new DecorPart([
                A(Gore + "Decor/Bones/Humanoid_Skeletons/Skeleton_Humanoid_White_Arranged_A1_1x2.webp", 0.65, 1.64, -0.03, 0.04),
                A(Gore + "Decor/Bones/Humanoid_Skeletons/Skeleton_Humanoid_White_Arranged_A4_1x2.webp", 0.625, 1.61, -0.002, 0.145)])
                { Scale = 0.88 },
        ], recolor: true);
        yield return Composite("sarcophagus-lord", "Túmulo de um senhor", DecorShape.Sarcophagus,
        [
            Standing(A(Stone + "Statues/Bases/Base_Stone_Earthy_Square_C_2x2.webp", 2.0, 1.995, 0, 0.002)) with { Scale = 1.3 },
            Standing(Lid("Lid_Peaked_E")),
        ], recolor: true);
        yield return Role("coffin", "Caixão", DecorShape.Rounded, Standing(
            A(Burial + "Coffins/Coffin_Wood_Dark_Top_D1_1x2.webp", 0.655, 1.68, -0.007, -0.025),
            A(Burial + "Coffins/Coffin_Wood_Dark_Top_B1_1x2.webp", 0.71, 1.65),
            A(Burial + "Coffins/Coffin_Wood_Dark_Top_E1_1x2.webp", 0.655, 1.68, -0.002, -0.025)),
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("skeleton", "Esqueleto", DecorShape.Blob, new DecorPart([
            A(Gore + "Decor/Bones/Humanoid_Skeletons/Skeleton_Humanoid_White_Arranged_A1_1x2.webp", 0.65, 1.64, -0.03, 0.04),
            A(Gore + "Decor/Bones/Humanoid_Skeletons/Skeleton_Humanoid_White_Arranged_A4_1x2.webp", 0.625, 1.61, -0.002, 0.145)])
            { Scale = 0.92 }, layer: Clutter);
        yield return Role("bone-heap", "Monte de ossos", DecorShape.Blob, new DecorPart([
            A(Gore + "Decor/Bones/Humanoid_Skeletons/Bones_Yellowed_Arranged_A3_2x2.webp", 1.175, 1.08, -0.138, 0.015),
            A(Gore + "Decor/Bones/Humanoid_Skeletons/Bones_White_Arranged_A1_2x2.webp", 0.945, 1.065, 0.018, -0.093)])
            { Scale = 0.8 }, layer: Clutter);
        yield return Role("urn", "Urna", DecorShape.Round, P(
            A("1|Decor/Pottery/Urns/Urn_Clay_Brown_Closed_A1_1x1.webp", 0.4, 0.4),
            A("1|Decor/Pottery/Urns/Urn_Clay_Brown_Open_B1_1x1.webp", 0.36, 0.32, 0, 0.005)), layer: Clutter);
        const string Skulls = Gore + "Decor/Bones/Humanoid_Bones/Skulls/";
        DecorPart Skull(double dx, double dy, double angle, double chance = 1) => new DecorPart([
            A(Skulls + "Skull_Yellowed_A_2x2.webp", 0.385, 0.485, 0.003, 0.003),
            A(Skulls + "Skull_Yellowed_C_2x2.webp", 0.43, 0.47),
            A(Skulls + "Cranium_Yellowed_A_2x2.webp", 0.385, 0.485, 0.003, 0.003)])
            { Scale = 0.62, Dx = dx, Dy = dy, Angle = angle, Chance = chance, Shadow = true };
        // Pequeno o bastante para um nicho de um quadrado.
        yield return Composite("skulls", "Crânios", DecorShape.Scatter,
            [Skull(-0.13, -0.03, -14), Skull(0.13, 0.01, 18), Skull(0, 0.12, 5, 0.45)], solid: false)
            .In(Clutter);
        yield return Role("bone-pile", "Ossada", DecorShape.Blob, new DecorPart([
            A(Gore + "Decor/Bones/Humanoid_Skeletons/Bones_Yellowed_Arranged_A1_2x2.webp", 0.945, 1.065, 0.018, -0.093),
            A(Gore + "Decor/Bones/Humanoid_Skeletons/Bones_Yellowed_Arranged_A5_2x2.webp", 1.06, 1.185, -0.065, -0.048)])
            { Scale = 0.56, Shadow = true }, layer: Clutter);

        // ---------- Templo e salão ----------
        yield return Role("altar", "Altar", DecorShape.Altar, Standing(
            A(Furniture + "Altars/Altar_Stone_Earthy_F_Runner_Red_C_2x1.webp", 1.705, 0.92, -0.002, 0)),
            solid: true, recolor: true);
        yield return Composite("statue", "Estátua", DecorShape.Statue,
        [
            Standing(A(Stone + "Statues/Bases/Base_Stone_Earthy_Square_C_2x2.webp", 2.0, 1.995, 0, 0.002)) with { Scale = 0.85 },
            Standing(
                A(Stone + "Statues/Statue_Stone_Earthy_Standing_Knight_A_2x2.webp", 1.86, 1.28, 0, 0.02),
                A(Stone + "Statues/Statue_Stone_Earthy_Standing_Knight_B_2x2.webp", 1.86, 1.325, 0, 0.043),
                A(Stone + "Statues/Statue_Stone_Earthy_Hooded_Figure_Praying_2x2.webp", 1.505, 1.13, -0.007, 0.01))
                with { Scale = 0.8 },
        ], recolor: true);
        yield return Role("statue-lion", "Estátua de leão", DecorShape.Statue, Standing(
            A(Stone + "Statues/Statue_Stone_Earthy_Sitting_Lion_A_2x2.webp", 1.07, 1.96, -0.05, 0.01)) with { Scale = 0.8 },
            solid: true, recolor: true);
        yield return Composite("throne", "Trono", DecorShape.Throne,
        [
            Standing(A(Stone + "Statues/Bases/Base_Stone_Earthy_Rectangle_A_2x2.webp", 1.99, 1.19, -0.005, 0)) with { Scale = 1.1 },
            Standing(A(Furniture + "Seating/Thrones/Throne_Stone_Earthy_B_1x1.webp", 0.98, 0.85, 0, -0.005)) with { Dy = -0.17 },
        ], anchor: Wall, overlap: 0.0, recolor: true);
        yield return Role("pew", "Banco de igreja", DecorShape.Pew, Standing(
            A(Furniture + "Seating/Benches/Pews/Pew_Wood_Dark_A_2x1.webp", 1.595, 0.395, 0.002, 0.002)));
        yield return Role("lectern", "Púlpito com um livro", DecorShape.Box, Standing(
            A(Furniture + "Book_Stands/BookStand_Stone_Earthy_A2_1x1.webp", 0.84, 0.56, 0.01, 0.01)),
            solid: true, anchor: Wall, recolor: true);
        yield return Role("rug", "Tapete", DecorShape.Rug, P(
            A(Rugs + "Rectangle_Large/Rug_Rectangle_Large_DesignD_Red_A1_4x3.webp", 3.165, 2.13, 0.002, 0)), layer: Decal);
        yield return Role("rug-large", "Tapete grande", DecorShape.Rug, P(
            A(Rugs + "Rectangle_Huge/Rug_Rectangle_Huge_DesignA_Red_A1_5x4.webp", 4.045, 3.05, 0.002, 0)), layer: Decal);
        yield return Role("rug-small", "Tapete pequeno", DecorShape.Rug, P(
            A(Rugs + "Rectangle_Medium/Rug_Rectangle_Medium_DesignA_Red_A1_2x2.webp", 1.865, 1.385, -0.002, 0.002)),
            layer: Decal);
        yield return Role("banner", "Estandarte", DecorShape.Banner, P(
            A("1|Decor/Wall_Hangings/Flags_and_Banners/Banners/Flag_Banner_Fabric_Red_Small_A2_1x1.webp", 0.67, 0.185, 0, 0.083)),
            anchor: Mount, overlap: 0.12);
        yield return Role("fountain", "Fonte", DecorShape.Well, new DecorPart([
            A(Stone + "Water_Structures/Fountains/Fountain_Stone_Earthy_Cut_D1_4x4.webp", 3.74, 3.74)])
            { Scale = 0.7, Shadow = true }, solid: true, recolor: true);

        // ---------- Alojamento e mesas ----------
        yield return Role("bed", "Cama", DecorShape.Bed, Standing(
            A(Furniture + "Bedding/Arranged_Bedding/Arranged_Bed_Wood_Dark_A15_2x2.webp", 1.22, 1.825, 0.145, 0.087),
            A(Furniture + "Bedding/Arranged_Bedding/Arranged_Bed_Wood_Dark_A2_2x2.webp", 1.18, 1.62, 0.135, 0.025),
            A(Furniture + "Bedding/Arranged_Bedding/Arranged_Bed_Wood_Dark_A3_2x2.webp", 1.05, 1.645, 0.125, 0.027)),
            solid: true, anchor: Wall, overlap: 0.04);
        yield return Role("bedroll", "Saco de dormir", DecorShape.Bed, P(
            A(Furniture + "Bedding/Bedrolls_and_Sleeping_Bags/Sleeping_Bag_Brown_B1_1x2.webp", 0.83, 1.645, 0, 0.002),
            A(Furniture + "Bedding/Bedrolls_and_Sleeping_Bags/Sleeping_Bag_Brown_C1_1x2.webp", 0.835, 1.715, -0.003, -0.003),
            A(Furniture + "Bedding/Bedrolls_and_Sleeping_Bags/Sleeping_Bag_Green_B1_1x2.webp", 0.83, 1.645, 0, 0.002)),
            layer: Clutter);
        yield return Composite("table", "Mesa", DecorShape.Rounded,
        [
            Standing(A(Furniture + "Tables/Rectangle_Tables/Table_Rectangle_Wood_Dark_G_2x1.webp", 1.52, 0.78, 0, 0.005)),
            new DecorPart([
                A(Meals + "Table_Arrangement_A48_2x1.webp", 1.445, 0.74, 0.013, -0.015),
                A(Meals + "Table_Arrangement_A56_2x1.webp", 1.535, 0.75, 0.032, -0.01),
                A(Meals + "Table_Arrangement_A36_2x1.webp", 1.475, 0.78, -0.007, -0.01)]) { Scale = 0.82, Chance = 0.8 },
        ]);
        yield return Composite("table-round", "Mesa redonda", DecorShape.Round,
        [
            Standing(
                A(Furniture + "Tables/Round_Tables/Table_Round_Wood_Dark_B1_2x2.webp", 1.29, 1.29, 0.01, 0.02),
                A(Furniture + "Tables/Round_Tables/Table_Round_Wood_Dark_A1_2x2.webp", 1.29, 1.29, 0.01, 0.02)),
            new DecorPart([A(Meals + "Table_Arrangement_A156_1x1.webp", 0.82, 0.755, -0.055, -0.013)])
                { Scale = 0.85, Chance = 0.75 },
        ]);
        yield return Composite("table-war", "Mesa de guerra com um mapa", DecorShape.Rounded,
        [
            Standing(A(Furniture + "Tables/Rectangle_Tables/Table_Rectangle_Wood_Dark_C_3x2.webp", 2.29, 1.035, -0.025, -0.007))
                with { Scale = 0.9 },
            new DecorPart([A(Meals + "Table_Arrangement_A80_3x2.webp", 2.27, 1.085, -0.05, -0.013)]) { Scale = 0.74 },
        ]);
        yield return Role("chair", "Cadeira", DecorShape.Chair, Standing(
            A(Furniture + "Seating/Chairs/Chair_Wood_Dark_C_1x1.webp", 0.6, 0.635, 0, 0.002)));
        yield return Role("stool", "Banquinho", DecorShape.Round, Standing(
            A(Furniture + "Seating/Stools/Stool_Wood_Dark_A_1x1.webp", 0.45, 0.47, 0.005, 0)));
        yield return Composite("desk", "Escrivaninha", DecorShape.Rounded,
        [
            Standing(A(Furniture + "Tables/Desks/Desk_Rectangle_Wood_Dark_A1_2x1.webp", 1.535, 0.79, -0.013, 0.01)),
            new DecorPart([
                A(Meals + "Table_Arrangement_A40_2x1.webp", 1.44, 0.79, 0.025, 0.01),
                A(Meals + "Table_Arrangement_A170_2x1.webp", 1.175, 0.51, 0.043, 0.01)]) { Scale = 0.85 },
        ]);
        yield return Role("wardrobe", "Armário", DecorShape.Shelf, Standing(
            A(Furniture + "Cupboards_and_Wardrobes/Wardrobes/Wardrobe_Wood_Dark_A1_2x1.webp", 1.605, 0.675, -0.003, -0.003),
            A(Furniture + "Cupboards_and_Wardrobes/Wardrobes/Wardrobe_Wood_Dark_B1_2x1.webp", 1.605, 0.68, -0.003, 0)),
            solid: true, anchor: Wall, overlap: 0.02);

        // ---------- Biblioteca ----------
        yield return Role("bookcase", "Estante de livros", DecorShape.Shelf, Standing(
            A(Furniture + "Shelves/Bookshelves/Bookcase_Wood_Dark_A_2x1.webp", 1.53, 0.505, 0, 0.002),
            A(Furniture + "Shelves/Bookshelves/Bookcase_Wood_Dark_C_2x1.webp", 1.53, 0.515, 0, 0.002)),
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("bookcase-long", "Estante grande de livros", DecorShape.Shelf, Standing(
            A(Furniture + "Shelves/Bookshelves/Bookcase_Wood_Dark_J_3x1.webp", 2.53, 0.525, 0, 0.002),
            A(Furniture + "Shelves/Bookshelves/Bookcase_Wood_Dark_G_3x1.webp", 2.595, 0.605, 0.002, 0.002)),
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("bookcase-scrolls", "Estante de pergaminhos", DecorShape.Shelf, Standing(
            A(Furniture + "Shelves/Bookshelves/Bookcase_Wood_Dark_Scrolls_B1_2x1.webp", 1.92, 0.545, 0, 0.002)),
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("bookshelf-double", "Estante dupla", DecorShape.Shelf, Standing(
            A(Furniture + "Shelves/Bookshelves/Bookshelf_Wood_Dark_B1_2x1.webp", 1.91, 0.77)), solid: true);

        // ---------- Depósito ----------
        yield return Role("barrel", "Barril", DecorShape.Round, Standing(
            A(Storage + "Barrels/Barrel_Wood_Dark_A_1x1.webp", 0.76, 0.76),
            A(Storage + "Barrels/Barrel_Wood_Dark_C_1x1.webp", 0.76, 0.76),
            A(Storage + "Barrels/Barrel_Wood_Dark_E_1x1.webp", 0.82, 0.82)), solid: true);
        yield return Role("barrel-lying", "Barril deitado", DecorShape.Rounded, new DecorPart([
            A(Storage + "Barrels/Barrel_Side_Wood_Dark_A_1x1.webp", 0.97, 0.775, 0, 0.002)]) { Scale = 0.9, Shadow = true },
            solid: true);
        yield return Role("crate", "Caixote", DecorShape.Box, Standing(
            A(Storage + "Boxes_and_Crates/Crates/Crate_Wood_Dark_A_1x1.webp", 0.8, 0.54)),
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("crate-large", "Caixote grande", DecorShape.Box, Standing(
            A(Storage + "Boxes_and_Crates/Crates/Crate_Wood_Dark_C_2x1.webp", 1.26, 0.905, 0, -0.002)),
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("sack", "Saco de mantimentos", DecorShape.Blob, new DecorPart([
            A(Storage + "Sacks/Sack_Brown_A1_1x1.webp", 0.695, 0.985, 0.002, 0.002),
            A(Storage + "Sacks/Sack_Brown_C1_1x1.webp", 0.615, 0.515, -0.002, 0.002),
            A(Storage + "Sacks/Sack_Brown_E1_1x1.webp", 0.945, 0.54, -0.002, 0)]) { Scale = 0.9, Shadow = true },
            solid: true, layer: Clutter);
        yield return Role("storage", "Caixotes e barris", DecorShape.Rounded, Standing(
            A(Storage + "Arranged_Storage/Storage_Arrangement_B63_2x1.webp", 1.61, 0.83, 0.07, 0.015),
            A(Storage + "Arranged_Storage/Storage_Arrangement_B26_2x1.webp", 1.82, 0.98, -0.045, 0.01),
            A(Storage + "Arranged_Storage/Storage_Arrangement_B31_2x1.webp", 1.705, 0.86, 0.083, 0.025),
            A(Storage + "Arranged_Storage/Storage_Arrangement_B58_2x1.webp", 1.83, 0.975, 0, 0.002)),
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("storage-pile", "Pilha de mantimentos", DecorShape.Blob, new DecorPart([
            A(Storage + "Arranged_Storage/Storage_Arrangement_B41_2x2.webp", 1.56, 1.09, -0.04, -0.06)])
            { Scale = 0.95, Shadow = true }, solid: true);
        yield return Role("shelf", "Prateleira de utensílios", DecorShape.Shelf, Standing(
            A(Furniture + "Shelves/Filled/Shelf_Wood_Dark_Filled_A1_2x1.webp", 1.53, 0.46, -0.005, 0.01),
            A(Furniture + "Shelves/Filled/Shelf_Wood_Dark_Filled_A2_2x1.webp", 1.53, 0.45, 0, 0.005),
            A(Furniture + "Shelves/Filled/Shelf_Wood_Dark_Filled_A3_2x1.webp", 1.53, 0.45, 0, 0.01),
            A(Furniture + "Shelves/Filled/Shelf_Wood_Dark_Filled_A4_2x1.webp", 1.53, 0.45, 0, 0.005)),
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("shelf-long", "Prateleira comprida", DecorShape.Shelf, Standing(
            A(Furniture + "Shelves/Filled/Shelf_Wood_Dark_Filled_B1_3x1.webp", 2.53, 0.455, 0, 0.003),
            A(Furniture + "Shelves/Filled/Shelf_Wood_Dark_Filled_B2_3x1.webp", 2.53, 0.45, 0.005, 0.01)),
            solid: true, anchor: Wall, overlap: 0.02);

        // ---------- Armas e forja ----------
        yield return Role("weapon-rack", "Suporte de armas", DecorShape.Rack, new DecorPart([
            A(Racks + "Weapon_Rack_Wood_Dark_B1_1x2.webp", 0.325, 1.95, 0.002, 0)]) { Turn = -90, Shadow = true },
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("weapon-rack-wide", "Suporte de armas e escudos", DecorShape.Rack, new DecorPart([
            A(Racks + "Weapon_Rack_Wood_Dark_C1_1x2.webp", 0.69, 1.95, 0, 0.005)]) { Turn = -90, Shadow = true },
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("weapon-rack-small", "Suporte de armas pequeno", DecorShape.Rack, new DecorPart([
            A(Racks + "Weapon_Rack_Wood_Dark_A2_1x2.webp", 0.295, 1.275, 0.002, 0.002),
            A(Racks + "Weapon_Rack_Wood_Dark_D1_1x2.webp", 0.355, 1.185, 0.002, 0.002)]) { Turn = -90, Shadow = true },
            solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("spear-rack", "Cavalete de lanças", DecorShape.Rack, Standing(
            A(Racks + "Weapon_Rack_Wood_Dark_Polearm_B1_1x2.webp", 0.86, 1.84)), solid: true);
        yield return Role("forge", "Forja acesa", DecorShape.Fire, Standing(
            A("1|Workplace_Equipment/Smithing/Forges/Forge_Lit_Stone_Earthy_Small_Square_A1_2x2.webp", 1.255, 1.58, 0.007, -0.085)),
            solid: true, anchor: Wall, overlap: 0.1, recolor: true);
        yield return Role("anvil", "Bigorna", DecorShape.Rounded, Standing(
            A("1|Workplace_Equipment/Smithing/Smithing_Tools/Benchtop_Tools/Anvil_Metal_Gray_A2_1x1.webp", 0.705, 0.88, -0.002, 0.025)),
            solid: true);
        yield return Role("trough", "Tina de água da forja", DecorShape.Rounded, new DecorPart([
            A("1|Workplace_Equipment/Smithing/Troughs/Trough_Metal_Gray_Water_Clear_B1_1x2.webp", 0.36, 1.26)])
            { Turn = 90, Shadow = true }, solid: true, anchor: Wall, overlap: 0.02);
        yield return Role("training-dummy", "Boneco de treino", DecorShape.Round, Standing(
            A("1|Combat/Targets_and_Dummies/Training_Dummies/Martial_Arts_Training_Dummy_Wood_Ashen_A1_1x1.webp", 0.975, 0.94, 0.003, 0)),
            solid: true);
        yield return Role("hay-target", "Alvo de palha", DecorShape.Rounded, Standing(
            A("1|Combat/Targets_and_Dummies/Archery_Targets/Target_Hay_A_01_1x1.webp", 0.93, 0.505, 0, 0.003)), solid: true);

        // ---------- Calabouço ----------
        yield return Role("oubliette", "Cela no chão, com grade", DecorShape.Well, P(
            A(Stone + "Building/Cells/Floor_Cell_Stone_Earthy_Metal_Gray_A1_2x2.webp", 1.02, 1.045, 0, 0.002)),
            solid: true, layer: Decal, recolor: true);
        yield return Role("cage", "Jaula", DecorShape.Cage, Standing(
            A(Torture + "Cages/Cage_Metal_Gray_A1_2x2.webp", 1.41, 1.405, 0.01, -0.002)), solid: true);
        yield return Role("torture-rack", "Cavalete de tortura", DecorShape.Box, Standing(
            A(Torture + "Torture_Devices/Rack_Wood_Dark_Metal_Gray_B1_2x3.webp", 1.06, 2.205, 0, 0.002)), solid: true);
        yield return Role("torture-table", "Mesa de tortura", DecorShape.Box, Standing(
            A(Torture + "Torture_Tables/Torture_Table_Wood_Dark_Metal_Gray_A1_1x2.webp", 0.925, 1.8, 0.002, 0)), solid: true);
        yield return Role("torture-chair", "Cadeira de tortura", DecorShape.Chair, Standing(
            A(Torture + "Torture_Chairs/Torture_Chair_Wood_Dark_Metal_Gray_A1_1x1.webp", 0.79, 0.86)),
            solid: true, anchor: Wall);
        yield return Role("blood", "Mancha de sangue", DecorShape.Blob, P(
            A(Gore + "Gore/Blood/Pools/Blood_Pool_Red_A10_1x1.webp", 0.44, 0.41)) with { Scale = 1.2 }, layer: Decal);
        yield return Role("chains", "Correntes no chão", DecorShape.Chains, P(
            A(Torture + "Restraints_and_Chains/Chain_Metal_Gray_FloorHoop_Manacles_A_1x1.webp", 0.79, 0.885, 0.005, 0.002)),
            layer: Decal);
        yield return Role("straw-bed", "Cama de palha", DecorShape.Bed, new DecorPart([
            A(Furniture + "Bedding/Hay_Bedding/Hay_Bedding_C1_Brown_2x3.webp", 1.72, 2.505, -0.055, 0.038)]) { Scale = 0.8 },
            anchor: Wall, layer: Clutter, overlap: 0.08);
        yield return Role("straw", "Palha no chão", DecorShape.Rounded, P(
            A(Furniture + "Bedding/Hay_Bedding/Hay_Bedding_A_1x2.webp", 0.985, 1.565, 0.007, 0.047)), layer: Clutter);

        // ---------- Caverna ----------
        yield return Role("stalagmites", "Estalagmites", DecorShape.Blob, new DecorPart([
            A(Rocks + "Stalagmites/Stalagmite_Rock_Earthy_Cluster_A10_2x2.webp", 1.52, 1.345, 0, 0.002),
            A(Rocks + "Stalagmites/Stalagmite_Rock_Earthy_Cluster_A11_2x2.webp", 1.95, 1.08),
            A(Rocks + "Stalagmites/Stalagmite_Rock_Earthy_Cluster_A12_2x2.webp", 1.895, 1.565, 0.002, 0.002)])
            { Scale = 0.85, Shadow = true }, solid: true, recolor: true);
        yield return Role("stalagmite", "Estalagmite", DecorShape.Blob, Standing(
            A(Rocks + "Stalagmites/Stalagmite_Rock_Earthy_Small_Cluster_A1_1x1.webp", 0.62, 0.52),
            A(Rocks + "Stalagmites/Stalagmite_Rock_Earthy_Small_Cluster_A2_1x1.webp", 0.665, 0.545, 0.002, 0.002)),
            solid: true, recolor: true);
        yield return Role("boulder", "Pedra grande", DecorShape.Blob, new DecorPart([
            A(Rocks + "Rock_Stone_Earthy_B5_1x1.webp", 0.71, 0.815, 0, 0.002),
            A(Rocks + "Rock_Stone_Earthy_D1_2x1.webp", 1.12, 0.82),
            A(Rocks + "Rock_Stone_Earthy_A9_1x1.webp", 0.81, 0.935, 0.005, -0.002)]) { Scale = 0.9, Shadow = true },
            solid: true, recolor: true);
        yield return Role("mushroom-giant", "Cogumelo gigante", DecorShape.Round, new DecorPart([
            A(Fungi + "Underdark_Mushroom_Brown_J7_2x2.webp", 1.44, 1.53, -0.015, 0.01),
            A(Fungi + "Underdark_Mushroom_Brown_J8_2x2.webp", 1.665, 1.675, -0.013, 0.002),
            A(Fungi + "Underdark_Mushroom_Brown_F11_2x2.webp", 1.465, 1.57, -0.003, 0.025),
            A(Fungi + "Underdark_Mushroom_Brown_K12_2x2.webp", 1.5, 1.725, -0.02, -0.018)])
            { Scale = 0.65, Shadow = true }, solid: true);
        yield return Role("mushrooms", "Cogumelos", DecorShape.Scatter, new DecorPart([
            A(Fungi + "Underdark_Mushroom_Brown_B4_1x1.webp", 0.565, 0.475, -0.018, 0.038),
            A(Fungi + "Underdark_Mushroom_Brown_A8_1x1.webp", 0.325, 0.35, 0.007, 0.025),
            A(Fungi + "Underdark_Mushroom_Brown_A10_1x1.webp", 0.4, 0.38, -0.01, -0.015),
            A(Fungi + "Underdark_Mushroom_Brown_D1_1x1.webp", 0.45, 0.465, 0, 0.002)]) { Scale = 0.9 },
            layer: Clutter);
        yield return Role("mushroom-shelf", "Cogumelos na parede", DecorShape.Blob, P(
            A(Fungi + "Underdark_Mushroom_Brown_G5_1x1.webp", 0.72, 0.705, 0.03, -0.002)),
            anchor: Wall, layer: Clutter, overlap: 0.1);
        yield return Role("mushrooms-glow", "Cogumelos que brilham", DecorShape.Scatter, new DecorPart([
            A(Fungi + "Underdark_Mushroom_Blue_O7_1x1.webp", 0.78, 0.61, -0.005, 0.01),
            A(Fungi + "Underdark_Mushroom_Blue_D1_1x1.webp", 0.45, 0.465, 0, 0.003),
            A(Fungi + "Underdark_Mushroom_Blue_O1_1x1.webp", 0.235, 0.235, 0.003, 0.003)]) { Scale = 0.85 },
            layer: Clutter);
        yield return Role("crystals", "Cristais", DecorShape.Blob, new DecorPart([
            A(Underdark + "Crystals/Cyan/Crystal_Cyan_Cluster_A6_2x2.webp", 1.765, 1.565, -0.052, 0.072)])
            { Scale = 0.65, Shadow = true }, solid: true);
        yield return Role("crystals-small", "Cristais pequenos", DecorShape.Blob, P(
            A(Underdark + "Crystals/Cyan/Crystal_Cyan_Cluster_A10_1x1.webp", 0.95, 0.82, 0.005, 0.01)) with { Scale = 0.75 },
            layer: Clutter);
        yield return Role("cocoon", "Casulo de aranha", DecorShape.Rounded, P(
            A(Underdark + "Spider_Cocoons/Underdark_Spider_Cocoon_White_Body_A1_1x1.webp", 0.415, 0.75, 0.002, 0.01),
            A(Underdark + "Spider_Cocoons/Underdark_Spider_Cocoon_White_Egg_D1_1x1.webp", 0.38, 0.315, 0.025, 0.002)),
            layer: Clutter);
        yield return Role("beast-bones", "Ossos de animal", DecorShape.Blob, P(
            A(Gore + "Decor/Bones/Beast_Bones/Bone_Piles/Beast_Bone_White_Pile_A13_1x1.webp", 0.62, 0.61, 0, 0.005),
            A(Gore + "Decor/Bones/Beast_Bones/Bone_Piles/Beast_Bone_White_Pile_A12_1x1.webp", 0.765, 0.93, 0.002, 0),
            A(Gore + "Decor/Bones/Beast_Bones/Bone_Piles/Beast_Bone_White_Pile_A14_1x1.webp", 0.635, 0.635, -0.002, 0.002)),
            layer: Clutter);
        yield return Role("beast-skeleton", "Ossada de fera", DecorShape.Blob, new DecorPart([
            A(Gore + "Decor/Bones/Beast_Bones/Bone_Piles/Beast_Bone_White_Pile_A17_2x2.webp", 1.39, 1.46)]) { Scale = 0.8 },
            layer: Clutter);

        // ---------- Taverna, cozinha e pátio ----------
        // O balcão sai da parede: a ponta esmaecida da arte entra nela, e a portinhola fecha a outra ponta.
        // O lado do freguês (com o apoio de pé) fica à esquerda de quem olha da parede.
        var flap = new DecorPart([A(Furniture + "Tables/Bars_and_Counters/Bar_Flap_Wood_Dark_A1_2x1.webp", 1.025, 0.64, -0.008, 0.05)])
            { Turn = 90, Shadow = true };
        yield return Composite("bar-counter", "Balcão da taverna", DecorShape.Box,
        [
            new DecorPart([A(Furniture + "Tables/Bars_and_Counters/Bar_Wood_Dark_A2_3x1.webp", 1.855, 0.735, 0.088, 0.103)])
                { Turn = 90, Dy = -0.51, Shadow = true },
            flap with { Dx = 0.053, Dy = 0.93 },
        ], anchor: Wall, overlap: 0.2);
        yield return Composite("bar-counter-long", "Balcão comprido da taverna", DecorShape.Box,
        [
            new DecorPart([A(Furniture + "Tables/Bars_and_Counters/Bar_Wood_Dark_A1_5x1.webp", 3.345, 0.735, -0.158, 0.103)])
                { Turn = 90, Dy = -0.515, Shadow = true },
            flap with { Dx = 0.053, Dy = 1.665 },
        ], anchor: Wall, overlap: 0.2);
        DecorPart Fire(double scale, double dy) => new(
            [A(Lights + "Campfires_and_Firepits/Campfire_Wood_Dark_Lit_A1_1x1.webp", 0.845, 0.96, 0.003, 0)])
            { Scale = scale, Dy = dy };
        yield return Composite("fireplace", "Lareira acesa", DecorShape.Fire,
        [
            new DecorPart([
                A(Stone + "Building/Fireplaces/Fireplace_Rectangle_Base_Stone_Earthy_A_2x2.webp", 0.945, 1.29, 0.108, -0.005),
                A(Stone + "Building/Fireplaces/Fireplace_Rectangle_Base_Stone_Earthy_C_2x2.webp", 0.935, 1.29, 0.103, -0.005)])
                { Turn = 90, Shadow = true },
            Fire(0.55, 0.03),
        ], anchor: Wall, overlap: 0.08, recolor: true);
        yield return Role("oven", "Forno de pão", DecorShape.Round, Standing(
            A(Furniture + "Cooking_Appliances/Cod_Oven_A_2x2.webp", 1.305, 1.245, -0.003, 0.033)),
            solid: true, anchor: Wall, overlap: 0.04);
        yield return Composite("grill", "Fogão de brasas", DecorShape.Fire,
        [
            Standing(A(Furniture + "Cooking_Appliances/Cooking_Pit_Brick_Earthy_B1_2x1.webp", 1.015, 0.545, 0.003, -0.003)),
            Fire(0.42, 0),
        ], anchor: Wall, overlap: 0.02, recolor: true);
        yield return Role("well", "Poço", DecorShape.Well, Standing(
            A(Stone + "Water_Structures/Wells/Well_Stone_Earthy_C1_2x2.webp", 1.315, 1.315, -0.003, -0.008),
            A(Stone + "Water_Structures/Wells/Well_Stone_Earthy_D1_2x2.webp", 1.18, 1.175, 0, 0.008)),
            solid: true, recolor: true);
    }
}
