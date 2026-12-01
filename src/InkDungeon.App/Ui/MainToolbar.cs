namespace InkDungeon.App;

internal enum ViewMode { Drawing, Split, Preview }

internal enum AppCommand
{
    New, Open, Save, SaveAs, Undo, Redo, Generate, GeneratorOptions, ExportPng,
    PopOutPreview, ToggleSidePanel, ShowDrawing, ShowSplit, ShowPreview, Help, Refresh, Recover, FurnishDrawing,
}

/// <summary>As ações principais numa barra só.</summary>
internal sealed class MainToolbar : ToolStrip
{
    private const int TitleFrom = 1100; // lógico
    private readonly Dictionary<AppCommand, ToolStripItem> _items = [];
    private readonly List<ToolStripMenuItem> _formats = [];

    public MainToolbar()
    {
        GripStyle = ToolStripGripStyle.Hidden;
        Renderer = Theme.Renderer;
        BackColor = Theme.Chrome;
        Padding = new Padding(8, 5, 8, 5);

        var title = new ToolStripLabel("INK DUNGEON")
        {
            Font = Widgets.Condensed(13f, FontStyle.Bold), Margin = new Padding(2, 0, 6, 0),
            Overflow = ToolStripItemOverflow.Never,
        };
        Items.Add(title);
        // Numa janela estreita o nome sai, para nenhum botão sumir.
        SizeChanged += (_, _) => title.Visible = Width >= LogicalToDeviceUnits(TitleFrom);
        _file = new ToolStripLabel { Margin = new Padding(0, 1, 6, 0), Overflow = ToolStripItemOverflow.AsNeeded };
        Items.Add(_file);
        Arrow(AppCommand.Undo, "↶", "Desfazer", "Desfazer (Ctrl+Z)");
        Arrow(AppCommand.Redo, "↷", "Refazer", "Refazer (Ctrl+Y)");
        Items.Add(new ToolStripSeparator());
        Button(AppCommand.New, "Novo", "Desenho em branco (Ctrl+N). Dá para desfazer.");
        var open = Split(AppCommand.Open, "Abrir…", "Abrir um desenho salvo (Ctrl+O)");
        Entry(open, AppCommand.Recover, "Recuperar desenho anterior…", null);
        var save = Split(AppCommand.Save, "Salvar", "Salvar o desenho (Ctrl+S)");
        Entry(save, AppCommand.SaveAs, "Salvar como…", "Ctrl+Shift+S");
        Items.Add(new ToolStripSeparator());
        Generate = Split(AppCommand.Generate, "Gerar mapa", "Mapa aleatório novo (Ctrl+G). Dá para desfazer.");
        foreach (var format in MapFormats.All)
        {
            var item = new ToolStripMenuItem(format.Name) { ToolTipText = format.Description };
            item.Click += (_, _) => FormatChosen?.Invoke(this, format.Name);
            _formats.Add(item);
            Generate.DropDownItems.Add(item);
        }
        Generate.DropDownItems.Add(new ToolStripSeparator());
        Furnish = new ToolStripMenuItem("Mobiliar as salas") { CheckOnClick = true };
        Generate.DropDownItems.Add(Furnish);
        Entry(Generate, AppCommand.GeneratorOptions, "Opções do gerador…", null);
        Generate.DropDownOpening += (_, _) => MenuOpening?.Invoke(this, EventArgs.Empty);
        Button(AppCommand.FurnishDrawing, "Mobiliar", "Põe móveis nas salas do desenho atual. Dá para desfazer e apagar um a um.");

        // Daqui em diante, da direita para a esquerda.
        var export = Button(AppCommand.ExportPng, "Exportar PNG…", "Salvar a imagem do mapa (Ctrl+E)", right: true);
        export.Font = new Font(export.Font, FontStyle.Bold);
        export.Tag = Theme.Primary;
        export.Padding = new Padding(10, 2, 10, 2);
        Button(AppCommand.Help, "Ajuda", "Atalhos de teclado e mouse (F1)", right: true);
        Separator(right: true);
        Button(AppCommand.PopOutPreview, "Outra janela", "Prévia em outra janela ou monitor (F6)", right: true);
        Separator(right: true);
        Button(AppCommand.ShowPreview, "Prévia", "Só a prévia (Ctrl+3)", right: true);
        Button(AppCommand.ShowSplit, "Lado a lado", "Desenho e prévia (Ctrl+2)", right: true);
        Button(AppCommand.ShowDrawing, "Desenho", "Só o desenho (Ctrl+1)", right: true);
        Separator(right: true);
        Button(AppCommand.ToggleSidePanel, "Painel", "Mostrar ou ocultar a coluna da esquerda (F4)", right: true);
    }

    private readonly ToolStripLabel _file;

    /// <summary>O nome do desenho aberto, ao lado do nome do programa.</summary>
    public void ShowFile(string name) => _file.Text = name.Length > 32 ? name[..31] + "…" : name;

    private void Arrow(AppCommand command, string glyph, string name, string tip)
    {
        var button = Button(command, glyph, tip);
        button.AccessibleName = name;
        button.Font = new Font("Segoe UI Symbol", 11f);
        button.Padding = new Padding(1, 0, 1, 0);
        button.Margin = new Padding(0);
    }

    public ToolStripSplitButton Generate { get; }
    public ToolStripMenuItem Furnish { get; }

    public event EventHandler<AppCommand>? Command;

    /// <summary>Um formato escolhido no menu do "Gerar mapa".</summary>
    public event EventHandler<string>? FormatChosen;

    /// <summary>O menu do "Gerar mapa" vai abrir: hora de marcar o que vale.</summary>
    public event EventHandler? MenuOpening;

    public ToolStripItem this[AppCommand command] => _items[command];

    /// <summary>Marca no menu o formato e a mobília escolhidos.</summary>
    public void ShowGeneratorChoice(string format, bool furnish)
    {
        foreach (var item in _formats) item.Checked = item.Text == format;
        Furnish.Checked = furnish;
    }

    public void ShowState(
        ViewMode view, bool sideVisible, bool poppedOut, bool canUndo, bool canRedo, bool canExport)
    {
        Check(AppCommand.ShowDrawing, view == ViewMode.Drawing);
        Check(AppCommand.ShowSplit, view == ViewMode.Split);
        Check(AppCommand.ShowPreview, view == ViewMode.Preview);
        _items[AppCommand.ShowSplit].Enabled = !poppedOut;
        _items[AppCommand.ShowPreview].Enabled = !poppedOut;
        Check(AppCommand.PopOutPreview, poppedOut);
        Check(AppCommand.ToggleSidePanel, sideVisible);
        _items[AppCommand.Undo].Enabled = canUndo;
        _items[AppCommand.Redo].Enabled = canRedo;
        _items[AppCommand.ExportPng].Enabled = canExport;
    }

    private void Check(AppCommand command, bool value)
    {
        if (_items[command] is ToolStripButton button) button.Checked = value;
    }

    private ToolStripButton Button(AppCommand command, string text, string tip, bool right = false)
    {
        var button = new ToolStripButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip, Padding = new Padding(3, 1, 3, 1),
            Alignment = right ? ToolStripItemAlignment.Right : ToolStripItemAlignment.Left,
            Overflow = command is AppCommand.Help or AppCommand.ToggleSidePanel
                ? ToolStripItemOverflow.AsNeeded
                : ToolStripItemOverflow.Never,
        };
        button.Click += (_, _) => Command?.Invoke(this, command);
        Items.Add(button);
        _items[command] = button;
        return button;
    }

    private ToolStripSplitButton Split(AppCommand command, string text, string tip)
    {
        var button = new ToolStripSplitButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip, Padding = new Padding(3, 1, 3, 1),
            Overflow = ToolStripItemOverflow.Never,
        };
        button.ButtonClick += (_, _) => Command?.Invoke(this, command);
        Items.Add(button);
        _items[command] = button;
        return button;
    }

    private void Entry(ToolStripSplitButton owner, AppCommand command, string text, string? keys)
    {
        var item = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys };
        item.Click += (_, _) => Command?.Invoke(this, command);
        owner.DropDownItems.Add(item);
        _items[command] = item;
    }

    private void Separator(bool right) => Items.Add(new ToolStripSeparator
    {
        Alignment = right ? ToolStripItemAlignment.Right : ToolStripItemAlignment.Left,
    });
}
