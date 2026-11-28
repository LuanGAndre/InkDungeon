using System.ComponentModel;

namespace DungeonPainter.App;

/// <summary>
/// Os pincéis em grupos recolhíveis do próprio Windows, cada um com a sua cor: as ferramentas (se
/// forem dadas) e os tipos de armadilha. Com <c>checkable</c>, serve para marcar os tipos sorteados.
/// </summary>
internal sealed class BrushList : ListView
{
    /// <summary>Um pincel que não é um tipo de armadilha; <paramref name="Tool"/> Trap é a sorteada.</summary>
    internal sealed record ToolBrush(string GroupId, string GroupName, SketchTool Tool, string Text, Color Color);

    private const int SwatchSide = 14; // lógico
    private static readonly Color ActiveBack = Theme.AccentSoft;

    private readonly ImageList _swatches = new() { ColorDepth = ColorDepth.Depth32Bit };
    private readonly List<Bitmap> _bitmaps = [];
    private Font? _bold;
    private bool _syncing;
    private readonly Dictionary<string, Color> _colors = [];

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
            var key = KeyOf(brush.Tool);
            _colors[key] = brush.Color;
            Items.Add(new ListViewItem(brush.Text)
            {
                Name = key, Tag = brush.Tool, Group = header, ImageKey = key,
                ToolTipText = ToolTexts.Tip(brush.Tool, null),
            });
        }
        foreach (var kind in kinds) _colors[kind] = DrawingPalette.Trap(kind);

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
                    Name = kind, Tag = kind, Group = header, ImageKey = kind,
                    ToolTipText = $"{kind}\n{ToolTexts.Tip(SketchTool.Trap, kind)}",
                });
            }
        }
        ItemSelectionChanged += (_, e) =>
        {
            if (_syncing || CheckBoxes || !e.IsSelected) return;
            if (e.Item!.Tag is SketchTool tool) ToolChosen?.Invoke(this, tool);
            else BrushChosen?.Invoke(this, (string)e.Item.Tag!);
        };
    }

    public event EventHandler<string>? BrushChosen;

    public event EventHandler<SketchTool>? ToolChosen;

    private static string KeyOf(SketchTool tool) => "ferramenta:" + tool;

    /// <summary>Os grupos recolhidos, para lembrar de uma execução para outra.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string[] CollapsedGroups
    {
        get => Groups.Cast<ListViewGroup>()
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

    /// <summary>Os tipos marcados (na lista com caixas), na ordem em que aparecem.</summary>
    [Browsable(false)]
    public IReadOnlyList<string> CheckedKinds =>
        Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => i.Name).ToList();

    /// <summary>Marca o pincel em uso, sem avisar de volta.</summary>
    public void ShowChoice(string? kind, SketchTool? tool = null)
    {
        if (tool is { } chosen) kind = KeyOf(chosen);
        _syncing = true;
        foreach (ListViewItem each in Items)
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
