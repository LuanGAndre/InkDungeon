using System.ComponentModel;
using System.Globalization;

namespace InkDungeon.App;

/// <summary>
/// Os pincéis em grupos recolhíveis do próprio Windows, cada um com a sua cor: as ferramentas (se
/// forem dadas) e os tipos de armadilha. Com <c>checkable</c>, serve para marcar os tipos sorteados.
/// </summary>
internal sealed class BrushList : ListView
{
    /// <summary>Um pincel que não é um tipo de armadilha; <paramref name="Tool"/> Trap é a sorteada.</summary>
    /// <param name="Prop">Nos pincéis de planta e de cidade (<paramref name="Tool"/> Prop): o que põem.</param>
    internal sealed record ToolBrush(
        string GroupId, string GroupName, SketchTool Tool, string Text, Color Color, string? Prop = null);

    private const int SwatchSide = 14; // lógico
    private static readonly Color ActiveBack = Theme.AccentSoft;

    private readonly ImageList _swatches = new() { ColorDepth = ColorDepth.Depth32Bit };
    private readonly List<Bitmap> _bitmaps = [];
    private Font? _bold;
    private bool _syncing;
    private readonly Dictionary<string, Color> _colors = [];
    private readonly List<(ListViewItem Item, ListViewGroup Group)> _all;
    private string[]? _collapsedBeforeSearch; // null = sem busca

    public BrushList(IReadOnlyList<string> kinds, bool checkable = false, IReadOnlyList<ToolBrush>? tools = null)
    {
        View = View.Details;
        HeaderStyle = ColumnHeaderStyle.None;
        FullRowSelect = true;
        MultiSelect = false;
        HideSelection = false;
        ShowGroups = true;
        ShowItemToolTips = true;
        CheckBoxes = checkable;
        Dock = DockStyle.Fill;
        Columns.Add("");

        foreach (var brush in tools ?? [])
        {
            if (Groups[brush.GroupId] is not { } header)
                Groups.Add(header = new ListViewGroup(brush.GroupId, brush.GroupName)
                {
                    CollapsedState = ListViewGroupCollapsedState.Expanded,
                });
            var key = KeyOf(brush.Tool, brush.Prop);
            _colors[SwatchKey(brush.Color)] = brush.Color;
            Items.Add(new ListViewItem(brush.Text)
            {
                Name = key, Tag = brush.Prop is null ? brush.Tool : brush, Group = header,
                ImageKey = SwatchKey(brush.Color),
                ToolTipText = ToolTexts.Tip(brush.Tool, null),
            });
        }
        foreach (var kind in kinds) _colors[SwatchKey(DrawingPalette.Trap(kind))] = DrawingPalette.Trap(kind);

        BuildSwatches();
        foreach (var group in BrushCatalog.Arrange(kinds))
        {
            var header = new ListViewGroup(group.Id, group.Name)
            {
                CollapsedState = ListViewGroupCollapsedState.Expanded,
            };
            Groups.Add(header);
            foreach (var kind in group.Kinds)
            {
                Items.Add(new ListViewItem(kind)
                {
                    Name = kind, Tag = kind, Group = header, ImageKey = SwatchKey(DrawingPalette.Trap(kind)),
                    ToolTipText = $"{kind}\n{ToolTexts.Tip(SketchTool.Trap, kind)}",
                });
            }
        }
        _all = Items.Cast<ListViewItem>().Select(i => (i, i.Group!)).ToList();
        ItemSelectionChanged += (_, e) =>
        {
            if (_syncing || CheckBoxes || !e.IsSelected) return;
            Choose(e.Item!);
        };
    }

    public event EventHandler<string>? BrushChosen;

    public event EventHandler<SketchTool>? ToolChosen;

    /// <summary>Um pincel de planta ou de cidade.</summary>
    public event EventHandler<string>? PropChosen;

    private void Choose(ListViewItem item)
    {
        if (item.Tag is SketchTool tool) ToolChosen?.Invoke(this, tool);
        else if (item.Tag is ToolBrush brush) PropChosen?.Invoke(this, brush.Prop!);
        else BrushChosen?.Invoke(this, (string)item.Tag!);
    }

    // Uma bolinha por cor, e não por pincel: são milhares de pincéis e poucas cores.
    private static string SwatchKey(Color color) => color.ToArgb().ToString("X8");

    private static string KeyOf(SketchTool tool, string? prop = null) => "ferramenta:" + tool + prop;

    /// <summary>Os grupos recolhidos, para lembrar de uma execução para outra.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string[] CollapsedGroups
    {
        // Durante a busca fica tudo aberto: vale o que havia antes dela.
        get => _collapsedBeforeSearch ?? Groups.Cast<ListViewGroup>()
            .Where(g => g.CollapsedState == ListViewGroupCollapsedState.Collapsed)
            .Select(g => g.Name!)
            .ToArray();
        set
        {
            foreach (ListViewGroup group in Groups)
                group.CollapsedState = value.Contains(group.Name)
                    ? ListViewGroupCollapsedState.Collapsed
                    : ListViewGroupCollapsedState.Expanded;
        }
    }

    /// <summary>Mostra só os pincéis cujo nome ou categoria contém o texto, sem ligar para acento.</summary>
    public void Search(string text)
    {
        var wanted = text.Trim();
        var before = CollapsedGroups;
        _syncing = true;
        BeginUpdate();
        Items.Clear();
        foreach (var (item, group) in _all)
        {
            if (wanted.Length > 0 && !Matches(item.Text, wanted) && !Matches(group.Header, wanted)) continue;
            item.Group = group;
            Items.Add(item);
        }
        _collapsedBeforeSearch = null;
        CollapsedGroups = wanted.Length > 0 ? [] : before;
        if (wanted.Length > 0) _collapsedBeforeSearch = before;
        EndUpdate();
        _syncing = false;
    }

    private static bool Matches(string text, string wanted) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(
        text, wanted, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    /// <summary>Escolhe o primeiro que a busca deixou à vista.</summary>
    public void ChooseFirst()
    {
        if (Items.Count == 0) return;
        Choose(_all.First(a => a.Item.ListView == this).Item);
    }

    /// <summary>Os tipos marcados (na lista com caixas), na ordem em que aparecem.</summary>
    [Browsable(false)]
    public IReadOnlyList<string> CheckedKinds =>
        Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => i.Name).ToList();

    /// <summary>Marca o pincel em uso, sem avisar de volta.</summary>
    public void ShowChoice(string? kind, SketchTool? tool = null, string? prop = null)
    {
        if (tool is { } chosen) kind = KeyOf(chosen, prop);
        _syncing = true;
        foreach (var (each, _) in _all) // os escondidos pela busca também, para não voltarem marcados
        {
            // Fundo azul e negrito: a seleção do Windows fica quase invisível sem o foco.
            var active = each.Name == kind;
            each.BackColor = active ? ActiveBack : BackColor;
            each.Font = active ? _bold ??= new Font(Font, FontStyle.Bold) : Font;
        }
        SelectedItems.Clear();
        if (kind is not null && Items[kind] is { } item)
        {
            item.Focused = true;
            if (item.Group is { CollapsedState: ListViewGroupCollapsedState.Collapsed } group)
                group.CollapsedState = ListViewGroupCollapsedState.Expanded;
            if (IsHandleCreated) item.EnsureVisible();
        }
        _syncing = false;
    }

    // Ao sair da lista, a seleção cinza do Windows sai também; fica só a marca azul.
    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        if (CheckBoxes) return;
        _syncing = true;
        SelectedItems.Clear();
        _syncing = false;
    }

    private void BuildSwatches()
    {
        var side = LogicalToDeviceUnits(SwatchSide);
        SmallImageList = null;
        _swatches.Images.Clear();
        foreach (var old in _bitmaps) old.Dispose();
        _bitmaps.Clear();
        _swatches.ImageSize = new Size(side, side);
        foreach (var (key, color) in _colors)
        {
            var bitmap = DrawingPalette.Swatch(color, side);
            _bitmaps.Add(bitmap);
            _swatches.Images.Add(key, bitmap);
        }
        SmallImageList = _swatches;
    }

    // A ImageList e a coluna não acompanham a escala sozinhas.
    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        BuildSwatches();
        FitColumn();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitColumn();
    }

    // Guarda sempre o lugar da barra de rolagem: abrir um grupo não faz surgir a barra de baixo.
    private void FitColumn()
    {
        if (Columns.Count > 0)
            Columns[0].Width = Math.Max(60, Width - SystemInformation.VerticalScrollBarWidth - LogicalToDeviceUnits(6));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _swatches.Dispose();
            foreach (var bitmap in _bitmaps) bitmap.Dispose();
            _bold?.Dispose();
        }
        base.Dispose(disposing);
    }
}
