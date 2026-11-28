using System.ComponentModel;

namespace DungeonPainter.App;

internal enum SidePage { Brushes, Look, Generator, Map }

/// <summary>A única coluna de opções: quatro botões em cima e uma página de cada vez.</summary>
internal sealed class SidePanel : Panel
{
    public const int LogicalWidth = 248;

    private readonly Dictionary<SidePage, RadioButton> _tabs = [];
    private readonly Dictionary<SidePage, Control> _pages = [];
    private readonly ToolTip _tips = new();
    private SidePage _page = SidePage.Brushes;

    public SidePanel(Control brushes, Control look, Control generator, Control map)
    {
        Width = LogicalWidth;
        Dock = DockStyle.Left;
        BackColor = Theme.Side;
        Padding = new Padding(0, 0, 1, 0); // sobra 1 px para a linha divisória

        var host = new Panel { Dock = DockStyle.Fill };
        var tabs = new TableLayoutPanel { Dock = DockStyle.Top, Height = 38, ColumnCount = 4, Padding = new Padding(4, 5, 4, 3) };
        // "Gerador" é o nome mais comprido: o botão chapado precisa de mais folga para não quebrar a linha.
        foreach (var share in (float[])[24, 23, 31, 22]) tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, share));
        foreach (var (page, text, tip, content) in new (SidePage, string, string, Control)[]
                 {
                     (SidePage.Brushes, "Pincéis", "Ferramentas de desenho", brushes),
                     (SidePage.Look, "Visual", "Paredes, pisos, portas e baús", look),
                     (SidePage.Generator, "Gerador", "Mapa aleatório e armadilhas sorteadas", generator),
                     (SidePage.Map, "Mapa", "Tamanho, resolução e pasta da arte", map),
                 })
        {
            var tab = BrushPage.Toggle(text);
            tab.Dock = DockStyle.Fill;
            tab.Margin = new Padding(1, 0, 1, 0);
            tab.Padding = Padding.Empty;
            tab.Click += (_, _) => Page = page;
            _tips.SetToolTip(tab, tip);
            _tabs[page] = tab;
            tabs.Controls.Add(tab);
            content.Visible = false;
            _pages[page] = content;
            host.Controls.Add(content);
        }

        Controls.Add(host);
        Controls.Add(tabs);
        Turn(SidePage.Brushes);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SidePage Page
    {
        get => _page;
        set
        {
            if (value != _page) Turn(value);
        }
    }

    private void Turn(SidePage page)
    {
        _page = page;
        foreach (var (key, tab) in _tabs) tab.Checked = key == page;
        foreach (var (key, content) in _pages) content.Visible = key == page;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var line = new Pen(Theme.SideLine);
        e.Graphics.DrawLine(line, Width - 1, 0, Width - 1, Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
