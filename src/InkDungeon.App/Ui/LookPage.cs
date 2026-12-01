using InkDungeon.Core;

namespace InkDungeon.App;

/// <summary>A página "Visual": tudo o que muda a aparência do mapa. Rótulo em cima, campo embaixo.</summary>
internal sealed class LookPage : Panel
{
    public const string CustomTerrain = "Personalizado";
    public const string PlainTerrain = "Cores simples (sem arte)";
    public const string NoDoors = "Sem portas";

    private readonly ComboBox _terrain;
    private readonly ComboBox _wall;
    private readonly ComboBox _wallColor;
    private readonly ComboBox _roomFloor;
    private readonly ComboBox _corridorFloor;
    private readonly ComboBox _background;
    private readonly ComboBox _door;
    private readonly ComboBox _treasure;
    private readonly CheckBox _grid = new() { Text = "Mostrar a grade no mapa", AutoSize = true, Margin = new Padding(1, 6, 0, 0) };
    private readonly CheckBox _tidy = new() { Text = "Alinhar paredes (construção)", AutoSize = true, Margin = new Padding(1, 2, 0, 0) };
    private readonly CheckBox _rough = new() { Text = "Paredes naturais (caverna)", AutoSize = true, Margin = new Padding(1, 2, 0, 6) };
    private readonly CheckBox _channel = new() { Text = "Canal de água no meio (esgoto)", AutoSize = true, Margin = new Padding(1, 2, 0, 0) };
    private readonly TextBox _trapFile;
    private readonly Button _chooseTrap;
    private readonly ToolTip _tips = new();

    private bool _loading = true; // ignora os eventos enquanto os campos são preenchidos
    private string? _wallsFolder;
    // O último modelo de porta escolhido: com "Sem portas", as pintadas à mão continuam com ele.
    private string _doorLook = MapCatalog.Doors[0].Name;

    // A parede escolhida que a pasta de agora não oferece (arte fora do ar, caminho errado): a lista
    // mostra outra, mas a escolha fica guardada até a pasta voltar ou o usuário escolher de novo.
    private (string Wall, string Color)? _missingWall;

    public LookPage()
    {
        Dock = DockStyle.Fill;
        AutoScroll = true;
        var table = FormTable.Stacked();

        _terrain = table.Choice("Tipo de terreno");
        _wall = table.Choice("Parede");
        _wall.DropDownWidth = 260;
        _wallColor = table.Choice("Cor da parede");
        _wallColor.DropDownWidth = 280;
        _roomFloor = table.Choice("Piso das salas");
        _corridorFloor = table.Choice("Piso dos corredores");
        _background = table.Choice("Fundo");
        _door = table.Choice("Portas");
        _treasure = table.Choice("Baús e tesouros");
        table.Full(_grid);
        table.Full(_channel);
        table.Caption("Contorno na prévia");
        table.Full(_tidy);
        table.Full(_rough);
        table.Caption("Imagem própria (pincel de armadilha)");
        (_trapFile, _chooseTrap) = table.FileRow(readOnly: true);
        Controls.Add(table);

        _terrain.Items.Add(PlainTerrain);
        _terrain.Items.AddRange([.. MapCatalog.Presets]);
        _terrain.Items.Add(CustomTerrain);
        _wall.Items.AddRange([.. MapCatalog.Walls]);
        _wall.SelectedIndex = 0;
        FillWallColors(null);
        _roomFloor.Items.AddRange([.. MapCatalog.Floors]);
        _corridorFloor.Items.AddRange([.. MapCatalog.Floors]);
        _background.Items.AddRange([.. MapCatalog.Backgrounds]);
        _door.Items.AddRange([.. MapCatalog.Doors]);
        _door.Items.Add(NoDoors);
        _treasure.Items.AddRange([.. MapCatalog.Treasures]);

        _tips.SetToolTip(_terrain, "Escolhe de uma vez paredes, pisos, fundo e portas.");
        _tips.SetToolTip(_wall, "Todos os modelos da pasta da arte. A parede acompanha o formato desenhado.");
        _tips.SetToolTip(_door,
            "As portas surgem onde um corredor entra numa sala; \"Sem portas\" desliga essas. " +
            "As pintadas à mão continuam com o último modelo escolhido.");
        // Antes dos outros avisos de mudança, e também ao preencher os campos.
        _door.SelectedIndexChanged += (_, _) =>
        {
            if (_door.SelectedItem is ArtChoice look) _doorLook = look.Name;
        };
        _tips.SetToolTip(_chooseTrap, "Qualquer PNG seu. 200 x 200 pixels ocupam um quadrado.");

        _wallColor.SelectedIndexChanged += (_, _) =>
        {
            if (!_loading) _missingWall = null; // o usuário escolheu outra
        };
        foreach (var combo in new[] { _wallColor, _roomFloor, _corridorFloor, _background, _door })
            combo.SelectedIndexChanged += (_, _) => DetailChanged();
        _wall.SelectedIndexChanged += (_, _) =>
        {
            if (!_loading) _missingWall = null;
            FillWallColors((_wallColor.SelectedItem as WallColor)?.Name);
            DetailChanged();
        };
        _terrain.SelectedIndexChanged += (_, _) => TerrainChosen();
        _treasure.SelectedIndexChanged += (_, _) => Notify();
        _grid.CheckedChanged += (_, _) => Notify();
        _channel.CheckedChanged += (_, _) => DetailChanged();
        _tips.SetToolTip(_tidy, "Paredes retas e na grade, para casas e tavernas. Muda só a prévia e o PNG.");
        _tips.SetToolTip(_rough, "Paredes irregulares, para cavernas. Muda só a prévia e o PNG.");
        // Um desmarca o outro; os dois desmarcados mostram o contorno como foi desenhado.
        _tidy.CheckedChanged += (_, _) => OutlineChosen(_tidy, _rough);
        _rough.CheckedChanged += (_, _) => OutlineChosen(_rough, _tidy);
        _chooseTrap.Click += (_, _) => ChooseTrapImage(FindForm());
    }

    /// <summary>Algo que muda a prévia (e as peças do desenho) foi escolhido.</summary>
    public event EventHandler? Changed;

    public bool UsesArt => _terrain.SelectedItem as string != PlainTerrain;

    public bool AutomaticDoors => _door.SelectedItem as string != NoDoors;

    public string TrapFile => _trapFile.Text;

    /// <summary>A aparência escolhida.</summary>
    /// <param name="traps">Os tipos sorteados, no formato de <see cref="MapStyle.Trap"/>.</param>
    public MapStyle ReadStyle(string traps) => new()
    {
        Wall = _missingWall?.Wall ?? _wall.Text,
        WallColor = _missingWall?.Color ?? _wallColor.Text,
        RoomFloor = _roomFloor.Text,
        CorridorFloor = _corridorFloor.Text,
        Background = _background.Text,
        Door = AutomaticDoors ? _door.Text : _doorLook,
        Trap = traps,
        TrapFile = _trapFile.Text,
        Treasure = _treasure.Text,
        ShowGrid = _grid.Checked,
        Channel = _channel.Checked,
        Outline = _tidy.Checked ? OutlineStyle.Tidy : _rough.Checked ? OutlineStyle.Natural : OutlineStyle.AsDrawn,
    };

    public void Apply(AppSettings settings)
    {
        _loading = true;
        FillWalls(settings.AssetsFolder);
        ApplyStyle(settings.Style);
        _grid.Checked = settings.Style.ShowGrid;
        _tidy.Checked = settings.Style.Outline == OutlineStyle.Tidy;
        _rough.Checked = settings.Style.Outline == OutlineStyle.Natural;
        _trapFile.Text = settings.Style.TrapFile;
        Select(_treasure, settings.Style.Treasure);
        if (!settings.Doors) _door.SelectedItem = NoDoors;
        ShowTerrainName(settings.UseArt);
        _loading = false;
    }

    /// <summary>O terreno pronto escolhido; null no personalizado e nas cores simples.</summary>
    public TerrainPreset? Preset => _terrain.SelectedItem as TerrainPreset;

    private void OutlineChosen(CheckBox chosen, CheckBox other)
    {
        if (chosen.Checked && other.Checked) other.Checked = false; // o aviso sai quando o outro desmarca
        else Notify();
    }

    /// <summary>A lista de paredes vem da pasta da arte: cada modelo que houver nela aparece.</summary>
    public void FillWalls(string folder)
    {
        folder = folder.Trim();
        if (folder == _wallsFolder) return;
        _wallsFolder = folder;

        IReadOnlyList<WallKind> walls;
        try
        {
            walls = MapCatalog.WallsIn(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            walls = MapCatalog.Walls;
        }

        var wasLoading = _loading;
        _loading = true;
        var wall = _missingWall?.Wall ?? (_wall.SelectedItem as WallKind)?.Name;
        var color = _missingWall?.Color ?? (_wallColor.SelectedItem as WallColor)?.Name;
        _wall.Items.Clear();
        _wall.Items.AddRange([.. walls]);
        SelectWall(wall ?? MapCatalog.Walls[0].Name, color);
        _loading = wasLoading;
    }

    private void SelectWall(string wall, string? color)
    {
        Select(_wall, wall);
        FillWallColors(color);
        _missingWall = _wall.Text == wall ? null : (wall, color ?? "");
    }

    /// <summary>Nas cores simples só o terreno e "Portas" continuam valendo.</summary>
    public void SetArtEnabled(bool enabled)
    {
        foreach (var control in new Control[]
                 {
                     _wall, _wallColor, _roomFloor, _corridorFloor, _background, _treasure, _grid, _channel, _trapFile,
                     _chooseTrap,
                 })
            control.Enabled = enabled;
    }

    /// <summary>Abre a janela de arquivo para a imagem do pincel "Imagem própria".</summary>
    public void ChooseTrapImage(IWin32Window? owner)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Escolha a imagem da armadilha",
            Filter = "Imagens (*.png;*.jpg;*.webp)|*.png;*.jpg;*.jpeg;*.webp",
            InitialDirectory = Path.GetDirectoryName(_trapFile.Text) is { Length: > 0 } folder
                ? folder
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        };
        if (dialog.ShowDialog(owner) == DialogResult.OK) SetTrapImage(dialog.FileName);
    }

    public void SetTrapImage(string path)
    {
        _trapFile.Text = path;
        _trapFile.Select(path.Length, 0); // mostra o fim do caminho, onde está o nome do arquivo
        _tips.SetToolTip(_trapFile, path);
        Notify();
    }

    private void ApplyStyle(MapStyle style)
    {
        SelectWall(style.Wall, style.WallColor);
        Select(_roomFloor, style.RoomFloor);
        Select(_corridorFloor, style.CorridorFloor);
        Select(_background, style.Background);
        Select(_door, style.Door);
        _channel.Checked = style.Channel;
    }

    /// <summary>Cada modelo de parede tem as suas cores.</summary>
    private void FillWallColors(string? wanted)
    {
        var colors = ((WallKind)_wall.SelectedItem!).Colors;
        var wasLoading = _loading;
        _loading = true;
        _wallColor.Items.Clear();
        _wallColor.Items.AddRange([.. colors]);
        Select(_wallColor, wanted ?? colors[0].Name);
        _loading = wasLoading;
    }

    private void TerrainChosen()
    {
        if (_loading) return;
        if (_terrain.SelectedItem is TerrainPreset preset)
        {
            _loading = true;
            var noDoors = !AutomaticDoors;
            ApplyStyle(preset.Style);
            if (noDoors) _door.SelectedItem = NoDoors;
            // Os tipos sorteados são escolha do usuário; trocar o terreno não mexe neles.
            Select(_treasure, preset.Style.Treasure);
            _loading = false;
        }
        Notify();
    }

    /// <summary>Mudar um detalhe à mão faz o tipo de terreno virar "Personalizado".</summary>
    private void DetailChanged()
    {
        if (_loading) return;
        if (UsesArt)
        {
            _loading = true;
            ShowTerrainName(useArt: true);
            _loading = false;
        }
        Notify();
    }

    private void ShowTerrainName(bool useArt)
    {
        if (!useArt)
        {
            _terrain.SelectedItem = PlainTerrain;
            return;
        }

        var current = ReadStyle("");
        // A grade, as armadilhas e o baú não mudam o tipo de terreno.
        var preset = MapCatalog.Presets.FirstOrDefault(p => p.Style with
        {
            ShowGrid = current.ShowGrid, Trap = current.Trap, TrapFile = current.TrapFile,
            Treasure = current.Treasure, Door = AutomaticDoors ? p.Style.Door : current.Door,
        } == current);
        _terrain.SelectedItem = (object?)preset ?? CustomTerrain;
    }

    private void Notify()
    {
        if (!_loading) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Seleciona o item pelo nome; se não existir, o primeiro.</summary>
    private static void Select(ComboBox combo, string name)
    {
        var index = combo.FindStringExact(name);
        combo.SelectedIndex = index >= 0 ? index : 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
