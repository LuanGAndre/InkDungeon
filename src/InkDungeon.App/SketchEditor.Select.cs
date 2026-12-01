using System.ComponentModel;
using System.Drawing.Drawing2D;
using InkDungeon.Core;
using Point = System.Drawing.Point;

namespace InkDungeon.App;

// A ferramenta Selecionar: mover, girar, redimensionar, tingir, trocar a imagem, duplicar e apagar um objeto.
internal sealed partial class SketchEditor
{
    internal const string RotateText = "Girar 90°";
    internal const string DuplicateText = "Duplicar (Ctrl+D)";
    internal const string DeleteText = "Excluir (Delete)";
    internal const string NextImageText = "Trocar imagem";
    internal const string ColorText = "Cor";
    internal const string OpacityText = "Opacidade";
    internal const string NaturalText = "Tamanho e cor originais";

    private const double RotateStep = 15;
    private const double SizeStep = 0.1;
    private const float HandleRadius = 6;      // lógico
    private const double HandleReach = 0.7;    // quanto a alça de giro fica acima da peça, em quadrados

    private static readonly (string Name, string? Tint)[] Tints =
    [
        ("Cor da arte", null), ("Vermelho", "#E0736A"), ("Laranja", "#E8A25C"), ("Dourado", "#E8CE6A"),
        ("Verde", "#8FCB7E"), ("Azul", "#7FA8E8"), ("Roxo", "#B890E0"), ("Escurecido", "#808080"),
    ];

    private enum Grip { Move, Turn, Scale }

    private SketchItem? _selected;
    private Grip _grip;
    private SketchItem? _gripStart;
    private Vec2 _gripFrom;
    private ContextMenuStrip? _pieceMenu;

    /// <summary>O objeto escolhido; null se nenhum (ou se ele saiu do desenho).</summary>
    [Browsable(false)]
    public SketchItem? Selected =>
        _selected is { } item && _sketch.Items.Any(i => ReferenceEquals(i, item)) ? item : null;

    private Piece? SelectedPiece => Selected is { } item
        ? Pieces.Pieces.FirstOrDefault(p => p.Sources.Any(s => ReferenceEquals(s, item)))
        : null;

    private SketchItem? ItemAt(Vec2 at)
    {
        if (CanvasRules.PieceUnder(Pieces, _sketch.Map, at) is not { Sources.Count: > 0 } piece) return null;
        // Numa cerca ou num tesouro, a peça é feita de vários: vale o mais perto do clique.
        return piece.Sources.MinBy(s => Vec2.Distance(new Vec2(s.X, s.Y), at));
    }

    // As alças só existem em móveis: são os que têm tamanho e giro livres.
    private (Vec2 Center, Vec2 Turn, Vec2 Scale, Vec2[] Corners)? Handles()
    {
        if (SelectedPiece is not DecorPiece piece) return null;
        var center = piece.Center;
        Vec2 Corner(double x, double y) => center + new Vec2(x * piece.Width / 2, y * piece.Height / 2).Rotate(piece.AngleDeg);
        var turn = center + new Vec2(0, -piece.Height / 2 - HandleReach).Rotate(piece.AngleDeg);
        return (center, turn, Corner(1, 1), [Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1)]);
    }

    private bool OnHandle(Vec2 handle, Point at)
    {
        var spot = ToScreen(handle.X, handle.Y);
        var reach = LogicalToDeviceUnits((int)HandleRadius) + 3;
        return Math.Abs(spot.X - at.X) <= reach && Math.Abs(spot.Y - at.Y) <= reach;
    }

    // Botão esquerdo com a ferramenta Selecionar: uma alça da escolhida, ou o objeto sob o ponteiro.
    private void SelectDown(Point location, Vec2 at)
    {
        var handles = Handles();
        if (handles is { } h && OnHandle(h.Turn, location)) _grip = Grip.Turn;
        else if (handles is { } k && OnHandle(k.Scale, location)) _grip = Grip.Scale;
        else
        {
            _selected = ItemAt(at);
            _grip = Grip.Move;
        }
        if (Selected is not { } item)
        {
            Invalidate();
            return;
        }
        _gesture = Gesture.Select;
        _gripStart = item;
        _gripFrom = at;
        Invalidate();
    }

    private void SelectDrag(Vec2 at)
    {
        if (Selected is not { } current || _gripStart is not { } start) return;
        if (Vec2.Distance(at, _gripFrom) < 0.05 && ReferenceEquals(current, start)) return; // foi só um clique

        // A conta parte sempre do começo do arraste, com a peça como ela estava à vista.
        var pinned = _pinned ??= Pinned(current);
        SketchItem next;
        switch (_grip)
        {
            case Grip.Move:
                next = pinned with { X = pinned.X + at.X - _gripFrom.X, Y = pinned.Y + at.Y - _gripFrom.Y };
                break;
            case Grip.Turn:
                var degrees = (at - new Vec2(pinned.X, pinned.Y)).AngleDeg + 90;
                if (ShiftHeld) degrees = Math.Round(degrees / RotateStep) * RotateStep;
                next = pinned with { Angle = Normalize(degrees) };
                break;
            default:
                var middle = new Vec2(pinned.X, pinned.Y);
                var ratio = Vec2.Distance(at, middle) / Math.Max(0.1, Vec2.Distance(_gripFrom, middle));
                next = pinned with { Size = ClampSize(pinned.Scaled * ratio) };
                break;
        }
        Swap(current, next);
    }

    private SketchItem? _pinned;

    // O que o programa decidiu (lugar encostado, giro, imagem sorteada) passa a ser do objeto antes de mexer
    // nele, para ele não pular nem trocar de imagem ao sair do lugar.
    private SketchItem Pinned(SketchItem item) =>
        SelectedPiece is DecorPiece piece ? piece.Pinned() : item;

    private bool Swap(SketchItem old, SketchItem next)
    {
        if (!_sketch.Replace(old, next)) return false;
        _selected = next;
        _changedInGesture = true;
        ForgetPieces();
        return true;
    }

    /// <summary>Uma mudança de uma vez (teclado, roda ou menu), com o próprio passo no desfazer.</summary>
    private void Edit(Func<SketchItem, SketchItem> change)
    {
        if (_gesture != Gesture.None || Selected is not { } item) return;
        var before = _sketch.Clone();
        if (!_sketch.Replace(item, change(Pinned(item)))) return;
        _selected = _sketch.Items.First(i => !before.Items.Any(b => ReferenceEquals(b, i)));
        Remember(new Step(before, null));
        Changed();
    }

    private static double ClampSize(double size) =>
        Math.Round(Math.Clamp(size, SketchItem.MinSize, SketchItem.MaxSize), 2);

    private static double Normalize(double degrees) => Math.IEEERemainder(degrees, 360);

    internal void RotateSelected(double degrees) =>
        Edit(item => item with { Angle = Normalize((item.Angle ?? 0) + degrees) });

    internal void ResizeSelected(double step) => Edit(item => item with { Size = ClampSize(item.Scaled + step) });

    internal void DuplicateSelected()
    {
        if (_gesture != Gesture.None || Selected is not { } item) return;
        var copy = Pinned(item) with { X = Math.Min(item.X + 0.6, _sketch.Width - 1), Y = Math.Min(item.Y + 0.6, _sketch.Height - 1) };
        var before = _sketch.Clone();
        if (!_sketch.AddItem(copy))
        {
            Notice?.Invoke(this, "Não há chão ao lado para a cópia.");
            return;
        }
        _selected = _sketch.Items[^1]; // o desenho guarda a sua própria versão do item
        Remember(new Step(before, null));
        Changed();
    }

    internal void DeleteSelected()
    {
        if (_gesture != Gesture.None || Selected is not { } item) return;
        var before = _sketch.Clone();
        if (!_sketch.Remove([item])) return;
        _selected = null;
        Remember(new Step(before, null));
        Changed();
    }

    /// <summary>As teclas da ferramenta Selecionar. True se a tecla era dela.</summary>
    private bool SelectKey(KeyEventArgs e)
    {
        if (_tool != SketchTool.Select || Selected is null) return false;
        var step = e.Shift ? 1 : RotateStep;
        switch (e.KeyCode)
        {
            case Keys.Delete or Keys.Back: DeleteSelected(); break;
            case Keys.D when e.Control: DuplicateSelected(); break;
            case Keys.Oemcomma: RotateSelected(-step); break;
            case Keys.OemPeriod: RotateSelected(step); break;
            default: return false;
        }
        e.SuppressKeyPress = true;
        return true;
    }

    private void ShowPieceMenu(Point where)
    {
        if (Selected is not { } item) return;
        _pieceMenu?.Dispose();
        _pieceMenu = Menus.New();

        if (item.Type == Tile.Decor)
        {
            Menus.Add(_pieceMenu.Items, RotateText, () => RotateSelected(90));
            Menus.Add(_pieceMenu.Items, "Maior (])", () => ResizeSelected(SizeStep * 2));
            Menus.Add(_pieceMenu.Items, "Menor ([)", () => ResizeSelected(-SizeStep * 2));
            var images = MapCatalog.ImageCount(item.Prop);
            if (images > 1)
                Menus.Add(_pieceMenu.Items, NextImageText,
                    () => Edit(i => i with { Variant = ((i.Variant ?? 0) + 1) % images }));
            var colors = Menus.Sub(_pieceMenu.Items, ColorText);
            foreach (var (name, tint) in Tints)
                Menus.Add(colors.DropDownItems, name, () => Edit(i => i with { Tint = tint }));
            Menus.Add(colors.DropDownItems, "Outra cor…", () =>
            {
                using var dialog = new ColorDialog { FullOpen = true };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var c = dialog.Color;
                Edit(i => i with { Tint = $"#{c.R:X2}{c.G:X2}{c.B:X2}" });
            });
            var opacity = Menus.Sub(_pieceMenu.Items, OpacityText);
            foreach (var percent in new[] { 100, 75, 50, 25 })
                Menus.Add(opacity.DropDownItems, $"{percent}%",
                    () => Edit(i => i with { Opacity = percent == 100 ? null : percent / 100.0 }));
            Menus.Add(_pieceMenu.Items, NaturalText,
                () => Edit(i => i with { Size = null, Tint = null, Opacity = null }));
            Menus.Add(_pieceMenu.Items, DuplicateText, DuplicateSelected);
            _pieceMenu.Items.Add(new ToolStripSeparator());
        }
        AddLayerMenu(_pieceMenu, item);
        Menus.Add(_pieceMenu.Items, DeleteText, DeleteSelected);

        if (OpenMenu is { } open) open(_pieceMenu, where);
        else _pieceMenu.Show(this, where);
    }

    partial void AddLayerMenu(ContextMenuStrip menu, SketchItem item);

    private void DrawSelection(Graphics g)
    {
        if (_tool != SketchTool.Select || Selected is not { } item) return;
        var radius = (float)LogicalToDeviceUnits((int)HandleRadius);
        using var line = new Pen(Color.FromArgb(40, 120, 220), 2) { DashStyle = DashStyle.Dash };
        using var fill = new SolidBrush(Color.White);
        using var edge = new Pen(Color.FromArgb(40, 120, 220), 2);

        void Knob(Vec2 at)
        {
            var spot = ToScreen(at.X, at.Y);
            g.FillEllipse(fill, spot.X - radius, spot.Y - radius, radius * 2, radius * 2);
            g.DrawEllipse(edge, spot.X - radius, spot.Y - radius, radius * 2, radius * 2);
        }

        if (Handles() is { } h)
        {
            var corners = h.Corners.Select(c => ToScreen(c.X, c.Y)).ToArray();
            g.DrawPolygon(line, corners);
            var top = ToScreen((h.Corners[0].X + h.Corners[1].X) / 2, (h.Corners[0].Y + h.Corners[1].Y) / 2);
            g.DrawLine(line, top, ToScreen(h.Turn.X, h.Turn.Y));
            Knob(h.Turn);
            Knob(h.Scale);
            return;
        }
        var middle = ToScreen(item.X, item.Y);
        var reach = PixelsPerSquare * 0.7f;
        g.DrawEllipse(line, middle.X - reach, middle.Y - reach, reach * 2, reach * 2);
    }
}
