using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DungeonPainter.App;

/// <summary>Prévia do mapa: ajustar à janela, zoom pela roda do mouse e arrastar para mover.</summary>
internal sealed class MapView : Panel
{
    private const float MaxZoom = 3f;
    private const int MaxControlSide = 30_000; // o Windows não aceita controles muito maiores

    private readonly SmoothPictureBox _picture = new() { SizeMode = PictureBoxSizeMode.StretchImage };
    private float _zoom = 1;
    private bool _fit = true;
    private Point? _dragFrom;

    public MapView()
    {
        AutoScroll = true;
        DoubleBuffered = true;
        BackColor = Theme.PreviewBack;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Controls.Add(_picture);

        _picture.Cursor = Cursors.SizeAll;
        _picture.MouseEnter += (_, _) => FocusOnHover();
        MouseEnter += (_, _) => FocusOnHover();
        _picture.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) _dragFrom = e.Location; };
        _picture.MouseUp += (_, _) => _dragFrom = null;
        _picture.MouseMove += (_, e) => Drag(e.Location);
    }

    public event EventHandler? ZoomChanged;

    // Com o foco aqui a roda dá zoom. Mas não o tira de quem está digitando um número.
    private void FocusOnHover()
    {
        if (FindForm() is { } form && Shortcuts.KeepsFocusOnHover(Shortcuts.Focused(form))) return;
        Focus();
    }

    public int ZoomPercent => (int)Math.Round(_zoom * 100);

    /// <summary>Troca a imagem. O controle passa a ser o dono dela e descarta a anterior.</summary>
    public void SetImage(Bitmap image)
    {
        var old = _picture.Image;
        // Mantém o zoom ao regerar um mapa do mesmo tamanho.
        if (old is null || old.Size != image.Size) _fit = true;
        _picture.Image = image;
        old?.Dispose();
        Arrange(_fit ? null : AutoScrollPosition);
    }

    public void FitToWindow()
    {
        _fit = true;
        Arrange(null);
    }

    public void ZoomBy(float factor) => ZoomTo(_zoom * factor, Middle);

    public void ActualSize() => ZoomTo(1, Middle);

    private Point Middle => new(ClientSize.Width / 2, ClientSize.Height / 2);

    /// <summary>Muda o zoom mantendo parado o ponto do mapa que está em <paramref name="anchor"/>.</summary>
    private void ZoomTo(float zoom, Point anchor)
    {
        if (_picture.Image is not { } image) return;

        var mapX = (anchor.X - _picture.Left) / _zoom;
        var mapY = (anchor.Y - _picture.Top) / _zoom;

        var largest = Math.Min(MaxZoom, MaxControlSide / (float)Math.Max(image.Width, image.Height));
        _zoom = Math.Clamp(zoom, Math.Min(FitZoom(image), largest), largest);
        _fit = false;
        Arrange(null);
        AutoScrollPosition = new Point((int)(mapX * _zoom) - anchor.X, (int)(mapY * _zoom) - anchor.Y);
    }

    private float FitZoom(Image image) => Math.Min(
        1, Math.Min(Math.Max(1, Width - 4) / (float)image.Width, Math.Max(1, Height - 4) / (float)image.Height));

    /// <param name="keepScroll">Posição de rolagem a restaurar (como devolvida por AutoScrollPosition).</param>
    private void Arrange(Point? keepScroll)
    {
        if (_picture.Image is not { } image) return;
        if (_fit) _zoom = FitZoom(image);

        var size = new Size(Math.Max(1, (int)(image.Width * _zoom)), Math.Max(1, (int)(image.Height * _zoom)));
        AutoScrollPosition = Point.Empty;
        AutoScrollMinSize = _fit ? Size.Empty : size;
        // Ajustado à janela não há o que rolar. Deixar a rolagem ligada manteria as barras de quando
        // a área era maior, e elas cortariam o mapa. (Mudar AutoScrollMinSize religa a rolagem.)
        AutoScroll = !_fit;
        _picture.Size = size;

        // Centraliza quando o mapa é menor que a área visível.
        _picture.Location = new Point(
            Math.Max(0, (ClientSize.Width - size.Width) / 2),
            Math.Max(0, (ClientSize.Height - size.Height) / 2));

        // O Windows devolve a rolagem com sinal negativo, mas espera um valor positivo.
        if (keepScroll is { } scroll) AutoScrollPosition = new Point(-scroll.X, -scroll.Y);

        _picture.Invalidate();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Drag(Point mouse)
    {
        if (_dragFrom is not { } from) return;
        AutoScrollPosition = new Point(
            -AutoScrollPosition.X - (mouse.X - from.X), -AutoScrollPosition.Y - (mouse.Y - from.Y));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        // A roda é do zoom, não da barra de rolagem.
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        ZoomTo(_zoom * (e.Delta > 0 ? 1.2f : 1 / 1.2f), PointToClient(MousePosition));
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_fit) Arrange(null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _picture.Image?.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>
    /// A imagem do mapa. Reduzida (o mapa inteiro na janela), a redução é feita uma vez e guardada:
    /// refazê-la a cada repintura custava meio segundo num mapa 200 x 200.
    /// </summary>
    internal sealed class SmoothPictureBox : PictureBox
    {
        private const long LargestCopy = 8_000_000; // pixels; maior que isso, pinta direto

        private Bitmap? _reduced;
        private Image? _reducedFrom;

        /// <summary>A cópia reduzida em uso; null quando a imagem é pintada direto.</summary>
        internal Bitmap? Reduced => _reduced;

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            var size = ClientSize;
            if (Image is not { } image || size.Width < 1 || size.Height < 1 ||
                size.Width >= image.Width || (long)size.Width * size.Height > LargestCopy)
            {
                Forget();
                base.OnPaint(e);
                return;
            }

            if (_reduced is null || !ReferenceEquals(_reducedFrom, image) || _reduced.Size != size)
            {
                Forget();
                _reduced = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
                _reducedFrom = image;
                using var g = Graphics.FromImage(_reduced);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(image, new Rectangle(Point.Empty, size));
            }
            var all = new Rectangle(Point.Empty, size);
            e.Graphics.DrawImage(_reduced, all, all, GraphicsUnit.Pixel);
        }

        private void Forget()
        {
            _reduced?.Dispose();
            _reduced = null;
            _reducedFrom = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Forget();
            base.Dispose(disposing);
        }
    }
}
