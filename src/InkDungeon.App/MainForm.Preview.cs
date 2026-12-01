using InkDungeon.Core;
using SkiaSharp;

namespace InkDungeon.App;

// A prévia com a arte e a barra de status.
internal sealed partial class MainForm
{
    private const string MissingArt = "Arte não encontrada"; // começo dos avisos de imagem do renderizador

    // Junta as mudanças em sequência (setas, roda do mouse) antes de redesenhar.
    private readonly System.Windows.Forms.Timer _delay = new() { Interval = 150 };
    private readonly System.Windows.Forms.Timer _messageTimer = new() { Interval = 8000 };

    /// <summary>O que está na prévia. A imagem pertence à <see cref="MapView"/>.</summary>
    internal sealed record PreviewShown(Bitmap Image, int CellSize, IReadOnlyList<string> Warnings);

    private PreviewShown? _preview;
    private int _version;        // muda a cada alteração do desenho ou das opções
    private int _previewVersion; // a versão que está na tela
    private bool _busy;
    private Task _rendering = Task.CompletedTask;
    private string _previewDetails = "";

    internal PreviewShown? Preview => _preview;

    internal bool PreviewIsCurrent => _preview is not null && _previewVersion == _version;

    private void QueuePreview()
    {
        ShowPreviewState("Atualizando…");
        _previewPane.Updating.Visible = true;
        _delay.Stop();
        _delay.Start();
    }

    /// <summary>Refaz a prévia. Chamada durante outra, devolve a que está em andamento.</summary>
    internal Task RefreshPreview() => _busy ? _rendering : _rendering = RenderLoop();

    private async Task RenderLoop()
    {
        _delay.Stop();
        _busy = true;
        _previewPane.Updating.Visible = true;
        try
        {
            do
            {
                var version = _version;
                var settings = ReadSettings();
                var placement = Editor.Placement;   // as mesmas opções da tela de desenho
                var sketch = Editor.Sketch.Clone(); // o usuário pode continuar desenhando enquanto pinta
                ShowPreviewState("Gerando a prévia…");

                var (result, image, empty) = await Task.Run(() => Render(settings, sketch, placement));
                if (IsDisposed)
                {
                    image.Dispose();
                    return;
                }

                // Mesmo já atrasada, a imagem aparece: num mapa grande, quem não para de mexer ficaria
                // sem ver nenhuma. Ela só não conta como em dia (exportar espera a seguinte).
                var shown = new PreviewShown(image, result.CellSize, result.Warnings);
                _preview = shown;
                _previewVersion = version;
                _previewPane.View.SetImage(image);
                if (version != _version)
                {
                    ShowPreviewState("Atualizando…");
                    continue;
                }
                _delay.Stop(); // o que foi mexido durante a pintura já está nesta imagem
                ShowSummary(shown, empty);
            }
            while (_previewVersion != _version);
        }
        catch (Exception ex)
        {
            // Qualquer falha na pintura aparece na barra de status; a janela continua de pé.
            if (!IsDisposed) ShowError(ex.Message);
        }
        finally
        {
            _busy = false;
            if (!IsDisposed) _previewPane.Updating.Visible = false;
        }
    }

    private static ((int CellSize, IReadOnlyList<string> Warnings), Bitmap, bool Empty) Render(
        AppSettings s, FreeSketch sketch, PlacementOptions placement)
    {
        using var map = PaintMap(s, sketch, placement, int.MaxValue);
        return ((map.CellSize, map.Warnings), PreviewImage.ToScreen(map.Pixels), sketch.IsEmpty);
    }

    private static DrawingPixels PaintMap(AppSettings s, FreeSketch sketch, PlacementOptions placement, int largestCell)
    {
        var painted = sketch.Items.Select(i => i.TrapKind).OfType<string>().Distinct();
        var tileset = s.UseArt ? MapCatalog.CreateTileset(s.Style, s.AssetsFolder, painted) : null;
        // A arte de cada terreno marcado numa sala ou num corredor.
        var terrains = tileset is null
            ? null
            : sketch.Terrains.Select(m => m.Terrain).Distinct()
                .Select(name => (Name: name, Style: MapCatalog.TerrainStyle(name, s.Style)))
                .Where(t => t.Style is not null)
                .ToDictionary(t => t.Name, t => MapCatalog.CreateTileset(
                    t.Style! with { ShowGrid = s.Style.ShowGrid }, s.AssetsFolder));
        return DrawingRenderer.Paint(sketch, tileset, new DrawingOptions
        {
            Terrains = terrains,
            // Um mapa 200 x 200 a 64 px passaria do limite de imagem: os quadrados encolhem para caber.
            CellSize = Math.Min(largestCell, MapPage.RenderCellSize(sketch.Width, sketch.Height, s.CellSize)),
            Seed = s.Seed,
            AutomaticDoors = s.Doors,
            Placement = placement,
            Outline = s.Style.Outline,
        });
    }

    private const int Cell3D = 48; // mais que isto não aparece em perspectiva e deixa o giro lento

    private bool _opening3D;

    /// <summary>Abre a visão 3D do andar à vista, como ele está agora.</summary>
    internal async Task Show3D()
    {
        if (_opening3D) return;
        _opening3D = true;
        try
        {
            var settings = ReadSettings();
            var placement = Editor.Placement;
            var sketch = Editor.Sketch.Clone();
            if (sketch.IsEmpty)
            {
                Say("Desenhe um mapa antes de abrir a visão 3D.");
                return;
            }
            Say("Montando a visão 3D…");
            var (ground, cell) = await Task.Run(() =>
            {
                using var map = PaintMap(settings, sketch, placement, Cell3D);
                return (SKImage.FromBitmap(map.Pixels), map.CellSize);
            });
            if (IsDisposed)
            {
                ground.Dispose();
                return;
            }
            var window = new Window3D(ground, cell, sketch, Scene3D.WallColorFor(settings.Style));
            window.FormClosed += (_, _) => window.Dispose();
            Show3DWindow(window);
        }
        catch (Exception ex)
        {
            if (!IsDisposed) ShowMessage("Visão 3D", ex.Message);
        }
        finally
        {
            _opening3D = false;
        }
    }

    // ---------- Barra de status ----------

    private void ShowSummary(PreviewShown result, bool empty)
    {
        var missing = result.Warnings.Count(w => w.StartsWith(MissingArt, StringComparison.Ordinal));
        var other = result.Warnings.Count - missing;
        _previewDetails = string.Join(Environment.NewLine, result.Warnings);
        if (empty) ShowPreviewState("Desenho vazio");
        else if (other > 0) ShowPreviewState($"{other} aviso(s) na prévia", Color.Firebrick);
        else if (missing > 0) ShowPreviewState($"{missing} imagem(ns) não encontrada(s)", Color.DarkOrange);
        else ShowPreviewState("Prévia atualizada");
        ShowMapInfo();
    }

    private void ShowError(string message)
    {
        _preview = null;
        _previewDetails = message;
        ShowPreviewState("Erro na prévia", Color.Firebrick);
        Say(message.ReplaceLineEndings(" "), Color.Firebrick);
    }

    /// <param name="problem">Com uma cor, o estado vira um link que mostra os detalhes.</param>
    private void ShowPreviewState(string text, Color? problem = null)
    {
        _previewState.Text = text;
        _previewState.IsLink = problem is not null;
        _previewState.LinkColor = problem is null ? Theme.Accent : OnChrome(problem.Value);
        _previewState.ForeColor = Theme.ChromeText;
        _previewState.ToolTipText = problem is null ? "" : "Clique para ver os detalhes";
    }

    private void ShowPreviewDetails()
    {
        if (_previewState.IsLink && _previewDetails.Length > 0) ShowMessage("Prévia", _previewDetails);
    }

    private void ShowMapInfo()
    {
        var sketch = Editor.Sketch;
        var cell = MapPage.RenderCellSize(sketch.Width, sketch.Height, _map.CellSize);
        var squares = ClientSize.Width >= LogicalToDeviceUnits(CursorFromWidth) ? " quadrados" : "";
        // Um mapa enorme encolhe os quadrados para a imagem caber: a barra diz quanto.
        var shrunk = cell < _map.CellSize ? $" ({cell} px/quadrado)" : "";
        _mapInfo.Text =
            $"{sketch.Width} x {sketch.Height}{squares} · {sketch.Width * cell} x {sketch.Height * cell} px{shrunk}";
        _mapInfo.ToolTipText = shrunk.Length > 0
            ? $"A imagem sai com {cell} px por quadrado para caber no limite."
            : "Tamanho do mapa e da imagem";
    }

    private void ShowCursor(HoverInfo? hover) => _cursor.Text = hover is null
        ? ""
        : string.Create(Portuguese, $"x {hover.X:0.0} · y {hover.Y:0.0}");

    private static Color OnChrome(Color color) =>
        color == Color.DarkOrange ? Theme.Warning : color == Color.Firebrick ? Theme.Error : color;

    /// <summary>A dica do pincel em uso.</summary>
    private void ShowHint()
    {
        _messageTimer.Stop();
        _hint.ForeColor = Theme.ChromeText;
        _hint.Text = NoRandomTypes
            ? "Armadilha sorteada: nenhum tipo marcado ainda. Escolha os tipos pelo link abaixo dos pincéis."
            : ToolTexts.Status(Editor.Tool, BrushKindName);
    }

    /// <summary>Um aviso passageiro no lugar da dica (some em uns segundos ou ao trocar de pincel).</summary>
    private void Say(string message, Color? color = null)
    {
        _hint.ForeColor = color is { } chosen ? OnChrome(chosen) : Theme.ChromeText;
        _hint.Text = message;
        _messageTimer.Stop();
        _messageTimer.Start();
    }
}
