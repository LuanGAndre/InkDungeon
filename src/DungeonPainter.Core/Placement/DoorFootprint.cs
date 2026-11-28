namespace DungeonPainter.Core;

/// <summary>
/// A pegada em cores chapadas de uma porta: a barra de batente a batente, com os batentes mais escuros
/// entrando na parede. Duas folhas têm um vão no meio, um portão são várias barras curtas e uma porta
/// solta tem um poste redondo de cada lado.
/// </summary>
internal static class DoorFootprint
{
    /// <summary>A espessura da barra, e a da caixa que os outros respeitam.</summary>
    public const double Thickness = 0.3;

    private const double GateThickness = 0.36;
    private const double TickLength = 0.16;   // o batente, ao longo da porta
    private const double TickAcross = 0.5;    // e atravessado nela
    private const double IntoWall = 0.12;     // quanto as pontas passam da face de dentro da parede
    private const double PostRadius = 0.18;
    private const double LeafGap = 0.12;
    private const double GateGap = 0.12;
    private const double GatePiece = 0.55;

    public static IReadOnlyList<FlatPart> Of(DoorFit fit, bool automatic, double wallHalf)
    {
        var role = automatic ? FlatRole.AutomaticDoor : FlatRole.Door;
        var chord = fit.Chord;
        var angle = chord.AngleDeg;
        var along = chord.Direction;
        var width = chord.Width;
        var posts = fit.Place is DoorPlace.Loose or DoorPlace.Rock or DoorPlace.Fence;
        // As pontas param dentro da faixa da parede, 0,12 depois da face de dentro. Numa porta na própria
        // parede ou solta, a barra vai de ponta a ponta.
        var inset = posts || fit.Place == DoorPlace.InWall ? 0.02 : Math.Clamp(wallHalf - IntoWall, -0.03, width / 4);
        double from = inset, to = width - inset;

        IReadOnlyList<Vec2> Bar(double a, double b, double thickness) =>
            FlatShapes.Rect(chord.A + along * ((a + b) / 2), b - a, thickness, angle);

        var parts = new List<FlatPart>();
        switch (fit.Form)
        {
            case DoorForm.Double:
                var middle = width / 2;
                parts.Add(new FlatPart(role,
                    [Bar(from, middle - LeafGap / 2, Thickness), Bar(middle + LeafGap / 2, to, Thickness)]));
                break;

            case DoorForm.Gate:
                var count = Math.Clamp((int)Math.Round((to - from) / GatePiece), 3, 10);
                var piece = (to - from - (count - 1) * GateGap) / count;
                parts.Add(new FlatPart(role, Enumerable.Range(0, count)
                    .Select(k => from + k * (piece + GateGap))
                    .Select(start => Bar(start, start + piece, GateThickness))
                    .ToList()));
                break;

            default:
                parts.Add(new FlatPart(role, Bar(from, to, Thickness)));
                break;
        }

        parts.Add(posts
            ? new FlatPart(FlatRole.DoorShade,
                [FlatShapes.Circle(chord.A, PostRadius, 16), FlatShapes.Circle(chord.B, PostRadius, 16)])
            : new FlatPart(FlatRole.DoorShade,
                [Bar(from, from + TickLength, TickAcross), Bar(to - TickLength, to, TickAcross)]));
        return parts;
    }
}
