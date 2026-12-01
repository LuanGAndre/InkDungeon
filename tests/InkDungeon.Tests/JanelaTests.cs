using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using InkDungeon.App;
using InkDungeon.Core;
using SkiaSharp;

namespace InkDungeon.Tests;

/// <summary>
/// As regras e a pintura da tela de desenho do aplicativo (compiladas direto do código-fonte, sem
/// janela). Só dependem do contrato das peças, para continuarem valendo quando os arrumadores mudarem.
/// </summary>
public sealed class JanelaTests
{
    private static PlacementOptions Options(int seed = 7) =>
        PlacementOptions.For(new MapStyle { Trap = MapCatalog.JoinTraps(["Lava", "Besta"]) }, seed, true);

    /// <summary>Uma sala à direita e um corredor riscado entrando nela.</summary>
    private static FreeSketch RoomAndCorridor()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(14, 4), new(26, 4), new(26, 16), new(14, 16)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 9.5), new(14.5, 9.5)]));
        return sketch;
    }

    private static MapLayout Arrange(FreeSketch sketch) => PlacementEngine.Arrange(sketch, Options());

    private static string Describe(Piece piece) => string.Join(
        "|", piece.GetType().Name, piece.Name,
        string.Join(";", piece.Flat.SelectMany(f => f.Contours).SelectMany(c => c)
            .Select(v => v.X.ToString("F3", CultureInfo.InvariantCulture) + "/" + v.Y.ToString("F3", CultureInfo.InvariantCulture))));

    [Fact]
    public void CadaTipoDeArmadilhaEstaEmUmGrupoDePinceisSo()
    {
        var grouped = MapCatalog.TrapGroups.SelectMany(g => g.Kinds).ToList();

        Assert.Equal(grouped.Count, grouped.Distinct().Count());
        Assert.Equal(MapCatalog.Traps.Select(t => t.Name).Order(), grouped.Order());
    }

    [Fact]
    public void CopiaComChaoCompartilhadoNaoRefazOChaoNemMexeNoOriginal()
    {
        var sketch = RoomAndCorridor();
        var geometry = sketch.Geometry;

        var copy = sketch.CloneWithSharedFloor();

        Assert.Same(geometry, copy.Geometry);
        Assert.True(copy.Place(new SketchItem(Tile.Trap, 20, 10, "Lava")));
        Assert.Empty(sketch.Items);
        copy.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(8, 3), new(8, 7), new(3, 7)]));
        Assert.Same(geometry, sketch.Geometry);
        Assert.NotSame(geometry, copy.Geometry);
    }

    [Theory]
    [InlineData("Barra com espinhos", 19.0, 8.0)]
    [InlineData(null, 21.3, 12.1)]
    [InlineData("Lava", 18.9, 10.0)]
    public void OFantasmaMostraExatamenteOQueOCliqueFaz(string? kind, double x, double y)
    {
        var sketch = RoomAndCorridor();
        var stroke = sketch.NextStroke();
        sketch.AddItem(new SketchItem(Tile.Trap, 18, 8, "Barra com espinhos", Stroke: stroke));
        sketch.AddItem(new SketchItem(Tile.Trap, 17.9, 10, "Lava", Stroke: stroke + 1));
        var before = sketch.ToJson();
        var candidate = CanvasRules.Candidate(sketch, SketchTool.Trap, kind, new Vec2(x, y), sketch.NextStroke())!;

        var ghost = CanvasRules.GhostFor(sketch, Arrange(sketch), candidate, Options())!;

        Assert.Equal(before, sketch.ToJson()); // olhar não muda o desenho
        Assert.All(ghost.Pieces, p => Assert.Contains(p.Sources, s => ReferenceEquals(s, ghost.Item)));
        var clicked = sketch.Clone();
        Assert.True(clicked.Place(candidate));
        var placed = clicked.Items[^1];
        var after = Arrange(clicked).PiecesOf(placed).Select(Describe);
        Assert.Equal(after, ghost.Pieces.Select(Describe));
    }

    [Fact]
    public void OFantasmaDizOQueSairiaDoLugarESomeOndeNadaMudaria()
    {
        var sketch = RoomAndCorridor();
        sketch.AddItem(new SketchItem(Tile.Treasure, 20, 10));
        sketch.AddItem(new SketchItem(Tile.Trap, 22, 12, "Besta"));
        var layout = Arrange(sketch);

        var over = CanvasRules.Candidate(sketch, SketchTool.Trap, "Lava", new Vec2(20.2, 10), sketch.NextStroke())!;
        var same = CanvasRules.Candidate(sketch, SketchTool.Trap, "Besta", new Vec2(22.2, 12), sketch.NextStroke())!;

        Assert.Equal(sketch.Items[0], Assert.Single(CanvasRules.GhostFor(sketch, layout, over, Options())!.Replaced));
        Assert.Null(CanvasRules.GhostFor(sketch, layout, same, Options())); // o clique não faria nada
    }

    [Fact]
    public void OBotaoDireitoTiraAPortaAutomaticaDeVez()
    {
        var sketch = RoomAndCorridor();
        var layout = Arrange(sketch);
        var door = Assert.Single(layout.Pieces.OfType<DoorPiece>(), d => d.Automatic);

        var target = CanvasRules.RemovalAt(layout, sketch.Map, door.Chord.Middle)!;

        Assert.True(target.SuppressesDoor);
        Assert.True(target.Whole);
        Assert.True(CanvasRules.Remove(sketch, target));
        Assert.Single(sketch.NoDoors);
        Assert.DoesNotContain(Arrange(sketch).Pieces, p => p is DoorPiece { Automatic: true });
    }

    [Fact]
    public void OBotaoDireitoTiraOQueAPecaIndicar()
    {
        var sketch = RoomAndCorridor();
        sketch.AddItem(new SketchItem(Tile.Trap, 20, 10, "Besta"));
        var layout = Arrange(sketch);
        var at = new Vec2(20, 10);

        var target = CanvasRules.RemovalAt(layout, sketch.Map, at)!;

        Assert.Equal(layout.PieceAt(at)!.ItemsToRemoveAt(at), target.Items);
        Assert.True(CanvasRules.Remove(sketch, target));
        Assert.Empty(sketch.Items);
        Assert.Null(CanvasRules.RemovalAt(Arrange(sketch), sketch.Map, at)); // no chão vazio não há o que tirar
    }

    [Fact]
    public void OQueOChaoRecortaNaoSeClicaNaRocha()
    {
        var sketch = RoomAndCorridor();
        var circle = new[] { new Vec2(25, 3), new Vec2(27, 3), new Vec2(27, 5), new Vec2(25, 5) };
        var decal = new AreaPiece(TrapProfiles.Named("Lava")!, PieceLayer.Area, "Lava", [])
        {
            Flat = [new FlatPart(FlatRole.Trap, circle, "Lava")],
        };
        var layout = new MapLayout([decal], []);

        Assert.Same(decal, CanvasRules.PieceUnder(layout, sketch.Map, new Vec2(25.5, 4.5)));
        Assert.Null(CanvasRules.PieceUnder(layout, sketch.Map, new Vec2(26.7, 3.3)));
    }

    [Fact]
    public void UmCliqueNaMetadeDeForaDaParedeValeNoChao()
    {
        var sketch = RoomAndCorridor();

        var near = CanvasRules.OntoFloor(sketch, new Vec2(26.12, 12));

        Assert.NotNull(near);
        Assert.True(sketch.IsFloor(near.Value.X, near.Value.Y));
        Assert.InRange(near.Value.X, 25.9, 26.0);
        Assert.Null(CanvasRules.OntoFloor(sketch, new Vec2(26.5, 12)));
    }

    [Fact]
    public void ArrastarUmaArmadilhaNaoDerrubaPortaNemBau()
    {
        var sketch = RoomAndCorridor();
        sketch.AddItem(new SketchItem(Tile.Treasure, 20, 10));
        sketch.AddItem(new SketchItem(Tile.Trap, 22, 10, "Lava"));

        Assert.True(CanvasRules.DragWouldCover(sketch, new SketchItem(Tile.Trap, 20.4, 10, "Barra com espinhos")));
        Assert.False(CanvasRules.DragWouldCover(sketch, new SketchItem(Tile.Trap, 22.3, 10, "Barra com espinhos")));
        Assert.False(CanvasRules.DragWouldCover(sketch, new SketchItem(Tile.Treasure, 20.1, 10)));
    }

    [Fact]
    public void AChaveDasOpcoesSoMudaQuandoAsPecasPodemMudar()
    {
        var style = new MapStyle { Trap = "Lava" };
        var key = CanvasRules.KeyOf(PlacementOptions.For(style, 3, true));

        Assert.Equal(key, CanvasRules.KeyOf(PlacementOptions.For(style with { ShowGrid = false, RoomFloor = "Pedrinhas" }, 3, true)));
        Assert.NotEqual(key, CanvasRules.KeyOf(PlacementOptions.For(style, 4, true)));
        Assert.NotEqual(key, CanvasRules.KeyOf(PlacementOptions.For(style, 3, false)));
        Assert.NotEqual(key, CanvasRules.KeyOf(PlacementOptions.For(style with { Trap = "Besta" }, 3, true)));
        Assert.NotEqual(key, CanvasRules.KeyOf(PlacementOptions.For(style with { Wall = "Pedra maciça" }, 3, true)));
        Assert.NotEqual(key, CanvasRules.KeyOf(PlacementOptions.For(style with { Treasure = "Losango dourado" }, 3, true)));
    }

    [Fact]
    public void SemArteAPreviaUsaExatamenteAsOpcoesDaTela()
    {
        var options = Options(11);

        var preview = DrawingRenderer.PlacementFor(null, new DrawingOptions { Placement = options, Seed = 99 });

        Assert.Same(options, preview);
    }

    [Fact]
    public void ATelaPintaAsPecasNaMesmaOrdemDaPrevia()
    {
        // Uma sala de 12 x 10 com a parede direita em x = 14; escala de 20 px por quadrado.
        var sketch = new FreeSketch(20, 14);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(14, 2), new(14, 12), new(2, 12)]));
        IReadOnlyList<Vec2> Box(double x0, double y0, double x1, double y1) =>
            [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];
        var lava = new AreaPiece(TrapProfiles.Named("Lava")!, PieceLayer.Area, "Lava", [])
        {
            Flat = [new FlatPart(FlatRole.Trap, Box(12.5, 3, 15.5, 5), "Lava")],
        };
        var fence = new FencePiece(FenceStyle.Spikes, [new FenceRun([new(12, 7), new(15, 7)], false)], "Cerca", [])
        {
            Flat = [new FlatPart(FlatRole.Trap, Box(12, 6.6, 15, 7.4), "Barra com espinhos")],
        };
        var gold = new TreasurePiece(TreasureTier.Trove, new Vec2(6, 4), 1, [], "Tesouro", [])
        {
            Flat = [new FlatPart(FlatRole.Gold, Box(5, 3, 7, 5)) { Layer = PieceLayer.Gold }],
        };
        var gas = new AreaPiece(TrapProfiles.Named("Gás venenoso")!, PieceLayer.Veil, "Gás", [])
        {
            Flat = [new FlatPart(FlatRole.Trap, Box(4, 8, 7, 10), "Gás venenoso") { Outlined = false }],
        };
        var layout = new MapLayout([lava, fence, gold, gas], []);
        using var bitmap = new SKBitmap(new SKImageInfo(400, 280, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
            CanvasPainter.PaintMap(canvas, sketch, layout, new CanvasView(20, 0, 0), grid: false);
        SKColor Pixel(double x, double y) => bitmap.GetPixel((int)(x * 20), (int)(y * 20));

        Assert.Equal(FlatPalette.Trap("Lava"), Pixel(13.2, 4));
        Assert.Equal(CanvasPainter.Wall, Pixel(14.05, 4));                       // a parede cobre a lava
        Assert.Equal(CanvasPainter.Paper, Pixel(15.2, 4));                       // e a rocha fica limpa
        Assert.Equal(FlatPalette.Trap("Barra com espinhos"), Pixel(14.05, 7));    // a cerca passa por cima da parede
        Assert.Equal(FlatPalette.Gold, Pixel(6, 4));
        var veiled = Pixel(5.5, 9);                                               // o gás deixa ver o chão
        Assert.NotEqual(FlatPalette.Trap("Gás venenoso"), veiled);
        Assert.NotEqual(CanvasPainter.Room, veiled);
        Assert.InRange(veiled.Red, (byte)155, (byte)185);
    }

    [Fact]
    public void OFantasmaNaoApagaAsPortasEAsCercasQueCruzamAParede()
    {
        // Uma cerca que entra na parede (como o batente de uma porta) e um fantasma rente ao chão longe dela.
        var sketch = RoomAndCorridor();
        var fence = new FencePiece(FenceStyle.Spikes, [new FenceRun([new(24, 14), new(26, 14)], false)], "Cerca", [])
        {
            Flat = [new FlatPart(FlatRole.Trap, new Vec2[] { new(24, 13.6), new(26.1, 13.6), new(26.1, 14.4), new(24, 14.4) },
                "Barra com espinhos")],
        };
        var layout = new MapLayout([fence], []);
        var lava = new AreaPiece(TrapProfiles.Named("Lava")!, PieceLayer.Area, "Lava", [])
        {
            Flat = [new FlatPart(FlatRole.Trap, new Vec2[] { new(18, 5), new(20, 5), new(20, 7), new(18, 7) }, "Lava")],
        };
        var ghost = new Ghost(new SketchItem(Tile.Trap, 19, 6, "Lava"), [lava], [], []);
        var view = new CanvasView(20, 0, 0);
        using var bitmap = new SKBitmap(new SKImageInfo(600, 400, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            CanvasPainter.PaintMap(canvas, sketch, layout, view, grid: false);
            CanvasPainter.PaintGhost(canvas, sketch, ghost, view);
        }

        Assert.Equal(FlatPalette.Trap("Barra com espinhos"), bitmap.GetPixel((int)(26.02 * 20), 14 * 20));
        Assert.Equal(CanvasPainter.Wall, bitmap.GetPixel(26 * 20, 8 * 20)); // a parede segue inteira
    }

    [Fact]
    public void OFantasmaEODestaqueNaoSaemParaARocha()
    {
        // Uma poça com a borda além da parede (x = 26): a pegada passa da parede, o desenho não.
        var sketch = RoomAndCorridor();
        var layout = Arrange(sketch);
        var candidate = CanvasRules.Candidate(sketch, SketchTool.Trap, "Lava", new Vec2(25.85, 6), sketch.NextStroke())!;
        var ghost = CanvasRules.GhostFor(sketch, layout, candidate, Options())!;
        var view = new CanvasView(20, 0, 0);

        using var ghosted = new SKBitmap(new SKImageInfo(600, 400, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(ghosted))
        {
            CanvasPainter.PaintMap(canvas, sketch, layout, view, grid: false);
            CanvasPainter.PaintGhost(canvas, sketch, ghost, view);
        }
        Assert.NotEqual(CanvasPainter.Room, ghosted.GetPixel((int)(25.6 * 20), 6 * 20)); // o fantasma está lá
        for (var x = (int)(26.3 * 20); x < 28 * 20; x++)
            Assert.Equal(CanvasPainter.Paper, ghosted.GetPixel(x, 6 * 20));

        Assert.True(sketch.Place(candidate));
        var painted = Arrange(sketch);
        var target = CanvasRules.RemovalAt(painted, sketch.Map, new Vec2(25.8, 6))!;
        using var highlighted = new SKBitmap(new SKImageInfo(600, 400, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(highlighted))
        {
            CanvasPainter.PaintMap(canvas, sketch, painted, view, grid: false);
            CanvasPainter.PaintRemoval(canvas, sketch, target, view);
        }
        for (var x = (int)(26.3 * 20); x < 28 * 20; x++)
            Assert.Equal(CanvasPainter.Paper, highlighted.GetPixel(x, 6 * 20));
    }
}

/// <summary>
/// A janela montada de verdade, sem nunca ser mostrada, com as preferências numa pasta descartável
/// (nunca a do usuário). O que abriria outra janela é trocado.
/// </summary>
public sealed class JanelaFormTests
{
    private const int WmChar = 0x0102;
    private const int WmKillFocus = 0x0008;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    /// <summary>Uma sala quase do tamanho do mapa de 30 x 40, com objetos perto das bordas.</summary>
    private static FreeSketch HandDrawing()
    {
        var sketch = new FreeSketch(30, 40);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(28, 2), new(28, 38), new(2, 38)]));
        sketch.AddItem(new SketchItem(Tile.Treasure, 6, 6));
        sketch.AddItem(new SketchItem(Tile.Trap, 24, 20, "Lava"));
        sketch.AddItem(new SketchItem(Tile.Treasure, 18, 34));
        return sketch;
    }

    private sealed class Window : IDisposable
    {
        public Window(string folder, AppSettings? settings = null)
        {
            Folder = folder;
            Use(folder);
            Form = new MainForm(settings ?? Defaults);
            Form.ShowMessage = (_, text) => Messages.Add(text);
            Form.ShowDialogFor = _ => DialogResult.Cancel;
            Form.ShowPreviewWindow = _ => { };
            Form.AskForPngPath = () => null;
            Form.AskForTrapImage = () => { };
            _ = Form.Handle; // cria a janela sem mostrá-la
        }

        public static AppSettings Defaults => new() { Width = 30, Height = 40, UseArt = false, CellSize = 16 };

        public string Folder { get; }
        public MainForm Form { get; }
        public List<string> Messages { get; } = [];
        public SketchEditor Editor => Form.DrawingPane.Editor;

        public NumericUpDown Width => Numbers(Form.MapOptions)[0];
        public NumericUpDown Height => Numbers(Form.MapOptions)[1];
        public NumericUpDown CellSize => Numbers(Form.MapOptions)[2];
        public NumericUpDown Seed => Numbers(Form.Generator)[0];

        private static List<NumericUpDown> Numbers(Control root) => Descendants(root).OfType<NumericUpDown>().ToList();

        private static IEnumerable<Control> Descendants(Control root) =>
            root.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

        /// <summary>O mesmo que fechar o programa, sem fechar nada.</summary>
        public void CloseProgram() => typeof(Form)
            .GetMethod("OnFormClosing", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(Form, [new FormClosingEventArgs(CloseReason.UserClosing, false)]);

        /// <summary>Todos os arquivos que o programa deixou na pasta dele.</summary>
        public IEnumerable<string> StoredDrawings() => Directory
            .EnumerateFiles(Folder, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith("settings.json", StringComparison.Ordinal))
            .Select(File.ReadAllText)
            .ToList();

        public void Dispose() => Form.Dispose();
    }

    private static void Use(string folder) =>
        Environment.SetEnvironmentVariable(AppSettings.FolderVariable, folder);

    /// <summary>Janelas pedem uma thread própria (STA); a pasta é apagada no fim.</summary>
    private static void OnWindowThread(Action<string> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), "masmorra-testes", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Use(folder);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test(folder);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sobra na pasta temporária não é motivo para falhar.
        }
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }

    private static void Pump(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        while (watch.ElapsedMilliseconds < milliseconds);
    }

    private static void Wait(Task task)
    {
        var watch = Stopwatch.StartNew();
        while (!task.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(60)) Pump(1);
        Assert.True(task.IsCompleted, "a tarefa não terminou");
        task.GetAwaiter().GetResult();
    }

    private static TextBox Inner(NumericUpDown field)
    {
        var box = field.Controls.OfType<TextBox>().Single();
        _ = box.Handle;
        return box;
    }

    private static void TypeDigit(NumericUpDown field, char digit) =>
        SendMessage(Inner(field).Handle, WmChar, digit, 0);

    private static void Leave(NumericUpDown field) => SendMessage(Inner(field).Handle, WmKillFocus, 0, 0);

    private static void WriteAutosave(string folder, FreeSketch sketch) =>
        File.WriteAllText(Path.Combine(folder, "desenho.json"), sketch.ToJson());

    // ---------- Campos de número ----------

    [Fact]
    public void BotaoMobiliarPoeMoveisNoDesenhoAtualEODesfazerTira() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);
        var before = window.Editor.Sketch.Items.Count;

        window.Form.Run(AppCommand.FurnishDrawing);

        Assert.Contains(window.Editor.Sketch.Items, item => item.Type == Tile.Decor);
        window.Form.Run(AppCommand.Undo);
        Assert.Equal(before, window.Editor.Sketch.Items.Count);
    });

    [Fact]
    public void DigitarAAlturaEnquantoAPreviaRodaNaoCortaOMapa() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);

        Inner(window.Height).SelectAll();
        TypeDigit(window.Height, '4');
        Wait(window.Form.RefreshPreview()); // a prévia lê as opções no meio da digitação

        Assert.Equal("4", Inner(window.Height).Text);
        Assert.Equal(40, window.Editor.Sketch.Height);
        Assert.Equal(3, window.Editor.Sketch.Items.Count);

        TypeDigit(window.Height, '5');
        Leave(window.Height); // sair do campo confirma

        Assert.Equal(45, window.Editor.Sketch.Height);
        Assert.Equal(3, window.Editor.Sketch.Items.Count);
    });

    [Fact]
    public void DigitarOsPixelsPorQuadradoEnquantoAPreviaTerminaNaoMudaONumero() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);
        var rendering = window.Form.RefreshPreview();

        Inner(window.CellSize).SelectAll();
        TypeDigit(window.CellSize, '1');
        Wait(rendering);
        TypeDigit(window.CellSize, '2');
        TypeDigit(window.CellSize, '8');
        Leave(window.CellSize);

        Assert.Equal(128, window.Form.ReadSettings().CellSize);
    });

    [Fact]
    public void DesenhoNovoUsaOTamanhoDigitadoSemCortarODesenhoAnterior() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);
        Inner(window.Height).SelectAll();
        TypeDigit(window.Height, '2');
        TypeDigit(window.Height, '0');

        window.Form.NewDrawing();

        Assert.Equal(20, window.Editor.Sketch.Height);
        window.Editor.Undo();
        Assert.Equal(40, window.Editor.Sketch.Height);
        Assert.Equal(3, window.Editor.Sketch.Items.Count);
        Assert.False(window.Editor.CanUndo);
    });

    [Fact]
    public void EncolherEVoltarPelasSetasNaoPerdeObjetosNemEncheODesfazer() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);

        for (var i = 0; i < 20; i++) window.Height.DownButton();
        Assert.Equal(20, window.Editor.Sketch.Height);
        for (var i = 0; i < 20; i++) window.Height.UpButton();

        Assert.Equal(3, window.Editor.Sketch.Items.Count);
        Assert.False(window.Editor.CanUndo); // voltou ao tamanho de antes: nada a desfazer

        for (var i = 0; i < 15; i++) window.Width.DownButton();
        window.Editor.Undo(); // um desfazer só volta tudo
        Assert.Equal(30, window.Editor.Sketch.Width);
        Assert.Equal(30, (int)window.Width.Value);
        Assert.Equal(3, window.Editor.Sketch.Items.Count);
    });

    // ---------- O trabalho do usuário ----------

    [Theory]
    [InlineData("novo")]
    [InlineData("gerar")]
    [InlineData("abrir")]
    [InlineData("encolher")]
    public void ODesenhoTrocadoSemSalvarFicaGuardadoDepoisDeFechar(string command) => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);

        switch (command)
        {
            case "novo": window.Form.NewDrawing(); break;
            case "gerar": Wait(window.Form.GenerateRandomMap(newSeed: true)); break;
            case "abrir":
                var other = Path.Combine(folder, "outro.masmorra.json");
                File.WriteAllText(other, new FreeSketch(20, 20).ToJson());
                Assert.True(window.Form.Open(other));
                break;
            case "encolher": window.Height.Value = 20; break;
        }
        window.CloseProgram();

        Assert.Contains(window.StoredDrawings(), json =>
            FreeSketch.FromJson(json) is { Height: 40, Items.Count: 3 });
    });

    [Theory]
    [InlineData("estragado")]
    [InlineData("apagado")]
    public void SemODesenhoGuardadoOArquivoDoUsuarioNaoViraUmaTelaVazia(string damage) => OnWindowThread(folder =>
    {
        const string Broken = "{ \"Version\": 2, \"Wi";
        var file = Path.Combine(folder, "castelo.masmorra.json");
        File.WriteAllText(file, HandDrawing().ToJson());
        if (damage == "estragado") File.WriteAllText(Path.Combine(folder, "desenho.json"), Broken);
        using var window = new Window(folder, Window.Defaults with { SketchFile = file });

        Assert.Equal(3, window.Editor.Sketch.Items.Count);
        Assert.True(window.Form.SaveSketchTo(window.Form.SketchFile));
        Assert.Equal(3, FreeSketch.FromJson(File.ReadAllText(file)).Items.Count);
        window.CloseProgram();
        if (damage == "estragado") // o arquivo ilegível é preservado para um conserto
            Assert.Contains(window.StoredDrawings(), text => text == Broken);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ODesenhoGuardadoPresoPorOutroProgramaNaoEApagadoAoFechar(bool drewSomething) => OnWindowThread(folder =>
    {
        var autosave = Path.Combine(folder, "desenho.json");
        var original = HandDrawing().ToJson();
        File.WriteAllText(autosave, original);
        Window opened;
        using (new FileStream(autosave, FileMode.Open, FileAccess.Read, FileShare.None))
            opened = new Window(folder);
        using var window = opened;
        if (drewSomething)
        {
            var drawn = new FreeSketch(30, 40);
            drawn.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(9, 3), new(9, 9), new(3, 9)]));
            window.Editor.Replace(drawn);
        }

        window.CloseProgram();

        Assert.Contains(window.StoredDrawings(), json => json == original); // o antigo não se perde
        if (drewSomething)
            Assert.Contains(window.StoredDrawings(), json => json != original && json.Contains("Room"));
    });

    [Fact]
    public void ASementeVaiNoDesenhoEVoltaAoAbrir() => OnWindowThread(folder =>
    {
        using var window = new Window(folder, Window.Defaults with { Seed = 5 });
        window.Editor.Replace(HandDrawing());
        var file = Path.Combine(folder, "meu.masmorra.json");
        Assert.True(window.Form.SaveSketchTo(file));
        Assert.Equal(5, FreeSketch.FromJson(File.ReadAllText(file)).Seed);

        window.Seed.Value = 9;
        Assert.Equal(9, window.Editor.Sketch.Seed);
        Assert.EndsWith("*", window.Form.Text);

        Assert.True(window.Form.Open(file));
        Assert.Equal(5, (int)window.Seed.Value);
        Assert.Equal(5, window.Editor.Placement.Seed);
        Assert.DoesNotContain("*", window.Form.Text);
        window.Editor.Undo();
        Assert.Equal(9, window.Editor.Placement.Seed);
    });

    [Fact]
    public void GerarUmMapaNaoDescartaOQueFoiFeitoEnquantoEleEraGerado() => OnWindowThread(folder =>
    {
        using var window = new Window(folder);
        var generating = window.Form.GenerateRandomMap(newSeed: true);
        window.Editor.Replace(HandDrawing());

        Wait(generating);

        Assert.Equal(3, window.Editor.Sketch.Items.Count);
    });

    // ---------- Prévia ----------

    [Fact]
    public void APreviaApareceMesmoSemOUsuarioPararDeMexer() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder, Window.Defaults with { CellSize = 48 });
        var rendering = window.Form.RefreshPreview();

        var watch = Stopwatch.StartNew();
        var moved = 0;
        while (window.Form.Preview is null && watch.Elapsed < TimeSpan.FromSeconds(8))
        {
            var next = window.Editor.Sketch.Clone();
            next.AddItem(new SketchItem(Tile.Treasure, 4 + moved++ % 100 * 0.01, 12));
            window.Editor.Replace(next); // um mapa que muda sem parar
            Pump(1);
        }

        Assert.NotNull(window.Form.Preview);
        Assert.False(window.Form.PreviewIsCurrent); // exportar ainda espera a imagem em dia
        Wait(rendering);
        Assert.True(window.Form.PreviewIsCurrent);
    });

    [Fact]
    public void OPincelDePlantaPoeUmaFileiraSemApagarOBau() => OnWindowThread(folder =>
    {
        var sketch = new FreeSketch(30, 30);
        sketch.Draw([new(4, 4), new(24, 4), new(24, 24), new(4, 24), new(4, 4.5)], 3, StrokeKind.Room);
        sketch.AddItem(new SketchItem(Tile.Treasure, 12, 12));
        WriteAutosave(folder, sketch);
        using var window = new Window(folder);
        var editor = window.Editor;
        var list = window.Form.BrushOptions.Traps;
        window.Form.BrushOptions.Search.Text = "flores";
        list.ChooseFirst();
        Assert.Equal(SketchTool.Prop, editor.Tool);
        Assert.Equal("flowers", editor.PropId);

        void Mouse(string name, double x) => typeof(SketchEditor)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor,
            [
                new System.Windows.Forms.MouseEventArgs(
                    System.Windows.Forms.MouseButtons.Left, 1, (int)editor.ToScreen(x, 12).X,
                    (int)editor.ToScreen(x, 12).Y, 0),
            ]);
        Mouse("OnMouseDown", 8);
        for (var x = 8.5; x <= 18; x += 0.5) Mouse("OnMouseMove", x);
        Mouse("OnMouseUp", 18);

        Assert.True(editor.Sketch.Items.Count(i => i.Prop == "flowers") >= 6);
        Assert.Single(editor.Sketch.Items, i => i.Type == Tile.Treasure);
        editor.Undo();
        Assert.DoesNotContain(editor.Sketch.Items, i => i.Type == Tile.Decor);
    });

    [Fact]
    public void AsCaixasDaPaginaVisualAbremDesmarcadas() => OnWindowThread(folder =>
    {
        // Mesmo que a última vez tenha deixado marcadas.
        var left = new AppSettings
        {
            Style = new MapStyle { ShowGrid = true, Outline = OutlineStyle.Tidy },
        };
        using var window = new Window(folder, left.Normalized() with { UseArt = false });
        var style = window.Form.ReadSettings().Style;

        Assert.False(style.ShowGrid);
        Assert.False(style.Channel);
        Assert.Equal(OutlineStyle.AsDrawn, style.Outline);
        Assert.False(new AppSettings().Style.ShowGrid);
    });

    [Fact]
    public void OMenuDaSalaMobiliaELimpaSoAquelaSala() => OnWindowThread(folder =>
    {
        var sketch = new FreeSketch(45, 30);
        sketch.Draw([new(3, 3), new(16, 3), new(16, 16), new(3, 16), new(3, 3.5)], 3, StrokeKind.Room);
        sketch.Draw([new(27, 3), new(40, 3), new(40, 16), new(27, 16), new(27, 3.5)], 3, StrokeKind.Room);
        sketch.Draw([new(16, 9), new(27, 9)], 2, StrokeKind.Corridor);
        sketch.AddItem(new SketchItem(Tile.Treasure, 6, 6));
        sketch.AddItem(new SketchItem(Tile.Decor, 35, 10, Prop: "barrel")); // a outra sala já tem móvel
        WriteAutosave(folder, sketch);
        using var window = new Window(folder);
        var editor = window.Editor;
        System.Windows.Forms.ContextMenuStrip? menu = null;
        editor.OpenMenu = (opened, _) => menu = opened;
        void RightClick(double x, double y)
        {
            menu = null;
            var at = System.Drawing.Point.Round(editor.ToScreen(x, y));
            foreach (var name in new[] { "OnMouseDown", "OnMouseUp" })
                typeof(SketchEditor).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(
                    editor,
                    [new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Right, 1, at.X, at.Y, 0)]);
        }
        System.Windows.Forms.ToolStripMenuItem? Item(string text) =>
            menu!.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().SingleOrDefault(i => i.Text == text);
        int Decor(bool left) => editor.Sketch.Items.Count(i => i.Type == Tile.Decor && i.X < 21 == left);

        RightClick(9.5, 12);
        Assert.False(Item(SketchEditor.ClearRoomText)!.Enabled); // nada para limpar
        Item(SketchEditor.FurnishRoomText)!.PerformClick();

        var placed = Decor(left: true);
        Assert.True(placed > 0);
        Assert.Equal(1, Decor(left: false)); // a vizinha ficou como estava
        Assert.DoesNotContain(editor.Sketch.Items, i => i.Type == Tile.Decor && i.X is > 17 and < 26);

        // Um ponto do chão sem objeto em cima, para o direito abrir o menu em vez de apagar.
        var free = Enumerable.Range(0, 121).Select(n => (X: n % 11 + 4.3, Y: n / 11 + 4.3))
            .First(p => editor.Sketch.IsRoom(p.X, p.Y) && editor.NameAt(new(p.X, p.Y)) is null);
        RightClick(free.X, free.Y);
        Assert.False(Item(SketchEditor.FurnishRoomText)!.Enabled);
        Item(SketchEditor.ClearRoomText)!.PerformClick();

        Assert.Equal(0, Decor(left: true));
        Assert.Equal(1, Decor(left: false));
        Assert.Single(editor.Sketch.Items, i => i.Type == Tile.Treasure); // limpar não leva o baú
        editor.Undo();
        Assert.Equal(placed, Decor(left: true));

        RightClick(21, 9); // no corredor
        Assert.Null(Item(SketchEditor.FurnishRoomText));
        Assert.NotNull(Item(SketchEditor.ClearHallText));
    });

    [Fact]
    public void OBotaoDireitoNoChaoAbreOsTerrenosDaquelaArea() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);
        var editor = window.Editor;
        System.Windows.Forms.ContextMenuStrip? menu = null;
        editor.OpenMenu = (opened, _) => menu = opened;
        var floor = HandDrawing().Shapes[0].Points;
        var middle = new Vec2(floor.Average(p => p.X), floor.Average(p => p.Y));
        Assert.True(editor.Sketch.IsFloor(middle.X, middle.Y));
        var at = System.Drawing.Point.Round(editor.ToScreen(middle.X, middle.Y));
        void RightClick()
        {
            menu = null;
            foreach (var name in new[] { "OnMouseDown", "OnMouseUp" })
                typeof(SketchEditor).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(
                    editor,
                    [new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Right, 1, at.X, at.Y, 0)]);
        }
        System.Windows.Forms.ToolStripMenuItem Item(string text) =>
            menu!.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(i => i.Text == text);

        RightClick();

        Assert.NotNull(menu);
        Assert.True(Item(SketchEditor.MapTerrain).Checked);
        Assert.Empty(editor.Sketch.Terrains); // abrir o menu não muda nada

        Item("Esgoto").PerformClick();

        Assert.Equal("Esgoto", editor.Sketch.TerrainAt(middle.X, middle.Y));
        Wait(window.Form.RefreshPreview());
        RightClick();
        Assert.True(Item("Esgoto").Checked);
        Item(SketchEditor.MapTerrain).PerformClick();
        Assert.Empty(editor.Sketch.Terrains);
        editor.Undo();
        Assert.Single(editor.Sketch.Terrains);

        var shapes = editor.Sketch.Shapes.Count;
        RightClick();
        var divide = Item(SketchEditor.DivideRoomText);
        divide.DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(i => i.Text == "2 seções")
            .PerformClick();
        Assert.True(editor.Sketch.Shapes.Count > shapes);

        // A parede é sorteada: o clique seguinte vai num ponto que continue sendo chão.
        var spot = Enumerable.Range(0, 40).Select(i => new Vec2(middle.X + i * 0.25, middle.Y))
            .First(p => editor.Sketch.IsRoom(p.X, p.Y));
        at = System.Drawing.Point.Round(editor.ToScreen(spot.X, spot.Y));
        Wait(window.Form.RefreshPreview());
        RightClick();
        Item(SketchEditor.RemoveSectionsText).PerformClick();

        Assert.Equal(shapes, editor.Sketch.Shapes.Count);
        editor.Undo();
        Assert.True(editor.Sketch.Shapes.Count > shapes);
    });

    [Fact]
    public void ArrastarComOQuadradoEOPincelDesenhaNoDesenho() => OnWindowThread(folder =>
    {
        using var window = new Window(folder);
        var editor = window.Editor;
        void Drag(SketchTool tool, Vec2 from, Vec2 to)
        {
            editor.Tool = tool;
            foreach (var (name, spot) in new[] { ("OnMouseDown", from), ("OnMouseMove", to), ("OnMouseUp", to) })
            {
                var at = System.Drawing.Point.Round(editor.ToScreen(spot.X, spot.Y));
                typeof(SketchEditor).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(
                    editor,
                    [new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, at.X, at.Y, 0)]);
            }
        }

        Drag(SketchTool.Square, new Vec2(5, 5), new Vec2(15, 11));

        var square = Assert.Single(editor.Sketch.Shapes);
        Assert.Equal(
            square.Points.Max(p => p.X) - square.Points.Min(p => p.X),
            square.Points.Max(p => p.Y) - square.Points.Min(p => p.Y), 6);

        Drag(SketchTool.Corridor, new Vec2(10, 14), new Vec2(10, 30));

        Assert.True(editor.Sketch.Shapes[^1].Brush);
        Assert.True(editor.Sketch.IsFloor(10, 25));
        editor.Undo();

        Drag(SketchTool.Wall, new Vec2(8, 4), new Vec2(8, 12));

        Assert.Equal(ShapeKind.Wall, editor.Sketch.Shapes[^1].Kind);
        Assert.False(editor.Sketch.IsFloor(8, 7));
        editor.Undo();
        Assert.Single(editor.Sketch.Shapes);
    });

    [Fact]
    public void SelecionarMoveEApagaETextoELuzSaoPostosComOClique() => OnWindowThread(folder =>
    {
        using var window = new Window(folder);
        var editor = window.Editor;
        var room = new FreeSketch(30, 40);
        room.AddFigure(new(3, 3), new(27, 37), round: false, free: true);
        room.AddItem(new SketchItem(Tile.Treasure, 10, 10));
        editor.Reset(room);
        editor.HeldKeys = () => System.Windows.Forms.Keys.None;
        ContextMenuStrip? menu = null;
        editor.OpenMenu = (opened, _) => menu = opened;
        editor.AskText = (_, _) => "Salão";
        void Mouse(string name, double x, double y, System.Windows.Forms.MouseButtons button)
        {
            var at = System.Drawing.Point.Round(editor.ToScreen(x, y));
            typeof(SketchEditor).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(
                editor, [new System.Windows.Forms.MouseEventArgs(button, 1, at.X, at.Y, 0)]);
        }
        void Drag(double x, double y, double toX, double toY)
        {
            Mouse("OnMouseDown", x, y, System.Windows.Forms.MouseButtons.Left);
            Mouse("OnMouseMove", toX, toY, System.Windows.Forms.MouseButtons.Left);
            Mouse("OnMouseUp", toX, toY, System.Windows.Forms.MouseButtons.Left);
        }

        editor.Tool = SketchTool.Select;
        var chest = editor.Pieces.Pieces[0].Sources[0];
        Drag(chest.X, chest.Y, chest.X + 8, chest.Y + 6);
        var moved = Assert.Single(editor.Sketch.Items);
        Assert.True(moved.X > chest.X + 6 && moved.Y > chest.Y + 4, $"foi para {moved.X}, {moved.Y}");
        editor.DeleteSelected();
        Assert.Empty(editor.Sketch.Items);
        editor.Undo();
        Assert.Single(editor.Sketch.Items);

        editor.Tool = SketchTool.Text;
        Drag(15, 20, 15, 20);
        Drag(15, 20, 15, 26);
        var label = Assert.Single(editor.Sketch.Labels);
        Assert.Equal("Salão", label.Text);
        Assert.Equal(26, label.Y, 0);
        Mouse("OnMouseDown", 15, 26, System.Windows.Forms.MouseButtons.Right);
        Assert.Contains(menu!.Items.Cast<ToolStripItem>(), i => i.Text == SketchEditor.EditLabelText);
        editor.StepBrush(1);
        Assert.True(editor.Sketch.Labels[0].Size > 1);

        editor.Tool = SketchTool.Light;
        Drag(8, 30, 8, 30);
        Assert.Single(editor.Sketch.Lights);
        editor.Undo();
        Assert.Empty(editor.Sketch.Lights);

        var items = new ToolStrip().Items;
        window.Form.DrawingPane.FillLighting(items);
        items.Cast<ToolStripItem>().First(i => i.Text == "Noite").PerformClick();
        Assert.Equal(MapLighting.Presets[^1].Lighting, editor.Sketch.Lighting);
        editor.Undo();
        Assert.Equal(MapLighting.Off, editor.Sketch.Lighting);
    });

    [Fact]
    public void AsFerramentasSaoBotoesEOEscolhidoTemBarraDeAcoes() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);
        var editor = window.Editor;
        var grid = window.Form.BrushOptions.Grid;

        foreach (var tool in grid.Tools)
        {
            grid.Choose(tool);
            Assert.Equal(tool, editor.Tool);
            Assert.Equal(tool, grid.Shown);
        }
        window.Form.ChooseProp("flowers");
        Assert.Null(grid.Shown);

        _ = editor.Handle;
        editor.Reset(HandDrawing());
        grid.Choose(SketchTool.Select);
        var chest = editor.Pieces.Pieces.First(p => p.Sources.Count > 0).Sources[0];
        var at = System.Drawing.Point.Round(editor.ToScreen(chest.X, chest.Y));
        foreach (var name in new[] { "OnMouseDown", "OnMouseUp" })
            typeof(SketchEditor).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(
                editor, [new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, at.X, at.Y, 0)]);

        var bar = editor.ChoiceBar!;
        editor.DuplicateSelected();
        Assert.NotNull(editor.Selected); // a cópia continua escolhida (e é ela que a barra de ações usa)
        var before = editor.Sketch.Items.Count;
        bar.Items.Cast<ToolStripItem>().Single(i => i.Text == SketchEditor.RemoveText).PerformClick();
        Assert.Equal(before - 1, editor.Sketch.Items.Count);
        Assert.Null(editor.Selected);
    });

    [Fact]
    public void ARodaComCtrlEOShiftFuncionamComoNoPhotoshop() => OnWindowThread(folder =>
    {
        using var window = new Window(folder);
        var editor = window.Editor;
        var held = System.Windows.Forms.Keys.None;
        editor.HeldKeys = () => held;
        void Send(string name, object args) => typeof(SketchEditor)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, [args]);
        void Mouse(string name, Vec2 spot)
        {
            var at = System.Drawing.Point.Round(editor.ToScreen(spot.X, spot.Y));
            Send(name, new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, at.X, at.Y, 0));
        }
        void Wheel(int delta) => Send(
            "OnMouseWheel", new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.None, 0, 50, 50, delta));

        editor.Tool = SketchTool.Corridor;
        var zoomed = editor.ToScreen(10, 10);
        held = System.Windows.Forms.Keys.Control;

        Wheel(120);
        Wheel(120);
        Wheel(120);

        Assert.Equal(4, editor.BrushSize);
        Assert.Equal(zoomed, editor.ToScreen(10, 10)); // com Ctrl a roda não aproxima
        Send("OnKeyPress", new System.Windows.Forms.KeyPressEventArgs('['));
        Assert.Equal(3, editor.BrushSize);
        for (var k = 0; k < 40; k++) Wheel(120);
        Assert.Equal(SketchEditor.MaxBrushSize, editor.BrushSize);
        for (var k = 0; k < 40; k++) Wheel(-120);
        Assert.Equal(1, editor.BrushSize);

        held = System.Windows.Forms.Keys.None;
        Wheel(120);
        Assert.NotEqual(zoomed, editor.ToScreen(10, 10));

        // Shift arrastando torto: reta deitada. Shift e um clique: liga do fim dela até o clique.
        held = System.Windows.Forms.Keys.Shift;
        Mouse("OnMouseDown", new Vec2(5, 8));
        Mouse("OnMouseMove", new Vec2(15, 11));
        Mouse("OnMouseUp", new Vec2(15, 11));
        var line = editor.Sketch.Shapes[^1].Points;
        Assert.Equal(2, line.Count);
        Assert.Equal(line[0].Y, line[1].Y, 6);

        Mouse("OnMouseDown", new Vec2(15, 20));
        Mouse("OnMouseUp", new Vec2(15, 20));
        var joined = editor.Sketch.Shapes[^1].Points;
        Assert.Equal(line[1], joined[0]);
        Assert.InRange(joined[^1].Y, 19.8, 20.2);
    });

    [Fact]
    public void OAmbienteDosMoveisSegueOTerrenoAteSerEscolhidoAMao() => OnWindowThread(folder =>
    {
        using var window = new Window(folder, Window.Defaults with { Furnishing = "Caverna natural" });
        var page = window.Form.Generator;
        Assert.Equal("Caverna natural", page.ChosenFurnishing!.Name);
        Assert.Equal("Caverna natural", window.Form.ReadSettings().Furnishing);

        page.Furnishing = "";

        Assert.Equal(FurnishingModels.Named(window.Form.Look.Preset?.Name), page.ChosenFurnishing);
        Assert.Equal("", window.Form.ReadSettings().Furnishing);
        Assert.NotEmpty(page.FurnishingText);
    });

    [Fact]
    public void ABuscaDePinceisIgnoraAcentoEDevolveAListaInteira() => OnWindowThread(folder =>
    {
        using var window = new Window(folder);
        var page = window.Form.BrushOptions;
        var list = page.Traps;
        var all = list.Found.Count;
        list.CollapsedGroups = ["plants"];

        page.Search.Text = "acido";

        Assert.Equal("Ácido", Assert.Single(list.Found).Text);
        Assert.Equal(["plants"], list.CollapsedGroups); // a busca não muda o que é lembrado
        list.ChooseFirst();
        Assert.Equal("Ácido", window.Editor.TrapKind);

        page.Search.Text = "";

        Assert.Equal(all, list.Found.Count);
        Assert.Equal(["plants"], list.CollapsedGroups);

        // Escolher um pincel de uma categoria fechada a abre.
        window.Form.ChooseProp("flowers");
        Assert.DoesNotContain("plants", list.CollapsedGroups);
    });

    [Fact]
    public void OPngExportadoTemOsPixelsDaPrevia() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);
        Wait(window.Form.RefreshPreview());
        var file = Path.Combine(folder, "mapa.png");
        File.WriteAllText(file, "arquivo antigo");

        Wait(window.Form.SaveTo(file));

        using var saved = new System.Drawing.Bitmap(file);
        var shown = window.Form.Preview!.Image;
        Assert.Equal(shown.Size, saved.Size);
        for (var y = 0; y < saved.Height; y += 7)
            for (var x = 0; x < saved.Width; x += 7)
                Assert.Equal(shown.GetPixel(x, y).ToArgb(), saved.GetPixel(x, y).ToArgb());
        Assert.Equal([file], Directory.GetFiles(folder, "mapa*")); // nem temporário nem ".bak"
    });

    [Fact]
    public void MexerDuranteAPinturaNaoGeraUmaPreviaRepetida() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);
        var rendering = window.Form.RefreshPreview();
        window.Editor.Replace(new FreeSketch(30, 40));
        Wait(rendering);
        var shown = window.Form.Preview;

        Pump(1500);

        Assert.Same(shown, window.Form.Preview);
    });

    // ---------- Fantasma ----------

    [Fact]
    public void OCliqueDaSorteadaPoeOTipoQueOFantasmaMostra() => OnWindowThread(_ =>
    {
        var options = PlacementOptions.For(new MapStyle { Trap = MapCatalog.JoinTraps(["Lava", "Besta"]) }, 7, true);
        using var editor = new SketchEditor { Size = new Size(620, 820) };
        editor.UsePlacement(options);
        editor.Tool = SketchTool.Trap;
        void Call(string name, params object[] arguments) => typeof(SketchEditor)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, arguments);
        MouseEventArgs At(System.Drawing.Point p, MouseButtons button) => new(button, 1, p.X, p.Y, 0);
        var wrong = 0;
        var tried = 0;
        for (var i = 0; i < 60; i++)
        {
            editor.Reset(HandDrawing());
            var hover = System.Drawing.Point.Round(editor.ToScreen(8 + i % 10 * 1.37, 10 + i / 10 * 1.53));
            Call("OnMouseMove", At(hover, MouseButtons.None));
            Call("GhostAfterPause");
            if (editor.CurrentGhost is not { } ghost) continue;
            tried++;
            var click = new System.Drawing.Point(hover.X + 1, hover.Y + 1); // o tremor de quem vai clicar
            Call("OnMouseDown", At(click, MouseButtons.Left));
            Call("OnMouseUp", At(click, MouseButtons.Left));
            var placed = editor.Sketch.Items[^1];
            if (editor.Pieces.PiecesOf(placed).First().Name != ghost.Pieces[0].Name) wrong++;
        }

        Assert.True(tried > 40, $"só {tried} fantasmas");
        Assert.Equal(0, wrong);
    });

    // ---------- Cópias, arquivos e opções ----------

    private static string[] Copies(Window window) =>
        Directory.Exists(Path.Combine(window.Folder, "anteriores"))
            ? Directory.GetFiles(Path.Combine(window.Folder, "anteriores"))
            : [];

    [Fact]
    public void ACopiaVoltaComoUmDesenhoSemNome() => OnWindowThread(folder =>
    {
        WriteAutosave(folder, HandDrawing());
        using var window = new Window(folder);
        window.Form.NewDrawing();

        Assert.True(window.Form.Recover(Assert.Single(Copies(window))));

        Assert.Equal(3, window.Editor.Sketch.Items.Count);
        Assert.Equal("", window.Form.SketchFile); // salvar não grava na pasta das cópias
        window.Editor.Undo();
        Assert.Empty(window.Editor.Sketch.Items);
    });

    [Fact]
    public void OQueEstaSalvoEOMapaSoGeradoNaoViramCopias() => OnWindowThread(folder =>
    {
        using var window = new Window(folder);
        Wait(window.Form.GenerateRandomMap(newSeed: true));
        Wait(window.Form.GenerateRandomMap(newSeed: true));
        Assert.Empty(Copies(window));

        window.Editor.Replace(HandDrawing());
        var file = Path.Combine(folder, "meu.masmorra.json");
        Assert.True(window.Form.SaveSketchTo(file));
        window.Form.NewDrawing();
        Assert.True(window.Form.Open(file));
        window.Height.Value = 20; // cortar um desenho salvo também não precisa de cópia

        Assert.Empty(Copies(window));
    });

    [Fact]
    public void SalvarPorCimaEDesfazerNaoEscondeOAsterisco() => OnWindowThread(folder =>
    {
        using var window = new Window(folder);
        var castle = Path.Combine(folder, "castelo.masmorra.json");
        File.WriteAllText(castle, HandDrawing().ToJson());
        Assert.True(window.Form.Open(castle));
        window.Form.NewDrawing();
        var other = new FreeSketch(30, 40);
        other.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(9, 3), new(9, 9), new(3, 9)]));
        window.Editor.Replace(other);
        Assert.True(window.Form.SaveSketchTo(castle));

        window.Editor.Undo();
        window.Editor.Undo();

        Assert.Equal(3, window.Editor.Sketch.Items.Count);
        Assert.EndsWith("castelo.masmorra.json*", window.Form.Text);
        Assert.True(File.Exists(castle + ".bak")); // o que estava no arquivo antes de salvar
    });

    [Fact]
    public void AParedeQueAPastaNaoOfereceAgoraContinuaEscolhida() => OnWindowThread(folder =>
    {
        var style = new MapStyle { Wall = "Tijolo de outra pasta", WallColor = "Verde" };
        using var window = new Window(folder, Window.Defaults with { Style = style });

        window.Form.Look.FillWalls(Path.Combine(folder, "pasta-que-nao-existe"));

        var kept = window.Form.ReadSettings().Style;
        Assert.Equal(("Tijolo de outra pasta", "Verde"), (kept.Wall, kept.WallColor));
    });

    [Fact]
    public void OpcoesComTextoNuloNaoDerrubamAJanela() => OnWindowThread(folder =>
    {
        File.WriteAllText(Path.Combine(folder, "settings.json"),
            "{ \"Style\": { \"Wall\": null, \"Trap\": null, \"TrapFile\": null, \"Door\": null } }");

        using var window = new Window(folder, AppSettings.Load() with { UseArt = false });

        Assert.NotNull(window.Form.ReadSettings().Style.Trap);
    });

    // ---------- Foco e prévia ----------

    [Fact]
    public void UmaListaJaFechadaSoltaOFocoParaAsLetrasVoltaremAosPinceis() => OnWindowThread(_ =>
    {
        using var list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        using var editable = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
        using var text = new TextBox();
        using var number = new NumericUpDown();

        Assert.False(Shortcuts.KeepsFocusOnHover(list));
        Assert.False(Shortcuts.KeepsFocusOnHover(null));
        Assert.True(Shortcuts.KeepsFocusOnHover(editable));
        Assert.True(Shortcuts.KeepsFocusOnHover(text));
        Assert.True(Shortcuts.KeepsFocusOnHover(number));
        Assert.True(Shortcuts.IsTyping(list)); // pelo teclado, a lista continua recebendo as letras
    });

    [Fact]
    public void APreviaInteiraNaJanelaEReduzidaUmaVezSo() => OnWindowThread(_ =>
    {
        using var box = new MapView.SmoothPictureBox
        {
            SizeMode = PictureBoxSizeMode.StretchImage, Size = new Size(200, 150),
            Image = new Bitmap(800, 600),
        };
        using var target = new Bitmap(200, 150);

        box.DrawToBitmap(target, new Rectangle(0, 0, 200, 150));
        var first = box.Reduced;
        box.DrawToBitmap(target, new Rectangle(0, 0, 200, 150));

        Assert.NotNull(first);
        Assert.Same(first, box.Reduced);
        box.Image.Dispose();
    });
}
