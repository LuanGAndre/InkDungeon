using System.ComponentModel;

namespace InkDungeon.App;

/// <summary>
/// Os tipos de armadilha com caixas de marcar, em grupos recolhíveis do próprio Windows, cada um com a sua cor:
/// é onde se escolhem os sorteados.
/// </summary>
internal sealed class BrushList : ListView
{
    private const int SwatchSide = 14; // lógico

    private readonly ImageList _swatches = new() { ColorDepth = ColorDepth.Depth32Bit };
    private readonly List<Bitmap> _bitmaps = [];
    private readonly Dictionary<string, Color> _colors = [];

    public BrushList(IReadOnlyList<string> kinds)
    {
        View = View.Details;
        HeaderStyle = ColumnHeaderStyle.None;
        FullRowSelect = true;
        MultiSelect = false;
        HideSelection = false;
        ShowGroups = true;
        ShowItemToolTips = true;
        CheckBoxes = true;
        Dock = DockStyle.Fill;
        Columns.Add("");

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
    }

    // Uma bolinha por cor, e não por pincel.
    private static string SwatchKey(Color color) => color.ToArgb().ToString("X8");

    /// <summary>Os tipos marcados, na ordem em que aparecem.</summary>
    [Browsable(false)]
    public IReadOnlyList<string> CheckedKinds =>
        Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => i.Name).ToList();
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
        }
        base.Dispose(disposing);
    }
}
