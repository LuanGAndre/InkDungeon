using InkDungeon.Core;
using Point = System.Drawing.Point;

namespace InkDungeon.App;

// Mouse e teclado: traços, carimbos, o botão direito, o fantasma do pincel e o que o direito apagaria.
internal sealed partial class SketchEditor
{
    private const double TrapSpacing = 1.0;   // arrastando, uma armadilha a cada tanto
    private const double PointSpacing = 0.12; // pontos mais juntos que isto não acrescentam nada
    private const double SweepStep = 0.15;    // o arraste que apaga confere o caminho a cada tanto
    private const double SweepSpacing = 0.35; // depois de apagar, anda isto antes de apagar de novo
    private const double SlowArrangeMs = 40;  // em mapas pesados o fantasma espera o mouse parar

    private enum Gesture
    {
        None,

        /// <summary>Desenhando ou apagando chão com o botão esquerdo.</summary>
        Floor,

        /// <summary>Movendo, girando ou redimensionando o objeto escolhido.</summary>
        Select,

        /// <summary>Movendo um texto ou uma luz.</summary>
        Mark,

        /// <summary>Pondo objetos com o botão esquerdo.</summary>
        Stamp,

        /// <summary>Botão direito num lugar vazio: ainda pode ser um clique.</summary>
        RightPending,

        /// <summary>Arraste do botão direito apagando chão.</summary>
        EraseFloor,

        /// <summary>Botão direito apagando os objetos por onde passa.</summary>
        Sweep,
    }

    private Gesture _gesture;
    private SketchTool _gestureTool;
    private MouseButtons _gestureButton;
    private FreeSketch? _before;
    private FreeSketch? _moveBase; // arrastando a entrada ou a saída: o desenho de antes, para só movê-la
    private bool _changedInGesture;
    private SketchItem? _clickOnly; // o primeiro carimbo em cima de algo, à espera de saber se é um clique
    private readonly List<StrokePoint> _stroke = [];
    private StrokePoint _lastStamp;
    private int _dragStroke;
    private Vec2 _sweepFrom;
    private Vec2? _lastRemoval;

    private Point _pointer;
    private bool _hovering;
    private Point? _panFrom;
    private bool _spaceHeld;

    // O que o ponteiro aponta, recalculado quando ele anda, o desenho muda ou o pincel muda.
    private RemovalTarget? _removal;
    private Ghost? _ghost;
    private Vec2 _ghostAt;
    private (int Revision, SketchTool Tool, string? Kind)? _ghostKey;
    private readonly System.Windows.Forms.Timer _ghostDelay = new() { Interval = 110 };

    /// <summary>As teclas seguradas; os testes põem as deles.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<Keys> HeldKeys { get; set; } = () => ModifierKeys;

    private bool ShiftHeld => (HeldKeys() & Keys.Shift) != 0;

    private bool FreeShape => ShiftHeld;

    // Onde o último traço terminou: Shift e um clique ligam dali até o clique, como no Photoshop.
    private StrokePoint? _lineStart;

    /// <summary>A largura do pincel mudou pelo próprio desenho (Ctrl e a roda, ou as teclas [ e ]).</summary>
    public event EventHandler<int>? BrushSizeStepped;

    /// <summary>Um passo na largura do pincel ou da borracha. Não muda no meio de um traço.</summary>
    internal void StepBrush(int step)
    {
        if (_tool == SketchTool.Select)
        {
            ResizeSelected(step * SizeStep);
            return;
        }
        if (Marking)
        {
            StepMark(step);
            return;
        }

        if (!HasSize || _gesture != Gesture.None) return;
        BrushSize += step;
        BrushSizeStepped?.Invoke(this, BrushSize);
    }

    /// <summary>Um traço de chão, que o Shift pode endireitar.</summary>
    private bool PaintingLine => _gesture == Gesture.Floor && !CanvasRules.IsFigure(_gestureTool);

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (e.KeyChar is not ('[' or ']')) return; // pelo caractere: vale em qualquer teclado
        StepBrush(e.KeyChar == ']' ? 1 : -1);
        e.Handled = true;
    }

    /// <summary>Há um traço em andamento.</summary>
    internal bool Drawing => _gesture != Gesture.None;

    internal Ghost? CurrentGhost => _ghost;

    internal RemovalTarget? CurrentRemoval => _removal;

    private bool ShowsHover =>
        _hovering && _gesture == Gesture.None && _panFrom is null && !_spaceHeld && _tool != SketchTool.Pan;

    private double EraserSize => _sizes[SketchTool.Erase];

    /// <summary>O nome do que está sob o ponto; null se for só chão ou rocha.</summary>
    internal string? NameAt(StrokePoint at) => CanvasRules.PieceUnder(Pieces, _sketch.Map, at)?.Name;

    // ---------- Mouse ----------

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_gesture != Gesture.None) return;
        // Mover a tela: botão do meio, ou o esquerdo com Espaço ou com a ferramenta Mover.
        if (e.Button == MouseButtons.Middle ||
            (e.Button == MouseButtons.Left && (_spaceHeld || _tool == SketchTool.Pan)))
        {
            _panFrom = e.Location;
            UpdateCursor();
            return;
        }
        if (_panFrom is not null || _tool == SketchTool.Pan) return;
        if (e.Button is not (MouseButtons.Left or MouseButtons.Right) || !OnPaper(e.Location)) return;

        _pointer = e.Location;
        _hovering = true;
        var at = ToSketch(e.Location);
        _before = _sketch.Clone();
        _gestureTool = _tool;
        _gestureButton = e.Button;
        _changedInGesture = false;
        _lastRemoval = null;
        _stroke.Clear();
        _stroke.Add(at);
        _removal = null;
        // Com um fantasma à vista ali, o clique faz exatamente o que ele mostra: o tipo sorteado muda
        // de um ponto para outro a menos de GhostStep, que é o que o fantasma espera para ser refeito.
        var shown = _ghost is { } seen && _ghostKey == (_revision, _tool, _trapKind) &&
                    Vec2.Distance(at, _ghostAt) < CanvasRules.GhostStep
            ? new StrokePoint(seen.Item.X, seen.Item.Y)
            : (StrokePoint?)null;
        SetGhost(null);

        if (_gestureTool is SketchTool.Text or SketchTool.Light)
        {
            if (e.Button == MouseButtons.Left)
            {
                MarkDown(at);
                if (_gesture == Gesture.None) _before = null;
                return;
            }
            _before = null;
            _mark = MarkAt(at);
            Invalidate();
            ShowMarkMenu(e.Location);
            return;
        }

        if (_gestureTool == SketchTool.Select)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pinned = null;
                SelectDown(e.Location, at);
                if (_gesture == Gesture.None) _before = null;
                return;
            }
            if (ItemAt(at) is { } under)
            {
                _selected = under;
                _before = null;
                Invalidate();
                ShowPieceMenu(e.Location);
                return;
            }
        }

        if (e.Button == MouseButtons.Right)
        {
            // O botão direito apaga primeiro os objetos; o chão, só arrastando num lugar vazio.
            if (CanvasRules.RemovalAt(Pieces, _sketch.Map, at) is null) _gesture = Gesture.RightPending;
            else
            {
                _gesture = Gesture.Sweep;
                _sweepFrom = at;
                SweepAt(at);
            }
        }
        else if (CanvasRules.ObjectFor(_gestureTool) is null) _gesture = Gesture.Floor;
        else
        {
            _gesture = Gesture.Stamp;
            _dragStroke = _sketch.NextStroke(); // um arraste inteiro tem um número só: as cercas dependem disso
            _moveBase = _gestureTool is SketchTool.Entrance or SketchTool.Exit ? _sketch.CloneWithSharedFloor() : null;
            _lastStamp = shown ?? at;
            Stamp(_lastStamp, first: true);
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // O botão foi solto sem aviso (outra janela apareceu no meio): o gesto termina aqui.
        if (_gesture != Gesture.None && (e.Button & _gestureButton) == 0) FinishGesture(e.Location);
        if (_panFrom is not null && e.Button == MouseButtons.None)
        {
            _panFrom = null;
            UpdateCursor();
        }

        _pointer = e.Location;
        _hovering = OnPaper(e.Location);
        if (_panFrom is { } from)
        {
            _panFrom = e.Location;
            PanBy(e.X - from.X, e.Y - from.Y);
            return;
        }

        var at = ToSketch(e.Location);
        if (_gesture != Gesture.None) Drag(at);
        Hovered?.Invoke(this, _hovering ? new HoverInfo(at.X, at.Y, Drawing ? null : NameAt(at)) : null);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_panFrom is not null && e.Button is MouseButtons.Middle or MouseButtons.Left)
        {
            _panFrom = null;
            UpdateCursor();
            Invalidate();
            return;
        }
        if (_gesture != Gesture.None && e.Button == _gestureButton) FinishGesture(e.Location);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        if ((HeldKeys() & Keys.Control) != 0)
        {
            if (e.Delta != 0) StepBrush(Math.Sign(e.Delta));
            Invalidate();
            return;
        }
        if (_tool == SketchTool.Select && (HeldKeys() & Keys.Alt) != 0)
        {
            if (e.Delta != 0) RotateSelected(Math.Sign(e.Delta) * RotateStep);
            return;
        }
        ZoomAt(e.Delta > 0 ? 1.2 : 1 / 1.2, e.Location);
    }

    // Com o foco aqui, Espaço e as setas movem a tela. Não rouba o foco de quem está digitando.
    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        var form = FindForm();
        if (form is null || Form.ActiveForm != form || Shortcuts.KeepsFocusOnHover(Shortcuts.Focused(form))) return;
        Focus();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovering = false;
        Hovered?.Invoke(this, null);
        Invalidate();
    }

    // ---------- Gestos ----------

    private void Drag(StrokePoint at)
    {
        var moved = Vec2.Distance(at, _stroke[^1]) >= PointSpacing;
        if (PaintingLine && ShiftHeld && Vec2.Distance(at, _stroke[0]) >= PointSpacing)
        {
            // Arrastando com Shift sai uma reta deitada ou em pé, a partir de onde o botão desceu.
            var start = _stroke[0];
            var flat = Math.Abs(at.X - start.X) >= Math.Abs(at.Y - start.Y);
            _stroke.RemoveRange(1, _stroke.Count - 1);
            _stroke.Add(flat ? new StrokePoint(at.X, start.Y) : new StrokePoint(start.X, at.Y));
            return;
        }
        if (moved) _stroke.Add(at);
        switch (_gesture)
        {
            case Gesture.Stamp when moved:
                if (_gestureTool is SketchTool.Entrance or SketchTool.Exit) Stamp(at, first: false);
                else if (_gestureTool is SketchTool.Trap or SketchTool.Prop) StampAlong(at);
                break;
            case Gesture.RightPending when Vec2.Distance(_stroke[0], at) > CanvasRules.DragThreshold:
                if (CanvasRules.RightDragErasesFloor(_gestureTool))
                {
                    _gesture = Gesture.EraseFloor;
                    break;
                }
                _gesture = Gesture.Sweep;
                _sweepFrom = _stroke[0];
                SweepTo(at);
                break;
            case Gesture.Sweep:
                SweepTo(at);
                break;
            case Gesture.Select:
                SelectDrag(at);
                break;
            case Gesture.Mark:
                MarkDrag(at);
                break;
        }
    }

    private void FinishGesture(Point location)
    {
        var last = ToSketch(location);
        Drag(last); // o último trecho também conta
        var straight = PaintingLine && ShiftHeld;
        if (!straight && last != _stroke[^1]) _stroke.Add(last);
        if (straight && _lineStart is { } from && Vec2.Distance(last, _stroke[0]) < PointSpacing)
        {
            var to = _stroke[0];
            _stroke.Clear();
            _stroke.Add(from);
            _stroke.Add(to);
        }
        if (PaintingLine) _lineStart = _stroke[^1];

        var changed = false;
        Vec2? menuAt = null;
        switch (_gesture)
        {
            case Gesture.Floor when _gestureTool == SketchTool.Erase:
            case Gesture.EraseFloor:
                changed = _sketch.Erase(_stroke, EraserSize);
                break;
            case Gesture.Floor when CanvasRules.IsFigure(_gestureTool):
                changed = _sketch.AddFigure(_stroke[0], last, _gestureTool == SketchTool.Circle, FreeShape);
                break;
            case Gesture.Floor when _gestureTool == SketchTool.Street:
                changed = _sketch.PaintStreet(_stroke, _sizes[_gestureTool]);
                if (!changed)
                    Notice?.Invoke(this, "A rua só aparece sobre o chão de fora: pinte-o antes com o pincel Corredor.");
                break;
            case Gesture.Floor when _gestureTool == SketchTool.Wall:
                changed = _sketch.PaintWall(_stroke);
                break;
            case Gesture.Floor:
                changed = _sketch.PaintStroke(_stroke, _sizes[_gestureTool], CanvasRules.BrushKind(_gestureTool));
                break;
            case Gesture.RightPending when _gestureTool == SketchTool.Erase:
                changed = _sketch.Erase([_stroke[0]], EraserSize); // com a borracha, o clique apaga o chão
                break;
            case Gesture.RightPending when _sketch.IsFloor(_stroke[0].X, _stroke[0].Y):
                menuAt = _stroke[0]; // um clique no chão livre: as opções daquela área
                break;
            case Gesture.Select or Gesture.Mark:
                changed = _changedInGesture;
                break;
            case Gesture.Stamp or Gesture.Sweep:
                // Foi um clique em cima de uma porta, um baú ou um móvel: agora sim ele troca.
                if (_clickOnly is { } click && _sketch.Place(click))
                {
                    _changedInGesture = true;
                    ForgetPieces();
                }
                changed = _changedInGesture;
                break;
        }

        var before = _before!;
        EndGesture();
        if (changed)
        {
            Remember(new Step(before, null));
            Changed();
        }
        else Invalidate();
        if (menuAt is { } spot) ShowTerrainMenu(spot, location);
    }

    private void EndGesture()
    {
        _gesture = Gesture.None;
        _before = null;
        _moveBase = null;
        _clickOnly = null;
        _stroke.Clear();
    }

    /// <summary>Esc: desiste do traço em andamento.</summary>
    public void CancelStroke()
    {
        if (_gesture == Gesture.None) return;
        _sketch = _before!;
        EndGesture();
        ForgetPieces();
    }

    private void Stamp(StrokePoint at, bool first)
    {
        if (_moveBase is { } start)
        {
            // Entrada e saída só mudam de lugar: cada passo parte do desenho de antes do arraste, para
            // não levar junto o que o arraste atravessar.
            var moved = start.CloneWithSharedFloor();
            if (CanvasRules.Candidate(moved, _gestureTool, null, at, _dragStroke) is not { } stairs) return;
            _changedInGesture = moved.Place(stairs);
            _sketch = moved;
            ForgetPieces();
            return;
        }

        if (CanvasRules.Candidate(_sketch, _gestureTool, _trapKind, at, _dragStroke, _prop) is not { } item) return;
        if (CanvasRules.DragWouldCover(_sketch, item))
        {
            // No primeiro carimbo ainda não se sabe se é clique ou arraste: só o clique troca o que está ali.
            if (first) _clickOnly = item;
            return;
        }
        if (!_sketch.Place(item)) return;
        _changedInGesture = true;
        ForgetPieces();
    }

    /// <summary>
    /// Carimba a intervalos iguais até o ponteiro. Um mouse rápido pula longe, e sem os pontos
    /// do meio a trilha ficaria com falhas em vez de virar uma área só.
    /// </summary>
    private void StampAlong(StrokePoint to)
    {
        while (true)
        {
            double dx = to.X - _lastStamp.X, dy = to.Y - _lastStamp.Y;
            var distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < TrapSpacing) return;
            _clickOnly = null; // virou arraste: o que estava sob o começo dele fica
            _lastStamp = new StrokePoint(
                _lastStamp.X + dx / distance * TrapSpacing, _lastStamp.Y + dy / distance * TrapSpacing);
            Stamp(_lastStamp, first: false);
        }
    }

    private void SweepTo(Vec2 to)
    {
        var steps = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(_sweepFrom, to) / SweepStep));
        for (var k = 1; k <= steps; k++) SweepAt(Vec2.Lerp(_sweepFrom, to, (double)k / steps));
        _sweepFrom = to;
    }

    private void SweepAt(Vec2 at)
    {
        // Um clique tira uma coisa só; para tirar a próxima, o arraste precisa andar um pouco.
        if (_lastRemoval is { } last && Vec2.Distance(last, at) < SweepSpacing) return;
        var before = Pieces;
        if (CanvasRules.RemovalAt(before, _sketch.Map, at) is not { } target ||
            !CanvasRules.Remove(_sketch, target)) return;
        if (target.Piece is DoorPiece { Automatic: false } door &&
            CanvasRules.SuppressReturningDoor(_sketch, before, door, _placement))
            Notice?.Invoke(this, "Porta tirada. A automática não volta ali (Ctrl+Z desfaz).");
        _lastRemoval = at;
        _changedInGesture = true;
        ForgetPieces();
    }

    // ---------- Fantasma e destaque ----------

    /// <summary>
    /// O que o botão direito apagaria sob o ponteiro e, num pincel de objeto, o fantasma de como
    /// ficaria. As peças só são arrumadas de novo quando o mouse anda 0,1 quadrado ou algo muda.
    /// </summary>
    private void UpdateHover()
    {
        if (!ShowsHover)
        {
            _removal = null;
            SetGhost(null);
            return;
        }

        Vec2 at = ToSketch(_pointer);
        _removal = _tool == SketchTool.Select || Marking ? null : CanvasRules.RemovalAt(Pieces, _sketch.Map, at);
        if (CanvasRules.ObjectFor(_tool) is null)
        {
            SetGhost(null);
            return;
        }

        var key = (_revision, _tool, _trapKind);
        if (_ghostKey == key && Vec2.Distance(at, _ghostAt) < CanvasRules.GhostStep) return;
        if (_arrangeMs > SlowArrangeMs)
        {
            // Um fantasma atrasado pode ficar um pouco para trás; o da sorteada não, porque ali ao
            // lado o tipo já é outro e ele prometeria o que o clique não faz.
            var random = _tool == SketchTool.Trap && _trapKind is null;
            var stale = random ? CanvasRules.GhostStep : 0.6;
            if (_ghostKey != key || Vec2.Distance(at, _ghostAt) >= stale) SetGhost(null);
            _ghostDelay.Stop();
            _ghostDelay.Start();
            return;
        }
        ComputeGhost(at);
    }

    private void GhostAfterPause()
    {
        _ghostDelay.Stop();
        if (!ShowsHover || CanvasRules.ObjectFor(_tool) is null) return;
        ComputeGhost(ToSketch(_pointer));
        Invalidate();
    }

    private void ComputeGhost(Vec2 at)
    {
        var candidate = CanvasRules.Candidate(
            _sketch, _tool, _trapKind, at.ToStrokePoint(), _sketch.NextStroke(), _prop);
        SetGhost(candidate is null ? null : CanvasRules.GhostFor(_sketch, Pieces, candidate, _placement));
        _ghostKey = (_revision, _tool, _trapKind);
        _ghostAt = at;
    }

    private void SetGhost(Ghost? ghost)
    {
        if (ghost is null) _ghostKey = null;
        if (ReferenceEquals(ghost, _ghost)) return;
        // As peças que o fantasma mostra refeitas ficam esmaecidas no desenho de baixo.
        var faded = ghost is { Superseded.Count: > 0 }
            ? new HashSet<Piece>(ghost.Superseded, ReferenceEqualityComparer.Instance)
            : null;
        // Passando o mouse por ali, quase sempre são as mesmas peças: aí o desenho não é repintado.
        if (!SamePieces(faded, _fadedPieces)) _mapStale = true;
        _fadedPieces = faded;
        _ghost = ghost;
    }

    private static bool SamePieces(HashSet<Piece>? a, HashSet<Piece>? b) =>
        a is null ? b is null : b is not null && a.SetEquals(b);

    // ---------- Teclado ----------

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Escape or Keys.Space or Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Delete
        || base.IsInputKey(keyData);

    /// <summary>Esc desiste do traço; Espaço segura a mão de mover; setas andam e Home ajusta.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (SelectKey(e) || MarkKey(e)) return;
        var step = LogicalToDeviceUnits(e.Shift ? 160 : 40);
        switch (e.KeyCode)
        {
            case Keys.Space:
                if (_gesture == Gesture.None) _spaceHeld = true;
                UpdateCursor();
                Invalidate();
                return;
            case Keys.Left: PanBy(step, 0); return;
            case Keys.Right: PanBy(-step, 0); return;
            case Keys.Up: PanBy(0, step); return;
            case Keys.Down: PanBy(0, -step); return;
            case Keys.Home: FitView(); return;
            case Keys.Escape: CancelStroke(); return;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode != Keys.Space) return;
        _spaceHeld = false;
        UpdateCursor();
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _spaceHeld = false;
        _panFrom = null;
        UpdateCursor();
    }

    private void UpdateCursor() =>
        Cursor = _panFrom is not null || _spaceHeld || _tool == SketchTool.Pan ? Cursors.SizeAll : Cursors.Cross;
}
