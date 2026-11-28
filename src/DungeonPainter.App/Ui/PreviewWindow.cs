namespace DungeonPainter.App;

/// <summary>A prévia em outra janela (ou monitor). Os atalhos continuam valendo nela.</summary>
internal sealed class PreviewWindow : Form
{
    private readonly Func<Keys, bool> _keys;

    /// <param name="keys">Trata um atalho; devolve true se fez alguma coisa.</param>
    public PreviewWindow(Func<Keys, bool> keys)
    {
        _keys = keys;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Dungeon Painter — prévia do mapa";
        ClientSize = new Size(960, 680);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        ResumeLayout(false);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        _keys(keyData) || base.ProcessCmdKey(ref msg, keyData);
}
