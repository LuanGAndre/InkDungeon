using System.ComponentModel;
using System.Drawing.Drawing2D;
using InkDungeon.Core;
using Point = System.Drawing.Point;

namespace InkDungeon.App;

// Camadas, textos, luzes e o clima do mapa.
internal sealed partial class SketchEditor
{
    internal const string LayerText = "Camada";
    internal const string BaseLayerText = "Base (sempre aparece)";
    internal const string NewLayerText = "Nova camada…";
    internal const string EditLabelText = "Editar o texto…";
    internal const string RemoveMarkText = "Excluir";

    private static readonly (string Name, string Color)[] LabelColors =
    [
        ("Creme", "#F4ECD8"), ("Branco", "#FFFFFF"), ("Dourado", "#F0C75E"), ("Vermelho", "#E8705F"),
        ("Verde", "#9AD17F"), ("Azul", "#8FC1F0"),
    ];

    private static readonly (string Name, string Color)[] LightColors =
    [
        ("Fogo", "#FFB45A"), ("Vela", "#FFD08A"), ("Branca", "#FFF4DC"), ("Luar", "#8FB4FF"),
        ("Verde", "#7DF09A"), ("Roxa", "#C58CFF"), ("Vermelha", "#FF6A55"),
    ];

    private object? _mark;          // o texto (MapLabel) ou a luz (MapLight) escolhido
    private object? _markStart;
    private Vec2 _markFrom;

    /// <summary>Pede um texto ao usuário (título, texto de agora); null = desistiu. Os testes põem o deles.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<string, string, string?>? AskText { get; set; }

    private string? Ask(string title, string text) => (AskText ?? ((t, v) => TextPrompt.Show(this, t, v)))(title, text);

    private bool Marking => _tool is SketchTool.Text or SketchTool.Light;

    /// <summary>Uma mudança de uma vez no desenho, com o próprio passo no desfazer.</summary>
    private bool Do(Func<FreeSketch, bool> change)
    {
        if (_gesture != Gesture.None) return false;
        var before = _sketch.Clone();
        if (!change(_sketch)) return false;
        Remember(new Step(before, null));
        Changed();
        return true;
    }

    /// <summary>Esquece o que estava escolhido (ao trocar de desenho).</summary>
    private void ForgetChoice() => (_selected, _mark) = (null, null);

    // ---------- Clima e camadas ----------

    public void SetLighting(MapLighting lighting) => Do(s =>
    {
        if (s.Lighting == lighting) return false;
        s.Lighting = lighting;
        return true;
    });

    /// <summary>Troca o andar à vista, acrescenta ou tira um: o prédio inteiro é um passo do desfazer.</summary>
    public void ChangeFloor(Func<FreeSketch, FreeSketch> change)
    {
        if (_gesture != Gesture.None) return;
        var next = change(_sketch);
        if (!ReferenceEquals(next, _sketch)) Replace(next);
    }

    public void SetHexGrid(bool hex) => Do(s =>
    {
        if (s.HexGrid == hex) return false;
        s.HexGrid = hex;
        return true;
    });

    public void ShowLayer(string layer, bool shown)
    {
        _selected = null;
        Do(s => s.ShowLayer(layer, shown));
    }

    private string? AskLayer() => Ask("Nome da camada nova", "") is { } name && name.Trim() is { Length: > 0 } clean
        ? clean
        : null;

    // O submenu "Camada": a base, as que já existem e uma nova.
    private void AddLayerChoices(ContextMenuStrip menu, string? current, Action<string?> move)
    {
        var layers = Menus.Sub(menu.Items, LayerText).DropDownItems;
        Menus.Add(layers, BaseLayerText, () => move(null)).Checked = current is null;
        foreach (var name in _sketch.Layers)
            Menus.Add(layers, name, () => move(name)).Checked = name == current;
        Menus.Add(layers, NewLayerText, () =>
        {
            if (AskLayer() is { } name) move(name);
        });
    }

    partial void AddLayerMenu(ContextMenuStrip menu, SketchItem item) =>
        AddLayerChoices(menu, item.Layer, name => Edit(i => i with { Layer = name }));

    // ---------- Textos e luzes ----------

    private (double X, double Y) Spot(object mark) =>
        mark is MapLabel label ? (label.X, label.Y) : (((MapLight)mark).X, ((MapLight)mark).Y);

    private object? Chosen =>
        _mark is { } mark && (_sketch.Labels.Any(l => ReferenceEquals(l, mark)) ||
                              _sketch.Lights.Any(l => ReferenceEquals(l, mark)))
            ? mark
            : null;

    private object? MarkAt(Vec2 at)
    {
        if (_gestureTool == SketchTool.Light)
            return _sketch.Lights.LastOrDefault(l =>
                _sketch.IsLayerShown(l.Layer) && Vec2.Distance(new Vec2(l.X, l.Y), at) <= 0.6);
        return _sketch.Labels.LastOrDefault(l =>
            _sketch.IsLayerShown(l.Layer) &&
            Math.Abs(at.X - l.X) <= Math.Max(0.6, l.Text.Length * l.Size * 0.3) &&
            Math.Abs(at.Y - l.Y) <= Math.Max(0.5, l.Size * 0.7));
    }

    private void MarkDown(Vec2 at)
    {
        _mark = MarkAt(at);
        if (_mark is null)
        {
            if (_gestureTool == SketchTool.Light)
            {
                var light = new MapLight(Math.Round(at.X, 2), Math.Round(at.Y, 2));
                if (Do(s => s.AddLight(light))) _mark = light;
            }
            else if (Ask("Texto no mapa", "") is { } text)
            {
                var label = new MapLabel(Math.Round(at.X, 2), Math.Round(at.Y, 2), text.Trim());
                if (Do(s => s.AddLabel(label))) _mark = _sketch.Labels[^1];
            }
            Invalidate();
            return;
        }
        _gesture = Gesture.Mark;
        _markStart = _mark;
        _markFrom = at;
        Invalidate();
    }

    private void MarkDrag(Vec2 at)
    {
        if (Chosen is not { } current || _markStart is not { } start) return;
        if (Vec2.Distance(at, _markFrom) < 0.05 && ReferenceEquals(current, start)) return;
        var (x, y) = Spot(start);
        x = Math.Round(x + at.X - _markFrom.X, 2);
        y = Math.Round(y + at.Y - _markFrom.Y, 2);
        var moved = start switch
        {
            MapLabel label => (object)(label with { X = x, Y = y }),
            _ => (MapLight)start with { X = x, Y = y },
        };
        if (!ReplaceMark(_sketch, current, moved)) return;
        _changedInGesture = true;
        ForgetPieces();
    }

    private bool ReplaceMark(FreeSketch sketch, object old, object next)
    {
        var done = old is MapLabel label
            ? sketch.ReplaceLabel(label, (MapLabel)next)
            : sketch.ReplaceLight((MapLight)old, (MapLight)next);
        if (done) _mark = next;
        return done;
    }

    private void ChangeMark(Func<object, object> change)
    {
        if (Chosen is { } mark) Do(s => ReplaceMark(s, mark, change(mark)));
    }

    /// <summary>Maior ou menor: a letra do texto, ou o alcance da luz.</summary>
    internal void StepMark(int step) => ChangeMark(mark => mark switch
    {
        MapLabel label => label with { Size = Math.Round(Math.Clamp(label.Size + step * 0.2, 0.4, 12), 2) },
        _ => (MapLight)mark with { Radius = Math.Clamp(((MapLight)mark).Radius + step * 0.5, 1, 30) },
    });

    private void DeleteMark()
    {
        if (Chosen is not { } mark) return;
        Do(s => mark is MapLabel label ? s.RemoveLabel(label) : s.RemoveLight((MapLight)mark));
    }

    private bool MarkKey(KeyEventArgs e)
    {
        if (!Marking || Chosen is null || e.KeyCode is not (Keys.Delete or Keys.Back)) return false;
        DeleteMark();
        e.SuppressKeyPress = true;
        return true;
    }

    private void ShowMarkMenu(Point where)
    {
        if (Chosen is not { } mark) return;
        _pieceMenu?.Dispose();
        _pieceMenu = Menus.New();
        var items = _pieceMenu.Items;
        Menus.Add(items, "Maior (])", () => StepMark(1));
        Menus.Add(items, "Menor ([)", () => StepMark(-1));

        var colors = Menus.Sub(items, ColorText).DropDownItems;
        foreach (var (name, color) in mark is MapLabel ? LabelColors : LightColors)
            Menus.Add(colors, name, () => ChangeMark(m => m is MapLabel l
                ? l with { Color = color }
                : (object)((MapLight)m with { Color = color })));

        string? layer;
        if (mark is MapLabel label)
        {
            layer = label.Layer;
            Menus.Add(items, EditLabelText, () =>
            {
                if (Ask("Texto no mapa", label.Text) is { } text)
                    ChangeMark(m => (MapLabel)m with { Text = text.Trim() });
            });
        }
        else
        {
            layer = ((MapLight)mark).Layer;
            var force = Menus.Sub(items, "Força").DropDownItems;
            foreach (var percent in new[] { 100, 75, 50, 25 })
                Menus.Add(force, $"{percent}%",
                    () => ChangeMark(m => (MapLight)m with { Intensity = percent / 100.0 }));
        }
        AddLayerChoices(_pieceMenu, layer, name => ChangeMark(m => m is MapLabel l
            ? l with { Layer = name }
            : (object)((MapLight)m with { Layer = name })));
        Menus.Add(items, RemoveMarkText, DeleteMark);

        if (OpenMenu is { } open) open(_pieceMenu, where);
        else _pieceMenu.Show(this, where);
    }

    // Na tela de cores o efeito da luz não aparece: cada fonte é um ponto, e o alcance, um círculo.
    private void DrawMarks(Graphics g)
    {
        var scale = PixelsPerSquare;
        var chosen = Chosen;
        foreach (var light in _sketch.Lights.Where(l => _sketch.IsLayerShown(l.Layer)))
        {
            var spot = ToScreen(light.X, light.Y);
            var dot = Math.Max(4f, scale * 0.22f);
            var color = ColorOf(light.Color);
            using var fill = new SolidBrush(color);
            using var edge = new Pen(DrawingPalette.Ink, 1.5f);
            g.FillEllipse(fill, spot.X - dot, spot.Y - dot, dot * 2, dot * 2);
            g.DrawEllipse(edge, spot.X - dot, spot.Y - dot, dot * 2, dot * 2);
            if (_tool != SketchTool.Light) continue;
            var reach = (float)(light.Radius * scale);
            using var ring = new Pen(color, ReferenceEquals(light, chosen) ? 3 : 1) { DashStyle = DashStyle.Dash };
            g.DrawEllipse(ring, spot.X - reach, spot.Y - reach, reach * 2, reach * 2);
        }

        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        foreach (var label in _sketch.Labels.Where(l => _sketch.IsLayerShown(l.Layer)))
        {
            var spot = ToScreen(label.X, label.Y);
            using var font = new Font(Font.FontFamily, Math.Max(6f, (float)(label.Size * scale * 0.75)),
                FontStyle.Bold, GraphicsUnit.Pixel);
            using var path = new GraphicsPath();
            path.AddString(label.Text, font.FontFamily, (int)font.Style, font.Size * 1.3f, spot, format);
            using var rim = new Pen(DrawingPalette.Ink, 3) { LineJoin = LineJoin.Round };
            using var ink = new SolidBrush(ColorOf(label.Color));
            g.DrawPath(rim, path);
            g.FillPath(ink, path);
            if (!ReferenceEquals(label, chosen) || _tool != SketchTool.Text) continue;
            var box = path.GetBounds();
            box.Inflate(4, 3);
            using var frame = new Pen(Color.FromArgb(40, 120, 220), 2) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(frame, box.X, box.Y, box.Width, box.Height);
        }
    }

    private static Color ColorOf(string text) =>
        SkiaSharp.SKColor.TryParse(text, out var c) ? Color.FromArgb(c.Red, c.Green, c.Blue) : Color.White;
}
