using InkDungeon.Core;
using InkDungeon.Core.Generation;

namespace InkDungeon.App;

// O desenho como documento: novo, abrir, salvar, gerar um mapa e exportar o PNG.
internal sealed partial class MainForm
{
    // .dungeon.json e .masmorra.json são extensões de nomes antigos do programa: esses desenhos continuam aparecendo.
    private const string SketchFilter =
        "Desenho (*.inkdungeon.json)|*.inkdungeon.json;*.dungeon.json;*.masmorra.json|JSON (*.json)|*.json";

    private string _sketchFile = "";  // o arquivo do desenho aberto; vazio = ainda sem nome
    private string? _savedJson;       // como ele está gravado no arquivo
    private string _saveFolder = "";  // onde o último PNG foi exportado
    private bool _generating;
    private bool _exporting;

    internal string SketchFile => _sketchFile;

    // O que cada arquivo tem de fato, pelo caminho: salvar por cima muda o que um desfazer reencontra.
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

    // A semente é a do desenho: o campo já pode ter outra, confirmada para o próximo.
    private EditorContext CurrentContext() =>
        new(Editor.Sketch.Seed ?? _generator.Seed, _sketchFile, _savedJson);

    // O desfazer trouxe um desenho de antes de gerar, abrir ou começar: a semente e o arquivo voltam junto.
    private void RestoreContext(EditorContext context)
    {
        _generator.Seed = context.Seed;
        _sketchFile = context.File;
        _savedJson = context.File.Length > 0 && _files.TryGetValue(Path.GetFullPath(context.File), out var now)
            ? now
            : context.SavedJson;
    }

    private void RememberFile(string path, string json) => _files[Path.GetFullPath(path)] = json;

    private void ShowDocument()
    {
        if (_sketchFile.Length == 0)
        {
            Text = "Ink Dungeon";
            _toolbar.ShowFile("Sem nome");
            return;
        }
        var unsaved = _savedJson != Editor.Sketch.ToJson();
        Text = $"Ink Dungeon — {Path.GetFileName(_sketchFile)}{(unsaved ? "*" : "")}";
        _toolbar.ShowFile(Path.GetFileName(_sketchFile) + (unsaved ? "*" : ""));
    }

    // ---------- Novo, abrir e salvar ----------

    internal void NewDrawing()
    {
        var previous = CurrentContext();
        CommitFields(apply: false);
        var kept = KeepCopy(Editor.Sketch);
        _sketchFile = "";
        _savedJson = null;
        var blank = new FreeSketch(_map.MapWidth, _map.MapHeight) { Seed = _generator.Seed };
        Editor.Replace(blank, previous);
        Say($"Desenho novo. Ctrl+Z volta ao anterior.{kept}");
    }

    private void CommitFields(bool apply)
    {
        _map.CommitFields(apply);
        _generator.CommitFields(apply);
    }

    private void AskAndOpen()
    {
        using var dialog = new OpenFileDialog { Title = "Abrir desenho", Filter = SketchFilter };
        if (_sketchFile.Length > 0) dialog.InitialDirectory = Path.GetDirectoryName(_sketchFile);
        if (dialog.ShowDialog(this) == DialogResult.OK) Open(dialog.FileName);
    }

    internal bool Open(string path)
    {
        if (!TryRead(path, out var sketch)) return false;

        var previous = CurrentContext();
        var kept = KeepCopy(Editor.Sketch);
        AdoptSeed(sketch);
        _sketchFile = path;
        _savedJson = sketch.ToJson();
        RememberFile(path, _savedJson);
        Editor.Replace(sketch, previous);
        Say($"Aberto: {path}.{kept}");
        return true;
    }

    private bool TryRead(string path, out FreeSketch sketch)
    {
        try
        {
            sketch = FreeSketch.FromJson(File.ReadAllText(path));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or ArgumentException or NotSupportedException)
        {
            sketch = null!;
            ShowMessage("Não foi possível abrir", ex.Message);
            return false;
        }
    }

    private void AskAndSaveSketch(bool askName)
    {
        var path = _sketchFile;
        if (askName || path.Length == 0)
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Salvar desenho", Filter = SketchFilter,
                FileName = path.Length > 0 ? Path.GetFileName(path) : "meu-mapa.inkdungeon.json",
            };
            if (path.Length > 0) dialog.InitialDirectory = Path.GetDirectoryName(path);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            path = dialog.FileName;
        }
        SaveSketchTo(path);
    }

    internal bool SaveSketchTo(string path)
    {
        var json = Editor.Sketch.ToJson();
        try
        {
            SafeFile.WriteAllText(path, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            ShowMessage("Não foi possível salvar", ex.Message);
            return false;
        }
        _sketchFile = path;
        _savedJson = json;
        RememberFile(path, json);
        ShowDocument();
        Say($"Desenho salvo em {path}", Color.DarkGreen);
        return true;
    }

    // ---------- Gerador ----------

    /// <summary>
    /// Troca o desenho por um mapa sorteado. Com <paramref name="newSeed"/>, a semente é nova a cada
    /// vez; sem ele, vale a da página do gerador.
    /// </summary>
    internal async Task GenerateRandomMap(bool newSeed)
    {
        if (_generating) return;
        CommitFields(apply: false); // o que está digitado vale para o mapa novo, sem cortar o de agora
        var seed = newSeed ? Random.Shared.Next(1_000_000) : _generator.Seed;
        var settings = ReadSettings() with { Seed = seed };
        var chosen = MapFormats.Named(settings.Layout).Style ?? _look.Preset?.Layout ?? LayoutStyle.Dungeon;
        // No automático, o ambiente do terreno só vale se o formato for o dele: um formato "Caverna"
        // num terreno de taverna não ganha mesas e camas.
        var furnishing = _generator.Furnishing.Length > 0 || _generator.ChosenFurnishing?.Layout == chosen
            ? _generator.ChosenFurnishing
            : null;
        var options = OptionsFrom(settings, chosen) with { Furnishing = furnishing };

        _generating = true;
        UseWaitCursor = true;
        _generator.SetBusy(true);
        _toolbar.Generate.Enabled = false;
        Say("Gerando o mapa…");
        var revision = Editor.DocumentRevision;
        try
        {
            // Um mapa 200 x 200 leva um segundo ou mais: a janela não pode congelar.
            var map = await Task.Run(() => SketchGenerator.Generate(seed, options));
            if (IsDisposed) return;
            // O que o usuário fez enquanto o mapa era gerado vale mais que o mapa.
            if (Editor.Drawing || Editor.DocumentRevision != revision)
            {
                Say("O desenho mudou enquanto o mapa era gerado e foi mantido. Gere de novo para trocar.",
                    Color.DarkOrange);
                return;
            }

            var previous = CurrentContext();
            var kept = KeepCopy(Editor.Sketch);
            _generator.Seed = seed;
            _sketchFile = ""; // um mapa novo não grava por cima do arquivo aberto
            _savedJson = null;
            map.Sketch.Seed = seed;
            _generated = map.Sketch.ToJson();
            Editor.Replace(map.Sketch, previous);

            var note = map.Layout.Style == chosen
                ? ""
                : $" O formato {MapFormats.NameOf(chosen)} não cabe neste tamanho: usei " +
                  $"{MapFormats.NameOf(map.Layout.Style)}.";
            var made = newSeed ? "Mapa novo" : "Mapa refeito";
            Say($"{made} (semente {seed}). Ctrl+Z volta ao anterior.{kept}{note}",
                note.Length > 0 ? Color.DarkOrange : null);
        }
        catch (Exception ex)
        {
            // Nada de falha calada: o que der errado aparece na barra de status.
            if (!IsDisposed) Say($"Não foi possível gerar o mapa: {ex.Message}", Color.Firebrick);
        }
        finally
        {
            _generating = false;
            if (!IsDisposed)
            {
                UseWaitCursor = false;
                _generator.SetBusy(false);
                _toolbar.Generate.Enabled = true;
            }
        }
    }

    private static SketchGeneratorOptions OptionsFrom(AppSettings s, LayoutStyle layout)
    {
        // Com arte e nenhum tipo marcado, o mapa fica sem armadilhas. Nas cores simples ninguém
        // escolhe arte: sem nada marcado, o X vermelho mostra onde elas estão.
        var kinds = MapCatalog.SplitTraps(s.Style.Trap);
        if (!s.UseArt && kinds.Count == 0) kinds = ["X vermelho (bem visível)"];
        return new SketchGeneratorOptions
        {
            Width = s.Width,
            Height = s.Height,
            Style = layout,
            AreaSize = s.Leaf,
            ExtraCorridorChance = s.LoopsPercent / 100.0,
            TreasureChance = s.TreasurePercent / 100.0,
            TrapChance = s.TrapPercent / 100.0,
            RoomTrapChance = s.RoomTrapPercent / 100.0,
            Doors = s.Doors,
            Furnish = s.Furnish,
            TrapKinds = kinds,
        };
    }

    // ---------- Exportar ----------

    internal async Task ExportPng()
    {
        if (_exporting) return;
        CommitFields(apply: true); // o PNG sai com o que está digitado
        if (Editor.Sketch.IsEmpty)
        {
            Say("Desenhe uma sala ou um corredor antes de exportar.", Color.DarkOrange);
            return;
        }

        _exporting = true;
        try
        {
            // Com a prévia atrasada, espera a imagem nova: o PNG é o que está na tela.
            if (!PreviewIsCurrent)
            {
                UseWaitCursor = true;
                await RefreshPreview();
                if (IsDisposed) return;
                UseWaitCursor = false;
            }
            if (!PreviewIsCurrent) return; // a falha já está na barra de status
            if (AskForPngPath() is { } path) await SaveTo(path);
        }
        catch (Exception ex)
        {
            if (!IsDisposed) ShowMessage("Não foi possível exportar", ex.Message);
        }
        finally
        {
            _exporting = false;
            if (!IsDisposed) UseWaitCursor = false;
        }
    }

    private string? AskPngPath()
    {
        var name = _sketchFile.Length > 0
            ? Path.GetFileName(_sketchFile).Replace(".inkdungeon.json", "").Replace(".dungeon.json", "").Replace(".masmorra.json", "").Replace(".json", "")
            : "ink-dungeon";
        using var dialog = new SaveFileDialog
        {
            Title = "Exportar o mapa",
            Filter = "Imagem PNG (*.png)|*.png",
            FileName = $"{name}.png",
            InitialDirectory = Directory.Exists(_saveFolder)
                ? _saveFolder
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private Task _writingPng = Task.CompletedTask;

    /// <summary>Grava a imagem que está na prévia, sem desenhar de novo.</summary>
    internal async Task SaveTo(string path)
    {
        if (_preview is null) return;
        var pixels = PreviewImage.Copy(_preview.Image);
        UseWaitCursor = true;
        Say("Salvando o PNG…");
        _writingPng = Task.Run(() =>
        {
            using (pixels) SafeFile.WriteAllBytes(path, DrawingRenderer.ToPng(pixels));
        });
        await _writingPng;
        if (IsDisposed) return;
        _saveFolder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Say($"PNG salvo em {path}", Color.DarkGreen);
    }
}
