namespace DungeonPainter.App;

/// <summary>A tabela das páginas de opções: títulos, rótulos e campos.</summary>
internal sealed class FormTable : TableLayoutPanel
{
    private FormTable()
    {
        AutoSize = true;
        Dock = DockStyle.Top;
        Padding = new Padding(8, 4, 8, 8);
    }

    /// <summary>Uma coluna: rótulo em cima e campo embaixo.</summary>
    public static FormTable Stacked()
    {
        var table = new FormTable { ColumnCount = 1 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    /// <summary>Duas colunas: rótulo e um campo estreito (números).</summary>
    public static FormTable Fields(int numberWidth = 64)
    {
        var table = new FormTable { ColumnCount = 2 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, numberWidth));
        return table;
    }

    public Label Title(string text)
    {
        var label = new Label { Text = text, AutoSize = true, Margin = new Padding(1, 6, 0, 4) };
        label.Font = new Font(label.Font, FontStyle.Bold);
        Full(label);
        return label;
    }

    public Label Caption(string text, bool muted = false)
    {
        // A largura máxima faz os textos longos quebrarem a linha em vez de cortar.
        var label = new Label
        {
            Text = text, AutoSize = true, Margin = new Padding(1, 3, 0, 0),
            MaximumSize = new Size(SidePanel.LogicalWidth - 20, 0),
        };
        if (muted) label.ForeColor = SystemColors.GrayText;
        Full(label);
        return label;
    }

    /// <summary>Um rótulo e, embaixo, uma lista de escolha.</summary>
    public ComboBox Choice(string caption)
    {
        Caption(caption);
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 20, Dock = DockStyle.Fill,
            Margin = new Padding(1, 1, 1, 2),
        };
        Full(combo);
        return combo;
    }

    public NumberField Number(string caption, int min, int max, string? tip = null, ToolTip? tips = null)
    {
        var label = new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(1, 3, 0, 3) };
        var number = new NumberField {Minimum = min, Maximum = max, Value = Math.Clamp(0, min, max), Dock = DockStyle.Fill };
        if (tip is not null)
        {
            tips?.SetToolTip(label, tip);
            tips?.SetToolTip(number, tip);
        }
        Controls.Add(label);
        Controls.Add(number);
        return number;
    }

    public void Full(Control control)
    {
        Controls.Add(control);
        if (ColumnCount > 1) SetColumnSpan(control, ColumnCount);
    }

    /// <summary>Um caminho com o botão "..." ao lado.</summary>
    public (TextBox Box, Button Browse) FileRow(bool readOnly)
    {
        var box = new TextBox { Dock = DockStyle.Fill, ReadOnly = readOnly };
        var browse = new Button { Text = "...", Width = 34, Dock = DockStyle.Right };
        Theme.Style(browse);
        var row = new Panel { Height = box.PreferredHeight + 4, Dock = DockStyle.Fill, Margin = new Padding(1) };
        row.Controls.Add(box);
        row.Controls.Add(browse);
        Full(row);
        return (box, browse);
    }
}
