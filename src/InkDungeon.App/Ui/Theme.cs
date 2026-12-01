using System.Runtime.InteropServices;

namespace InkDungeon.App;

/// <summary>As cores da janela: tudo escuro em volta do desenho e um dourado para o que está escolhido.</summary>
internal static class Theme
{
    public static readonly Color Chrome = Color.FromArgb(37, 35, 40);
    public static readonly Color ChromeHover = Color.FromArgb(60, 57, 65);
    public static readonly Color ChromeLine = Color.FromArgb(76, 72, 82);
    public static readonly Color ChromeText = Color.FromArgb(236, 232, 224);
    public static readonly Color ChromeDim = Color.FromArgb(122, 117, 126);
    public static readonly Color Accent = Color.FromArgb(222, 164, 54);
    public static readonly Color AccentHover = Color.FromArgb(238, 185, 82);
    public static readonly Color AccentSoft = Color.FromArgb(86, 70, 38); // sob o ponteiro e o pincel marcado na lista
    public static readonly Color OnAccent = Color.FromArgb(36, 28, 12);
    public static readonly Color Side = Chrome;
    public static readonly Color SideLine = ChromeLine;
    public static readonly Color Field = Color.FromArgb(49, 46, 54);      // botões e campos da coluna
    public static readonly Color SideDim = Color.FromArgb(170, 164, 174); // texto apagado, ainda legível no escuro
    public static readonly Color DrawingBack = Color.FromArgb(58, 55, 62);
    public static readonly Color PreviewBack = Color.FromArgb(27, 26, 30);
    // Avisos na barra escura: o vermelho comum do Windows quase não se lê nela.
    public static readonly Color Warning = Color.FromArgb(242, 170, 76);
    public static readonly Color Error = Color.FromArgb(255, 128, 112);

    /// <summary>Marca (em Tag) o botão da barra que é a ação principal.</summary>
    public const string Primary = "principal";

    /// <summary>Marca (em Tag) um aviso dourado numa barra.</summary>
    public const string Notice = "aviso";

    public static ToolStripRenderer Renderer { get; } = new ChromeRenderer();

    /// <summary>Um botão chapado; <paramref name="primary"/> o enche de dourado.</summary>
    public static void Style(ButtonBase button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.BackColor = primary ? Accent : Field;
        button.ForeColor = primary ? OnAccent : ChromeText;
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = SideLine;
        button.FlatAppearance.CheckedBackColor = Accent;
        button.FlatAppearance.MouseOverBackColor = primary ? AccentHover : AccentSoft;
        button.FlatAppearance.MouseDownBackColor = AccentHover;
    }

    /// <summary>Escurece os campos de uma página: o resto herda as cores da coluna.</summary>
    public static void Darken(Control root)
    {
        switch (root)
        {
            case ComboBox combo:
                (combo.FlatStyle, combo.BackColor, combo.ForeColor) = (FlatStyle.Flat, Field, ChromeText);
                DarkScrollBars(combo, "DarkMode_CFD");
                return;
            case NumericUpDown number:
                (number.BorderStyle, number.BackColor, number.ForeColor) = (BorderStyle.FixedSingle, Field, ChromeText);
                DarkScrollBars(number);
                return;
            case TextBoxBase box:
                (box.BackColor, box.ForeColor) = (Field, ChromeText);
                if (box.BorderStyle != BorderStyle.None) box.BorderStyle = BorderStyle.FixedSingle;
                return;
            case LinkLabel link:
                (link.LinkColor, link.ActiveLinkColor, link.VisitedLinkColor) = (Accent, AccentHover, Accent);
                break;
            case ScrollableControl { AutoScroll: true } page:
                DarkScrollBars(page);
                break;
        }
        foreach (Control child in root.Controls) Darken(child);
    }

    /// <summary>As barras de rolagem escuras do Windows (antes do Windows 10, nada muda).</summary>
    public static void DarkScrollBars(Control control, string style = "DarkMode_Explorer")
    {
        if (control.IsHandleCreated) _ = SetWindowTheme(control.Handle, style, null);
        control.HandleCreated += (_, _) => _ = SetWindowTheme(control.Handle, style, null);
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string name, string? ids);

    /// <summary>A barra de título do Windows também escura (Windows 10 em diante; antes, não faz nada).</summary>
    public static void DarkTitleBar(IntPtr window)
    {
        var on = 1;
        _ = DwmSetWindowAttribute(window, 20, ref on, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private sealed class ChromeRenderer() : ToolStripProfessionalRenderer(new ChromeColors())
    {
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e);
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var button = (ToolStripButton)e.Item;
            var area = new Rectangle(0, 0, button.Width, button.Height);
            if (button.Tag as string == Primary)
                Fill(e.Graphics, button.Enabled ? button.Selected ? AccentHover : Accent : ChromeHover, area);
            else if (button.Selected || button.Pressed || button.Checked)
            {
                Fill(e.Graphics, ChromeHover, area);
                if (button.Checked) Fill(e.Graphics, Accent, area with { Y = area.Bottom - 3, Height = 3 });
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? ChromeDim
                : e.Item.Tag as string == Primary ? OnAccent
                : e.Item.Tag as string == Notice ? Accent
                : e.Item is ToolStripStatusLabel own && own.ForeColor != SystemColors.ControlText ? e.TextColor
                : ChromeText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item?.Enabled == false ? ChromeDim : ChromeText;
            base.OnRenderArrow(e);
        }

        private static void Fill(Graphics g, Color color, Rectangle area)
        {
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, area);
        }
    }

    private sealed class ChromeColors : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin => Chrome;
        public override Color ToolStripGradientMiddle => Chrome;
        public override Color ToolStripGradientEnd => Chrome;
        public override Color StatusStripGradientBegin => Chrome;
        public override Color StatusStripGradientEnd => Chrome;
        public override Color SeparatorDark => ChromeLine;
        public override Color SeparatorLight => Chrome;
        public override Color ButtonSelectedGradientBegin => ChromeHover;
        public override Color ButtonSelectedGradientMiddle => ChromeHover;
        public override Color ButtonSelectedGradientEnd => ChromeHover;
        public override Color ButtonPressedGradientBegin => ChromeHover;
        public override Color ButtonPressedGradientMiddle => ChromeHover;
        public override Color ButtonPressedGradientEnd => ChromeHover;
        public override Color ButtonSelectedBorder => ChromeLine;
        public override Color ToolStripDropDownBackground => Chrome;
        public override Color ImageMarginGradientBegin => Chrome;
        public override Color ImageMarginGradientMiddle => Chrome;
        public override Color ImageMarginGradientEnd => Chrome;
        public override Color MenuBorder => ChromeLine;
        public override Color MenuItemBorder => ChromeLine;
        public override Color MenuItemSelected => ChromeHover;
        public override Color MenuItemSelectedGradientBegin => ChromeHover;
        public override Color MenuItemSelectedGradientEnd => ChromeHover;
        public override Color MenuItemPressedGradientBegin => ChromeHover;
        public override Color MenuItemPressedGradientEnd => ChromeHover;
        public override Color CheckBackground => ChromeLine;
        public override Color CheckSelectedBackground => ChromeLine;
        public override Color CheckPressedBackground => ChromeLine;
    }
}