using InkDungeon.Core.Generation;

namespace InkDungeon.Core;

/// <summary>Uma escolha para mostrar numa lista. <paramref name="File"/> nulo = marcador de cor chapada.</summary>
/// <param name="Layout">Só em armadilhas: como a imagem é posta na célula.</param>
/// <param name="Spreads">Só em armadilhas: as que se tocam se juntam numa área só.</param>
public sealed record ArtChoice(
    string Name, string? File, TrapLayout Layout = TrapLayout.AsIs, bool Spreads = false)
{
    public override string ToString() => Name;
}

public sealed record WallColor(string Name, string Id)
{
    public override string ToString() => Name;
}

/// <param name="Folder">Pasta dentro de Walls_and_Curbs.</param>
/// <param name="Pattern">Nome base dos arquivos; {0} é a cor.</param>
/// <param name="StripOnly">Só tem a faixa que se curva, sem as peças do mapa em grade.</param>
public sealed record WallKind(
    string Name, string Folder, string Pattern, IReadOnlyList<WallColor> Colors, bool StripOnly = false)
{
    public override string ToString() => Name;

    /// <summary>
    /// Parede de caverna, de um lado só: a linha da imagem que fica sobre o contorno, como fração da altura.
    /// A borda nítida fica no chão e a rocha vai para fora. <see cref="Folder"/> é então um caminho do
    /// catálogo e <see cref="Pattern"/> o nome do arquivo, sem extensão. Null nas paredes comuns.
    /// </summary>
    public double? RockAnchor { get; init; }
}

/// <summary>As escolhas de aparência do mapa. Os campos guardam nomes das listas do catálogo.</summary>
public sealed record MapStyle
{
    public string Wall { get; init; } = "Pedra bruta";
    public string WallColor { get; init; } = "Terrosa";
    public string RoomFloor { get; init; } = "Lajes grandes";
    public string CorridorFloor { get; init; } = "Pedrinhas";
    public string Background { get; init; } = "Rocha escura";
    public string Door { get; init; } = "Madeira reforçada";
    /// <summary>
    /// Um ou mais nomes de <see cref="MapCatalog.Traps"/>, separados por ";"
    /// (ver <see cref="MapCatalog.JoinTraps"/>). Os tipos se revezam no mapa.
    /// </summary>
    public string Trap { get; init; } = "Armadilha de caça";

    /// <summary>
    /// Imagem usada quando <see cref="Trap"/> é <see cref="MapCatalog.CustomTrap"/>.
    /// Segue a escala dos pacotes de mapa: 200 pixels = 1 célula.
    /// </summary>
    public string TrapFile { get; init; } = "";
    public string Treasure { get; init; } = "Baú com ouro";
    public bool ShowGrid { get; init; } = true;

    /// <summary>Um canal de água turva no meio do chão, com passarela de pedra em volta.</summary>
    public bool Channel { get; init; }

    /// <summary>Como a prévia e o PNG tratam o contorno desenhado.</summary>
    public OutlineStyle Outline { get; init; }
}

/// <param name="Layout">O formato do mapa aleatório quando "Formato" está no automático.</param>
public sealed record TerrainPreset(string Name, MapStyle Style, LayoutStyle Layout = LayoutStyle.Dungeon)
{
    public override string ToString() => Name;
}

/// <summary>
/// As opções de arte tiradas do Core Mapmaking Pack da Forgotten Adventures (partes 1 e 2).
/// Só guarda nomes de arquivo; a arte é lida da pasta do usuário.
/// </summary>
public static class MapCatalog
{
    /// <summary>Quantas imagens um pincel de peça tem para sortear (ou escolher).</summary>
    public static int ImageCount(string? prop) => DecorCatalog.Find(prop)?.Parts is [var first, ..] ? first.Art.Count : 0;

    /// <summary>Os pincéis de planta.</summary>
    public static IReadOnlyList<PropBrush> PlantBrushes => DecorCatalog.PlantBrushes;

    /// <summary>Os pincéis de peças de cidade.</summary>
    public static IReadOnlyList<PropBrush> CityBrushes => DecorCatalog.CityBrushes;

    /// <summary>Os outros grupos de pincéis de peças.</summary>
    public static IReadOnlyList<PropGroup> ExtraBrushGroups => DecorCatalog.ExtraBrushGroups;

    /// <summary>Todos os pincéis de peças.</summary>
    public static IEnumerable<PropBrush> AllPropBrushes =>
        PlantBrushes.Concat(CityBrushes).Concat(ExtraBrushGroups.SelectMany(g => g.Brushes));

    private const int ArtPixelsPerCell = 200;
    private const double BackgroundShade = 0.55;

    // "1|" e "2|" indicam a parte do pacote, a partir de !Core_Settlements.
    // "3|" é a parte 3, que tem pastas por tema (Volcanic, Swamp...) ao lado de !Core_Settlements.
    private const string Textures = "1|Textures/";
    private const string Stone = Textures + "Stone_Floors/";
    private const string Building = "2|Structures/Building/";

    // Os efeitos ficam ao lado de !Core_Settlements (na parte 1, nos pacotes antigos).
    private const string Effects = "3|!Effects/";

    private static readonly WallColor[] StoneColors =
    [
        new("Terrosa", "Earthy"), new("Vermelha", "Redrock"), new("Arenito", "Sandstone"),
        new("Ardósia", "Slate"), new("Vulcânica", "Volcanic"),
    ];

    private static readonly WallColor[] WoodColors =
    [
        new("Escura", "Dark"), new("Clara", "Light"), new("Cinzenta", "Ashen"),
        new("Avermelhada", "Red"), new("Nogueira", "Walnut"),
    ];

    public static IReadOnlyList<WallKind> Walls { get; } =
    [
        new("Pedra bruta", "Wall_Stone_G", "Wall_Stone_{0}_G", StoneColors),
        new("Pedra lisa", "Wall_Stone_A", "Wall_Stone_{0}_A", StoneColors),
        new("Pedra talhada", "Wall_Stone_B", "Wall_Stone_{0}_B1", StoneColors),
        new("Pedra com argamassa", "Wall_Stone_H", "Wall_Stone_{0}_H", StoneColors),
        new("Pedra maciça", "Wall_Stone_K", "Wall_Stone_{0}_K1", StoneColors),
        new("Tijolo", "Wall_Brick_A", "Wall_Brick_{0}_A", StoneColors),
        new("Madeira", "Wall_Wood_A", "Wall_Wood_{0}_A", WoodColors),
        // A rocha natural: transparente no lado do chão, recortada para não cobrir o chão vizinho.
        new("Rocha natural", "3|Mountain/!Wilderness/Elevation/Cliff_Paths", "Burrows_Cave_Stone_{0}_Path_A1",
            [new("Terrosa", "Earthy"), new("Ardósia", "Slate")], StripOnly: true) { RockAnchor = 260.0 / 400 },
    ];

    public static IReadOnlyList<ArtChoice> Floors { get; } =
    [
        new("Lajes grandes", Stone + "Large_Flagstone_A_01.jpg"),
        new("Lajes cinzentas", Stone + "Large_Flagstone_B_01.jpg"),
        new("Pedrinhas", Stone + "Cobblestone_A_01.jpg"),
        new("Paralelepípedos", Stone + "Cobblestone_Square_A_01.jpg"),
        new("Paralelepípedos em leque", Stone + "Cobblestone_Square_B_01.jpg"),
        new("Pedra gasta", Stone + "Flat_Stone_Floor_A_01.jpg"),
        new("Espinha de peixe", Stone + "Herringbone_A_04.jpg"),
        new("Blocos retangulares", Stone + "Rectangular_Tiles_A_01.jpg"),
        new("Pedra rachada", Stone + "Rock_Tiles_A_01.jpg"),
        new("Pedra com musgo", Stone + "Rock_Tiles_A_Mossy_01.jpg"),
        new("Pedra clara rachada", Stone + "Rock_Tiles_B_01.jpg"),
        new("Chão liso", Stone + "Smooth_Stone_Floor_Terrain_C_01.jpg"),
        new("Ladrilhos quadrados", Textures + "Stone_Square_Tiles/Stone_Square_Tiles_01_A.jpg"),
        new("Assoalho escuro", Textures + "Wooden_Floors/Wooden_Flooring_A_Dark.jpg"),
        new("Assoalho claro", Textures + "Wooden_Floors/Wooden_Flooring_A_Light.jpg"),
        new("Chão de caverna", "3|Mountain/!Wilderness/Textures/Rock/Cave_Floor_01_A.jpg"),
        new("Grama", "3|Woodlands/!Wilderness/Textures/Grass/Grass_A_01.jpg"),
        new("Cor simples", null),
    ];

    public static IReadOnlyList<ArtChoice> Backgrounds { get; } =
    [
        new("Rocha escura", Stone + "Smooth_Stone_Floor_Terrain_A_01.jpg"),
        new("Rocha cinzenta", Stone + "Smooth_Stone_Floor_Terrain_B_01.jpg"),
        new("Pedra lisa", Stone + "Smooth_Stone_Floor_Terrain_C_01.jpg"),
        new("Musgo", Stone + "Rock_Tiles_A_Mossy_01.jpg"),
        new("Rocha de caverna", "3|Mountain/!Wilderness/Textures/Rock/Rock_A_01.jpg"),
        new("Telhado de palha", Textures + "Roof/Roof_Texture_Hay_01_A1.png"),
        new("Preto liso", null),
    ];

    public static IReadOnlyList<ArtChoice> Doors { get; } =
    [
        new("Madeira reforçada", Building + "Doors/Door_Wood_Dark_M_1x1.png"),
        new("Madeira simples", Building + "Doors/Door_Wood_Dark_I_1x1.png"),
        new("Troncos", Building + "Doors/Door_Wood_Dark_H_1x1.png"),
        new("Metal", Building + "Doors/Door_Metal_Gray_A_1x1.png"),
        new("Pedra", Building + "Doors/Door_Stone_Earthy_E_1x1.png"),
        new("Marcador simples", null),
    ];

    public static IReadOnlyList<ArtChoice> Traps { get; } =
    [
        new("Lava", "3|Volcanic/!Wilderness/Textures/Lava/Lava_D.jpg", TrapLayout.Pool, Spreads: true),
        new("Ácido", "3|Swamp/!Wilderness/Textures/Acid/Acid_A_01.jpg", TrapLayout.Pool, Spreads: true),
        new("Fogo", Effects + "Fire/Fire_Red_A5_1x1.png", Spreads: true),
        new("Espinhos", Building + "Palisades/Palisade_Pillar_Spike_Wood_Dark_A1_1x1.png", TrapLayout.SpikePit, Spreads: true),
        new("Gás venenoso", Effects + "Spore_Clouds/Spore_Cloud_Green_A12_1x1.png", TrapLayout.Layered, Spreads: true),
        new("Raio", Effects + "Lightning/Lightning_Blue_A1_1x1.png", Spreads: true),
        new("Runa mágica", Effects + "Magic/Magic_Circles/MagicCircle_Arcane_Red_A_2x2.png", TrapLayout.Fit, Spreads: true),
        new("Explosão", Effects + "Blast_Marks/Blast_Mark_A1_2x2.png", TrapLayout.Fit, Spreads: true),
        new("Besta", "1|Combat/Weapons/Crossbows/Crossbow_Light_A_01_1x1.png"),
        new("Guilhotina",
            "1|Decor/Restraints_and_Torture/Torture_Devices/Guillotine_Wood_Dark_Metal_Gray_A1_2x2.png", TrapLayout.Fit),
        new("Barra com espinhos",
            "1|Decor/Restraints_and_Torture/Torture_Devices/Parts/Rack_Spikes_Metal_Gray_A1_1x1.png"),
        new("Grade de ferro", Building + "Doors/Large_Doors/Portcullis_Metal_Gray_A_2x1.png"),
        new("Barricada de estacas", "1|Combat/Barricades/Barricade_Spike_Dark_A1_2x2.png", TrapLayout.Fit),
        new("Estrepes", "1|Clutter/Adventuring_Gear/Thieves_Tools/Caltrops_Metal_Gray_A_1x1.png", TrapLayout.Scatter, Spreads: true),
        new("Teia de aranha", Effects + "Webs/Spiderwebs/Spiderweb_White_A15_1x1.png", TrapLayout.Layered, Spreads: true),
        new("Planta carnívora",
            "3|Woodlands/!Wilderness/Flora/Plants/Exotic_Plants/Venus_Flytraps/Venus_Flytrap_Plant_02_A1_2x2.png",
            TrapLayout.Fit),
        new("Rede", "1|Workplace_Equipment/Fishing/Traps/Fishing_Net_01_Trap_Wood_Light_A1_3x3.png", TrapLayout.Fit, Spreads: true),
        new("Covo de pesca",
            "1|Workplace_Equipment/Fishing/Traps/Fishing_Trap_Wood_Dark_A1_1x2.png", TrapLayout.Fit),
        new("Ratoeira grande", "1|Clutter/Misc/Pest_Traps/Rat_Trap_Wood_Dark_Metal_Gray_A1_1x1.png"),
        new("Ratoeira pequena", "1|Clutter/Misc/Pest_Traps/Mouse_Trap_Wood_Dark_Metal_Gray_A1_1x1.png"),
        new("Armadilha de caça", "1|Clutter/Adventuring_Gear/Traps/Hunting_Trap_Metal_Gray_A1_1x1.png"),
        new("Armadilha enferrujada", "1|Clutter/Adventuring_Gear/Traps/Hunting_Trap_Metal_Rusty_A1_1x1.png"),
        new("Alçapão de madeira", Building + "Doors/Trapdoors/Trapdoor_Wood_Dark_A1_Closed_1x1.png"),
        new("Fosso aberto (metal)", Building + "Doors/Trapdoors/Trapdoor_Metal_Gray_A5_Open_1x1.png", TrapLayout.MetalPit, Spreads: true),
        new("Fosso aberto (madeira)", Building + "Doors/Trapdoors/Trapdoor_Wood_Dark_A5_Open_1x1.png", TrapLayout.WoodPit, Spreads: true),
        new("Fosso com escada", Building + "Doors/Trapdoors/Trapdoor_Metal_Rusty_A2_Open_1x1.png"),
        new("X vermelho (bem visível)", null),
        new(CustomTrap, null),
    ];

    /// <summary>Nome da opção que usa a imagem escolhida pelo usuário.</summary>
    public const string CustomTrap = "Imagem própria...";

    private const char TrapSeparator = ';';

    /// <summary>Junta os tipos escolhidos no formato de <see cref="MapStyle.Trap"/>.</summary>
    public static string JoinTraps(IEnumerable<string> names) => string.Join(TrapSeparator, names);

    public static IReadOnlyList<string> SplitTraps(string names) =>
        names.Split(TrapSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private const string Chests = "1|Decor/Storage/Chests/";

    public static IReadOnlyList<ArtChoice> Treasures { get; } =
    [
        new("Baú com ouro", Chests + "Treasure_Chests/Treasure_Chest_Wood_Ashen_A1_Coins_Gold_1x1.png"),
        new("Baú fechado", Chests + "Chest_Wood_Ashen_E_1x1.png"),
        new("Baú de madeira escura", Chests + "Chest_Wood_Dark_A_1x1.png"),
        new("Losango dourado", null),
    ];

    private const string SewerWater = "3|Swamp/!Wilderness/Textures/Water/Water_Opaque_A_05.jpg";

    private static readonly ArtChoice Stairs =
        new("Escada", Building + "Stairs_and_Ladders/Stairs_Stone/Stairs_Stone_Earthy_C_1x1.png");

    private static readonly ArtChoice ExitHatch =
        new("Alçapão", Building + "Doors/Trapdoors/Trapdoor_Metal_Gray_A1_Closed_1x1.png");

    public static IReadOnlyList<TerrainPreset> Presets { get; } =
    [
        new("Masmorra de pedra", new MapStyle()),
        new("Cripta de ardósia", new MapStyle
        {
            Wall = "Pedra talhada", WallColor = "Ardósia", RoomFloor = "Ladrilhos quadrados",
            CorridorFloor = "Blocos retangulares", Door = "Pedra",
        }, LayoutStyle.Crypt),
        new("Ruínas com musgo", new MapStyle
        {
            Wall = "Pedra com argamassa", RoomFloor = "Pedra com musgo", CorridorFloor = "Pedra rachada",
            Background = "Musgo", Door = "Troncos", Trap = "Armadilha enferrujada",
        }, LayoutStyle.Ruins),
        new("Templo de arenito", new MapStyle
        {
            Wall = "Pedra maciça", WallColor = "Arenito", RoomFloor = "Pedra clara rachada",
            CorridorFloor = "Paralelepípedos", Background = "Pedra lisa",
        }, LayoutStyle.Temple),
        new("Fortaleza vulcânica", new MapStyle
        {
            Wall = "Pedra bruta", WallColor = "Vulcânica", RoomFloor = "Lajes cinzentas",
            CorridorFloor = "Pedra rachada", Door = "Metal",
        }, LayoutStyle.Fortress),
        new("Porão de tijolos", new MapStyle
        {
            Wall = "Tijolo", WallColor = "Vermelha", RoomFloor = "Espinha de peixe",
            CorridorFloor = "Paralelepípedos", Door = "Madeira simples",
        }, LayoutStyle.Building),
        new("Taverna de madeira", new MapStyle
        {
            Wall = "Madeira", WallColor = "Escura", RoomFloor = "Assoalho claro",
            CorridorFloor = "Assoalho escuro", Door = "Madeira simples", Trap = "Alçapão de madeira",
            Background = "Pedra lisa",
        }, LayoutStyle.Building),
        new("Caverna natural", new MapStyle
        {
            Wall = "Rocha natural", WallColor = "Terrosa", RoomFloor = "Chão de caverna", CorridorFloor = "Chão de caverna",
            Background = "Rocha de caverna", Door = "Troncos", Trap = "Teia de aranha",
        }, LayoutStyle.Cave),
        new("Esgoto", new MapStyle
        {
            Wall = "Tijolo", WallColor = "Ardósia", RoomFloor = "Pedra com musgo", CorridorFloor = "Pedra com musgo",
            Background = "Musgo", Door = "Metal", Trap = "Ácido", Channel = true,
        }),
        new("Cidade", new MapStyle
        {
            Wall = "Pedra com argamassa", RoomFloor = "Paralelepípedos", CorridorFloor = "Pedrinhas",
            Background = "Telhado de palha", Door = "Madeira simples",
        }),
        new("Vila", new MapStyle
        {
            Wall = "Madeira", WallColor = "Escura", RoomFloor = "Assoalho claro", CorridorFloor = "Grama",
            Background = "Rocha escura", Door = "Madeira simples", Trap = "Alçapão de madeira",
        }, LayoutStyle.Village),
        new("Jardim", new MapStyle
        {
            Wall = "Pedra com argamassa", RoomFloor = "Grama", CorridorFloor = "Pedrinhas", Background = "Musgo",
            Door = "Madeira simples",
        }),
    ];

    /// <summary>True se dá para achar a arte de mapa a partir da pasta.</summary>
    public static bool HasArt(string assetsFolder) => FindArt(assetsFolder) is not null;

    private const string WallsFolder = "Structures/Building/Walls_and_Curbs";
    private const string StripSuffix = "_Straight_Path";

    // Nomes das pastas e das cores da biblioteca, para mostrar em português.
    private static readonly Dictionary<string, string> Words = new()
    {
        ["Stone"] = "Pedra", ["Wood"] = "Madeira", ["Brick"] = "Tijolo", ["Plaster"] = "Reboco",
        ["BrickWood"] = "Tijolo e madeira", ["StoneWood"] = "Pedra e madeira",
        ["StoneMetal"] = "Pedra e metal", ["PlasterWood"] = "Reboco e madeira",
        ["Earthy"] = "terrosa", ["Redrock"] = "vermelha", ["Sandstone"] = "arenito", ["Slate"] = "ardósia",
        ["Volcanic"] = "vulcânica", ["Dark"] = "escura", ["Light"] = "clara", ["Ashen"] = "cinzenta",
        ["Red"] = "avermelhada", ["Walnut"] = "nogueira", ["Metal"] = "metal", ["Gray"] = "cinza",
        ["Rusty"] = "enferrujado", ["Spikes"] = "espinhos", ["Black"] = "preto", ["White"] = "branco",
    };

    private static string Translate(string name) =>
        string.Join(' ', name.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => Words.GetValueOrDefault(word, word)));

    /// <summary>
    /// Todas as paredes que o desenho livre pode usar: as da lista pronta e, depois delas, cada
    /// faixa "Straight_Path" que existir na pasta da arte.
    /// </summary>
    public static IReadOnlyList<WallKind> WallsIn(string assetsFolder)
    {
        var found = new List<WallKind>(Walls);
        if (FindArt(assetsFolder)?.Invoke(2, WallsFolder) is not { } root || !Directory.Exists(root)) return found;

        // O que a lista pronta já oferece não se repete.
        var listed = Walls
            .SelectMany(k => k.Colors.Select(c => string.Format(k.Pattern, c.Id)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in Directory.GetDirectories(root, "Wall_*").Order(StringComparer.Ordinal))
        {
            var folderName = Path.GetFileName(folder);
            var parts = folderName.Split('_'); // Wall_<material>_<modelo>
            if (parts.Length < 3) continue;

            var strips = Directory.GetFiles(folder)
                .Select(Path.GetFileNameWithoutExtension)
                .OfType<string>()
                .Where(name => name.EndsWith(StripSuffix, StringComparison.OrdinalIgnoreCase))
                .Select(name => name[..^StripSuffix.Length])
                .Where(name => !listed.Contains(name))
                .Distinct()
                .Order(StringComparer.Ordinal)
                .ToList();
            if (strips.Count == 0) continue;

            var prefix = $"Wall_{parts[1]}_";
            var others = Walls.Any(k => k.Folder == folderName) ? " (outras)" : "";
            found.Add(new WallKind(
                $"{Translate(parts[1])} - modelo {parts[2]}{others}", folderName, "{0}",
                strips.Select(id => new WallColor(
                    Translate(id.StartsWith(prefix, StringComparison.Ordinal) ? id[prefix.Length..] : id), id)).ToList(),
                StripOnly: true));
        }
        return found;
    }

    /// <summary>Um terreno de área que troca só o piso: o prefixo e o nome de um de <see cref="Floors"/>.</summary>
    public const string FloorPrefix = "Piso: ";

    public static bool IsFloorOnly(string terrain) => terrain.StartsWith(FloorPrefix, StringComparison.Ordinal);

    /// <summary>
    /// O visual de uma área com terreno próprio: o de um terreno pronto ou, num que só troca o piso, o do mapa
    /// com aquele piso. Null num nome que o catálogo não conhece.
    /// </summary>
    public static MapStyle? TerrainStyle(string terrain, MapStyle map)
    {
        if (!IsFloorOnly(terrain)) return Presets.FirstOrDefault(p => p.Name == terrain)?.Style;
        var floor = terrain[FloorPrefix.Length..];
        return Floors.Any(f => f.Name == floor)
            ? map with { RoomFloor = floor, CorridorFloor = floor, Channel = false }
            : null;
    }

    /// <summary>Monta o tileset das escolhas feitas.</summary>
    /// <param name="assetsFolder">
    /// A pasta da biblioteca em WebP ("FA Studio", "FA Library" ou "assets"), ou a pasta que contém
    /// os pacotes antigos Core_Mapmaking_Pack_Part1 e Part2.
    /// </param>
    /// <param name="paintedTraps">Tipos escolhidos célula a célula num desenho.</param>
    public static Tileset CreateTileset(
        MapStyle style, string assetsFolder, IEnumerable<string>? paintedTraps = null)
    {
        var art = FindArt(assetsFolder) ?? throw new DirectoryNotFoundException(
            $"Não achei a arte de mapa em: {assetsFolder}. Aponte para a pasta FA Studio (ou FA Library), " +
            "ou para a que contém Core_Mapmaking_Pack_Part1 e Part2.");

        string? FullPath(string? file) => file is null ? null : art(file[0] - '0', file[2..]);

        var kind = Walls.FirstOrDefault(k => k.Name == style.Wall)
            ?? WallsIn(assetsFolder).FirstOrDefault(k => k.Name == style.Wall)
            ?? Walls[0];
        // Madeira e pedra têm cores diferentes; uma cor que não existe no estilo vira a primeira.
        var color = kind.Colors.FirstOrDefault(c => c.Name == style.WallColor) ?? kind.Colors[0];
        var piece = $"{Building}Walls_and_Curbs/{kind.Folder}/{string.Format(kind.Pattern, color.Id)}";
        var strip = kind.RockAnchor is null
            ? $"{piece}_Straight_Path.png"
            : $"{kind.Folder}/{string.Format(kind.Pattern, color.Id)}.png";

        // A imagem do usuário já vem com o caminho completo. Sem arquivo, fica o X vermelho.
        TrapArt? Art(ArtChoice choice)
        {
            var file = choice.Name == CustomTrap
                ? (string.IsNullOrWhiteSpace(style.TrapFile) ? null : style.TrapFile)
                : FullPath(choice.File);
            return file is null ? null : new TrapArt(file, choice.Layout, choice.Spreads);
        }

        var random = RandomTraps(style.Trap);
        var traps = random.Select(Art).ToList();

        var images = new Dictionary<Tile, string?>
        {
            [Tile.Wall] = FullPath(Find(Backgrounds, c => c.Name, style.Background).File),
            [Tile.Floor] = FullPath(Find(Floors, c => c.Name, style.RoomFloor).File),
            [Tile.Corridor] = FullPath(Find(Floors, c => c.Name, style.CorridorFloor).File),
            [Tile.Door] = FullPath(Find(Doors, c => c.Name, style.Door).File),
            [Tile.Entrance] = FullPath(Stairs.File),
            [Tile.Exit] = FullPath(ExitHatch.File),
            [Tile.Treasure] = FullPath(Find(Treasures, c => c.Name, style.Treasure).File),
        };

        var walls = kind.StripOnly ? null : new WallPieces(
            FullPath($"{piece}_Straight_C_1x1.png")!,
            FullPath($"{piece}_Corner_C_1x1.png")!,
            FullPath($"{piece}_Joint_C_1x1.png")!);

        // Um nome que o catálogo não conhece fica de fora e a célula entra no sorteio.
        var named = (paintedTraps ?? [])
            .Distinct()
            .Select(name => Traps.FirstOrDefault(t => t.Name == name))
            .OfType<ArtChoice>()
            .ToDictionary(choice => choice.Name, Art);

        var tileset = Tileset.Create(
            ArtPixelsPerCell, images, walls, BackgroundShade, style.ShowGrid, traps, named,
            wallStrip: FullPath(strip),
            trapNames: random.Select(c => c.Name).ToList(), style: style, wallKind: kind, wallColor: color,
            artPaths: path => FullPath(path)!);
        // Sem o arquivo da água, o canal sai em cor chapada.
        if (style.Channel && FullPath(SewerWater) is { } water && File.Exists(water)) tileset.ChannelImage = water;
        if (FullPath(Floors.First(f => f.Name == "Paralelepípedos").File) is { } paving && File.Exists(paving))
            tileset.StreetImage = paving;
        return tileset;
    }

    /// <summary>
    /// Os tipos que se revezam nas sorteadas, na ordem escolhida, sem repetir. Um nome desconhecido
    /// vira o primeiro da lista.
    /// </summary>
    public static IReadOnlyList<ArtChoice> RandomTraps(string names) =>
        SplitTraps(names).Select(name => Find(Traps, c => c.Name, name)).Distinct().ToList();

    /// <summary>Metade da espessura de uma parede comum, em células.</summary>
    public const double DefaultWallHalf = 0.17;

    /// <summary>Metade da espessura da parede, em células, medida na faixa de cada modelo.</summary>
    public static double WallHalf(string wallName) => wallName switch
    {
        "Tijolo" or "Pedra talhada" => 0.16,
        "Pedra maciça" => 0.23,
        "Pedra lisa" => 0.17,
        "Pedra bruta" or "Pedra com argamassa" => 0.18,
        _ => IsWoodenWall(wallName) ? 0.11 : DefaultWallHalf,
    };

    public static bool IsWoodenWall(string wallName) => wallName.StartsWith("Madeira", StringComparison.Ordinal);

    /// <summary>Um grupo de pincéis de armadilha, com a explicação de como eles se comportam.</summary>
    public sealed record TrapGroup(string Id, string Name, string Hint, IReadOnlyList<string> Kinds);

    public static IReadOnlyList<TrapGroup> TrapGroups { get; } =
    [
        new("fences", "Cercas e grades",
            "Lado a lado viram uma cerca contínua que segue o desenho. Em volta de algo, fecha uma jaula.",
            ["Barra com espinhos", "Grade de ferro", "Barricada de estacas", "Guilhotina"]),
        new("areas", "Poças e áreas",
            "Vizinhas do mesmo tipo viram uma área só. Arraste para fazer lagos e trilhas.",
            ["Lava", "Ácido", "Fogo", "Espinhos", "Gás venenoso", "Raio", "Teia de aranha", "Estrepes"]),
        new("marks", "Marcas que crescem",
            "Vizinhas viram uma peça só, maior.",
            ["Runa mágica", "Explosão", "Rede"]),
        new("pits", "Fossos e alçapões",
            "Alinham-se às paredes. Vizinhos viram um buraco ou um poço de escada só.",
            ["Fosso aberto (metal)", "Fosso aberto (madeira)", "Fosso com escada", "Alçapão de madeira"]),
        new("devices", "Mecanismos",
            "Peças soltas que se ajeitam ao lugar. Perto da parede, a besta se prende nela.",
            ["Besta", "Planta carnívora", "Covo de pesca", "Ratoeira grande", "Ratoeira pequena",
             "Armadilha de caça", "Armadilha enferrujada"]),
        new("markers", "Marcadores",
            "Um X bem visível ou a sua própria imagem.",
            ["X vermelho (bem visível)", CustomTrap]),
    ];

    /// <summary>Nome desconhecido (de uma versão antiga das preferências) vira a primeira opção.</summary>
    private static T Find<T>(IReadOnlyList<T> list, Func<T, string> name, string wanted) =>
        list.FirstOrDefault(item => name(item) == wanted) ?? list[0];

    /// <summary>
    /// Descobre como a arte está guardada e devolve quem traduz (parte, caminho) no arquivo real.
    /// </summary>
    private static Func<int, string, string>? FindArt(string folder)
    {
        if (!Directory.Exists(folder)) return null;

        // Biblioteca única em WebP. Aceita a pasta de cima ou qualquer uma até "webp".
        // A pasta ".thumbnails", ao lado, tem só miniaturas e nunca é usada.
        string[] inside = [Path.Combine("FA Library", "assets", "webp"), Path.Combine("assets", "webp"), "webp", ""];
        foreach (var relative in inside)
        {
            var core = Path.Combine(folder, relative, "!Core_Settlements");
            if (!Directory.Exists(core)) continue;
            var themes = Path.GetDirectoryName(core)!;
            return (part, file) => PreferExisting(Path.Combine(part == 3 ? themes : core, file));
        }

        // Pacotes separados em PNG.
        var parts = new[] { FindPack(folder, 1), FindPack(folder, 2) };
        if (parts[0] is null || parts[1] is null) return null;
        // A parte 3 é opcional: só lava e ácido vêm dela, e sem ela viram o X vermelho.
        var third = FindPack(folder, 3) ?? Path.Combine(folder, "Core_Mapmaking_Pack_Part3");
        return (part, file) => part == 3
            ? Path.Combine(
                file.StartsWith("!Effects/", StringComparison.Ordinal) ? parts[0]! : third, "FA_Assets", file)
            : Path.Combine(parts[part - 1]!, "FA_Assets", "!Core_Settlements", file);
    }

    /// <summary>Na biblioteca nova os PNG viraram WebP; as texturas continuam em JPG.</summary>
    private static string PreferExisting(string file)
    {
        if (File.Exists(file)) return file;
        var webp = Path.ChangeExtension(file, ".webp");
        return File.Exists(webp) ? webp : file;
    }

    /// <summary>O nome da pasta termina na versão do pacote, que pode mudar.</summary>
    private static string? FindPack(string folder, int part) =>
        Directory.Exists(folder)
            ? Directory.GetDirectories(folder, $"Core_Mapmaking_Pack_Part{part}*").Order().LastOrDefault()
            : null;
}
