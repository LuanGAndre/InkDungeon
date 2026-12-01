using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using SkiaSharp;

namespace InkDungeon.Core;

/// <summary>As três peças de parede. As outras posições saem delas, girando.</summary>
/// <param name="Straight">Peça reta, deitada (liga esquerda e direita).</param>
/// <param name="Corner">Canto que liga a direita com a parte de baixo.</param>
/// <param name="Cross">Cruzamento das quatro direções.</param>
public sealed record WallPieces(string Straight, string Corner, string Cross);

/// <summary>Como a imagem de uma armadilha é posta na célula.</summary>
public enum TrapLayout
{
    /// <summary>Um objeto no tamanho próprio da arte.</summary>
    AsIs,

    /// <summary>Reduz ou aumenta a imagem para caber numa célula.</summary>
    Fit,

    /// <summary>A imagem é uma textura (lava, ácido) que enche uma poça.</summary>
    Pool,

    /// <summary>Um buraco escuro com quatro cópias da imagem (estacas vistas de cima).</summary>
    SpikePit,

    /// <summary>Várias cópias espalhadas sobre o piso (estrepes).</summary>
    Scatter,

    /// <summary>Três camadas giradas, para arte quase transparente aparecer (gás, teia).</summary>
    Layered,

    /// <summary>Alçapão de metal aberto. Vários juntos viram um buraco grande com borda de metal.</summary>
    MetalPit,

    /// <summary>Como <see cref="MetalPit"/>, com borda de madeira.</summary>
    WoodPit,
}

/// <summary>A aparência de um tipo de armadilha.</summary>
/// <param name="Spreads">
/// True para o que se alastra (lava, ácido, gás): no desenho, as que se tocam viram uma área só.
/// </param>
public sealed record TrapArt(string File, TrapLayout Layout = TrapLayout.AsIs, bool Spreads = false);

/// <summary>
/// Que imagem usar para cada tipo de célula, lido de um JSON. Guarda só caminhos:
/// a arte fica onde o usuário a pôs. O que faltar é desenhado em cor chapada.
/// </summary>
public sealed class Tileset
{
    /// <summary>A textura da água do canal; null = sem canal ou sem a arte.</summary>
    internal string? ChannelImage { get; set; }

    /// <summary>A textura das ruas de vila; null = sem a arte.</summary>
    internal string? StreetImage { get; set; }

    private readonly Dictionary<Tile, string> _images;

    private Tileset(
        int pixelsPerCell, Dictionary<Tile, string> images, WallPieces? walls,
        double backgroundShade, List<string> missing)
    {
        PixelsPerCell = pixelsPerCell;
        _images = images;
        Walls = walls;
        BackgroundShade = backgroundShade;
        MissingFiles = missing;
    }

    /// <summary>Quantos pixels da arte equivalem a uma célula (200 nos pacotes de mapa da FA).</summary>
    public int PixelsPerCell { get; }

    /// <summary>Null se não houver as três peças; aí as paredes ficam em cor chapada.</summary>
    public WallPieces? Walls { get; }

    /// <summary>
    /// Faixa de parede ("Straight_Path") que o desenho livre curva por qualquer contorno.
    /// Null = parede em cor chapada.
    /// </summary>
    public string? WallStrip { get; private init; }

    /// <summary>Quanto escurecer o fundo de rocha: 0 = original, 1 = preto.</summary>
    public double BackgroundShade { get; }

    /// <summary>Arquivos citados na configuração que não existem.</summary>
    public IReadOnlyList<string> MissingFiles { get; }

    /// <summary>Linhas da grade sobre o piso.</summary>
    public bool ShowGrid { get; private init; } = true;

    /// <summary>
    /// Tipos de armadilha que se revezam no mapa; um item nulo é o marcador de cor chapada.
    /// Vazio = todas usam <see cref="ImageFor"/>.
    /// </summary>
    public IReadOnlyList<TrapArt?> Traps { get; private init; } = [];

    /// <summary>
    /// Arte pelo nome do tipo, para armadilhas cujo tipo foi escolhido célula a célula.
    /// Um item nulo é o marcador de cor chapada.
    /// </summary>
    public IReadOnlyDictionary<string, TrapArt?> NamedTraps { get; private init; } =
        new Dictionary<string, TrapArt?>();

    /// <summary>Os nomes de <see cref="Traps"/>, na mesma ordem, quando se sabe.</summary>
    public IReadOnlyList<string> TrapNames { get; private init; } = [];

    /// <summary>A aparência escolhida, nos tilesets do catálogo.</summary>
    public MapStyle? Style { get; private init; }

    /// <summary>O modelo e a cor de parede de verdade (a escolha pode não existir na pasta).</summary>
    public WallKind? WallKind { get; private init; }

    public WallColor? WallColor { get; private init; }

    private Func<string, string>? ArtPaths { get; init; }

    /// <summary>Se dá para buscar mais arte pelo nome do catálogo.</summary>
    internal bool HasArtFolder => ArtPaths is not null;

    /// <summary>O arquivo de um caminho do catálogo ("1|Combat/..."); null se não existir.</summary>
    internal string? ArtFile(string catalogPath) =>
        ArtPaths?.Invoke(catalogPath) is { } file && File.Exists(file) ? file : null;

    /// <summary>O tipo de um nome pintado, com a arte deste tileset; null se ele não o conhece.</summary>
    internal TrapProfile? ProfileFor(string name)
    {
        if (!NamedTraps.TryGetValue(name, out var art))
        {
            var index = TrapNames.ToList().IndexOf(name);
            if (index < 0 || index >= Traps.Count) return null;
            art = Traps[index];
        }
        return new TrapProfile(name, TrapProfiles.BehaviorOf(name, art), Openable(art));
    }

    /// <summary>Os tipos que se revezam nas armadilhas sorteadas.</summary>
    internal IReadOnlyList<TrapProfile> RandomPool() => Traps
        .Select((art, i) =>
        {
            var name = i < TrapNames.Count ? TrapNames[i] : $"armadilha {i + 1}";
            return new TrapProfile(name, TrapProfiles.BehaviorOf(name, art), Openable(art));
        })
        .ToList();

    // ---------- Imagens que não abrem ----------

    // O resultado vale enquanto o arquivo não mudar: decodificar uma vez por arquivo basta.
    private static readonly ConcurrentDictionary<(string File, long Stamp, long Length), bool> Decodable = new();

    private readonly ConcurrentDictionary<string, bool> _unreadable = new(StringComparer.Ordinal);

    /// <summary>Imagens de armadilha que existem mas não abrem (estragadas, ou nem são imagens).</summary>
    internal IReadOnlyCollection<string> UnreadableFiles => _unreadable.Keys.Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// A arte, ou null se a imagem dela não abre: aí a armadilha vira o X, como quando o arquivo falta,
    /// em vez de derrubar o mapa inteiro. É o caso de uma imagem própria estragada.
    /// </summary>
    private TrapArt? Openable(TrapArt? art)
    {
        if (art is null || Decodes(art.File)) return art;
        _unreadable[art.File] = true;
        return null;
    }

    private static bool Decodes(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists) return true; // o que falta já é avisado como não encontrado
            return Decodable.GetOrAdd((file, info.LastWriteTimeUtc.Ticks, info.Length), key =>
            {
                using var data = SKData.CreateCopy(File.ReadAllBytes(key.File));
                using var bitmap = SKBitmap.Decode(data);
                return bitmap is not null;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Monta um tileset direto no código. Arquivos que não existem viram cor chapada.</summary>
    /// <param name="images">Caminhos completos; um valor nulo deixa o tipo em cor chapada.</param>
    /// <param name="artPaths">Traduz um caminho do catálogo no arquivo da pasta da arte.</param>
    public static Tileset Create(
        int pixelsPerCell, IReadOnlyDictionary<Tile, string?> images, WallPieces? walls,
        double backgroundShade = 0, bool showGrid = true, IReadOnlyList<TrapArt?>? traps = null,
        IReadOnlyDictionary<string, TrapArt?>? namedTraps = null, string? wallStrip = null,
        IReadOnlyList<string>? trapNames = null, MapStyle? style = null, WallKind? wallKind = null,
        WallColor? wallColor = null, Func<string, string>? artPaths = null)
    {
        var missing = new List<string>();
        bool Exists(string file)
        {
            if (File.Exists(file)) return true;
            missing.Add(file);
            return false;
        }

        var found = new Dictionary<Tile, string>();
        foreach (var (tile, file) in images)
            if (file is not null && Exists(file)) found[tile] = file;

        if (walls is not null)
        {
            // Conta todas as peças que faltam, não só a primeira.
            string[] pieces = [walls.Straight, walls.Corner, walls.Cross];
            if (pieces.Count(Exists) < pieces.Length) walls = null;
        }

        var kinds = (traps ?? []).Select(art => art is not null && Exists(art.File) ? art : null).ToList();
        // O primeiro objeto também responde por ImageFor(Tile.Trap).
        if (kinds is [{ Layout: TrapLayout.AsIs } first, ..]) found[Tile.Trap] = first.File;

        var named = (namedTraps ?? new Dictionary<string, TrapArt?>()).ToDictionary(
            entry => entry.Key,
            // Um arquivo já visto na lista acima não é contado de novo entre os que faltam.
            entry => entry.Value is { } art && (kinds.Contains(art) || (!missing.Contains(art.File) && Exists(art.File)))
                ? art
                : null);

        return new Tileset(pixelsPerCell, found, walls, backgroundShade, missing)
        {
            ShowGrid = showGrid,
            Traps = kinds,
            NamedTraps = named,
            WallStrip = wallStrip is not null && Exists(wallStrip) ? wallStrip : null,
            TrapNames = trapNames ?? [],
            Style = style,
            WallKind = wallKind,
            WallColor = wallColor,
            ArtPaths = artPaths,
        };
    }

    /// <summary>
    /// Imagem da célula. Em Floor e Corridor é uma textura repetida; em Wall, a textura da rocha;
    /// nos outros tipos, um objeto desenhado sobre o piso. Null = usar a cor chapada.
    /// </summary>
    public string? ImageFor(Tile tile) => _images.GetValueOrDefault(tile);

    private sealed record Entry(
        string? Image = null, string? Straight = null, string? Corner = null,
        string? Cross = null, double? Shade = null, string? Path = null);

    private sealed record Config(
        string? Root = null, int PixelsPerCell = 200, Dictionary<string, Entry?>? Tiles = null);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // pega erros de digitação
    };

    /// <summary>
    /// Lê a configuração. Caminhos relativos partem de "root", que por sua vez parte da pasta do JSON
    /// e aceita variáveis de ambiente, como %USERPROFILE%.
    /// </summary>
    public static Tileset Load(string configPath)
    {
        Config config;
        try
        {
            config = JsonSerializer.Deserialize<Config>(File.ReadAllText(configPath), Json)
                ?? throw new InvalidDataException($"Tileset vazio: {configPath}");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Tileset com JSON inválido ({configPath}): {ex.Message}", ex);
        }

        if (config.PixelsPerCell < 1)
            throw new InvalidDataException("pixelsPerCell precisa ser maior que zero.");

        var configFolder = Path.GetDirectoryName(Path.GetFullPath(configPath))!;
        var root = Path.GetFullPath(Environment.ExpandEnvironmentVariables(config.Root ?? "."), configFolder);

        var missing = new List<string>();
        string? Resolve(string? file)
        {
            if (string.IsNullOrWhiteSpace(file)) return null;
            var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(file), root);
            if (File.Exists(full)) return full;
            missing.Add(full);
            return null;
        }

        var images = new Dictionary<Tile, string>();
        WallPieces? walls = null;
        var shade = 0.0;
        string? strip = null;

        foreach (var (name, entry) in config.Tiles ?? [])
        {
            // Enum.TryParse aceitaria números; só os nomes valem.
            if (!Enum.TryParse<Tile>(name, ignoreCase: true, out var tile) || char.IsAsciiDigit(name[0]))
                throw new InvalidDataException(
                    $"Tipo de célula desconhecido no tileset: \"{name}\". Use: {string.Join(", ", Enum.GetNames<Tile>())}.");
            if (entry is null) continue;

            if (Resolve(entry.Image) is { } image) images[tile] = image;

            if (tile != Tile.Wall)
            {
                if ((entry.Straight ?? entry.Corner ?? entry.Cross ?? entry.Path) is not null || entry.Shade is not null)
                    throw new InvalidDataException($"straight, corner, cross, path e shade só valem em Wall, não em {name}.");
                continue;
            }

            shade = entry.Shade ?? 0;
            if (!(shade >= 0 && shade <= 1))
                throw new InvalidDataException("shade precisa estar entre 0 e 1.");

            strip = Resolve(entry.Path);
            var straight = Resolve(entry.Straight);
            var corner = Resolve(entry.Corner);
            var cross = Resolve(entry.Cross);
            if (straight is not null && corner is not null && cross is not null)
                walls = new WallPieces(straight, corner, cross);
        }

        return new Tileset(config.PixelsPerCell, images, walls, shade, missing) { WallStrip = strip };
    }
}
