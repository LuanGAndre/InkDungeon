using System.ComponentModel;
using System.Globalization;

namespace InkDungeon.App;

/// <summary>Um pincel da prateleira: um objeto (<paramref name="Prop"/>) ou um tipo de armadilha.</summary>
internal sealed record ShelfBrush(
    string GroupId, string GroupName, string Text, Color Color, string? Prop, string? Trap, string Tip);

/// <summary>
/// Os objetos e as armadilhas por categoria: cada categoria é uma linha que abre e fecha, com os pincéis em
/// fichas de duas colunas. Só o que está à vista é pintado, porque são milhares.
/// </summary>
internal sealed class BrushShelf : ScrollableControl
{
    private const int HeaderHeight = 30, ChipHeight = 28, Gap = 4, Indent = 8; // lógico

    /// <summary>Uma linha de categoria (sem pincel) ou uma ficha, na posição em que é pintada.</summary>
    private readonly record struct Cell(Rectangle Area, string Group, ShelfBrush? Brush);

    private readonly List<ShelfBrush> _all = [];
    private readonly List<Cell> _cells = [];
    private readonly HashSet<string> _collapsed = [];
    private readonly ToolTip _tips = new();
    private readonly Font _countFace = Widgets.Condensed(8f);
    private Font? _bold;
    private string _search = "";
    private string? _chosenTrap, _chosenProp;
    private int _focus;
    private int _hover = -1;

    public BrushShelf()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Side;
        AutoScroll = true;
        TabStop = true;
        Dock = DockStyle.Fill;
        AccessibleName = "Objetos e armadilhas";
        AccessibleRole = AccessibleRole.List;
        ForeColor = Theme.ChromeText;
        Theme.DarkScrollBars(this);
    }

    public event EventHandler<string>? BrushChosen;

    /// <summary>Um pincel de objeto.</summary>
    public event EventHandler<string>? PropChosen;

    /// <summary>Quantos pincéis a busca deixou mudou.</summary>
    public event EventHandler? CountChanged;

    /// <summary>Os pincéis que a busca deixa, os das categorias fechadas também.</summary>
    [Browsable(false)]
    public IReadOnlyList<ShelfBrush> Found => _all.Where(Matches).ToList();

    /// <summary>As categorias fechadas, para lembrar de uma execução para outra.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string[] CollapsedGroups
    {
        get => _collapsed.ToArray();
        set
        {
            _collapsed.Clear();
            _collapsed.UnionWith(value.Where(id => _all.Any(b => b.GroupId == id)));
            Arrange();
        }
    }

    public void Fill(IEnumerable<ShelfBrush> brushes)
    {
        _all.AddRange(brushes);
        Arrange();
        CountChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Acrescenta um pincel com a janela já montada (a arte que o usuário importa).</summary>
    public void Add(ShelfBrush brush)
    {
        var last = _all.FindLastIndex(b => b.GroupId == brush.GroupId);
        _all.Insert(last < 0 ? 0 : last + 1, brush); // uma categoria nova vai para o topo, à vista
        Arrange();
        CountChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Mostra só os pincéis cujo nome ou categoria contém o texto, sem ligar para acento.</summary>
    public void Search(string text)
    {
        if (_search == text.Trim()) return;
        _search = text.Trim();
        _focus = 0;
        AutoScrollPosition = Point.Empty;
        Arrange();
        CountChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool Matches(ShelfBrush brush) =>
        _search.Length == 0 || Contains(brush.Text) || Contains(brush.GroupName);

    private bool Contains(string text) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(
        text, _search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    // Na busca fica tudo aberto, sem mexer no que é lembrado.
    private bool IsOpen(string group) => _search.Length > 0 || !_collapsed.Contains(group);

    /// <summary>Escolhe o primeiro que a busca deixou.</summary>
    public void ChooseFirst()
    {
        if (_all.FirstOrDefault(Matches) is { } first) Choose(first);
    }

    private void Choose(ShelfBrush brush)
    {
        if (brush.Prop is { } prop) PropChosen?.Invoke(this, prop);
        else BrushChosen?.Invoke(this, brush.Trap!);
    }

    private void Toggle(string group)
    {
        if (_search.Length > 0) return;
        if (!_collapsed.Remove(group)) _collapsed.Add(group);
        Arrange();
    }

    /// <summary>Marca o pincel em uso, abrindo a categoria dele, sem avisar de volta.</summary>
    public void ShowChoice(string? trap, string? prop)
    {
        var changed = trap != _chosenTrap || prop != _chosenProp;
        (_chosenTrap, _chosenProp) = (trap, prop);
        if (changed && _all.FirstOrDefault(IsChosen) is { } chosen)
        {
            if (_collapsed.Remove(chosen.GroupId)) Arrange();
            var index = _cells.FindIndex(c => ReferenceEquals(c.Brush, chosen));
            if (index >= 0)
            {
                _focus = index;
                Reveal(index);
            }
        }
        Invalidate();
    }

    private bool IsChosen(ShelfBrush brush) =>
        (_chosenTrap is not null && brush.Trap == _chosenTrap) ||
        (_chosenProp is not null && brush.Prop == _chosenProp);

    // ---------- Arrumação ----------

    private int Dip(int logical) => LogicalToDeviceUnits(logical);

    private void Arrange()
    {
        _cells.Clear();
        _hover = -1;
        var width = Math.Max(Dip(120), Width - SystemInformation.VerticalScrollBarWidth - Dip(2));
        var chip = (width - Dip(Indent) - Dip(Gap)) / 2;
        var y = 0;
        foreach (var group in _all.Where(Matches).GroupBy(b => b.GroupId))
        {
            _cells.Add(new Cell(new Rectangle(0, y, width, Dip(HeaderHeight)), group.Key, null));
            y += Dip(HeaderHeight);
            if (!IsOpen(group.Key)) continue;

            var column = 0;
            foreach (var brush in group)
            {
                var x = Dip(Indent) + column * (chip + Dip(Gap));
                _cells.Add(new Cell(new Rectangle(x, y, chip, Dip(ChipHeight)), group.Key, brush));
                if (++column < 2) continue;
                column = 0;
                y += Dip(ChipHeight + Gap);
            }
            if (column > 0) y += Dip(ChipHeight + Gap);
            y += Dip(Gap);
        }
        _focus = Math.Clamp(_focus, 0, Math.Max(0, _cells.Count - 1));
        AutoScrollMinSize = new Size(0, y);
        Invalidate();
    }

    private void Reveal(int index)
    {
        if (!IsHandleCreated) return;
        var area = _cells[index].Area;
        var top = -AutoScrollPosition.Y;
        if (area.Top < top) AutoScrollPosition = new Point(0, area.Top);
        else if (area.Bottom > top + ClientSize.Height)
            AutoScrollPosition = new Point(0, area.Bottom - ClientSize.Height);
    }

    // ---------- Pintura ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var shift = AutoScrollPosition.Y;
        var counts = _all.Where(Matches).GroupBy(b => b.GroupId).ToDictionary(x => x.Key, x => x.Count());
        var names = _all.GroupBy(b => b.GroupId).ToDictionary(x => x.Key, x => x.First().GroupName);
        using var line = new Pen(Theme.SideLine);
        const TextFormatFlags Left =
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        for (var i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            var area = cell.Area;
            area.Offset(0, shift);
            if (area.Bottom < 0 || area.Top > ClientSize.Height) continue;

            if (cell.Brush is not { } brush)
            {
                if (i == _hover)
                {
                    using var over = new SolidBrush(Theme.AccentSoft);
                    g.FillRectangle(over, area);
                }
                DrawChevron(g, area, IsOpen(cell.Group));
                TextRenderer.DrawText(
                    g, names[cell.Group], Font, area with { X = Dip(22), Width = area.Width - Dip(64) }, Widgets.Ink,
                    Left);
                TextRenderer.DrawText(
                    g, counts[cell.Group].ToString(CultureInfo.CurrentCulture), _countFace,
                    area with { Width = area.Width - Dip(6) }, Widgets.Muted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                g.DrawLine(line, area.Left, area.Bottom - 1, area.Right, area.Bottom - 1);
            }
            else
            {
                var chosen = IsChosen(brush);
                using (var back = new SolidBrush(chosen || i == _hover ? Theme.AccentSoft : Theme.Field))
                    g.FillRectangle(back, area);
                using (var edge = new Pen(chosen ? Theme.Accent : Theme.SideLine, chosen ? 2 : 1))
                    g.DrawRectangle(edge, area.X, area.Y, area.Width - 1, area.Height - 1);
                var swatch = new Rectangle(area.X + Dip(6), area.Y + (area.Height - Dip(12)) / 2, Dip(12), Dip(12));
                using (var color = new SolidBrush(brush.Color)) g.FillRectangle(color, swatch);
                using (var rim = new Pen(Color.FromArgb(150, 0, 0, 0))) g.DrawRectangle(rim, swatch);
                TextRenderer.DrawText(
                    g, brush.Text, chosen ? _bold ??= new Font(Font, FontStyle.Bold) : Font,
                    new Rectangle(swatch.Right + Dip(3), area.Y, area.Right - swatch.Right - Dip(5), area.Height),
                    Widgets.Ink, Left);
            }
            if (i == _focus && Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(area, -2, -2));
        }

        if (_cells.Count == 0)
            TextRenderer.DrawText(g, "Nada com esse nome.", Font, new Point(Dip(6), Dip(8)), Widgets.Muted);
    }

    private void DrawChevron(Graphics g, Rectangle row, bool open)
    {
        using var pen = new Pen(Widgets.Muted, 1.6f);
        float x = Dip(11), y = row.Y + row.Height / 2f, r = Dip(4);
        PointF[] points = open
            ? [new(x - r, y - r / 2), new(x, y + r / 2), new(x + r, y - r / 2)]
            : [new(x - r / 2, y - r), new(x + r / 2, y), new(x - r / 2, y + r)];
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.DrawLines(pen, points);
        g.SmoothingMode = smoothing;
    }

    // ---------- Mouse e teclado ----------

    private int CellAt(Point at)
    {
        var paper = new Point(at.X, at.Y - AutoScrollPosition.Y);
        return _cells.FindIndex(c => c.Area.Contains(paper));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var over = CellAt(e.Location);
        if (over == _hover) return;
        _hover = over;
        Cursor = over < 0 ? Cursors.Default : Cursors.Hand;
        _tips.SetToolTip(this, over >= 0 && _cells[over].Brush is { } brush ? brush.Tip : null);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var index = CellAt(e.Location);
        if (e.Button != MouseButtons.Left || index < 0) return;
        _focus = index;
        Activate(index);
    }

    private void Activate(int index)
    {
        if (_cells[index].Brush is { } brush) Choose(brush);
        else Toggle(_cells[index].Group);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_cells.Count == 0) return;
        var page = Math.Max(1, ClientSize.Height / Dip(ChipHeight + Gap) * 2);
        var next = e.KeyCode switch
        {
            Keys.Down or Keys.Right => _focus + 1,
            Keys.Up or Keys.Left => _focus - 1,
            Keys.PageDown => _focus + page,
            Keys.PageUp => _focus - page,
            Keys.Home => 0,
            Keys.End => _cells.Count - 1,
            _ => _focus,
        };
        if (e.KeyCode is Keys.Enter or Keys.Space) Activate(_focus);
        else if (next != _focus)
        {
            _focus = Math.Clamp(next, 0, _cells.Count - 1);
            Reveal(_focus);
            AccessibleDescription = _cells[_focus].Brush?.Text ?? _cells[_focus].Group;
        }
        else return;
        e.Handled = e.SuppressKeyPress = true;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Arrange();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _countFace.Dispose();
            _bold?.Dispose();
        }
        base.Dispose(disposing);
    }
}
