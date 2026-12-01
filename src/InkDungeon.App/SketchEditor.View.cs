using System.ComponentModel;
using InkDungeon.Core;
using Point = System.Drawing.Point;

namespace InkDungeon.App;

// A vista da tela de desenho: zoom e posição. 100% é o mapa inteiro na tela.
internal sealed partial class SketchEditor
{
    private const int EdgeGap = 8;
    private const int MaxSquarePixels = 160; // lógico: o maior que um quadrado fica na tela

    private double _zoom = 1;
    private SizeF _pan; // quanto o papel se afasta do centro, em pixels
    private bool _showGrid;

    /// <summary>100 = o mapa inteiro na tela.</summary>
    [Browsable(false)]
    public int ZoomPercent => (int)Math.Round(_zoom * 100);

    /// <summary>Linhas de referência de um quadrado. Não prendem o desenho.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowGrid
    {
        get => _showGrid;
        set
        {
            _showGrid = value;
            _mapStale = true;
            Invalidate();
        }
    }

    /// <summary>Pixels por quadrado com o mapa inteiro na tela.</summary>
    private float FitScale => Math.Max(2f, Math.Min(
        (Width - 2f * EdgeGap) / _sketch.Width, (Height - 2f * EdgeGap) / _sketch.Height));

    private float PixelsPerSquare => (float)(FitScale * _zoom);

    private PointF Origin => new(
        (Width - _sketch.Width * PixelsPerSquare) / 2 + _pan.Width,
        (Height - _sketch.Height * PixelsPerSquare) / 2 + _pan.Height);

    private CanvasView CurrentView => new(PixelsPerSquare, Origin.X, Origin.Y);

    private double MaxZoom => Math.Max(1, LogicalToDeviceUnits(MaxSquarePixels) / FitScale);

    /// <summary>Aproxima ou afasta pelo meio da tela.</summary>
    public void ZoomBy(double factor) => ZoomAt(factor, new PointF(Width / 2f, Height / 2f));

    /// <summary>Muda o zoom sem tirar do lugar o ponto do mapa que está em <paramref name="anchor"/>.</summary>
    public void ZoomAt(double factor, PointF anchor)
    {
        var origin = Origin;
        var before = PixelsPerSquare;
        double x = (anchor.X - origin.X) / before, y = (anchor.Y - origin.Y) / before;

        _zoom = Math.Clamp(_zoom * factor, 1, MaxZoom);

        var after = PixelsPerSquare;
        _pan = new SizeF(
            (float)(anchor.X - x * after - (Width - _sketch.Width * after) / 2),
            (float)(anchor.Y - y * after - (Height - _sketch.Height * after) / 2));
        ViewMoved();
    }

    public void PanBy(float dx, float dy)
    {
        _pan += new SizeF(dx, dy);
        ViewMoved();
    }

    /// <summary>O mapa inteiro na tela, centralizado.</summary>
    public void FitView()
    {
        _zoom = 1;
        _pan = SizeF.Empty;
        ViewMoved();
    }

    private void ViewMoved()
    {
        // O arrasto vai só até a borda do papel aparecer.
        var scale = PixelsPerSquare;
        var spareX = Math.Max(0, (_sketch.Width * scale - Width) / 2 + EdgeGap);
        var spareY = Math.Max(0, (_sketch.Height * scale - Height) / 2 + EdgeGap);
        _pan = new SizeF(Math.Clamp(_pan.Width, -spareX, spareX), Math.Clamp(_pan.Height, -spareY, spareY));
        _mapStale = true;
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        _zoom = Math.Min(_zoom, MaxZoom);
        ViewMoved();
        PlaceChoiceBar();
    }

    /// <summary>Do desenho (em células) para a tela.</summary>
    internal PointF ToScreen(double x, double y) =>
        new((float)(Origin.X + x * PixelsPerSquare), (float)(Origin.Y + y * PixelsPerSquare));

    /// <summary>Da tela para o desenho, sem passar da borda do papel.</summary>
    internal StrokePoint ToSketch(Point p) => new(
        Math.Clamp((p.X - Origin.X) / PixelsPerSquare, 0, _sketch.Width),
        Math.Clamp((p.Y - Origin.Y) / PixelsPerSquare, 0, _sketch.Height));

    private bool OnPaper(Point p) =>
        new RectangleF(Origin, new SizeF(_sketch.Width * PixelsPerSquare, _sketch.Height * PixelsPerSquare)).Contains(p);
}
