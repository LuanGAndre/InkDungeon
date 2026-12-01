using System.ComponentModel;
using System.Diagnostics;
using InkDungeon.Core;

namespace InkDungeon.App;

/// <summary>Onde o ponteiro está no papel, em quadrados, e o nome do que há ali.</summary>
internal sealed record HoverInfo(double X, double Y, string? Name);

/// <summary>O que muda junto com o desenho e volta no desfazer: a semente e o arquivo aberto.</summary>
internal sealed record EditorContext(int Seed, string File, string? SavedJson);

/// <summary>
/// A tela de desenho à mão livre, sem grade. Enquanto o traço é feito, mostra como ele está sendo
/// entendido. Aqui tudo é cor, sem ícones, mas as peças são as mesmas que a prévia desenha com a
/// arte: o motor de encaixe (<see cref="PlacementEngine"/>) arruma o desenho a cada mudança.
/// </summary>
internal sealed partial class SketchEditor : Control
{
    private const int MaxUndo = 100;
    internal const int MaxBrushSize = 20;

    /// <param name="Context">Só nas ações que trocam a semente ou o arquivo (novo, abrir, gerar).</param>
    private sealed record Step(FreeSketch Sketch, EditorContext? Context);

    private readonly LinkedList<Step> _undo = new();
    private readonly Stack<Step> _redo = new();
    private readonly Dictionary<SketchTool, int> _sizes = new()
    {
        [SketchTool.Room] = 3, [SketchTool.Corridor] = 1, [SketchTool.Erase] = 2, [SketchTool.Street] = 3,
    };

    private FreeSketch _sketch = new(60, 40);
    private SketchTool _tool = SketchTool.Room;
    private string? _trapKind;

    // As peças do desenho, arrumadas só quando ele ou as opções mudam.
    private PlacementOptions _placement = new();
    private string _placementKey = CanvasRules.KeyOf(new PlacementOptions());
    private MapLayout? _pieces;
    private int _revision;     // muda quando as peças precisam ser refeitas
    private double _arrangeMs; // quanto a última arrumação levou

    public SketchEditor()
    {
        SetStyle(
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.DrawingBack;
        Cursor = Cursors.Cross;
        TabStop = true;
        _ghostDelay.Tick += (_, _) => GhostAfterPause();
    }

    /// <summary>O desenho mudou por uma ação do usuário.</summary>
    public event EventHandler? Edited;

    /// <summary>Outro desenho passou a ser mostrado sem ser uma edição.</summary>
    public event EventHandler? FloorShown;

    /// <summary>Um aviso sobre o que uma ação fez além do óbvio.</summary>
    public event EventHandler<string>? Notice;

    /// <summary>O zoom ou a posição da tela mudaram.</summary>
    public event EventHandler? ViewChanged;

    /// <summary>O ponteiro andou pelo papel; null quando saiu dele.</summary>
    public event EventHandler<HoverInfo?>? Hovered;

    /// <summary>Desfazer ou refazer trouxe a semente e o arquivo daquele momento.</summary>
    public event EventHandler<EditorContext>? ContextRestored;

    /// <summary>A semente e o arquivo de agora, guardados quando o desfazer precisa devolvê-los.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<EditorContext>? CaptureContext { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public SketchTool Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            UpdateCursor();
            Invalidate();
        }
    }

    /// <summary>O tipo que o pincel de armadilha pinta; null = sorteado entre os marcados.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? TrapKind
    {
        get => _trapKind;
        set
        {
            _trapKind = value;
            Invalidate();
        }
    }

    private string _prop = "bush";

    /// <summary>O que o pincel de plantas e de cidade põe.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string PropId
    {
        get => _prop;
        set
        {
            _prop = value;
            SetGhost(null);
            Invalidate();
        }
    }

    [Browsable(false)]
    public bool HasSize => _sizes.ContainsKey(_tool);

    /// <summary>Em células: largura do corredor desenhado ou da borracha. Cada um lembra a sua.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int BrushSize
    {
        get => _sizes.GetValueOrDefault(_tool, 1);
        set
        {
            if (HasSize) _sizes[_tool] = Math.Clamp(value, 1, MaxBrushSize);
            Invalidate();
        }
    }

    [Browsable(false)]
    public FreeSketch Sketch => _sketch;

    /// <summary>As opções do motor: a prévia recebe exatamente estas.</summary>
    [Browsable(false)]
    public PlacementOptions Placement => _placement;

    /// <summary>As peças como a prévia vai desenhar, arrumadas uma vez por mudança.</summary>
    [Browsable(false)]
    public MapLayout Pieces
    {
        get
        {
            if (_pieces is not null) return _pieces;
            _ = _sketch.Map; // o chão fica fora da conta: o fantasma reaproveita o já calculado
            var watch = Stopwatch.StartNew();
            _pieces = PlacementEngine.Arrange(_sketch, _placement);
            _arrangeMs = watch.Elapsed.TotalMilliseconds;
            return _pieces;
        }
    }

    /// <summary>Troca as opções do motor (semente, sorteadas, parede, baú, portas automáticas).</summary>
    public void UsePlacement(PlacementOptions options)
    {
        var key = CanvasRules.KeyOf(options);
        if (key == _placementKey) return;
        _placement = options;
        _placementKey = key;
        ForgetPieces();
    }

    [Browsable(false)]
    public bool CanUndo => _undo.Count > 0;

    [Browsable(false)]
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Troca o desenho sem registrar no desfazer (usado ao abrir o programa).</summary>
    public void Reset(FreeSketch sketch)
    {
        CancelStroke();
        _resizing = null;
        _lineStart = null;
        ForgetChoice();
        Use(sketch);
        _undo.Clear();
        _redo.Clear();
        ForgetPieces();
        FitView();
        FloorShown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Troca o desenho inteiro; dá para desfazer.</summary>
    /// <param name="previous">
    /// A semente e o arquivo de antes, quando a troca muda um deles: o desfazer devolve os dois juntos.
    /// </param>
    public void Replace(FreeSketch sketch, EditorContext? previous = null)
    {
        CancelStroke();
        if (previous is not null) _lineStart = null; // outro desenho: a linha do Shift não continua nele
        ForgetChoice();
        Remember(new Step(_sketch, previous));
        Use(sketch);
        Changed();
    }

    // Mudanças de tamanho em sequência (setas, roda do mouse) são uma ação só.
    private (FreeSketch Before, FreeSketch Shown)? _resizing;

    /// <summary>
    /// Muda o tamanho do mapa. Enquanto nada mais for mexido, cada tamanho novo parte do desenho de
    /// antes do primeiro: encolher e voltar não perde objetos, e um desfazer só volta tudo.
    /// </summary>
    /// <returns>O desenho de antes da sequência, para se saber o que ficou de fora.</returns>
    public FreeSketch ResizeMap(int width, int height)
    {
        CancelStroke();
        if (_resizing is not { } sequence || !ReferenceEquals(sequence.Shown, _sketch))
        {
            var before = _sketch;
            if (before.Width == width && before.Height == height) return before;
            Replace(before.Resized(width, height));
            _resizing = (before, _sketch);
            return before;
        }

        var original = sequence.Before;
        if (_sketch.Width == width && _sketch.Height == height) return original;
        if (original.Width == width && original.Height == height)
        {
            _undo.RemoveLast(); // voltou ao tamanho de antes: não sobrou nada para desfazer
            _resizing = null;
            Use(original);
        }
        else
        {
            Use(original.Resized(width, height));
            _resizing = (original, _sketch);
        }
        Changed();
        return original;
    }

    public void Undo()
    {
        if (_gesture != Gesture.None || _undo.Last is not { Value: var step }) return;
        _undo.RemoveLast();
        _redo.Push(new Step(_sketch, step.Context is null ? null : CaptureContext?.Invoke()));
        Restore(step);
    }

    public void Redo()
    {
        if (_gesture != Gesture.None || !_redo.TryPop(out var step)) return;
        _undo.AddLast(new Step(_sketch, step.Context is null ? null : CaptureContext?.Invoke()));
        Restore(step);
    }

    private void Restore(Step step)
    {
        _resizing = null;
        Use(step.Sketch);
        // Antes de avisar que mudou: a prévia precisa da semente certa.
        if (step.Context is { } context) ContextRestored?.Invoke(this, context);
        Changed();
    }

    /// <summary>Guarda o estado anterior a uma ação nova; o que fora desfeito não volta mais.</summary>
    private void Remember(Step step)
    {
        _resizing = null; // qualquer outra ação encerra a sequência de tamanhos
        _redo.Clear();
        _undo.AddLast(step);
        if (_undo.Count > MaxUndo) _undo.RemoveFirst();
    }

    /// <summary>Passa a mostrar outro desenho. Com outro tamanho de mapa, a vista volta a ajustar.</summary>
    private void Use(FreeSketch next)
    {
        var resized = next.Width != _sketch.Width || next.Height != _sketch.Height;
        _sketch = next;
        if (resized) FitView();
    }

    private void ForgetPieces()
    {
        _pieces = null;
        _revision++;
        _removal = null;
        SetGhost(null);
        _mapStale = true;
        Invalidate();
    }

    /// <summary>Sobe a cada mudança no desenho (não nas opções).</summary>
    internal int DocumentRevision { get; private set; }

    private void Changed()
    {
        DocumentRevision++;
        ForgetPieces();
        Edited?.Invoke(this, EventArgs.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _ghostDelay.Dispose();
            _terrainMenu?.Dispose();
            _pieceMenu?.Dispose();
            DisposeBitmaps();
            _tagFont?.Dispose();
            _inviteFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
