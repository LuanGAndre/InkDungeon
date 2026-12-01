using System.Globalization;
using InkDungeon.Core;

namespace InkDungeon.App;

/// <summary>
/// A janela principal: uma barra com as ações, uma coluna de opções em quatro páginas e, lado a lado,
/// a tela de desenho e a prévia com a arte. A prévia se atualiza sozinha e nada é gravado até o
/// usuário salvar ou exportar; o PNG exportado é exatamente a imagem mostrada.
/// </summary>
internal sealed partial class MainForm : Form
{
    private const int CursorFromWidth = 1100; // lógico: abaixo disto as coordenadas dão lugar à dica
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    private readonly MainToolbar _toolbar = new();
    private readonly StatusStrip _statusBar = new() { ShowItemToolTips = true };
    private readonly EllipsisStatusLabel _hint = new();
    private readonly ToolStripStatusLabel _cursor = new()
    {
        AutoSize = false, TextAlign = ContentAlignment.MiddleLeft,
    };
    private readonly ToolStripStatusLabel _mapInfo = new() { Margin = new Padding(14, 3, 0, 2) };
    private readonly ToolStripStatusLabel _previewState = new() { Margin = new Padding(14, 3, 6, 2) };
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, SplitterWidth = 6 };
    private readonly DrawingPane _drawing = new();
    private readonly PreviewPane _previewPane = new();
    private readonly BrushPage _brushes = new();
    private readonly LookPage _look = new();
    private readonly GeneratorPage _generator = new();
    private readonly MapPage _map = new();
    private readonly SidePanel _side;

    private bool _loading = true; // ignora os avisos enquanto os campos são preenchidos
    private List<string> _randomTraps = []; // os tipos sorteados, na ordem do catálogo
    private string _lastTrap = "";          // o último pincel de armadilha; vazio = sorteada
    private SketchTool _toolBeforePan = SketchTool.Room;
    private ViewMode _viewMode = ViewMode.Split;
    private bool _sideVisible = true;
    private double _splitRatio = AppSettings.DefaultSplitRatio;
    private bool _balancing;
    private bool _splitterDragged;
    private PreviewWindow? _previewWindow;

    public MainForm(AppSettings settings)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Ink Dungeon";
        ClientSize = new Size(1280, 760);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized; // desenho e prévia lado a lado pedem espaço

        _statusBar.Renderer = Theme.Renderer;
        _statusBar.BackColor = Theme.Chrome;
        _statusBar.ForeColor = Theme.ChromeText;
        // A faixa do divisor entre o desenho e a prévia também é escura.
        _split.BackColor = Theme.Chrome;
        _split.Panel1.BackColor = Theme.DrawingBack;
        _split.Panel2.BackColor = Theme.PreviewBack;
        HandleCreated += (_, _) => Theme.DarkTitleBar(Handle);

        _side = new SidePanel(_brushes, _look, _generator, _map);
        _split.Panel1.Controls.Add(_drawing);
        _split.Panel2.Controls.Add(_previewPane);
        _statusBar.Items.AddRange([_hint, _cursor, _mapInfo, _previewState]);
        _cursor.Width = LogicalToDeviceUnits(112); // itens da barra não escalam sozinhos

        // Quem preenche entra primeiro; quem entra por último é encaixado primeiro.
        Controls.Add(_split);
        Controls.Add(_side);
        Controls.Add(_statusBar);
        Controls.Add(_toolbar);
        ResumeLayout(false);
        PerformLayout();

        ShowPreviewWindow = window => window.Show();
        ShowDialogFor = dialog => dialog.ShowDialog(this);
        Show3DWindow = window => window.Show(this);
        ShowMessage = (title, text) => MessageBox.Show(this, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        AskForTrapImage = () => BeginInvoke(() => _look.ChooseTrapImage(this));
        AskForPngPath = AskPngPath;

        Apply(settings);
        OpenLastDrawing(settings);
        _loading = false;
        Wire();
        Changed();
        ShowTool();
        ApplyViewMode();
    }

    private SketchEditor Editor => _drawing.Editor;

    // Para conferir a janela sem mostrá-la: o que abriria outras janelas pode ser trocado.
    internal Action<Form> ShowPreviewWindow { get; set; }
    internal Func<Form, DialogResult> ShowDialogFor { get; set; }
    internal Action<string, string> ShowMessage { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<Window3D> Show3DWindow { get; set; }
    internal Action AskForTrapImage { get; set; }
    internal Func<string?> AskForPngPath { get; set; }

    internal ViewMode ShownView => _previewWindow is null ? _viewMode : ViewMode.Drawing;
    internal PreviewWindow? PopOut => _previewWindow;
    internal IReadOnlyList<string> RandomTraps => _randomTraps;
    internal DrawingPane DrawingPane => _drawing;
    internal PreviewPane PreviewPane => _previewPane;
    internal BrushPage BrushOptions => _brushes;
    internal LookPage Look => _look;
    internal GeneratorPage Generator => _generator;
    internal MapPage MapOptions => _map;
    internal SidePanel Side => _side;
    internal MainToolbar Toolbar => _toolbar;
    internal SplitContainer Split => _split;
    internal StatusStrip StatusBar => _statusBar;
    internal string StatusHint => _hint.Text ?? "";
    internal string MapInfo => _mapInfo.Text ?? "";
    internal string PreviewStateText => _previewState.Text ?? "";

    // ---------- Montagem ----------

    private void Apply(AppSettings s)
    {
        _look.Apply(s);
        _generator.Apply(s);
        _map.Apply(s);
        _saveFolder = s.SaveFolder;
        var stored = MapCatalog.SplitTraps(s.Style.Trap).ToHashSet();
        _randomTraps = MapCatalog.Traps.Select(t => t.Name).Where(stored.Contains).ToList();
        _lastTrap = MapCatalog.Traps.Any(t => t.Name == s.LastTrap) ? s.LastTrap : "";
        foreach (var file in s.MyArt) _brushes.AddArt(file);
        _brushes.Traps.CollapsedGroups = s.CollapsedBrushGroups;
        _side.Page = s.SidePage;
        _sideVisible = s.SidePanelVisible;
        _side.Visible = _sideVisible;
        _viewMode = s.ViewMode;
        _splitRatio = s.SplitRatio;
        _drawing.ShowGrid(s.CanvasGrid);
    }

    private void Wire()
    {
        Editor.CaptureContext = CurrentContext;
        Editor.ChosenFurnishing = () => _generator.ChosenFurnishing;
        Editor.ContextRestored += (_, context) => RestoreContext(context);
        Editor.Edited += (_, _) => Changed();
        Editor.Hovered += (_, hover) => ShowCursor(hover);
        Editor.Notice += (_, message) => Say(message);
        Editor.BrushSizeStepped += (_, width) =>
        {
            ShowTool();
            Say($"Largura: {width}");
        };
        _drawing.MoveClicked += (_, _) => TogglePan();

        _brushes.ToolChosen += (_, tool) => Choose(tool);
        _brushes.TrapChosen += (_, kind) => ChooseTrap(kind);
        _brushes.WidthChosen += (_, width) => ChooseWidth(width);
        _brushes.PropChosen += (_, prop) => ChooseProp(prop);
        _brushes.ImportClicked += (_, _) => ImportArt();
        _previewPane.ThreeDClicked += async (_, _) => await Show3D();
        _brushes.LinkClicked += (_, _) => BrushLink();

        _look.Changed += (_, _) => Changed();
        _generator.SeedChanged += (_, _) => Changed();
        _generator.GenerateRequested += async (_, _) => await GenerateRandomMap(newSeed: true);
        _generator.RegenerateRequested += async (_, _) => await GenerateRandomMap(newSeed: false);
        _generator.ChooseRandomRequested += (_, _) => ChooseRandomTraps();
        _map.SizeChosen += (_, _) => ResizeMap();
        _map.CellSizeChanged += (_, _) => Changed();
        _map.AssetsChosen += (_, _) =>
        {
            _look.FillWalls(_map.AssetsFolder);
            Changed();
        };

        // O formato e a mobília moram na página do gerador; o menu do botão só os espelha.
        _toolbar.Command += (_, command) => Run(command);
        _toolbar.MenuOpening += (_, _) => _toolbar.ShowGeneratorChoice(_generator.Format, _generator.Furnish);
        _toolbar.FormatChosen += (_, format) => _generator.Format = format;
        _toolbar.Furnish.Click += (_, _) => _generator.Furnish = _toolbar.Furnish.Checked;

        _previewPane.RefreshClicked += async (_, _) => await RefreshPreview();
        _previewState.Click += (_, _) => ShowPreviewDetails();
        _delay.Tick += async (_, _) => await RefreshPreview();
        _messageTimer.Tick += (_, _) => ShowHint();

        _split.SplitterMoving += (_, _) => _splitterDragged = true;
        _split.SplitterMoved += (_, _) => RememberSplit();
        _split.SizeChanged += (_, _) => Balance();

        Shown += async (_, _) =>
        {
            Balance(); // só agora a janela tem o tamanho final
            ShowStartupNotice();
            await RefreshPreview();
        };
        FormClosing += (_, _) =>
        {
            // Fechar no meio da exportação não pode jogar o PNG fora; a falha dele já tem aviso próprio.
            try { _writingPng.Wait(); }
            catch (AggregateException) { }
            SaveSession();
        };
    }

    // ---------- Opções ----------

    internal AppSettings ReadSettings() => new()
    {
        Seed = _generator.Seed,
        Width = _map.MapWidth,
        Height = _map.MapHeight,
        Leaf = _generator.Leaf,
        CellSize = _map.CellSize,
        LoopsPercent = _generator.LoopsPercent,
        TreasurePercent = _generator.TreasurePercent,
        TrapPercent = _generator.CorridorTrapPercent,
        RoomTrapPercent = _generator.RoomTrapPercent,
        Layout = _generator.Format,
        Furnish = _generator.Furnish,
        Furnishing = _generator.Furnishing,
        Doors = _look.AutomaticDoors,
        UseArt = _look.UsesArt,
        Style = _look.ReadStyle(MapCatalog.JoinTraps(_randomTraps)),
        AssetsFolder = _map.AssetsFolder,
        SaveFolder = _saveFolder,
        SidePage = _side.Page,
        SidePanelVisible = _sideVisible,
        ViewMode = _viewMode,
        SplitRatio = _splitRatio,
        CollapsedBrushGroups = _brushes.Traps.CollapsedGroups,
        MyArt = [.. _brushes.MyArt],
        LastTrap = _lastTrap,
        CanvasGrid = Editor.ShowGrid,
        SketchFile = _sketchFile,
    };

    /// <summary>Algo mudou no desenho ou nas opções: refaz as peças e, daqui a pouco, a prévia.</summary>
    private void Changed()
    {
        if (_loading) return;
        _look.SetArtEnabled(_look.UsesArt);
        _map.SetArtEnabled(_look.UsesArt);
        _generator.ShowRandomTraps(_randomTraps, _look.UsesArt);
        _generator.ShowTerrainFurnishing(FurnishingModels.Named(_look.Preset?.Name));
        _map.ShowSize(Editor.Sketch.Width, Editor.Sketch.Height);
        Editor.Sketch.Seed = _generator.Seed; // vai junto no arquivo, para abrir sempre igual
        UpdatePlacement();
        _version++;
        ShowDocument();
        ShowCommands();
        ShowMapInfo();
        QueuePreview();
    }

    /// <summary>A tela de desenho e a prévia usam as mesmas opções do motor de encaixe.</summary>
    private void UpdatePlacement() => Editor.UsePlacement(PlacementOptions.For(
        _look.ReadStyle(MapCatalog.JoinTraps(_randomTraps)), _generator.Seed, _look.AutomaticDoors));

    private void ResizeMap()
    {
        var sketch = Editor.Sketch;
        if (_loading || (sketch.Width == _map.MapWidth && sketch.Height == _map.MapHeight)) return;

        var before = Editor.ResizeMap(_map.MapWidth, _map.MapHeight);
        var lost = before.Items.Count - Editor.Sketch.Items.Count;
        if (lost <= 0)
        {
            ShowHint(); // um aviso de antes (objetos de fora) já não vale
            return;
        }
        // O desfazer traz de volta, mas só com o programa aberto: sem estar salvo, fica uma cópia.
        var kept = KeepCopy(before);
        Say($"{lost} objeto(s) ficaram fora do mapa. Volte o tamanho ou use Desfazer.{kept}", Color.DarkOrange);
    }

    private void ChooseRandomTraps()
    {
        using var dialog = new RandomTrapsDialog(_randomTraps, _look.TrapFile.Length > 0);
        if (ShowDialogFor(dialog) != DialogResult.OK) return;
        var chosen = dialog.Chosen;
        SetRandomTraps(chosen);
        // Marcou "Imagem própria" sem ter uma: pede o arquivo.
        if (chosen.Contains(MapCatalog.CustomTrap) && _look.TrapFile.Length == 0) AskForTrapImage();
    }

    internal void SetRandomTraps(IReadOnlyList<string> kinds)
    {
        _randomTraps = [.. kinds];
        Changed();
        ShowTool(); // a dica da sorteada depende de haver tipos marcados
    }

    private bool NoRandomTypes =>
        Editor.Tool == SketchTool.Trap && Editor.TrapKind is null && _randomTraps.Count == 0;

    // ---------- Pincéis ----------

    /// <summary>Escolhe a ferramenta e mostra a página dos pincéis (o Mover não troca de página).</summary>
    internal void Choose(SketchTool tool)
    {
        if (tool == SketchTool.Pan && Editor.Tool != SketchTool.Pan) _toolBeforePan = Editor.Tool;
        Editor.Tool = tool;
        if (tool != SketchTool.Pan) _side.Page = SidePage.Brushes;
        ShowTool();
    }

    private void TogglePan() => Choose(Editor.Tool == SketchTool.Pan ? _toolBeforePan : SketchTool.Pan);

    /// <summary>Um pincel de armadilha; null = sorteada.</summary>
    internal void ChooseTrap(string? kind)
    {
        Editor.TrapKind = kind;
        _lastTrap = kind ?? "";
        Choose(SketchTool.Trap);
        if (kind == MapCatalog.CustomTrap && _look.TrapFile.Length == 0) AskForTrapImage();
    }

    private void ImportArt()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Imagens que vão virar pincéis", Filter = "Imagens|*.png;*.webp;*.jpg;*.jpeg", Multiselect = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string? last = null;
        foreach (var file in dialog.FileNames.Where(CustomArt.Accepts))
        {
            _brushes.AddArt(file);
            last = file;
        }
        if (last is not null) ChooseProp(CustomArt.IdOf(last));
        else ShowMessage("Minha arte", "Escolha imagens PNG, WebP ou JPG guardadas neste computador.");
    }

    /// <summary>Um pincel de planta ou de cidade.</summary>
    internal void ChooseProp(string prop)
    {
        Editor.PropId = prop;
        Choose(SketchTool.Prop);
    }

    /// <summary>O nome da armadilha, da planta ou da peça do pincel em uso.</summary>
    private string? BrushKindName => Editor.Tool switch
    {
        SketchTool.Trap => Editor.TrapKind,
        SketchTool.Prop => Editor.PropId.StartsWith(CustomArt.Prefix, StringComparison.Ordinal)
            ? CustomArt.NameOf(Editor.PropId)
            : MapCatalog.AllPropBrushes.FirstOrDefault(b => b.Id == Editor.PropId)?.Name,
        _ => null,
    };

    private void ChooseWidth(int width)
    {
        if (!Editor.HasSize) return;
        Editor.BrushSize = width;
        ShowTool();
    }

    private void BrushLink()
    {
        if (Editor.TrapKind is null) ChooseRandomTraps();
        else _look.ChooseTrapImage(this);
    }

    private void ShowTool()
    {
        var tool = Editor.Tool;
        var kind = tool == SketchTool.Trap ? Editor.TrapKind : null;
        var link = tool != SketchTool.Trap ? null
            : kind is null ? "Escolher os tipos sorteados…"
            : kind == MapCatalog.CustomTrap ? "Escolher a imagem…"
            : null;
        var tip = NoRandomTypes
            ? "Nenhum tipo marcado ainda: escolha os tipos abaixo."
            : ToolTexts.Tip(tool, BrushKindName);
        _drawing.MoveButton.Checked = tool == SketchTool.Pan;
        _brushes.ShowTool(tool, kind, Editor.HasSize ? Editor.BrushSize : null, tip, link, Editor.PropId);
        ShowHint();
    }

    // ---------- Vista ----------

    internal void SetViewMode(ViewMode mode)
    {
        if (_previewWindow is not null) return;
        _viewMode = mode;
        ApplyViewMode();
    }

    private void ApplyViewMode()
    {
        _split.Panel1Collapsed = false;
        _split.Panel2Collapsed = false;
        if (ShownView == ViewMode.Drawing) _split.Panel2Collapsed = true;
        if (ShownView == ViewMode.Preview) _split.Panel1Collapsed = true;
        Balance();
        ShowCommands();
    }

    private void ToggleSidePanel()
    {
        _sideVisible = !_sideVisible;
        _side.Visible = _sideVisible;
        Balance();
        ShowCommands();
    }

    /// <summary>Divide o espaço pela proporção lembrada, respeitando os mínimos de cada lado.</summary>
    internal void Balance()
    {
        if (_split.Panel1Collapsed || _split.Panel2Collapsed) return;
        var width = _split.Width;
        int left = LogicalToDeviceUnits(300), right = LogicalToDeviceUnits(260);
        if (width <= left + right + _split.SplitterWidth) return;
        _balancing = true;
        _split.Panel1MinSize = 0;
        _split.Panel2MinSize = 0;
        _split.SplitterDistance = Math.Clamp((int)(width * _splitRatio), left, width - right - _split.SplitterWidth);
        _split.Panel1MinSize = left;
        _split.Panel2MinSize = right;
        _balancing = false;
    }

    private void RememberSplit()
    {
        // Só quando foi o usuário que arrastou a divisória.
        if (_balancing || !_splitterDragged || _split.Width <= 0) return;
        _splitterDragged = false;
        _splitRatio = Math.Clamp((double)_split.SplitterDistance / _split.Width, 0.3, 0.75);
    }

    internal void TogglePreviewWindow()
    {
        if (_previewWindow is not null)
        {
            _previewWindow.Close();
            return;
        }

        var window = new PreviewWindow(keys => HandleKey(keys, typing: false, inPreviewWindow: true)) { Owner = this };
        // Com dois monitores, a prévia abre no outro.
        var here = Screen.FromControl(this);
        if (Screen.AllScreens.FirstOrDefault(s => s.DeviceName != here.DeviceName) is { } other)
        {
            window.StartPosition = FormStartPosition.Manual;
            window.Location = other.WorkingArea.Location;
            window.WindowState = FormWindowState.Maximized;
        }
        window.FormClosing += (_, _) => PreviewReturns(window);

        _previewWindow = window;
        window.Controls.Add(_previewPane);
        ApplyViewMode();
        ShowPreviewWindow(window);
    }

    private void PreviewReturns(PreviewWindow window)
    {
        if (_previewWindow != window) return;
        // A prévia volta para a janela principal antes de a outra ser destruída.
        _split.Panel2.Controls.Add(_previewPane);
        _previewWindow = null;
        ApplyViewMode();
    }

    private void ShowCommands() => _toolbar.ShowState(
        ShownView, _sideVisible, _previewWindow is not null, Editor.CanUndo, Editor.CanRedo,
        !Editor.Sketch.IsEmpty);

    private void FurnishDrawing()
    {
        // shortcut: roda na própria janela (uns 2 s num mapa 200x200); mover para segundo plano se incomodar.
        var furnished = Editor.Sketch.Clone();
        var model = _generator.ChosenFurnishing;
        // Um sorteio novo a cada vez: desfazer (ou limpar) e mobiliar de novo dá outro arranjo.
        var added = Furnisher.Furnish(furnished, Random.Shared.Next(), model);
        if (added == 0)
        {
            Say("Nada para mobiliar: não há sala livre (salas que já têm móveis ficam como estão).");
            return;
        }
        Editor.Replace(furnished);
        var place = model is null ? "" : $" ({model.Name})";
        Say($"Móveis colocados: {added}{place}. Botão direito apaga um; Ctrl+Z desfaz todos.");
    }

    // ---------- Comandos e atalhos ----------

    internal void Run(AppCommand command)
    {
        switch (command)
        {
            case AppCommand.New: NewDrawing(); break;
            case AppCommand.Open: AskAndOpen(); break;
            case AppCommand.Recover: AskAndRecover(); break;
            case AppCommand.Save: AskAndSaveSketch(askName: false); break;
            case AppCommand.SaveAs: AskAndSaveSketch(askName: true); break;
            case AppCommand.Undo: Editor.Undo(); break;
            case AppCommand.Redo: Editor.Redo(); break;
            case AppCommand.Generate: _ = GenerateRandomMap(newSeed: true); break;
            case AppCommand.FurnishDrawing: FurnishDrawing(); break;
            case AppCommand.GeneratorOptions:
                if (!_sideVisible) ToggleSidePanel();
                _side.Page = SidePage.Generator;
                break;
            case AppCommand.ExportPng: _ = ExportPng(); break;
            case AppCommand.PopOutPreview: TogglePreviewWindow(); break;
            case AppCommand.ToggleSidePanel: ToggleSidePanel(); break;
            case AppCommand.ShowDrawing: SetViewMode(ViewMode.Drawing); break;
            case AppCommand.ShowSplit: SetViewMode(ViewMode.Split); break;
            case AppCommand.ShowPreview: SetViewMode(ViewMode.Preview); break;
            case AppCommand.Refresh: _ = RefreshPreview(); break;
            case AppCommand.Help:
                using (var help = new HelpDialog()) ShowDialogFor(help);
                break;
        }
        ShowCommands();
    }

    /// <summary>Todos os atalhos passam por aqui, também os da janela da prévia separada.</summary>
    internal bool HandleKey(Keys keys, bool typing, bool inPreviewWindow = false)
    {
        switch (Shortcuts.Find(keys, typing))
        {
            case KeyAction.Run run: Run(run.Command); return true;
            case KeyAction.Zoom zoom: ZoomActivePane(zoom.Direction, inPreviewWindow); return true;
            case KeyAction.Pick { Tool: SketchTool.Pan }: TogglePan(); return true;
            case KeyAction.Pick pick: Choose(pick.Tool); return true;
            case KeyAction.LastTrap: ChooseTrap(_lastTrap.Length > 0 ? _lastTrap : null); return true;
            case KeyAction.Width width when Editor.HasSize: ChooseWidth(width.Squares); return true;
            case KeyAction.Grid: _drawing.ToggleGrid(); return true;
            default: return false;
        }
    }

    private void ZoomActivePane(int direction, bool inPreviewWindow)
    {
        // A prévia recebe o zoom se o ponteiro estiver nela (ou se for a única à vista).
        var onPreview = inPreviewWindow || _split.Panel1Collapsed ||
                        (!_split.Panel2Collapsed && _previewPane.IsHandleCreated &&
                         _previewPane.RectangleToScreen(_previewPane.ClientRectangle).Contains(MousePosition));
        if (!onPreview)
        {
            if (direction == 0) Editor.FitView();
            else Editor.ZoomBy(direction > 0 ? 1.25 : 0.8);
        }
        else if (direction == 0) _previewPane.View.FitToWindow();
        else _previewPane.View.ZoomBy(direction > 0 ? 1.25f : 0.8f);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        HandleKey(keyData, Shortcuts.IsTyping(Shortcuts.Focused(this))) || base.ProcessCmdKey(ref msg, keyData);

    // ---------- Tamanho da janela ----------

    // Telas estreitas: o texto do mapa encurta e as coordenadas somem, para sobrar lugar à dica.
    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        if (_side is null) return; // ainda sendo montada
        _cursor.Visible = ClientSize.Width >= LogicalToDeviceUnits(CursorFromWidth);
        ShowMapInfo();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ClampMinimumSize();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ClampMinimumSize();
    }

    // A 150% o mínimo passaria da tela de um notebook pequeno.
    private void ClampMinimumSize()
    {
        var area = Screen.FromControl(this).WorkingArea.Size;
        var wanted = LogicalToDeviceUnits(new Size(900, 600));
        MinimumSize = new Size(Math.Min(wanted.Width, area.Width), Math.Min(wanted.Height, area.Height));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _delay.Dispose();
            _messageTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
