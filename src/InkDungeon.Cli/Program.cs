using System.Globalization;
using InkDungeon.Core;

const string help = """
    Gerador de masmorras procedural

    Uso: dotnet run --project src/InkDungeon.Cli -- [opções]

      --seed <n>       Semente do mapa (padrão: aleatória). A mesma semente gera o mesmo mapa.
      --width <n>      Largura em células (padrão: 60)
      --height <n>     Altura em células (padrão: 40)
      --leaf <n>       Tamanho mínimo de cada divisão; menor = mais salas (padrão: 10)
      --loops <0-1>    Chance de corredores extras por sala (padrão: 0.15)
      --treasure <0-1> Chance de tesouro por sala (padrão: 0.35)
      --traps <0-1>    Chance de armadilha por célula de corredor (padrão: 0.03)
      --room-traps <0-1> Chance de cada sala ter de 1 a 3 armadilhas (padrão: 0)
      --png <arquivo>  Caminho do PNG (padrão: ink-dungeon-<seed>.png)
      --cell <n>       Pixels por célula no PNG (padrão: 32; com --tokens ou --tileset, 64)
      --no-png         Não gera o PNG, só mostra o mapa em texto
      --tileset <json> Arte de paredes, pisos, portas e objetos, como em tileset.fa.json.
                       O que faltar é desenhado em cor chapada.
      --help           Mostra esta ajuda

    Criaturas (tokens da Forgotten Adventures, que você baixa à parte):

      --tokens <zip|pasta>  Biblioteca de tokens. Povoa as salas e lista os encontros.
      --monsters <lista>    Temas separados por vírgula, procurados no nome das pastas,
                            como Undead,Goblinoids (padrão: Adversaries e Creatures)
      --encounters <0-1>    Chance de encontro por sala (padrão: 0.6). Acima de 0, a sala
                            da saída sempre tem um chefe; com 0 não há encontros.
    """;

DotEnv.Load(Directory.GetCurrentDirectory(), AppContext.BaseDirectory);
var options = new GeneratorOptions();
var encounterOptions = new EncounterOptions();
var seed = Random.Shared.Next();
string? pngPath = null;
string? tokensPath = null;
string? monsters = null;
string? tilesetPath = null;
int? cellSize = null;
var encountersGiven = false;
var writePng = true;

try
{
    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--help" or "-h":
                Console.WriteLine(help);
                return 0;
            case "--seed": seed = ReadInt(args, ref i); break;
            case "--width": options = options with { Width = ReadInt(args, ref i) }; break;
            case "--height": options = options with { Height = ReadInt(args, ref i) }; break;
            case "--leaf": options = options with { MinLeafSize = ReadInt(args, ref i) }; break;
            case "--loops": options = options with { ExtraCorridorChance = ReadDouble(args, ref i) }; break;
            case "--treasure": options = options with { TreasureChance = ReadDouble(args, ref i) }; break;
            case "--traps": options = options with { TrapChance = ReadDouble(args, ref i) }; break;
            case "--room-traps": options = options with { RoomTrapChance = ReadDouble(args, ref i) }; break;
            case "--png": pngPath = ReadValue(args, ref i); break;
            case "--cell": cellSize = ReadInt(args, ref i); break;
            case "--no-png": writePng = false; break;
            case "--tokens": tokensPath = ReadValue(args, ref i); break;
            case "--tileset": tilesetPath = ReadValue(args, ref i); break;
            case "--monsters": monsters = ReadValue(args, ref i); break;
            case "--encounters":
                encounterOptions = encounterOptions with { Chance = ReadDouble(args, ref i) };
                encountersGiven = true;
                break;
            default: throw new ArgumentException($"Opção desconhecida: {args[i]}");
        }
    }

    if (tokensPath is null && (monsters is not null || encountersGiven))
        throw new ArgumentException("--monsters e --encounters precisam de --tokens.");

    var dungeon = DungeonGenerator.Generate(seed, options);

    var tileset = tilesetPath is null ? null : Tileset.Load(tilesetPath);
    foreach (var file in tileset?.MissingFiles ?? [])
        Console.Error.WriteLine($"Aviso: arte não encontrada, usando cor chapada: {file}");

    // Os tokens são lidos do lugar onde o usuário os guardou; nada é copiado.
    using var library = tokensPath is null ? null : TokenLibrary.Open(tokensPath);
    IReadOnlyList<Encounter> encounters = [];
    if (library is not null)
    {
        var themes = TokenPool.ParseThemes(monsters ?? "");
        var pool = TokenPool.Select(library.Tokens, themes);
        if (pool.Count == 0)
        {
            var groups = TokenPool.Select(library.Tokens).Select(t => t.GroupPath).Distinct();
            throw new ArgumentException(
                $"Nenhum token disponível para os encontros. Pastas do padrão:{Environment.NewLine}  " +
                string.Join(Environment.NewLine + "  ", groups));
        }

        foreach (var theme in TokenPool.UnmatchedThemes(library.Tokens, themes))
            Console.Error.WriteLine($"Aviso: nenhum token no tema \"{theme}\".");

        encounters = EncounterGenerator.Generate(dungeon, pool, encounterOptions);
    }

    Console.WriteLine(AsciiRenderer.Render(dungeon));
    Console.WriteLine(AsciiRenderer.Legend);
    Console.WriteLine($"Semente: {seed} | {dungeon.Width}x{dungeon.Height} células | {dungeon.Rooms.Count} salas");

    if (library is not null)
    {
        Console.WriteLine();
        Console.WriteLine(EncounterReport.Render(dungeon, encounters));
    }

    if (writePng)
    {
        pngPath ??= $"ink-dungeon-{seed}.png";
        var hasArt = library is not null || tileset is not null;
        cellSize ??= hasArt ? PngRenderer.DefaultTokenCellSize : PngRenderer.DefaultCellSize;
        PngRenderer.Save(
            dungeon, pngPath, cellSize.Value,
            encounters.SelectMany(e => e.Creatures).ToList(), library, tileset);
        Console.WriteLine($"PNG salvo em: {Path.GetFullPath(pngPath)}");
    }

    return 0;
}
catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
{
    Console.Error.WriteLine($"Erro: {ex.Message}");
    Console.Error.WriteLine("Use --help para ver as opções.");
    return 1;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
{
    // Arquivo de tokens ausente ou danificado, ou PNG que não pôde ser gravado.
    Console.Error.WriteLine($"Erro: {ex.Message}");
    return 1;
}

static string ReadValue(string[] args, ref int i)
{
    if (i + 1 >= args.Length) throw new ArgumentException($"Faltou o valor de {args[i]}.");
    return args[++i];
}

static int ReadInt(string[] args, ref int i)
{
    var name = args[i];
    var value = ReadValue(args, ref i);
    return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
        ? n
        : throw new ArgumentException($"{name} espera um número inteiro, recebeu \"{value}\".");
}

static double ReadDouble(string[] args, ref int i)
{
    var name = args[i];
    var value = ReadValue(args, ref i);
    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !(n >= 0 && n <= 1))
        throw new ArgumentException($"{name} espera um número entre 0 e 1 (com ponto), recebeu \"{value}\".");
    return n;
}
