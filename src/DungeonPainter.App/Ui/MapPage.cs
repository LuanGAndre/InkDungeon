using DungeonPainter.Core;

namespace DungeonPainter.App;

/// <summary>A página "Mapa": tamanho, resolução do PNG e a pasta da arte.</summary>
internal sealed class MapPage : Panel
{
    private readonly NumberField _width;
    private readonly NumberField _height;
    private readonly NumberField _cellSize;
    private readonly Label _png;
    private readonly TextBox _assets;
    private readonly Button _browse;
    private readonly Label _artState;
    private readonly ToolTip _tips = new();
    private bool _loading;
    private string _checkedFolder = "";

    public MapPage()
    {
        Dock = DockStyle.Fill;
        AutoScroll = true;
        var table = FormTable.Fields();

        table.Title("Tamanho do mapa");
        _width = table.Number("Largura (quadrados)", FreeSketch.MinSide, FreeSketch.MaxSide);
        _height = table.Number("Altura (quadrados)", FreeSketch.MinSide, FreeSketch.MaxSide);
        _cellSize = table.Number("Pixels por quadrado", 8, 200, "Resolução do PNG exportado.", _tips);
        _png = table.Caption("", muted: true);

        table.Title("Arte (Forgotten Adventures)");
        table.Caption("Pasta FA Studio (ou FA Library)", muted: true);
        (_assets, _browse) = table.FileRow(readOnly: false);
        _tips.SetToolTip(_assets, "A pasta FA Studio, ou a que contém os pacotes Core_Mapmaking_Pack.");
        _artState = table.Caption("", muted: true);
        Controls.Add(table);

        _width.ValueChanged += (_, _) => SizeEdited();
        _height.ValueChanged += (_, _) => SizeEdited();
        _cellSize.ValueChanged += (_, _) =>
        {
            Describe();
            if (!_loading) CellSizeChanged?.Invoke(this, EventArgs.Empty);
        };
        _assets.Leave += (_, _) => FolderEdited();
        _assets.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            FolderEdited();
        };
        _browse.Click += (_, _) => ChooseAssetsFolder(FindForm());
    }

    /// <summary>O usuário mudou a largura ou a altura.</summary>
    public event EventHandler? SizeChosen;

    public event EventHandler? CellSizeChanged;

    /// <summary>Outra pasta de arte.</summary>
    public event EventHandler? AssetsChosen;

    // Sempre o valor confirmado: ler o campo no meio da digitação o reescreveria (ver NumberField).
    public int MapWidth => _width.Committed;
    public int MapHeight => _height.Committed;
    public int CellSize => _cellSize.Committed;
    public string AssetsFolder => _assets.Text.Trim();

    internal string PngText => _png.Text;
    internal string ArtStateText => _artState.Text;

    public void Apply(AppSettings settings)
    {
        static void Set(NumericUpDown field, int value) =>
            field.Value = Math.Clamp(value, (int)field.Minimum, (int)field.Maximum);

        _loading = true;
        Set(_width, settings.Width);
        Set(_height, settings.Height);
        Set(_cellSize, settings.CellSize);
        _assets.Text = settings.AssetsFolder;
        CheckArt();
        Describe();
        _loading = false;
    }

    /// <summary>Mostra o tamanho do desenho (ao abrir ou desfazer), sem avisar de volta.</summary>
    public void ShowSize(int width, int height)
    {
        if (width == MapWidth && height == MapHeight) return;
        _loading = true;
        // Só o campo que mudou: no outro pode haver um número sendo digitado.
        if (width != MapWidth) _width.ShowValue(width);
        if (height != MapHeight) _height.ShowValue(height);
        _loading = false;
        Describe();
    }

    /// <summary>
    /// Confirma o que está digitado, quando o usuário dá um comando (atalhos e botões da barra não
    /// tiram o foco do campo).
    /// </summary>
    /// <param name="apply">
    /// False num desenho novo ou gerado: o tamanho digitado vale para o próximo, e o atual não é cortado.
    /// </param>
    public void CommitFields(bool apply)
    {
        var loading = _loading;
        _loading |= !apply;
        foreach (var field in new[] { _width, _height, _cellSize }) field.Commit();
        _loading = loading;
        Describe();
    }

    public void SetArtEnabled(bool enabled)
    {
        _assets.Enabled = enabled;
        _browse.Enabled = enabled;
        _artState.Enabled = enabled;
    }

    private void SizeEdited()
    {
        Describe();
        if (!_loading) SizeChosen?.Invoke(this, EventArgs.Empty);
    }

    // A conta do PNG, que antes só aparecia quando a geração falhava ou encolhia.
    private void Describe()
    {
        long width = (long)MapWidth * CellSize, height = (long)MapHeight * CellSize;
        var megapixels = width * height / 1_000_000.0;
        var tooBig = width * height > MapBuilder.MaxPixels;
        var text = $"PNG: {width} x {height} px ({megapixels.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} MP)";
        if (tooBig)
        {
            var fits = RenderCellSize(MapWidth, MapHeight, CellSize);
            text = $"Acima do limite de {MapBuilder.MaxPixels / 1_000_000} MP: a imagem sai com {fits} px por quadrado " +
                   $"({MapWidth * fits} x {MapHeight * fits} px).";
        }
        _png.Text = text;
        _png.ForeColor = tooBig ? Color.Firebrick : SystemColors.GrayText;
    }

    /// <summary>Os pixels por quadrado que a imagem usa: os pedidos, ou o máximo que cabe.</summary>
    public static int RenderCellSize(int width, int height, int cellSize) =>
        Math.Min(cellSize, (int)Math.Sqrt(MapBuilder.MaxPixels / (double)(width * height)));

    public void ChooseAssetsFolder(IWin32Window? owner)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Pasta FA Studio (ou a dos pacotes Core_Mapmaking_Pack)",
            UseDescriptionForTitle = true,
            InitialDirectory = _assets.Text,
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return;
        _assets.Text = dialog.SelectedPath;
        FolderEdited();
    }

    private void FolderEdited()
    {
        if (AssetsFolder == _checkedFolder) return;
        CheckArt();
        AssetsChosen?.Invoke(this, EventArgs.Empty);
    }

    private void CheckArt()
    {
        _checkedFolder = AssetsFolder;
        bool found;
        try
        {
            found = AssetsFolder.Length > 0 && MapCatalog.HasArt(AssetsFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            found = false;
        }
        _artState.Text = found ? "Arte encontrada." : "Pasta sem a arte do mapa.";
        _artState.ForeColor = found ? SystemColors.GrayText : Color.Firebrick;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
