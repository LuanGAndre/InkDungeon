namespace InkDungeon.App;

/// <summary>A faixa de título de um painel: o nome à esquerda e os botões de vista à direita.</summary>
internal sealed class PaneBar : ToolStrip
{
    public PaneBar(string title)
    {
        GripStyle = ToolStripGripStyle.Hidden;
        Renderer = Theme.Renderer;
        BackColor = Theme.Chrome;
        Padding = new Padding(8, 4, 6, 4);
        var label = new ToolStripLabel(title);
        label.Font = new Font(label.Font, FontStyle.Bold);
        Items.Add(label);
    }

    /// <summary>Um aviso dourado logo depois do título.</summary>
    public ToolStripLabel AddNotice(string text)
    {
        var notice = new ToolStripLabel(text)
        {
            Tag = Theme.Notice, Visible = false, Margin = new Padding(10, 1, 0, 2),
            Overflow = ToolStripItemOverflow.Never,
        };
        Items.Add(notice);
        return notice;
    }

    // Os itens da direita aparecem na ordem inversa: acrescente do mais à direita ao mais à esquerda.
    public ToolStripButton AddRight(
        string text, string tip, Action action, ToolStripItemOverflow overflow = ToolStripItemOverflow.Never)
    {
        var button = new ToolStripButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text, Alignment = ToolStripItemAlignment.Right,
            ToolTipText = tip, Overflow = overflow,
        };
        button.Click += (_, _) => action();
        Items.Add(button);
        return button;
    }

    public ToolStripLabel AddRightLabel(string text, int width, string tip)
    {
        var label = new ToolStripLabel(text)
        {
            Alignment = ToolStripItemAlignment.Right, AutoSize = false, ToolTipText = tip,
            TextAlign = ContentAlignment.MiddleCenter, Overflow = ToolStripItemOverflow.Never,
        };
        label.Size = LogicalToDeviceUnits(new Size(width, 20)); // itens da barra não escalam sozinhos
        Items.Add(label);
        return label;
    }

    public void AddRightSeparator() => Items.Add(new ToolStripSeparator
    {
        Alignment = ToolStripItemAlignment.Right, Overflow = ToolStripItemOverflow.Never,
    });
}

/// <summary>A tela de desenho com a sua barra de vista.</summary>
internal sealed class DrawingPane : Panel
{
    public DrawingPane()
    {
        Dock = DockStyle.Fill;
        Bar = new PaneBar("Desenho");
        Bar.AddRight("Ajustar", "Mapa inteiro na tela (Ctrl+0 com o mouse no desenho)", Editor.FitView);
        Bar.AddRight("+", "Aproximar (Ctrl++ ou a roda do mouse)", () => Editor.ZoomBy(1.25));
        Zoom = Bar.AddRightLabel("100%", 44, "100% = mapa inteiro na tela");
        Bar.AddRight("−", "Afastar (Ctrl+−)", () => Editor.ZoomBy(0.8));
        Bar.AddRightSeparator();
        MoveButton = Bar.AddRight(
            "Mover", "Arrastar move a tela (H). Também: botão do meio ou Espaço + arrastar.",
            () => MoveClicked?.Invoke(this, EventArgs.Empty));
        GridButton = Bar.AddRight("Grade", "Linhas de um quadrado, só como referência (G)", () => ToggleGrid());
        Editor.ViewChanged += (_, _) => Zoom.Text = $"{Editor.ZoomPercent}%";

        Controls.Add(Editor);
        Controls.Add(Bar);
    }

    public SketchEditor Editor { get; } = new() { Dock = DockStyle.Fill };
    public PaneBar Bar { get; }
    public ToolStripLabel Zoom { get; }
    public ToolStripButton MoveButton { get; }
    public ToolStripButton GridButton { get; }

    public event EventHandler? MoveClicked;

    public void ToggleGrid() => ShowGrid(!Editor.ShowGrid);

    public void ShowGrid(bool shown)
    {
        Editor.ShowGrid = shown;
        GridButton.Checked = shown;
    }
}

/// <summary>A prévia com a arte. Vai inteira para a outra janela.</summary>
internal sealed class PreviewPane : Panel
{
    public PreviewPane()
    {
        Dock = DockStyle.Fill;
        Bar = new PaneBar("Prévia");
        Updating = Bar.AddNotice("● Atualizando…");
        Bar.AddRight("1:1", "Tamanho real", View.ActualSize);
        Bar.AddRight("Ajustar", "Ajustar à janela (Ctrl+0 com o mouse na prévia)", View.FitToWindow);
        Bar.AddRight("+", "Aproximar (Ctrl++ ou a roda do mouse)", () => View.ZoomBy(1.25f));
        Zoom = Bar.AddRightLabel("100%", 44, "Roda do mouse: zoom. Arraste para mover.");
        Bar.AddRight("−", "Afastar (Ctrl+−)", () => View.ZoomBy(0.8f));
        Bar.AddRightSeparator();
        RefreshButton = Bar.AddRight(
            "Atualizar", "Redesenhar a prévia (F5)", () => RefreshClicked?.Invoke(this, EventArgs.Empty),
            ToolStripItemOverflow.AsNeeded);
        View.ZoomChanged += (_, _) => Zoom.Text = $"{View.ZoomPercent}%";

        Controls.Add(View);
        Controls.Add(Bar);
    }

    public MapView View { get; } = new() { Dock = DockStyle.Fill };
    public PaneBar Bar { get; }
    public ToolStripLabel Zoom { get; }
    public ToolStripButton RefreshButton { get; }

    /// <summary>Visível enquanto a imagem à mostra está atrasada.</summary>
    public ToolStripLabel Updating { get; }

    public event EventHandler? RefreshClicked;
}
