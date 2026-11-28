namespace DungeonPainter.App;

/// <summary>Os atalhos de teclado e o que o mouse faz.</summary>
internal sealed class HelpDialog : Form
{
    public HelpDialog()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Atalhos";
        ClientSize = new Size(640, 650);
        MinimumSize = new Size(420, 320);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;

        List = new ListView
        {
            View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, ShowGroups = true,
            HeaderStyle = ColumnHeaderStyle.None,
        };
        List.Columns.Add("Atalho", 170);
        List.Columns.Add("O que faz", 440);
        foreach (var group in Shortcuts.Help.GroupBy(h => h.Group))
        {
            var header = new ListViewGroup(group.Key);
            List.Groups.Add(header);
            foreach (var (_, keys, what) in group)
                List.Items.Add(new ListViewItem([keys, what], header));
        }

        var close = new Button { Text = "Fechar", DialogResult = DialogResult.OK, Width = 90 };
        AcceptButton = close;
        CancelButton = close;
        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6),
        };
        bottom.Controls.Add(close);

        Controls.Add(List);
        Controls.Add(bottom);
        ResumeLayout(false);
        PerformLayout();
    }

    public ListView List { get; }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        List.ClientSizeChanged += (_, _) => FitColumns();
        FitColumns();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitColumns();
    }

    // A lista não escala as colunas com a tela: a primeira segue o texto e a segunda fica com o resto.
    internal void FitColumns()
    {
        List.AutoResizeColumn(0, ColumnHeaderAutoResizeStyle.ColumnContent);
        List.Columns[1].Width = Math.Max(
            LogicalToDeviceUnits(200),
            List.ClientSize.Width - List.Columns[0].Width - SystemInformation.VerticalScrollBarWidth);
    }
}
