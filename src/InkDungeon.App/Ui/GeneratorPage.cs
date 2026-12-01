using InkDungeon.Core;

namespace InkDungeon.App;

/// <summary>A página "Gerador": formato, mobília, semente, proporções e armadilhas sorteadas.</summary>
internal sealed class GeneratorPage : Panel
{
    private readonly Button _generate = new()
    {
        Text = "Gerar novo mapa", Dock = DockStyle.Fill, Height = 34, Margin = new Padding(1, 0, 1, 2),
    };
    private readonly ComboBox _format;
    private readonly Label _formatTip;
    private readonly CheckBox _furnish = new() { Text = "Mobiliar as salas", AutoSize = true, Margin = new Padding(1, 4, 0, 6) };
    private readonly ComboBox _furnishing;
    private readonly Label _furnishingTip;
    private FurnishingModel? _terrainFurnishing; // o do tipo de terreno, para o "Automático"
    private readonly NumberField _seed;
    private readonly LinkLabel _repeat = new()
    {
        Text = "Gerar de novo com esta semente", AutoSize = true, Margin = new Padding(1, 0, 0, 8),
    };
    private readonly NumberField _leaf;
    private readonly NumberField _loops;
    private readonly NumberField _corridorTraps;
    private readonly NumberField _roomTraps;
    private readonly NumberField _treasure;
    private readonly Label _randomSummary = new()
    {
        AutoSize = false, Height = 34, AutoEllipsis = true, Dock = DockStyle.Fill,
        ForeColor = Theme.SideDim, Margin = new Padding(1, 0, 0, 2),
    };
    private readonly Button _choose = new() { Text = "Escolher os tipos…", AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
    private readonly ToolTip _tips = new();
    private bool _loading;

    public GeneratorPage()
    {
        Dock = DockStyle.Fill;
        AutoScroll = true;
        var table = FormTable.Fields();

        _generate.Font = new Font(_generate.Font, FontStyle.Bold);
        Theme.Style(_generate, primary: true);
        _tips.SetToolTip(_generate, "Mapa novo com uma semente nova (Ctrl+G). Dá para desfazer.");
        table.Full(_generate);

        _format = table.Choice("Formato do mapa");
        _format.Items.AddRange([.. MapFormats.All.Select(f => f.Name)]);
        _format.SelectedIndex = 0;
        _formatTip = table.Caption(MapFormats.All[0].Description, muted: true);
        _formatTip.AutoSize = false;
        _formatTip.Dock = DockStyle.Fill;
        _formatTip.Height = 32; // duas linhas: o resto não pula quando a descrição muda
        _format.SelectedIndexChanged += (_, _) => _formatTip.Text = MapFormats.Named(_format.Text).Description;

        _tips.SetToolTip(_furnish, "Põe móveis nas salas do mapa gerado; dá para apagar um a um.");
        table.Full(_furnish);

        _furnishing = table.Choice("Ambiente dos móveis");
        _furnishing.Items.Add(AutomaticFurnishing);
        _furnishing.Items.AddRange([.. FurnishingModels.All]);
        _furnishing.SelectedIndex = 0;
        _tips.SetToolTip(_furnishing, "Que salas e móveis o botão Mobiliar e o gerador colocam.");
        _furnishingTip = table.Caption("", muted: true);
        _furnishingTip.AutoSize = false;
        _furnishingTip.Dock = DockStyle.Fill;
        _furnishingTip.Height = 48; // três linhas
        _furnishing.SelectedIndexChanged += (_, _) => DescribeFurnishing();
        DescribeFurnishing();

        _seed = table.Number("Semente", int.MinValue, int.MaxValue, "Decide o mapa e as armadilhas sorteadas.", _tips);
        _tips.SetToolTip(_repeat, "Refaz o mapa com a mesma semente e as opções de agora.");
        table.Full(_repeat);

        _leaf = table.Number("Tamanho das áreas", 6, 40, "Valores menores geram mais salas.", _tips);
        _loops = table.Number("Corredores extras (%)", 0, 100, "Caminhos alternativos.", _tips);
        _corridorTraps = table.Number("Armadilhas no corredor (%)", 0, 100, "Chance em cada quadrado de corredor.", _tips);
        _roomTraps = table.Number(
            "Salas com armadilha (%)", 0, 100, "Cada sala sorteada ganha um conjunto que faz sentido ali.", _tips);
        _treasure = table.Number("Salas com baú (%)", 0, 100, null, _tips);

        table.Title("Armadilhas sorteadas");
        table.Full(_randomSummary);
        _tips.SetToolTip(_choose, "Os tipos que o pincel Sorteada e o gerador usam, em rodízio.");
        Theme.Style(_choose);
        table.Full(_choose);
        Controls.Add(table);

        _generate.Click += (_, _) => GenerateRequested?.Invoke(this, EventArgs.Empty);
        _repeat.LinkClicked += (_, _) => RegenerateRequested?.Invoke(this, EventArgs.Empty);
        _choose.Click += (_, _) => ChooseRandomRequested?.Invoke(this, EventArgs.Empty);
        _seed.ValueChanged += (_, _) =>
        {
            if (!_loading) SeedChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler? GenerateRequested;
    public event EventHandler? RegenerateRequested;
    public event EventHandler? ChooseRandomRequested;

    /// <summary>A semente mudou: as armadilhas sorteadas (e as variações das peças) mudam junto.</summary>
    public event EventHandler? SeedChanged;

    public int Seed
    {
        get => _seed.Committed;
        set
        {
            _loading = true;
            _seed.ShowValue(value);
            _loading = false;
        }
    }

    /// <summary>Confirma o que está digitado, quando o usuário dá um comando.</summary>
    /// <param name="apply">False: o comando que vem a seguir já usa a semente nova.</param>
    public void CommitFields(bool apply)
    {
        var loading = _loading;
        _loading |= !apply;
        foreach (var field in new[] { _seed, _leaf, _loops, _corridorTraps, _roomTraps, _treasure }) field.Commit();
        _loading = loading;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Format
    {
        get => _format.Text;
        set => _format.SelectedItem = MapFormats.Named(value).Name;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Furnish
    {
        get => _furnish.Checked;
        set => _furnish.Checked = value;
    }

    internal const string AutomaticFurnishing = "Automático (segue o terreno)";

    /// <summary>O ambiente escolhido à mão; vazio = automático.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Furnishing
    {
        get => (_furnishing.SelectedItem as FurnishingModel)?.Name ?? "";
        set => _furnishing.SelectedItem = (object?)FurnishingModels.Named(value) ?? AutomaticFurnishing;
    }

    /// <summary>O ambiente que vale agora; null = a mistura comum de masmorra.</summary>
    public FurnishingModel? ChosenFurnishing => _furnishing.SelectedItem as FurnishingModel ?? _terrainFurnishing;

    internal string FurnishingText => _furnishingTip.Text;

    /// <summary>O tipo de terreno mudou: o automático acompanha.</summary>
    public void ShowTerrainFurnishing(FurnishingModel? model)
    {
        _terrainFurnishing = model;
        DescribeFurnishing();
    }

    private void DescribeFurnishing() => _furnishingTip.Text = ChosenFurnishing switch
    {
        null => "Terreno sem modelo próprio: mistura de masmorra.",
        { } model when Furnishing.Length > 0 => $"Salas: {model.Summary}.",
        { } model => $"{model.Name}: {model.Summary}.",
    };

    public int Leaf => _leaf.Committed;
    public int LoopsPercent => _loops.Committed;
    public int CorridorTrapPercent => _corridorTraps.Committed;
    public int RoomTrapPercent => _roomTraps.Committed;
    public int TreasurePercent => _treasure.Committed;

    public void Apply(AppSettings settings)
    {
        static void Set(NumericUpDown field, int value) =>
            field.Value = Math.Clamp(value, (int)field.Minimum, (int)field.Maximum);

        _loading = true;
        Format = settings.Layout;
        _furnish.Checked = settings.Furnish;
        Furnishing = settings.Furnishing;
        Set(_seed, settings.Seed);
        Set(_leaf, settings.Leaf);
        Set(_loops, settings.LoopsPercent);
        Set(_corridorTraps, settings.TrapPercent);
        Set(_roomTraps, settings.RoomTrapPercent);
        Set(_treasure, settings.TreasurePercent);
        _loading = false;
    }

    /// <summary>O resumo dos tipos sorteados.</summary>
    public void ShowRandomTraps(IReadOnlyList<string> kinds, bool usesArt)
    {
        _randomSummary.Text = kinds.Count switch
        {
            0 => usesArt
                ? "Nenhum tipo marcado: o mapa aleatório sai sem armadilhas."
                : "Nenhum tipo marcado: nas cores simples, o mapa usa o X vermelho.",
            1 => $"1 tipo: {kinds[0]}",
            _ => $"{kinds.Count} tipos: {string.Join(", ", kinds)}",
        };
        _tips.SetToolTip(_randomSummary, kinds.Count > 0 ? string.Join("\n", kinds) : "");
    }

    internal string RandomSummary => _randomSummary.Text;

    /// <summary>Enquanto um mapa é gerado, não dá para pedir outro.</summary>
    public void SetBusy(bool busy)
    {
        _generate.Enabled = !busy;
        _repeat.Enabled = !busy;
        _generate.Text = busy ? "Gerando…" : "Gerar novo mapa";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
