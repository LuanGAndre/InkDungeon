using System.Drawing.Drawing2D;

namespace InkDungeon.App;

/// <summary>As ferramentas em botões com desenho, sempre à vista, separadas da lista de objetos.</summary>
internal sealed class ToolGrid : TableLayoutPanel
{
    private const int Columns = 4;
    private const int IconSide = 19;   // lógico
    private const int ButtonHeight = 44, ShortButtonHeight = 40;

    private static readonly (string Title, (SketchTool Tool, string Label, string Key)[] Entries)[] Sections =
    [
        ("Edição",
        [
            (SketchTool.Select, "Selecionar", "V"), (SketchTool.Text, "Texto", "X"), (SketchTool.Light, "Luz", "L"),
            (SketchTool.Erase, "Borracha", "B"),
        ]),
        ("Estrutura",
        [
            (SketchTool.Room, "Sala", "R"), (SketchTool.Corridor, "Corredor", "C"), (SketchTool.Wall, "Parede", "W"),
            (SketchTool.Street, "Rua", "U"),
        ]),
        ("Formas", [(SketchTool.Square, "Quadrado", "Q"), (SketchTool.Circle, "Círculo", "O")]),
        ("Marcadores",
        [
            (SketchTool.Door, "Porta", "P"), (SketchTool.Treasure, "Baú", "T"), (SketchTool.Entrance, "Entrada", "E"),
            (SketchTool.Exit, "Saída", "S"), (SketchTool.Trap, "Armadilha", ""),
        ]),
    ];

    private readonly Dictionary<SketchTool, RadioButton> _buttons = [];
    private readonly ToolTip _tips = new();
    private readonly List<Bitmap> _icons = [];
    private Font? _small;
    private readonly List<Label> _headings = [];
    private bool _compact;

    public ToolGrid()
    {
        ColumnCount = Columns;
        AutoSize = true;
        Dock = DockStyle.Fill;
        Margin = new Padding(0, 0, 0, 4);
        for (var i = 0; i < Columns; i++) ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / Columns));

        foreach (var (title, entries) in Sections)
        {
            var heading = Widgets.Section(title);
            _headings.Add(heading);
            Controls.Add(heading);
            SetColumnSpan(heading, Columns);
            var place = 0;
            foreach (var (tool, label, key) in entries)
            {
                var button = new ToolTile(key)
                {
                    Text = label, Dock = DockStyle.Fill, Margin = new Padding(2), AccessibleName = label,
                    Height = LogicalToDeviceUnits(ButtonHeight),
                    Font = _small ??= new Font(Control.DefaultFont.FontFamily, 7.75f),
                };
                button.MinimumSize = new Size(0, button.Height);
                var (light, dark) = (
                    Icon(tool, LogicalToDeviceUnits(IconSide), Theme.ChromeText),
                    Icon(tool, LogicalToDeviceUnits(IconSide), Theme.OnAccent));
                _icons.AddRange([light, dark]);
                (button.Image, button.CheckedImage) = (light, dark);
                var name = key.Length > 0 ? $"{label} ({key})" : "Armadilha sorteada";
                _tips.SetToolTip(button, $"{name}\n{ToolTexts.Tip(tool, null)}");
                button.Click += (_, _) => Chosen?.Invoke(this, tool);
                _buttons[tool] = button;
                Controls.Add(button);
                place++;
            }
            // Completa a linha, para a próxima seção começar embaixo.
            for (; place % Columns != 0; place++) Controls.Add(new Panel { Size = Size.Empty, Margin = Padding.Empty });
        }
    }
    /// <summary>Sem os títulos das seções e com botões mais baixos, para telas baixas.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Compact
    {
        get => _compact;
        set
        {
            if (value == _compact) return;
            _compact = value;
            SuspendLayout();
            foreach (var heading in _headings) heading.Visible = !value;
            var height = LogicalToDeviceUnits(value ? ShortButtonHeight : ButtonHeight);
            foreach (var button in _buttons.Values)
            {
                button.MinimumSize = new Size(0, height);
                button.Height = height;
            }
            ResumeLayout(true);
        }
    }

    public event EventHandler<SketchTool>? Chosen;

    /// <summary>A ferramenta marcada; null quando o pincel em uso é um da lista de objetos.</summary>
    public SketchTool? Shown => _buttons.Where(b => b.Value.Checked).Select(b => (SketchTool?)b.Key).FirstOrDefault();

    public IReadOnlyCollection<SketchTool> Tools => _buttons.Keys;

    public void Choose(SketchTool tool) => Chosen?.Invoke(this, tool);

    public void ShowChoice(SketchTool? tool)
    {
        foreach (var (each, button) in _buttons) button.Checked = each == tool;
    }

    // Os desenhos são feitos numa folha de 24 x 24.
    private static Bitmap Icon(SketchTool tool, int side, Color dark)
    {
        var bitmap = new Bitmap(side, side);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(side / 24f, side / 24f);
        using var line = new Pen(dark, 1.4f) // contorno fino
        {
            LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round,
        };
        using var ink = new SolidBrush(dark);

        void Filled(Color color, params PointF[] points)
        {
            using var fill = new SolidBrush(color);
            g.FillPolygon(fill, points);
            g.DrawPolygon(line, points);
        }

        void Box(Color color, float x, float y, float w, float h) =>
            Filled(color, new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h));

        switch (tool)
        {
            case SketchTool.Select: // a seta do mouse
                Filled(Color.Transparent, new(6, 3), new(18, 14), new(12.5f, 14.5f), new(15.5f, 21), new(12.5f, 22),
                    new(10, 15.5f), new(6, 19));
                break;
            case SketchTool.Text:
                g.DrawLines(line, [new PointF(5, 7), new(5, 4), new(19, 4), new(19, 7)]);
                g.DrawLine(line, 12, 4, 12, 20);
                g.DrawLine(line, 9, 20, 15, 20);
                break;
            case SketchTool.Light: // lâmpada
                using (var glow = new SolidBrush(Color.FromArgb(255, 200, 90))) g.FillEllipse(glow, 6, 3, 12, 12);
                g.DrawEllipse(line, 6, 3, 12, 12);
                g.DrawLine(line, 9.5f, 17.5f, 14.5f, 17.5f);
                g.DrawLine(line, 10.5f, 21, 13.5f, 21);
                break;
            case SketchTool.Erase:
                Filled(Color.FromArgb(240, 150, 150), new(3, 16), new(13, 5), new(21, 12), new(12, 21), new(8, 21));
                g.DrawLine(line, 8, 11, 16, 18);
                break;
            case SketchTool.Room:
                Box(DrawingPalette.Room, 3, 5, 18, 14);
                break;
            case SketchTool.Corridor:
                Box(DrawingPalette.Corridor, 2, 9, 20, 6);
                break;
            case SketchTool.Square:
                Box(DrawingPalette.Room, 5, 5, 14, 14);
                foreach (var (x, y) in new[] { (5, 5), (19, 5), (19, 19), (5, 19) })
                    g.FillRectangle(ink, x - 2, y - 2, 4, 4);
                break;
            case SketchTool.Circle:
                using (var fill = new SolidBrush(DrawingPalette.Room)) g.FillEllipse(fill, 4, 4, 16, 16);
                g.DrawEllipse(line, 4, 4, 16, 16);
                break;
            case SketchTool.Wall: // tijolos
                Box(Color.FromArgb(170, 140, 120), 3, 5, 18, 14);
                g.DrawLine(line, 3, 9.7f, 21, 9.7f);
                g.DrawLine(line, 3, 14.3f, 21, 14.3f);
                foreach (var (x, y) in new[] { (12f, 5f), (8f, 9.7f), (16f, 9.7f), (12f, 14.3f) })
                    g.DrawLine(line, x, y, x, y + 4.6f);
                break;
            case SketchTool.Street:
                Filled(DrawingPalette.Street, new(8, 3), new(16, 3), new(21, 21), new(3, 21));
                using (var dash = new Pen(Color.White, 1.6f) { DashPattern = [2.2f, 1.8f] })
                    g.DrawLine(dash, 12, 5, 12, 20);
                break;
            case SketchTool.Door:
                Box(DrawingPalette.Door, 6, 3, 12, 18);
                g.FillEllipse(Brushes.Gold, 13.5f, 11, 3, 3);
                break;
            case SketchTool.Treasure:
                Box(DrawingPalette.Treasure, 3, 10, 18, 10);
                Filled(DrawingPalette.Treasure, new(3, 10), new(6, 5), new(18, 5), new(21, 10));
                g.FillRectangle(ink, 10.5f, 9, 3, 5);
                break;
            case SketchTool.Entrance or SketchTool.Exit: // escada com seta para dentro ou para fora
                var color = tool == SketchTool.Entrance ? DrawingPalette.Entrance : DrawingPalette.Exit;
                Filled(color, new(3, 21), new(3, 16), new(8, 16), new(8, 11), new(13, 11), new(13, 21));
                var (from, to) = tool == SketchTool.Entrance ? (4f, 13f) : (13f, 4f);
                g.DrawLine(line, 18, from, 18, to);
                var back = to > from ? -3.5f : 3.5f;
                g.DrawLines(line, [new PointF(15, to + back), new(18, to), new(21, to + back)]);
                break;
            case SketchTool.Trap: // triângulo de perigo
                Filled(DrawingPalette.RandomTrap, new(12, 3), new(22, 21), new(2, 21));
                using (var mark = new Pen(Color.White, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(mark, 12, 9.5f, 12, 15);
                g.FillEllipse(Brushes.White, 10.8f, 16.8f, 2.4f, 2.4f);
                break;
        }
        return bitmap;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            foreach (var icon in _icons) icon.Dispose();
            _small?.Dispose();
        }
        base.Dispose(disposing);
    }
}
