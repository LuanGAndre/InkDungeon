using System.Drawing.Drawing2D;
using System.Globalization;

namespace InkDungeon.App;

/// <summary>As peças de desenho próprio da coluna da esquerda: abas, botões de ferramenta, títulos e busca.</summary>
internal static class Widgets
{
    public static readonly Color Ink = Theme.ChromeText;
    public static readonly Color Muted = Theme.SideDim;

    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A letra estreita dos títulos (vem com o Windows 10; sem ela, o Windows põe a padrão).</summary>
    public static Font Condensed(float points, FontStyle style = FontStyle.Regular) => new("Bahnschrift", points, style);

    public static string Upper(string text) => text.ToUpper(Portuguese);

    /// <summary>Um título pequeno de seção, em maiúsculas.</summary>
    public static Label Section(string text) => new()
    {
        Text = Upper(text), AutoSize = true, ForeColor = Muted, Font = Condensed(8f),
        Margin = new Padding(1, 3, 0, 1), Padding = new Padding(0, 3, 0, 0), UseCompatibleTextRendering = true,
    };

    /// <summary>Uma linha fina que separa dois blocos.</summary>
    public static Panel Divider() => new()
    {
        Height = 1, Dock = DockStyle.Fill, BackColor = Theme.SideLine, Margin = new Padding(0, 8, 0, 2),
    };
}

/// <summary>Um botão que fica apertado quando escolhido e se desenha sozinho; quem marca é o código.</summary>
internal abstract class FlatToggle : RadioButton
{
    private bool _hover;

    protected FlatToggle()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);
        Appearance = Appearance.Button;
        AutoCheck = false;
        Cursor = Cursors.Hand;
    }

    protected bool Hover => _hover;

    protected int Dip(float logical) => (int)Math.Round(logical * DeviceDpi / 96f);

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected void DrawFocus(Graphics g)
    {
        if (!Focused || !ShowFocusCues) return;
        var area = ClientRectangle;
        area.Inflate(-3, -3);
        ControlPaint.DrawFocusRectangle(g, area);
    }
}

/// <summary>Uma aba: só o nome em maiúsculas; a escolhida fica cheia de dourado.</summary>
internal sealed class TabToggle : FlatToggle
{
    private readonly Font _face = Widgets.Condensed(9.5f, FontStyle.Bold);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Checked ? Theme.Accent : Hover ? Theme.AccentSoft : Theme.Side);
        TextRenderer.DrawText(
            g, Widgets.Upper(Text), _face, ClientRectangle, Checked ? Theme.OnAccent : Widgets.Ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        using var line = new SolidBrush(Theme.SideLine);
        g.FillRectangle(line, 0, Height - 1, Width, 1);
        DrawFocus(g);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _face.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>O botão de uma ferramenta: desenho, nome e a tecla no canto.</summary>
internal sealed class ToolTile(string shortcut) : FlatToggle
{
    private readonly Font _keyFace = Widgets.Condensed(7f);

    /// <summary>O desenho com traço escuro, para o botão escolhido (dourado).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Image? CheckedImage { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Checked ? Theme.Accent : Hover ? Theme.AccentSoft : Theme.Field);
        if (!Checked)
        {
            using var edge = new Pen(Theme.SideLine);
            g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        }
        var ink = Checked ? Theme.OnAccent : Widgets.Ink;
        if ((Checked ? CheckedImage : Image) is { } icon) g.DrawImage(icon, (Width - icon.Width) / 2, Dip(6), icon.Width, icon.Height);
        TextRenderer.DrawText(
            g, Text, Font, new Rectangle(0, Height - Dip(19), Width, Dip(16)), ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (shortcut.Length > 0)
            TextRenderer.DrawText(
                g, shortcut, _keyFace, new Rectangle(0, Dip(2), Width - Dip(4), Dip(14)), Checked ? ink : Widgets.Muted,
                TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPadding);
        DrawFocus(g);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _keyFace.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>A caixa de busca: uma lupa e o campo sem borda dentro de um quadro.</summary>
internal sealed class SearchField : Panel
{
    public SearchField(TextBox box)
    {
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Theme.Field;
        Dock = DockStyle.Fill;
        Margin = new Padding(1, 0, 1, 6);
        box.BorderStyle = BorderStyle.None;
        (box.BackColor, box.ForeColor) = (Theme.Field, Theme.ChromeText);
        Height = LogicalToDeviceUnits(30);
        Controls.Add(box);
        Resize += (_, _) =>
        {
            var left = LogicalToDeviceUnits(28);
            box.SetBounds(left, (Height - box.PreferredHeight) / 2, Math.Max(10, Width - left - 6), box.PreferredHeight);
        };
        Click += (_, _) => box.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var edge = new Pen(Theme.SideLine);
        g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var lens = new Pen(Widgets.Muted, LogicalToDeviceUnits(1) + 0.4f);
        float side = LogicalToDeviceUnits(9), x = LogicalToDeviceUnits(9), y = (Height - side * 1.35f) / 2;
        g.DrawEllipse(lens, x, y, side, side);
        g.DrawLine(lens, x + side * 0.85f, y + side * 0.85f, x + side * 1.35f, y + side * 1.35f);
    }
}
