using System.Drawing.Imaging;
using InkDungeon.Core;
using SkiaSharp;
using Point = System.Drawing.Point;

namespace InkDungeon.App;

/// <summary>A janela da visão 3D: arrastar gira e inclina, a roda aproxima.</summary>
internal sealed class Window3D : Form
{
    internal const string Help =
        "Arraste: girar e inclinar.  Roda: zoom.  Ctrl+Roda: altura das paredes.  Home: voltar.";

    private readonly SKImage _ground;
    private readonly int _cell;
    private readonly FreeSketch _sketch;
    private readonly SKColor _wall;
    private SKBitmap? _frame;
    private Bitmap? _frameImage;
    private Point? _from;

    /// <param name="ground">O mapa pintado de cima; a janela fica com ele e o descarta.</param>
    public Window3D(SKImage ground, int cell, FreeSketch sketch, SKColor wall)
    {
        (_ground, _cell, _sketch, _wall) = (ground, cell, sketch, wall);
        Text = "Visão 3D  —  " + Help;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1100, 760);
        DoubleBuffered = true;
        KeyPreview = true;
        ShowInTaskbar = false;
    }

    internal Camera3D Camera { get; private set; } = new();

    private void Look(Camera3D camera)
    {
        Camera = camera.Limited();
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var size = ClientSize;
        if (size.Width < 1 || size.Height < 1) return;
        if (_frame is null || _frame.Width != size.Width || _frame.Height != size.Height)
        {
            _frameImage?.Dispose();
            _frame?.Dispose();
            _frame = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            _frameImage = new Bitmap(
                size.Width, size.Height, _frame.RowBytes, PixelFormat.Format32bppPArgb, _frame.GetPixels());
        }
        using (var canvas = new SKCanvas(_frame))
            Scene3D.Draw(canvas, size.Width, size.Height, _ground, _cell, _sketch, _wall, Camera);
        e.Graphics.DrawImageUnscaled(_frameImage!, 0, 0);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) _from = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_from is not { } from || (e.Button & MouseButtons.Left) == 0) return;
        _from = e.Location;
        Look(Camera with { Yaw = Camera.Yaw + (e.X - from.X) * 0.4, Tilt = Camera.Tilt - (e.Y - from.Y) * 0.25 });
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _from = null;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var up = Math.Sign(e.Delta);
        Look((ModifierKeys & Keys.Control) != 0
            ? Camera with { WallHeight = Camera.WallHeight + up * 0.2 }
            : Camera with { Zoom = Camera.Zoom * (up > 0 ? 1.15 : 1 / 1.15) });
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Home) Look(new Camera3D());
        else if (e.KeyCode == Keys.Escape) Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _frameImage?.Dispose();
            _frame?.Dispose();
            _ground.Dispose();
        }
        base.Dispose(disposing);
    }
}
