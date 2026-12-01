using InkDungeon.Core;

namespace InkDungeon.App;

/// <summary>A página "Pincéis": a largura e todos os pincéis numa lista só, por categoria.</summary>
internal sealed class BrushPage : TableLayoutPanel
{
    private static readonly int[] Widths = [1, 2, 3, 5];
    private const int TipFromHeight = 860, CompactBelow = 720; // lógico: em telas baixas a dica fica só na barra de status


    private readonly Dictionary<int, RadioButton> _widths = [];
    private readonly TableLayoutPanel _widthRow = new()
    {
        AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0),
    };
    private readonly Label _widthLabel = new()
    {
        Text = WidthTitle, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Widgets.Muted,
        Font = Widgets.Condensed(8f), Margin = new Padding(1, 0, 6, 0),
    };
    private const string WidthTitle = "LARGURA DO TRAÇO";
    private readonly Label _tip = new()
    {
        AutoSize = true, ForeColor = Theme.SideDim, Margin = new Padding(1, 4, 1, 0),
    };
    private readonly LinkLabel _link = new() { AutoSize = true, Margin = new Padding(1, 2, 1, 0), Visible = false };
    private readonly ToolTip _tips = new();
    public BrushPage()
    {
        Dock = DockStyle.Fill;
        ColumnCount = 1;
        Padding = new Padding(8, 6, 8, 6);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Grid = new ToolGrid();
        Grid.Chosen += (_, tool) =>
        {
            if (tool == SketchTool.Trap) TrapChosen?.Invoke(this, null); // a sorteada
            else ToolChosen?.Invoke(this, tool);
        };
        AddRow(Grid);

        // A largura num controle só, de pedaços encostados.
        var segments = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty,
        };
        foreach (var width in Widths)
        {
            var button = Toggle(width.ToString());
            button.Size = LogicalToDeviceUnits(new Size(34, 26));
            button.Margin = Padding.Empty;
            button.Click += (_, _) => WidthChosen?.Invoke(this, width);
            _tips.SetToolTip(button, $"Largura do pincel ou da borracha: {width} (tecla {width})");
            _widths[width] = button;
            segments.Controls.Add(button);
        }
        _widthRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _widthRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _widthRow.Controls.Add(_widthLabel);
        _widthRow.Controls.Add(segments);
        AddRow(_widthRow);
        AddRow(Widgets.Divider());

        var title = new TableLayoutPanel
        {
            AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4),
        };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.Controls.Add(new Label
        {
            Text = "Objetos e armadilhas", AutoSize = true, ForeColor = Widgets.Ink,
            Font = Widgets.Condensed(10.5f, FontStyle.Bold), Margin = new Padding(1, 0, 0, 0),
        });
        var count = new Label
        {
            AutoSize = true, ForeColor = Widgets.Muted, Font = Widgets.Condensed(8f), Anchor = AnchorStyles.Right,
        };
        title.Controls.Add(count);
        AddRow(title);
        Search = new TextBox
        {
            PlaceholderText = "Buscar objeto ou armadilha…",
            AccessibleName = "Buscar pincel",
        };
        _tips.SetToolTip(Search, "Enter escolhe o primeiro da lista; Esc limpa a busca");
        Search.TextChanged += (_, _) =>
        {
            Traps!.Search(Search.Text);
        };
        Search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) Traps!.ChooseFirst();
            else if (e.KeyCode == Keys.Escape) Search.Clear();
            else return;
            e.SuppressKeyPress = true; // sem o bipe do Windows
        };
        AddRow(new SearchField(Search));

        Traps = new BrushShelf { Margin = new Padding(1, 0, 1, 0) };
        Traps.CountChanged += (_, _) => count.Text = Traps.Found.Count == 1 ? "1 item" : $"{Traps.Found.Count} itens";
        Traps.Fill(Brushes());
        Traps.BrushChosen += (_, kind) => TrapChosen?.Invoke(this, kind);
        Traps.PropChosen += (_, prop) => PropChosen?.Invoke(this, prop);
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(Traps);

        var import = new Button
        {
            Text = ImportText, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(1, 4, 1, 0),
        };
        _tips.SetToolTip(import, "Imagens suas viram pincéis (PNG, WebP ou JPG; 200 pixels = 1 quadrado)");
        Theme.Style(import);
        import.Height = LogicalToDeviceUnits(30);
        import.Click += (_, _) => ImportClicked?.Invoke(this, EventArgs.Empty);
        AddRow(import);

        AddRow(_tip);
        _link.LinkClicked += (_, _) => LinkClicked?.Invoke(this, EventArgs.Empty);
        AddRow(_link);
    }


    public TextBox Search { get; }

    /// <summary>As ferramentas, em botões.</summary>
    public ToolGrid Grid { get; }

    /// <summary>Os objetos e as armadilhas, por categoria.</summary>
    public BrushShelf Traps { get; }

    private static IEnumerable<ShelfBrush> Props(
        string group, string title, Color color, IReadOnlyList<PropBrush> brushes) =>
        brushes.Select(b => new ShelfBrush(group, title, b.Name, color, b.Id, null, b.Name));

    private static IEnumerable<ShelfBrush> Brushes()
    {
        var other = Color.FromArgb(150, 130, 140);
        return Props("plants", "Plantas", Color.FromArgb(92, 150, 62), MapCatalog.PlantBrushes)
            .Concat(Props("city", "Cidade", other, MapCatalog.CityBrushes))
            .Concat(MapCatalog.ExtraBrushGroups.SelectMany(g => Props(g.Id, g.Name, other, g.Brushes)))
            .Concat(BrushCatalog.Arrange(BrushCatalog.AllKinds).SelectMany(g => g.Kinds.Select(kind => new ShelfBrush(
                g.Id, g.Name, kind, DrawingPalette.Trap(kind), null, kind,
                $"{kind}\n{ToolTexts.Tip(SketchTool.Trap, kind)}"))));
    }
    public event EventHandler<SketchTool>? ToolChosen;

    /// <summary>Um pincel de armadilha foi escolhido; null = sorteada.</summary>
    public event EventHandler<string?>? TrapChosen;

    public event EventHandler<string>? PropChosen;

    public event EventHandler<int>? WidthChosen;

    internal const string ImportText = "Importar minha arte…";

    public event EventHandler? ImportClicked;

    private readonly List<string> _myArt = [];

    /// <summary>As imagens do usuário que são pincéis.</summary>
    public IReadOnlyList<string> MyArt => _myArt;

    public void AddArt(string file)
    {
        if (!CustomArt.Accepts(file) || _myArt.Contains(file, StringComparer.OrdinalIgnoreCase)) return;
        _myArt.Add(file);
        Traps.Add(new ShelfBrush(
            "mine", "Minha arte", CustomArt.NameOf(file), Color.FromArgb(40, 160, 170), CustomArt.IdOf(file), null,
            file));
    }

    /// <summary>O link de baixo (escolher os tipos sorteados ou a imagem própria).</summary>
    public event EventHandler? LinkClicked;

    /// <summary>O texto do link de baixo; vazio quando não há.</summary>
    internal string LinkText => _link.Text;

    /// <summary>Espelha o pincel em uso.</summary>
    public void ShowTool(SketchTool tool, string? trapKind, int? width, string tip, string? link, string? prop = null)
    {
        Traps.ShowChoice(tool == SketchTool.Trap ? trapKind : null, tool == SketchTool.Prop ? prop : null);
        Grid.ShowChoice(tool == SketchTool.Prop || (tool == SketchTool.Trap && trapKind is not null) ? null : tool);
        _widthRow.Enabled = width is not null;
        // Fora dos botões (pela roda ou pelas teclas [ e ]), o número é o que mostra a largura.
        _widthLabel.Text = width is { } wide && !_widths.ContainsKey(wide) ? $"{WidthTitle}: {wide}" : WidthTitle;
        foreach (var (key, button) in _widths) button.Checked = key == width;
        _tip.Text = tip;
        _link.Text = link ?? "";
        _link.Visible = link is not null;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_tip is null) return;
        Grid.Compact = Height < LogicalToDeviceUnits(CompactBelow);
        _tip.Visible = Height >= LogicalToDeviceUnits(TipFromHeight);
        // Sem isto o rótulo cresce para o lado em vez de quebrar a linha.
        _tip.MaximumSize = new Size(Math.Max(50, ClientSize.Width - Padding.Horizontal - 2), 0);
    }

    private void AddRow(Control control)
    {
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(control);
    }

    /// <summary>Um botão que fica apertado quando escolhido; quem marca é o código.</summary>
    internal static RadioButton Toggle(string text)
    {
        var button = new RadioButton
        {
            Text = text, Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter,
            AutoCheck = false, Height = 30, Margin = new Padding(1),
        };
        Theme.Style(button);
        // O texto do escolhido fica escuro sobre o dourado.
        button.CheckedChanged += (_, _) => button.ForeColor = button.Checked ? Theme.OnAccent : Theme.ChromeText;
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
