using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using InkDungeon.Core;
using SkiaSharp;

namespace InkDungeon.App;

// A pintura. O desenho pronto fica guardado numa imagem, refeita só quando ele, as peças ou a vista
// mudam; o que segue o ponteiro (fantasma, destaque, traço, etiqueta) vai por cima.
internal sealed partial class SketchEditor
{
    private SKBitmap? _map;
    private Bitmap? _mapImage; // o GDI+ olhando os mesmos pixels
    private SKBitmap? _frame;  // o desenho com o fantasma e o destaque
    private Bitmap? _frameImage;
    private bool _mapStale = true;
    private HashSet<Piece>? _fadedPieces; // as que o fantasma mostra refeitas
    private Font? _tagFont;
    private Font? _inviteFont;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
        UpdateHover();
        RenderMap();
        Show(g, _ghost is null && _removal is null ? _mapImage! : Compose());

        g.SmoothingMode = SmoothingMode.AntiAlias;
        DrawStroke(g, PixelsPerSquare);
        DrawMarks(g);
        DrawSelection(g);
        if (HoverText() is { } text) DrawTag(g, text, new PointF(_pointer.X + 14, _pointer.Y + 14));
        if (_sketch.IsEmpty && _sketch.Labels.Count == 0 && _gesture == Gesture.None) DrawInvitation(g);
    }

    private static void Show(Graphics g, Bitmap image)
    {
        var state = g.Save();
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var all = new Rectangle(0, 0, image.Width, image.Height);
        g.DrawImage(image, all, all, GraphicsUnit.Pixel); // pixel a pixel, sem a escala de DPI da imagem
        g.Restore(state);
    }

    private void RenderMap()
    {
        var size = ClientSize;
        if (_map is null || _map.Width != size.Width || _map.Height != size.Height)
        {
            DisposeBitmaps();
            (_map, _mapImage) = NewSurface(size);
        }
        if (!_mapStale) return;
        using var canvas = new SKCanvas(_map);
        canvas.Clear(new SKColor((uint)BackColor.ToArgb()));
        CanvasPainter.PaintMap(canvas, _sketch, Pieces, CurrentView, _showGrid, _fadedPieces);
        canvas.Flush();
        _mapStale = false;
    }

    private Bitmap Compose()
    {
        if (_frame is null) (_frame, _frameImage) = NewSurface(new Size(_map!.Width, _map.Height));
        using var canvas = new SKCanvas(_frame);
        canvas.DrawBitmap(_map, 0, 0, SKSamplingOptions.Default);
        if (_ghost is not null) CanvasPainter.PaintGhost(canvas, _sketch, _ghost, CurrentView);
        if (_removal is not null)
            CanvasPainter.PaintRemoval(canvas, _sketch, _removal, CurrentView, compact: _ghost is not null);
        canvas.Flush();
        return _frameImage!;
    }

    private static (SKBitmap, Bitmap) NewSurface(Size size)
    {
        var pixels = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        return (pixels, new Bitmap(
            size.Width, size.Height, pixels.RowBytes, PixelFormat.Format32bppPArgb, pixels.GetPixels()));
    }

    private void DisposeBitmaps()
    {
        // A imagem do GDI+ vai primeiro: ela usa os pixels da outra.
        _mapImage?.Dispose();
        _map?.Dispose();
        _frameImage?.Dispose();
        _frame?.Dispose();
        (_mapImage, _map, _frameImage, _frame) = (null, null, null, null);
        _mapStale = true;
    }

    private PointF[] OnScreen(IReadOnlyList<StrokePoint> points) => points.Select(p => ToScreen(p.X, p.Y)).ToArray();

    private bool Erasing => _gesture switch
    {
        Gesture.EraseFloor => true,
        Gesture.Floor => _gestureTool == SketchTool.Erase,
        Gesture.None => _tool == SketchTool.Erase,
        _ => false,
    };

    private void DrawStroke(Graphics g, float scale)
    {
        var floorStroke = _gesture is Gesture.Floor or Gesture.EraseFloor;

        if (floorStroke && Erasing && _stroke.Count > 1)
        {
            using var ink = new Pen(Color.FromArgb(120, Color.OrangeRed), (float)(scale * EraserSize))
            {
                LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round,
            };
            g.DrawLines(ink, OnScreen(_stroke));
        }
        else if (_gesture == Gesture.Floor && !Erasing && _stroke.Count > 0)
        {
            if (CanvasRules.IsFigure(_gestureTool)) DrawFigure(g);
            else if (_gestureTool == SketchTool.Wall) DrawWall(g, scale);
            else DrawPaint(g, scale);
        }

        // Como no Paint, um círculo do tamanho do pincel acompanha o mouse.
        if (_hovering && _panFrom is null && !Erasing && _tool is SketchTool.Room or SketchTool.Corridor or SketchTool.Street &&
            _gesture is Gesture.None or Gesture.Floor)
        {
            var across = scale * _sizes[_tool];
            using var ring = new Pen(Color.FromArgb(150, DrawingPalette.Ink), 1);
            g.DrawEllipse(ring, _pointer.X - across / 2, _pointer.Y - across / 2, across, across);
        }

        if (!_hovering || !Erasing || _panFrom is not null) return;
        var side = (float)(scale * EraserSize);
        using var edge = new Pen(Color.OrangeRed, 2);
        g.DrawRectangle(edge, _pointer.X - side / 2, _pointer.Y - side / 2, side, side);
    }

    private Color PaintColor => Color.FromArgb(190, _gestureTool switch
    {
        SketchTool.Corridor => DrawingPalette.Corridor,
        SketchTool.Street => DrawingPalette.Street,
        _ => DrawingPalette.Room,
    });

    private void DrawPaint(Graphics g, float scale)
    {
        var across = scale * _sizes[_gestureTool];
        var points = OnScreen(_stroke);
        if (points.Length < 2)
        {
            using var dot = new SolidBrush(PaintColor);
            g.FillEllipse(dot, points[0].X - across / 2, points[0].Y - across / 2, across, across);
            return;
        }
        using var pen = new Pen(PaintColor, across)
        {
            LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round,
        };
        g.DrawLines(pen, points);
    }

    private void DrawWall(Graphics g, float scale)
    {
        if (_stroke.Count < 2) return;
        using var pen = new Pen(DrawingPalette.Ink, Math.Max(3f, scale * 0.3f))
        {
            LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round,
        };
        g.DrawLines(pen, OnScreen(_stroke));
    }

    private void DrawFigure(Graphics g)
    {
        var outline = FreeSketch.Figure(
            _stroke[0], ToSketch(_pointer), _gestureTool == SketchTool.Circle, FreeShape);
        if (outline.Count == 0) return;

        var points = OnScreen(outline);
        using var fill = new SolidBrush(PaintColor);
        using var edge = new Pen(DrawingPalette.Ink, 2);
        g.FillPolygon(fill, points);
        g.DrawPolygon(edge, points);
        var width = outline.Max(p => p.X) - outline.Min(p => p.X);
        var height = outline.Max(p => p.Y) - outline.Min(p => p.Y);
        DrawTag(g, $"{width:0.#} × {height:0.#}", new PointF(_pointer.X + 14, _pointer.Y + 10));
    }

    /// <summary>
    /// Só com cores, o nome aparece junto do ponteiro: o do que está embaixo dele e, num pincel de
    /// objeto, o do que o clique faria, quando isso diz algo (uma porta, peças que se juntam...).
    /// </summary>
    internal string? HoverText()
    {
        if (!_hovering || _gesture != Gesture.None || _panFrom is not null) return null;
        Vec2 at = ToSketch(_pointer);
        var under = _removal?.Piece is { } piece && piece.Contains(at, 0) ? piece.Name : null;
        var preview = _ghost is { } ghost ? GhostText(ghost) : null;
        if (under is not null && preview is not null && preview != $"Clique: {under}") return $"{under}\n{preview}";
        return under ?? preview ?? _removal?.Piece.Name ?? (ShowsHover ? null : NameAt(ToSketch(_pointer)));
    }

    private static string? GhostText(Ghost ghost)
    {
        if (ghost.LooseDoor) return "Porta solta aqui: clique num vão para ela se encaixar";
        var piece = ghost.Pieces[0];
        var random = ghost.Item is { Type: Tile.Trap, TrapKind: null }; // o tipo sorteado ali
        var says = random || piece is DoorPiece || piece.Sources.Count > 1 || ghost.Replaced.Count > 0;
        return says ? $"Clique: {piece.Name}" : null;
    }

    private void DrawTag(Graphics g, string text, PointF at)
    {
        _tagFont ??= new Font(Font.FontFamily, 10f, FontStyle.Bold);
        var size = g.MeasureString(text, _tagFont);
        float width = size.Width + 6, height = size.Height + 2;
        // Perto da borda, a etiqueta passa para o outro lado do ponteiro.
        if (at.X + width > Width) at.X = Math.Max(0, at.X - width - 24);
        if (at.Y + height > Height) at.Y = Math.Max(0, at.Y - height - 24);
        using var back = new SolidBrush(DrawingPalette.Ink);
        g.FillRectangle(back, at.X, at.Y, width, height);
        g.DrawString(text, _tagFont, Brushes.White, at.X + 3, at.Y + 1);
    }

    private void DrawInvitation(Graphics g)
    {
        _inviteFont ??= new Font(Font.FontFamily, 13f);
        var paper = new RectangleF(Origin, new SizeF(_sketch.Width * PixelsPerSquare, _sketch.Height * PixelsPerSquare));
        using var ink = new SolidBrush(Color.FromArgb(120, 112, 100));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(
            "Desenhe aqui com o mouse\n\nPincel Sala (R) ou Corredor (C): pinta como no Paint\n" +
            "Quadrado (Q) ou Círculo (O): arraste de um canto ao outro", _inviteFont, ink, paper, format);
    }
}
