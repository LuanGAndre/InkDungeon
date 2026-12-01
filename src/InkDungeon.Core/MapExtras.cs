namespace InkDungeon.Core;

/// <summary>Um texto escrito no mapa. X e Y são o meio dele; <paramref name="Size"/> é a altura da letra, em quadrados.</summary>
public sealed record MapLabel(
    double X, double Y, string Text, double Size = 1, string Color = "#F4ECD8", string? Layer = null);

/// <summary>Uma fonte de luz posta à mão. O raio é em quadrados.</summary>
public sealed record MapLight(
    double X, double Y, double Radius = 4, string Color = "#FFB45A", double Intensity = 1, string? Layer = null);

/// <summary>A luz do mapa inteiro. Tudo no padrão = mapa sem efeito nenhum.</summary>
/// <param name="Darkness">De 0 (dia claro) a 1.</param>
/// <param name="Shade">A cor da escuridão.</param>
/// <param name="SunAngle">Para onde as sombras caem, em graus (0 = direita, 90 = baixo).</param>
/// <param name="ShadowLength">Comprimento da sombra das paredes, em quadrados; 0 = sem sombra.</param>
/// <param name="FiresShine">Tochas, lareiras, velas e lampiões do mapa iluminam sozinhos.</param>
public sealed record MapLighting(
    double Darkness = 0, string Shade = "#0B1026", double SunAngle = 45, double ShadowLength = 0,
    bool FiresShine = true)
{
    public static readonly MapLighting Off = new();

    /// <summary>Os climas prontos, na ordem do menu.</summary>
    public static IReadOnlyList<(string Name, MapLighting Lighting)> Presets { get; } =
    [
        ("Sem efeito", Off),
        ("Manhã", new MapLighting(0.12, "#3A2A50", 20, 1.4)),
        ("Dia", new MapLighting(0, "#0B1026", 60, 0.7)),
        ("Entardecer", new MapLighting(0.36, "#3A1408", 160, 2.2)),
        ("Noite", new MapLighting(0.72, "#050A22", 45, 0.5)),
    ];
}

/// <summary>Textos, luzes e camadas de um desenho.</summary>
public sealed partial class FreeSketch
{
    private const int MaxLabelLength = 200;
    private readonly List<MapLabel> _labels = [];
    private readonly List<MapLight> _lights = [];
    private readonly List<string> _hiddenLayers = [];

    public IReadOnlyList<MapLabel> Labels => _labels;
    public IReadOnlyList<MapLight> Lights => _lights;
    public IReadOnlyList<string> HiddenLayers => _hiddenLayers;

    public MapLighting Lighting { get; set; } = MapLighting.Off;

    /// <summary>Grade de hexágonos no mapa pronto, no lugar da de quadrados.</summary>
    public bool HexGrid { get; set; }

    public bool IsLayerShown(string? layer) => layer is null || !_hiddenLayers.Contains(layer);

    /// <summary>Os nomes das camadas em uso (a base, sem nome, não entra).</summary>
    public IReadOnlyList<string> Layers => _items.Select(i => i.Layer)
        .Concat(_labels.Select(l => l.Layer)).Concat(_lights.Select(l => l.Layer)).Concat(_hiddenLayers)
        .OfType<string>().Distinct().Order(StringComparer.CurrentCulture).ToList();

    /// <summary>Os objetos que aparecem: os das camadas escondidas ficam de fora de tudo.</summary>
    public IEnumerable<SketchItem> VisibleItems => _items.Where(i => IsLayerShown(i.Layer));

    public bool ShowLayer(string layer, bool shown)
    {
        if (shown) return _hiddenLayers.Remove(layer);
        if (_hiddenLayers.Contains(layer)) return false;
        _hiddenLayers.Add(layer);
        return true;
    }

    private bool OnPaper(double x, double y) => x >= 0 && y >= 0 && x <= Width && y <= Height;

    public bool AddLabel(MapLabel label)
    {
        if (string.IsNullOrWhiteSpace(label.Text) || !OnPaper(label.X, label.Y)) return false;
        _labels.Add(label.Text.Length > MaxLabelLength ? label with { Text = label.Text[..MaxLabelLength] } : label);
        return true;
    }

    /// <summary>Troca um texto por outra versão; com o texto vazio, ele sai.</summary>
    public bool ReplaceLabel(MapLabel old, MapLabel next)
    {
        var index = _labels.FindIndex(l => ReferenceEquals(l, old));
        if (index < 0 || !OnPaper(next.X, next.Y)) return false;
        if (string.IsNullOrWhiteSpace(next.Text)) _labels.RemoveAt(index);
        else _labels[index] = next;
        return true;
    }

    public bool RemoveLabel(MapLabel label) => _labels.RemoveAll(l => ReferenceEquals(l, label)) > 0;

    public bool AddLight(MapLight light)
    {
        if (!OnPaper(light.X, light.Y) || !(light.Radius > 0)) return false;
        _lights.Add(light);
        return true;
    }

    public bool ReplaceLight(MapLight old, MapLight next)
    {
        var index = _lights.FindIndex(l => ReferenceEquals(l, old));
        if (index < 0 || !OnPaper(next.X, next.Y)) return false;
        _lights[index] = next;
        return true;
    }

    public bool RemoveLight(MapLight light) => _lights.RemoveAll(l => ReferenceEquals(l, light)) > 0;

    private void CopyExtras(FreeSketch copy)
    {
        copy._labels.AddRange(_labels.Where(l => l.X < copy.Width && l.Y < copy.Height));
        copy._lights.AddRange(_lights.Where(l => l.X < copy.Width && l.Y < copy.Height));
        copy._hiddenLayers.AddRange(_hiddenLayers);
        copy.Lighting = Lighting;
        copy.HexGrid = HexGrid;
        copy._otherFloors.AddRange(_otherFloors);
        copy.FloorIndex = FloorIndex;
    }

    // Um arquivo estragado não derruba o desenho: o que não presta fica de fora.
    private void LoadExtras(
        List<MapLabel>? labels, List<MapLight>? lights, List<string>? hidden, MapLighting? lighting)
    {
        foreach (var label in labels ?? [])
            if (label is { Text: not null, Color: not null } && double.IsFinite(label.Size)) AddLabel(label);
        foreach (var light in lights ?? [])
            if (light is { Color: not null } && double.IsFinite(light.Radius) && double.IsFinite(light.Intensity))
                AddLight(light with { Radius = Math.Min(light.Radius, 60) });
        _hiddenLayers.AddRange((hidden ?? []).OfType<string>().Distinct());
        if (lighting is { Shade: not null } && double.IsFinite(lighting.Darkness) &&
            double.IsFinite(lighting.SunAngle) && double.IsFinite(lighting.ShadowLength))
            Lighting = lighting;
    }
}
