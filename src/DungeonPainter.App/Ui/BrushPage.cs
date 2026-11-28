using DungeonPainter.Core;

namespace DungeonPainter.App;

/// <summary>A página "Pincéis": a largura e todos os pincéis numa lista só, por categoria.</summary>
internal sealed class BrushPage : TableLayoutPanel
{
    private static readonly int[] Widths = [1, 2, 3, 5];
    private const int TipFromHeight = 520; // lógico: em telas baixas a dica fica só na barra de status


    private readonly Dictionary<int, RadioButton> _widths = [];
    private readonly FlowLayoutPanel _widthRow = Row();
    private readonly Label _tip = new()
    {
        AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(1, 4, 1, 0),
    };
    private readonly LinkLabel _link = new() { AutoSize = true, Margin = new Padding(1, 2, 1, 0), Visible = false };
    private readonly ToolTip _tips = new();

    public BrushPage()
    {
        Dock = DockStyle.Fill;
        ColumnCount = 1;
        Padding = new Padding(8, 6, 8, 6);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _widthRow.Controls.Add(new Label { Text = "Largura", AutoSize = true, Margin = new Padding(1, 7, 6, 0) });
        foreach (var width in Widths)
        {
            var button = Toggle(width.ToString());
            button.Width = 38;
            button.Click += (_, _) => WidthChosen?.Invoke(this, width);
            _tips.SetToolTip(button, $"Largura do pincel ou da borracha: {width} (tecla {width})");
            _widths[width] = button;
            _widthRow.Controls.Add(button);
        }
        AddRow(_widthRow);

        var heading = new Label { Text = "Pincéis", AutoSize = true, Margin = new Padding(1, 8, 0, 3) };
        heading.Font = new Font(heading.Font, FontStyle.Bold);
        AddRow(heading);

        Traps = new BrushList(BrushCatalog.AllKinds, tools: Tools) { Margin = new Padding(1, 0, 1, 0) };
        Traps.BrushChosen += (_, kind) => TrapChosen?.Invoke(this, kind);
        Traps.ToolChosen += (_, tool) =>
        {
            if (tool == SketchTool.Trap) TrapChosen?.Invoke(this, null); // a sorteada
            else ToolChosen?.Invoke(this, tool);
        };
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(Traps);

        AddRow(_tip);
        _link.LinkClicked += (_, _) => LinkClicked?.Invoke(this, EventArgs.Empty);
        AddRow(_link);
    }

    /// <summary>A lista com todos os pincéis, as armadilhas inclusive.</summary>
    public BrushList Traps { get; }

    private static readonly BrushList.ToolBrush[] Tools =
    [
        new("floor", "Chão", SketchTool.Room, "Sala (R)", DrawingPalette.Room),
        new("floor", "Chão", SketchTool.Corridor, "Corredor (C)", DrawingPalette.Corridor),
        new("floor", "Chão", SketchTool.Erase, "Borracha (B)", Color.White),
        new("objects", "Objetos", SketchTool.Door, "Porta (P)", DrawingPalette.Door),
        new("objects", "Objetos", SketchTool.Treasure, "Baú (T)", DrawingPalette.Treasure),
        new("objects", "Objetos", SketchTool.Entrance, "Entrada (E)", DrawingPalette.Entrance),
        new("objects", "Objetos", SketchTool.Exit, "Saída (S)", DrawingPalette.Exit),
        new("objects", "Objetos", SketchTool.Trap, "Armadilha sorteada", DrawingPalette.RandomTrap),
    ];

    public event EventHandler<SketchTool>? ToolChosen;

    /// <summary>Um pincel de armadilha foi escolhido; null = sorteada.</summary>
    public event EventHandler<string?>? TrapChosen;

    public event EventHandler<int>? WidthChosen;

    /// <summary>O link de baixo (escolher os tipos sorteados ou a imagem própria).</summary>
    public event EventHandler? LinkClicked;

    /// <summary>O texto do link de baixo; vazio quando não há.</summary>
    internal string LinkText => _link.Text;

    /// <summary>Espelha o pincel em uso.</summary>
    public void ShowTool(SketchTool tool, string? trapKind, int? width, string tip, string? link)
    {
        Traps.ShowChoice(trapKind, tool == SketchTool.Trap && trapKind is not null ? null : tool);
        _widthRow.Enabled = width is not null;
        foreach (var (key, button) in _widths) button.Checked = key == width;
        _tip.Text = tip;
        _link.Text = link ?? "";
        _link.Visible = link is not null;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_tip is null) return;
        _tip.Visible = Height >= LogicalToDeviceUnits(TipFromHeight);
        // Sem isto o rótulo cresce para o lado em vez de quebrar a linha.
        _tip.MaximumSize = new Size(Math.Max(50, ClientSize.Width - Padding.Horizontal - 2), 0);
    }

    private void AddRow(Control control)
    {
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(control);
    }

    private static FlowLayoutPanel Row() => new()
    {
        AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 2),
    };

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
        button.CheckedChanged += (_, _) => button.ForeColor = button.Checked ? Theme.OnAccent : Color.FromArgb(40, 36, 32);
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
