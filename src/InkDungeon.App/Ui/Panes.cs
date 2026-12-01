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

    /// <summary>Um botão que abre uma lista montada na hora.</summary>
    public ToolStripDropDownButton AddRightMenu(string text, string tip, Action<ToolStripItemCollection> fill)
    {
        var button = new ToolStripDropDownButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text, Alignment = ToolStripItemAlignment.Right,
            ToolTipText = tip, Overflow = ToolStripItemOverflow.AsNeeded,
        };
        var drop = new ToolStripDropDownMenu();
        Menus.Style(drop);
        button.DropDown = drop;
        button.DropDownOpening += (_, _) =>
        {
            drop.Items.Clear();
            fill(drop.Items);
        };
        drop.Items.Add(" "); // sem nenhum item a lista nem abriria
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
        Bar.AddRightSeparator();
        LayersButton = Bar.AddRightMenu("Camadas", "Mostrar e esconder camadas", FillLayers);
        FloorsButton = Bar.AddRightMenu("Andares", "Trocar de andar, criar e excluir", FillFloors);
        LightButton = Bar.AddRightMenu("Cena", "Dia, noite, sombras, fogos e o tipo de grade do mapa", FillLighting);
        Editor.ViewChanged += (_, _) => Zoom.Text = $"{Editor.ZoomPercent}%";
        Editor.Edited += (_, _) => ShowFloor();
        Editor.FloorShown += (_, _) => ShowFloor();

        Controls.Add(Editor);
        Controls.Add(Bar);
    }

    public SketchEditor Editor { get; } = new() { Dock = DockStyle.Fill };
    public PaneBar Bar { get; }
    public ToolStripLabel Zoom { get; }
    public ToolStripButton MoveButton { get; }
    public ToolStripButton GridButton { get; }
    public ToolStripDropDownButton LayersButton { get; }
    public ToolStripDropDownButton LightButton { get; }
    public ToolStripDropDownButton FloorsButton { get; }

    internal const string SameWallsText = "Novo andar em cima, com as mesmas paredes";
    internal const string BlankFloorText = "Novo andar em cima, em branco";
    internal const string RemoveFloorText = "Excluir este andar";

    // Com mais de um andar, o botão diz em qual se está.
    internal void ShowFloor() => FloorsButton.Text = Editor.Sketch.FloorCount == 1
        ? "Andares"
        : Core.FreeSketch.FloorName(Editor.Sketch.FloorIndex);

    internal void FillFloors(ToolStripItemCollection into)
    {
        var sketch = Editor.Sketch;
        // De cima para baixo, como num prédio.
        for (var i = sketch.FloorCount - 1; i >= 0; i--)
        {
            var floor = i;
            Menus.Add(into, Core.FreeSketch.FloorName(i), () => Editor.ChangeFloor(s => s.SwitchFloor(floor)))
                .Checked = i == sketch.FloorIndex;
        }
        into.Add(new ToolStripSeparator());
        var room = sketch.FloorCount < Core.FreeSketch.MaxFloors;
        Menus.Add(into, SameWallsText, () => Editor.ChangeFloor(s => s.AddFloor(sameWalls: true))).Enabled = room;
        Menus.Add(into, BlankFloorText, () => Editor.ChangeFloor(s => s.AddFloor(sameWalls: false))).Enabled = room;
        Menus.Add(into, RemoveFloorText, () => Editor.ChangeFloor(s => s.RemoveFloor())).Enabled = sketch.FloorCount > 1;
    }

    public event EventHandler? MoveClicked;

    internal const string NoLayersText = "Para criar: botão direito num objeto, com Selecionar (V)";

    internal void FillLayers(ToolStripItemCollection into)
    {
        var sketch = Editor.Sketch;
        if (sketch.Layers.Count == 0) Menus.Add(into, NoLayersText, null).Enabled = false;
        foreach (var name in sketch.Layers)
        {
            var shown = sketch.IsLayerShown(name);
            Menus.Add(into, name, () => Editor.ShowLayer(name, !shown)).Checked = shown;
        }
    }

    internal void FillLighting(ToolStripItemCollection into)
    {
        var now = Editor.Sketch.Lighting;

        void Choices<T>(ToolStripItemCollection list, T current, Func<T, Core.MapLighting> with,
            params (string Name, T Value)[] options)
        {
            foreach (var (name, value) in options)
                Menus.Add(list, name, () => Editor.SetLighting(with(value))).Checked = Equals(value, current);
        }

        foreach (var (name, lighting) in Core.MapLighting.Presets)
            Menus.Add(into, name, () => Editor.SetLighting(lighting with { FiresShine = now.FiresShine }))
                .Checked = now == lighting with { FiresShine = now.FiresShine };
        into.Add(new ToolStripSeparator());
        Choices(Menus.Sub(into, "Escuridão").DropDownItems, now.Darkness, v => now with { Darkness = v },
            ("Nenhuma", 0.0), ("Leve", 0.25), ("Média", 0.5), ("Forte", 0.72), ("Quase total", 0.9));
        Choices(Menus.Sub(into, "Sombra das paredes").DropDownItems, now.ShadowLength,
            v => now with { ShadowLength = v },
            ("Sem sombra", 0.0), ("Curta", 0.6), ("Média", 1.4), ("Longa", 2.5), ("Muito longa", 4.0));
        Choices(Menus.Sub(into, "A sombra cai para").DropDownItems, now.SunAngle, v => now with { SunAngle = v },
            ("Direita", 0.0), ("Baixo à direita", 45.0), ("Baixo", 90.0), ("Baixo à esquerda", 135.0),
            ("Esquerda", 180.0), ("Cima à esquerda", 225.0), ("Cima", 270.0), ("Cima à direita", 315.0));
        into.Add(new ToolStripSeparator());
        var hex = Editor.Sketch.HexGrid;
        Menus.Add(into, "Grade hexagonal no mapa", () => Editor.SetHexGrid(!hex)).Checked = hex;
        Menus.Add(into, "Tochas, lareiras e velas iluminam",
            () => Editor.SetLighting(now with { FiresShine = !now.FiresShine })).Checked = now.FiresShine;
    }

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
        ThreeDButton = Bar.AddRight(
            "3D", "Ver o mapa em 3D, com as paredes levantadas", () => ThreeDClicked?.Invoke(this, EventArgs.Empty));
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
    public ToolStripButton ThreeDButton { get; }
    public event EventHandler? ThreeDClicked;

    /// <summary>Visível enquanto a imagem à mostra está atrasada.</summary>
    public ToolStripLabel Updating { get; }

    public event EventHandler? RefreshClicked;
}
