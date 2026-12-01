using System.Text.Json;
using InkDungeon.Core;

namespace InkDungeon.App;

/// <summary>O que aconteceu ao ler um desenho guardado.</summary>
internal enum StoredDrawing { Missing, Loaded, Unreadable }

/// <summary>As opções da janela, lembradas entre uma execução e outra. Da arte, guarda só o caminho.</summary>
internal sealed record AppSettings
{
    public const double DefaultSplitRatio = 0.56;

    /// <summary>Troca a pasta das preferências, para experimentar sem mexer nas do usuário.</summary>
    public const string FolderVariable = "INK_DUNGEON_SETTINGS_DIR";

    public int Seed { get; init; } = 42;
    public int Width { get; init; } = 60;
    public int Height { get; init; } = 40;
    public int Leaf { get; init; } = 10;
    public int LoopsPercent { get; init; } = 15;
    public int TreasurePercent { get; init; } = 35;
    public int TrapPercent { get; init; } = 3;
    public int RoomTrapPercent { get; init; } = 25;

    /// <summary>"Formato do mapa" do gerador aleatório (um nome de <see cref="MapFormats.All"/>).</summary>
    public string Layout { get; init; } = MapFormats.Automatic;

    public bool Furnish { get; init; } = true;

    /// <summary>O ambiente dos móveis (um nome de <see cref="FurnishingModels.All"/>); vazio = automático.</summary>
    public string Furnishing { get; init; } = "";
    public bool Doors { get; init; } = true;
    public bool UseArt { get; init; } = true;
    public MapStyle Style { get; init; } = new() { ShowGrid = false };
    public string AssetsFolder { get; init; } = "";
    public int CellSize { get; init; } = 64;
    public string SaveFolder { get; init; } = "";

    // A janela.
    public SidePage SidePage { get; init; }
    public bool SidePanelVisible { get; init; } = true;
    public ViewMode ViewMode { get; init; } = ViewMode.Split;
    public double SplitRatio { get; init; } = DefaultSplitRatio;
    public string[] CollapsedBrushGroups { get; init; } = ["markers", .. LotGroups];

    private static IEnumerable<string> LotGroups => MapCatalog.ExtraBrushGroups.Select(g => g.Id);
    public string LastTrap { get; init; } = ""; // vazio = sorteada

    /// <summary>As imagens do próprio usuário que viraram pincel; guarda só os caminhos.</summary>
    public string[] MyArt { get; init; } = [];
    public bool CanvasGrid { get; init; }

    /// <summary>O arquivo do desenho aberto; vazio num desenho ainda não salvo.</summary>
    public string SketchFile { get; init; } = "";

    internal static string Folder =>
        Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } folder
            ? folder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InkDungeon");

    /// <summary>Na primeira vez com o nome novo, traz as opções, o desenho e as cópias do nome antigo.</summary>
    public static void BringOldFolder()
    {
        if (Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 }) return;
        // Do nome mais recente para o mais antigo: o primeiro que existir é copiado (os outros não mudam nada,
        // porque a pasta nova passa a existir).
        var data = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var old in new[] { "DungeonPainter", "Masmorra" }) CopyOnce(Path.Combine(data, old), Folder);
    }

    /// <summary>
    /// Copia a pasta antiga, que fica onde está, só se a nova ainda não existe. A cópia é montada à parte
    /// e só então ganha o nome certo: interrompida no meio, é refeita na próxima vez.
    /// </summary>
    internal static void CopyOnce(string from, string to)
    {
        if (!Directory.Exists(from) || Directory.Exists(to)) return;
        var partial = to + ".copiando";
        try
        {
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            Directory.CreateDirectory(partial);
            foreach (var folder in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(partial, Path.GetRelativePath(from, folder)));
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(partial, Path.GetRelativePath(from, file)));
            Directory.Move(partial, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem a cópia o programa abre com as opções padrão; a pasta antiga continua intacta.
        }
    }

    private static string FilePath => Path.Combine(Folder, "settings.json");

    /// <summary>O desenho em andamento, guardado ao fechar.</summary>
    internal static string SketchPath => Path.Combine(Folder, "desenho.json");

    /// <summary>
    /// Lê um desenho. "Não existe" e "não deu para ler" são coisas diferentes: um arquivo estragado ou
    /// preso por outro programa ainda é trabalho do usuário, e não pode ser gravado por cima.
    /// </summary>
    public static StoredDrawing ReadSketch(string path, out FreeSketch? sketch)
    {
        sketch = null;
        if (!File.Exists(path)) return StoredDrawing.Missing;
        try
        {
            sketch = FreeSketch.FromJson(File.ReadAllText(path));
            return StoredDrawing.Loaded;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return StoredDrawing.Unreadable;
        }
    }

    /// <summary>Guarda o desenho em andamento. False se não deu para gravar.</summary>
    public static bool SaveSketch(FreeSketch sketch)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            SafeFile.WriteAllText(SketchPath, sketch.ToJson());
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // não é motivo para travar o fechamento: a janela guarda uma cópia à parte
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) &&
                JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) is { Style: not null } saved)
                return saved.Normalized();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Preferências ilegíveis não impedem o programa de abrir.
        }

        var found = FindAssets();
        return new AppSettings { AssetsFolder = found ?? "", UseArt = found is not null };
    }

    /// <summary>Conserta o que um arquivo antigo ou mexido à mão tiver de estranho.</summary>
    internal AppSettings Normalized() => this with
    {
        // As caixas da página Visual abrem sempre desmarcadas (o canal de água segue o terreno).
        Style = WithoutNulls(Style) with { ShowGrid = false, Outline = OutlineStyle.AsDrawn },
        Layout = Layout ?? MapFormats.Automatic,
        Furnishing = Furnishing ?? "",
        AssetsFolder = AssetsFolder ?? "",
        SaveFolder = SaveFolder ?? "",
        SidePage = Enum.IsDefined(SidePage) ? SidePage : SidePage.Brushes,
        ViewMode = Enum.IsDefined(ViewMode) ? ViewMode : ViewMode.Split,
        SplitRatio = double.IsFinite(SplitRatio) ? Math.Clamp(SplitRatio, 0.3, 0.75) : DefaultSplitRatio,
        // Com tantos pincéis, os grupos de peças mapeadas em lotes abrem sempre recolhidos (a busca os abre).
        CollapsedBrushGroups = (CollapsedBrushGroups ?? ["markers"]).Union(LotGroups).ToArray(),
        LastTrap = LastTrap ?? "",
        MyArt = (MyArt ?? []).Where(f => f is not null && CustomArt.Accepts(f)).Distinct().ToArray(),
        SketchFile = SketchFile ?? "",
    };

    // Um "null" escrito à mão numa opção do visual derrubaria a janela ao abrir.
    private static MapStyle WithoutNulls(MapStyle style)
    {
        var usual = new MapStyle();
        return style with
        {
            Wall = style.Wall ?? usual.Wall, WallColor = style.WallColor ?? usual.WallColor,
            RoomFloor = style.RoomFloor ?? usual.RoomFloor,
            CorridorFloor = style.CorridorFloor ?? usual.CorridorFloor,
            Background = style.Background ?? usual.Background, Door = style.Door ?? usual.Door,
            Trap = style.Trap ?? usual.Trap, TrapFile = style.TrapFile ?? usual.TrapFile,
            Treasure = style.Treasure ?? usual.Treasure,
        };
    }

    /// <summary>
    /// Primeira execução: a pasta de INK_DUNGEON_ART_DIR (arquivo .env); senão procura "FA Studio" na área de
    /// trabalho e depois Downloads.
    /// </summary>
    private static string? FindAssets()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates =
        [
            Environment.GetEnvironmentVariable("INK_DUNGEON_ART_DIR") ?? "",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FA Studio"),
            Path.Combine(home, "Downloads"),
        ];
        return candidates.FirstOrDefault(MapCatalog.HasArt);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Não conseguir lembrar as opções não é motivo para travar o fechamento.
        }
    }
}
