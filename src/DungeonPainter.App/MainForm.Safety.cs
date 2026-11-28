using DungeonPainter.Core;

namespace DungeonPainter.App;

// Nada do que o usuário fez some calado: o desenho em andamento ao abrir e ao fechar o programa, e as
// cópias de segurança do que é trocado ou cortado sem estar salvo.
internal sealed partial class MainForm
{
    private const string RecoverHint = "Há uma cópia em Abrir ▾ Recuperar desenho anterior.";

    // O último mapa gerado, como saiu: sem nada feito à mão nele, não há o que guardar.
    private string? _generated;

    // O desenho guardado não pôde nem ser copiado (preso por outro programa): não é gravado por cima.
    private bool _autosaveLocked;
    private int _startRevision;
    private string _startSketchFile = "";

    /// <summary>O aviso sobre o desenho guardado, mostrado quando a janela abre; vazio se está tudo bem.</summary>
    internal string StartupNotice { get; private set; } = "";

    private void OpenLastDrawing(AppSettings settings)
    {
        var state = AppSettings.ReadSketch(AppSettings.SketchPath, out var sketch);
        FreeSketch? file = null;
        if (settings.SketchFile.Length > 0) AppSettings.ReadSketch(settings.SketchFile, out file);
        // O nome de um arquivo só vale se ele ainda abre; e nunca vai para uma tela em branco, senão
        // um "Salvar" apagaria o que está nele.
        var name = file is null ? "" : settings.SketchFile;

        if (sketch is null)
        {
            sketch = file?.Clone();
            if (state == StoredDrawing.Unreadable)
            {
                var copy = DrawingBackups.KeepUnreadable(AppSettings.SketchPath);
                _autosaveLocked = copy is null;
                _startSketchFile = settings.SketchFile;

                var shown = $"A tela mostra o arquivo {name}, como ele está salvo.";
                if (sketch is null)
                {
                    // Sem arquivo, vale a versão que o programa guardou antes da última.
                    AppSettings.ReadSketch(AppSettings.SketchPath + ".bak", out sketch);
                    shown = sketch is null ? "A tela começa em branco." : "A tela mostra a versão anterior dele.";
                }
                var kept = copy is null
                    ? "Ele parece estar em uso por outro programa e não será apagado: feche o Dungeon Painter e abra de novo."
                    : $"Uma cópia dele ficou em {copy}.";
                StartupNotice = $"Não deu para ler o desenho guardado ao fechar ({AppSettings.SketchPath}). {shown} {kept}";
            }
        }
        sketch ??= new FreeSketch(_map.MapWidth, _map.MapHeight);

        AdoptSeed(sketch);
        Editor.Reset(sketch);
        _startRevision = Editor.DocumentRevision;
        _map.ShowSize(sketch.Width, sketch.Height);

        if (file is null) return;
        file.Seed ??= sketch.Seed;
        _sketchFile = name;
        _savedJson = file.ToJson();
        RememberFile(name, _savedJson);
    }

    /// <summary>
    /// A semente é parte do desenho (decide as peças sorteadas): um desenho que a traz a leva para o
    /// campo; um antigo, sem ela, fica com a que está em uso.
    /// </summary>
    private void AdoptSeed(FreeSketch sketch)
    {
        if (sketch.Seed is { } seed) _generator.Seed = seed;
        else sketch.Seed = _generator.Seed;
    }

    /// <summary>Se trocar este desenho perderia, ao fechar o programa, algo que não está salvo.</summary>
    private bool HasUnsavedWork(FreeSketch sketch)
    {
        if (sketch.Shapes.Count == 0 && sketch.Items.Count == 0) return false;
        return sketch.ToJson() != (_sketchFile.Length > 0 ? _savedJson : _generated);
    }

    /// <summary>
    /// Antes de trocar ou cortar um desenho com trabalho não salvo, guarda uma cópia: o desfazer só vale
    /// com o programa aberto.
    /// </summary>
    /// <returns>O que acrescentar ao aviso da barra de status.</returns>
    private string KeepCopy(FreeSketch sketch)
    {
        if (!HasUnsavedWork(sketch)) return "";
        return DrawingBackups.Keep(sketch.ToJson()) is null
            ? " Atenção: não deu para guardar uma cópia do desenho anterior."
            : $" {RecoverHint}";
    }

    /// <summary>O que o fechamento grava: as opções e o desenho em andamento.</summary>
    private void SaveSession()
    {
        var settings = ReadSettings();
        if (_autosaveLocked)
        {
            if (Editor.DocumentRevision == _startRevision)
            {
                // Nada foi feito: o desenho preso continua lá para a próxima vez, com o arquivo dele.
                (settings with { SketchFile = _startSketchFile }).Save();
                return;
            }
            if (DrawingBackups.KeepUnreadable(AppSettings.SketchPath) is null)
            {
                settings.Save();
                DrawingBackups.Keep(Editor.Sketch.ToJson()); // ainda preso: o trabalho novo vai à parte
                return;
            }
        }
        settings.Save();
        if (!AppSettings.SaveSketch(Editor.Sketch)) DrawingBackups.Keep(Editor.Sketch.ToJson());
    }

    private void ShowStartupNotice()
    {
        if (StartupNotice.Length == 0) return;
        Say(StartupNotice, Color.Firebrick);
        ShowMessage("Desenho guardado", StartupNotice);
    }

    // ---------- Recuperar ----------

    private void AskAndRecover()
    {
        if (!DrawingBackups.Any())
        {
            Say("Ainda não há desenho guardado para recuperar.", Color.DarkOrange);
            return;
        }
        using var dialog = new OpenFileDialog
        {
            Title = "Recuperar desenho anterior (o nome diz quando foi guardado)",
            Filter = SketchFilter,
            InitialDirectory = DrawingBackups.Folder,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) Recover(dialog.FileName);
    }

    /// <summary>Traz uma cópia de volta como um desenho sem nome: salvar não grava na pasta das cópias.</summary>
    internal bool Recover(string path)
    {
        if (!TryRead(path, out var sketch)) return false;
        var previous = CurrentContext();
        var kept = KeepCopy(Editor.Sketch);
        AdoptSeed(sketch);
        _sketchFile = "";
        _savedJson = null;
        Editor.Replace(sketch, previous);
        Say($"Desenho recuperado; use Salvar para guardá-lo num arquivo.{kept}");
        return true;
    }
}
