namespace InkDungeon.Core;

/// <summary>Os pincéis como no Paint: o que se pinta é o que fica. Nada é adivinhado nem alisado.</summary>
public sealed partial class FreeSketch
{
    private const double PaintTolerance = 0.02; // pontos que não mudam o traço à vista saem do arquivo
    private const double MinFigureSide = 1;
    private const int CirclePoints = 72;

    /// <summary>Pinta sala ou corredor por onde o traço passou, com ponta redonda. Um ponto só é uma bolinha.</summary>
    public bool PaintStroke(IReadOnlyList<StrokePoint> stroke, double width, StrokeKind kind)
    {
        if (stroke.Count == 0 || kind == StrokeKind.None) return false;

        var points = stroke.Count > 2 ? StrokeRecognizer.Simplify(stroke, PaintTolerance) : stroke;
        // Exact: a limpeza de contorno não mexe. Brush: continua sendo feito à mão (corredor ganha porta).
        Add(new SketchShape(
            kind == StrokeKind.Room ? ShapeKind.RoomBrush : ShapeKind.Corridor, points.ToList(), width,
            Exact: true, Brush: true));
        return true;
    }

    /// <summary>
    /// Calça uma rua por onde o traço passou. A rua é pintura sobre o chão de fora (o de corredor); num
    /// desenho vazio, o mapa inteiro vira esse chão. False se o traço não passou por ele.
    /// </summary>
    public bool PaintStreet(IReadOnlyList<StrokePoint> stroke, double width)
    {
        if (stroke.Count == 0) return false;
        var points = stroke.Count > 2 ? StrokeRecognizer.Simplify(stroke, PaintTolerance) : stroke;
        var empty = _shapes.Count == 0;
        if (!empty && !Outdoors(stroke)) return false;

        if (empty)
            Add(new SketchShape(
                ShapeKind.CorridorArea,
                [new(Border, Border), new(Width - Border, Border), new(Width - Border, Height - Border), new(Border, Height - Border)],
                Exact: true));
        Add(new SketchShape(ShapeKind.Street, points.ToList(), width, Exact: true, Brush: true));
        return true;

        bool Outdoors(IReadOnlyList<StrokePoint> along) =>
            along.Any(p => IsFloor(p.X, p.Y) && !IsRoom(p.X, p.Y));
    }

    /// <summary>
    /// O contorno de um quadrado ou círculo arrastado de um canto ao outro; <paramref name="free"/> deixa os
    /// lados diferentes (retângulo ou oval). Vazio quando é pequeno demais.
    /// </summary>
    public static IReadOnlyList<StrokePoint> Figure(StrokePoint from, StrokePoint to, bool round, bool free)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        if (!free)
        {
            // O lado é o maior dos dois arrastos, para o lado para onde o mouse foi.
            var side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            (dx, dy) = (dx < 0 ? -side : side, dy < 0 ? -side : side);
        }
        if (Math.Abs(dx) < MinFigureSide || Math.Abs(dy) < MinFigureSide) return [];

        double left = Math.Min(from.X, from.X + dx), top = Math.Min(from.Y, from.Y + dy);
        double width = Math.Abs(dx), height = Math.Abs(dy);
        if (!round)
            return
            [
                new(left, top), new(left + width, top), new(left + width, top + height), new(left, top + height),
            ];
        return Enumerable.Range(0, CirclePoints)
            .Select(i => i * 2 * Math.PI / CirclePoints)
            .Select(a => new StrokePoint(left + width / 2 * (1 + Math.Cos(a)), top + height / 2 * (1 + Math.Sin(a))))
            .ToList();
    }

    /// <summary>Uma sala com o contorno de <see cref="Figure"/>.</summary>
    public bool AddFigure(StrokePoint from, StrokePoint to, bool round, bool free)
    {
        var outline = Figure(from, to, round, free);
        if (outline.Count == 0) return false;

        Add(new SketchShape(ShapeKind.Room, outline, Exact: true));
        return true;
    }
}
