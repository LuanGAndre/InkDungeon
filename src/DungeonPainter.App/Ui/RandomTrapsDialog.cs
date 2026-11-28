using DungeonPainter.Core;

namespace DungeonPainter.App;

/// <summary>Os tipos que o pincel Sorteada e o gerador usam.</summary>
internal sealed class RandomTrapsDialog : Form
{
    private readonly bool _hasImage;

    /// <param name="hasImage">Há arquivo para "Imagem própria"; sem ele, "Marcar todas" a pula.</param>
    public RandomTrapsDialog(IEnumerable<string> chosen, bool hasImage)
    {
        _hasImage = hasImage;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Armadilhas sorteadas";
        ClientSize = new Size(320, 520);
        MinimumSize = new Size(300, 360);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;

        var intro = new Label
        {
            Text = "Usadas pelo pincel Sorteada e pelo gerador; elas se revezam pelo mapa.",
            Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 6, 10, 0),
        };
        List = new BrushList(BrushCatalog.AllKinds, checkable: true);
        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 10, 0) };
        listHost.Controls.Add(List);

        var all = new Button { Text = "Marcar todas", AutoSize = true };
        var none = new Button { Text = "Desmarcar todas", AutoSize = true };
        all.Click += (_, _) => CheckAll(true);
        none.Click += (_, _) => CheckAll(false);
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 80 };
        var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Width = 80 };
        AcceptButton = ok;
        CancelButton = cancel;

        // Duas linhas: numa só, a 320 px, o segundo botão fica cortado.
        var buttons = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 1, Padding = new Padding(6) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var marks = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        marks.Controls.AddRange([all, none]);
        var answers = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, Margin = Padding.Empty, Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
        };
        answers.Controls.AddRange([cancel, ok]); // da direita para a esquerda
        buttons.Controls.Add(marks);
        buttons.Controls.Add(answers);

        Controls.Add(listHost);
        Controls.Add(intro);
        Controls.Add(buttons);
        ResumeLayout(false);
        PerformLayout();

        var wanted = chosen.ToHashSet();
        foreach (ListViewItem item in List.Items) item.Checked = wanted.Contains(item.Name);
    }

    public BrushList List { get; }

    /// <summary>Os marcados, na ordem do catálogo (a ordem do rodízio).</summary>
    public IReadOnlyList<string> Chosen
    {
        get
        {
            var chosen = List.CheckedKinds.ToHashSet();
            return MapCatalog.Traps.Select(t => t.Name).Where(chosen.Contains).ToList();
        }
    }

    internal void CheckAll(bool value)
    {
        foreach (ListViewItem item in List.Items)
            item.Checked = value && (item.Name != MapCatalog.CustomTrap || _hasImage);
    }
}
