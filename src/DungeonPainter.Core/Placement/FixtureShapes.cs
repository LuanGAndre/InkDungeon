namespace DungeonPainter.Core;

/// <summary>
/// As pegadas em cores chapadas das peças orientadas: a forma de cada uma vista de cima, com um tom
/// mais escuro no lado que importa (o arco da besta, a travessa da guilhotina, a dobradiça do alçapão).
/// Nada de ícones nem letras.
/// </summary>
internal static class FixtureShapes
{
    /// <summary>Um retângulo no referencial de uma peça (x à direita, y para baixo, antes de girar).</summary>
    public static IReadOnlyList<Vec2> Local(
        Vec2 center, double angleDeg, double x, double y, double width, double height) =>
        FlatShapes.Rect(center + new Vec2(x, y).Rotate(angleDeg), width, height, angleDeg);

    public static Vec2 Point(Vec2 center, double angleDeg, double x, double y) =>
        center + new Vec2(x, y).Rotate(angleDeg);

    /// <summary>Três degraus; a saída ganha um pilar em cada canto do fundo.</summary>
    public static List<FlatPart> Stairs(Vec2 center, double width, double depth, double angleDeg, bool exit)
    {
        var role = exit ? FlatRole.Exit : FlatRole.Entrance;
        var parts = Enumerable.Range(0, 3)
            .Select(i => new FlatPart(
                role, Local(center, angleDeg, 0, -depth / 2 + depth * (2 * i + 1) / 6, width, depth / 3)))
            .ToList();
        if (!exit) return parts;
        const double post = 0.26;
        foreach (var side in (ReadOnlySpan<int>)[-1, 1])
            parts.Add(new FlatPart(
                role, Local(center, angleDeg, side * (width - post) / 2, -(depth - post) / 2, post, post)));
        return parts;
    }

    /// <summary>A besta: a coronha e o arco; o arco, escuro, mostra para onde atira.</summary>
    public static List<FlatPart> Crossbow(Vec2 center, double scale, double angleDeg, string? kind)
    {
        var bow = new[]
        {
            Point(center, angleDeg, -0.4 * scale, -0.18 * scale), Point(center, angleDeg, 0, -0.36 * scale),
            Point(center, angleDeg, 0.4 * scale, -0.18 * scale),
        };
        return
        [
            new FlatPart(FlatRole.Trap, Local(center, angleDeg, 0, 0, 0.17 * scale, 0.96 * scale), kind),
            new FlatPart(FlatRole.TrapShade, FlatShapes.Stroke(bow, 0.15 * scale, closed: false), kind),
        ];
    }

    /// <summary>A guilhotina: a prancha comprida e a travessa (a lâmina), escura.</summary>
    public static List<FlatPart> Guillotine(Vec2 center, double scale, double angleDeg, string? kind) =>
    [
        new FlatPart(FlatRole.Trap, Local(center, angleDeg, 0, -0.04 * scale, 0.5 * scale, 1.49 * scale), kind),
        new FlatPart(FlatRole.TrapShade, Local(center, angleDeg, 0, 0.585 * scale, 1.29 * scale, 0.4 * scale), kind),
    ];

    /// <summary>A planta: a moita e o miolo, puxado para o lado do caule.</summary>
    public static List<FlatPart> Plant(Vec2 center, double radius, double angleDeg, string? kind) =>
    [
        new FlatPart(FlatRole.Trap, FlatShapes.Circle(center, radius), kind),
        new FlatPart(FlatRole.TrapShade, FlatShapes.Circle(Point(center, angleDeg, radius * 0.3, 0), radius * 0.35), kind),
    ];

    /// <summary>O covo: um comprido de cantos redondos, com a boca escura numa ponta.</summary>
    public static List<FlatPart> FishTrap(Vec2 center, double width, double height, double angleDeg, string? kind) =>
    [
        new FlatPart(FlatRole.Trap, FlatShapes.RoundedRect(center, width, height, angleDeg, width * 0.3), kind),
        new FlatPart(
            FlatRole.TrapShade, Local(center, angleDeg, 0, height * 0.36, width * 0.62, height * 0.16), kind)
        {
            Outlined = false,
        },
    ];

    /// <summary>A ratoeira: a tábua e a ponta da isca, escura.</summary>
    public static List<FlatPart> RatTrap(Vec2 center, double width, double height, double angleDeg, string? kind) =>
    [
        new FlatPart(FlatRole.Trap, Local(center, angleDeg, 0, 0, width, height), kind),
        new FlatPart(FlatRole.TrapShade, Local(center, angleDeg, 0, height * 0.3, width * 0.9, height * 0.34), kind)
        {
            Outlined = false,
        },
    ];

    /// <summary>A armadilha de caça: o aro, as alças e a corrente (escura) saindo para um lado.</summary>
    public static List<FlatPart> HuntingTrap(Vec2 center, double scale, double angleDeg, string? kind) =>
    [
        new FlatPart(
            FlatRole.TrapShade,
            FlatShapes.Capsule(
                Point(center, angleDeg, 0.08 * scale, -0.04 * scale), Point(center, angleDeg, 0.33 * scale, -0.18 * scale),
                0.07 * scale), kind),
        new FlatPart(FlatRole.Trap, Local(center, angleDeg, 0, 0.02 * scale, 0.74 * scale, 0.13 * scale), kind),
        new FlatPart(FlatRole.Trap, FlatShapes.Circle(Point(center, angleDeg, 0, 0.02 * scale), 0.19 * scale), kind),
        new FlatPart(FlatRole.TrapShade, FlatShapes.Circle(Point(center, angleDeg, 0, 0.02 * scale), 0.08 * scale), kind)
        {
            Outlined = false,
        },
    ];

    /// <summary>O X do mestre (ou o X de uma sorteada sem tipo marcado).</summary>
    public static List<FlatPart> Cross(Vec2 center, double size, string? kind)
    {
        var arm = size / 2 - 0.07;
        return
        [
            new FlatPart(
                FlatRole.Trap,
                [
                    FlatShapes.Capsule(center + new Vec2(-arm, -arm), center + new Vec2(arm, arm), 0.14),
                    FlatShapes.Capsule(center + new Vec2(arm, -arm), center + new Vec2(-arm, arm), 0.14),
                ], kind),
        ];
    }

    /// <summary>Uma peça sem forma própria (imagem do usuário, armadilha sem regras).</summary>
    public static List<FlatPart> Plain(Vec2 center, double size, double angleDeg, string? kind) =>
        [new FlatPart(FlatRole.Trap, FlatShapes.RoundedRect(center, size, size, angleDeg, 0.2), kind)];

    // ---------- Fossos ----------

    /// <summary>
    /// Fossos abertos: a união dos retângulos na cor do tipo; nos com escada, degraus escuros
    /// descendo até o fundo preto.
    /// </summary>
    public static List<FlatPart> Hole(
        IReadOnlyList<OrientedBox> boxes, IReadOnlyList<OrientedBox> ladders, string kind)
    {
        var parts = new List<FlatPart>
        {
            new(FlatRole.Trap, boxes.Select(b => (IReadOnlyList<Vec2>)b.Corners()).ToList(), kind),
        };
        foreach (var ladder in ladders) parts.AddRange(Steps(ladder));
        return parts;
    }

    /// <summary>Degraus de uma escada que desce no sentido do comprimento do retângulo.</summary>
    public static IEnumerable<FlatPart> Steps(OrientedBox box)
    {
        var inner = Math.Min(box.Width, box.Height) * 0.12;
        double length = box.Width - 2 * inner, width = box.Height - 2 * inner;
        for (var i = 0; i < 3; i++)
            yield return new FlatPart(
                FlatRole.Hole, Local(box.Center, box.AngleDeg, -length / 2 + length * (0.14 + 0.2 * i), 0,
                    length * 0.07, width))
            {
                Outlined = false,
            };
        yield return new FlatPart(
            FlatRole.Hole, Local(box.Center, box.AngleDeg, length * 0.29, 0, length * 0.42, width))
        {
            Outlined = false,
        };
    }

    /// <summary>Um alçapão fechado: a tampa e a faixa das dobradiças, escura, no lado pedido.</summary>
    public static IEnumerable<FlatPart> Trapdoor(OrientedBox box, bool hingeOnPositive, string kind)
    {
        yield return new FlatPart(FlatRole.Trap, box.Corners(), kind);
        var side = hingeOnPositive ? 1 : -1;
        yield return new FlatPart(
            FlatRole.TrapShade,
            Local(box.Center, box.AngleDeg, side * box.Width * 0.38, 0, box.Width * 0.14, box.Height * 0.86), kind)
        {
            Outlined = false,
        };
    }
}
