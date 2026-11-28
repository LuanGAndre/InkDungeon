namespace DungeonPainter.App;

/// <summary>
/// O rótulo elástico da barra de status. O ToolStripStatusLabel comum, com um texto mais largo que o
/// espaço, faz a barra inteira sumir; este pede pouco espaço e corta o texto com reticências.
/// </summary>
internal sealed class EllipsisStatusLabel : ToolStripStatusLabel
{
    public EllipsisStatusLabel()
    {
        Spring = true;
        TextAlign = ContentAlignment.MiddleLeft;
        AutoToolTip = false;
    }

    public override Size GetPreferredSize(Size constrainingSize) =>
        new(40, base.GetPreferredSize(constrainingSize).Height);

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        ToolTipText = Text; // o texto inteiro aparece ao passar o mouse
    }

    protected override void OnPaint(PaintEventArgs e) => TextRenderer.DrawText(
        e.Graphics, Text, Font, new Rectangle(Point.Empty, Size), ForeColor,
        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
        TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
}
