namespace InkDungeon.App;

/// <summary>Os menus montados em código, com as cores do programa.</summary>
internal static class Menus
{
    public static ContextMenuStrip New() => new()
    {
        Renderer = Theme.Renderer, BackColor = Theme.Chrome, ForeColor = Theme.ChromeText, ShowImageMargin = false,
    };

    public static ToolStripMenuItem Add(ToolStripItemCollection into, string text, Action? run)
    {
        var entry = new ToolStripMenuItem(text) { ForeColor = Theme.ChromeText };
        if (run is not null) entry.Click += (_, _) => run();
        into.Add(entry);
        return entry;
    }

    public static ToolStripMenuItem Sub(ToolStripItemCollection into, string text)
    {
        var entry = Add(into, text, null);
        Style(entry.DropDown);
        return entry;
    }

    // Com a marca de escolhido, a margem da imagem precisa ficar: é nela que a marca aparece.
    public static void Style(ToolStripDropDown drop)
    {
        drop.Renderer = Theme.Renderer;
        drop.BackColor = Theme.Chrome;
        if (drop is ToolStripDropDownMenu menu) (menu.ShowImageMargin, menu.ShowCheckMargin) = (false, true);
    }
}

/// <summary>A janelinha que pede um texto.</summary>
internal static class TextPrompt
{
    public static string? Show(Control owner, string title, string text)
    {
        using var form = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, AutoScaleMode = AutoScaleMode.Dpi, Padding = new Padding(10),
        };
        var rows = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
        var box = new TextBox { Text = text, Width = owner.LogicalToDeviceUnits(300), MaxLength = 200 };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        rows.Controls.Add(box);
        rows.Controls.Add(buttons);
        form.Controls.Add(rows);
        (form.AcceptButton, form.CancelButton) = (ok, cancel);
        return form.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }
}
