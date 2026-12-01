namespace InkDungeon.Core;

/// <summary>
/// As pegadas dos móveis em cores chapadas: formas simples que se leem de longe, com um tom mais
/// escuro dizendo para que lado a peça olha (a cabeceira da cama, as costas da cadeira).
/// </summary>
internal static class DecorShapes
{
    private const FlatRole Light = FlatRole.Decor;
    private const FlatRole Dark = FlatRole.DecorShade;

    public static IReadOnlyList<FlatPart> Build(
        DecorRole role, Vec2 center, double width, double height, double angle)
    {
        var parts = Plain(role, center, width, height, angle);
        return !role.Green
            ? parts
            : parts.Select(p => p with { Role = p.Role == Dark ? FlatRole.PlantShade : FlatRole.Plant }).ToList();
    }

    private static IReadOnlyList<FlatPart> Plain(
        DecorRole role, Vec2 center, double width, double height, double angle)
    {
        var f = new Frame(center, angle);
        double w = width, h = height, small = Math.Min(w, h);
        return role.Shape switch
        {
            DecorShape.Round => [f.Disc(Light, 0, 0, small / 2), f.Disc(Dark, 0, 0, small * 0.26, false)],
            DecorShape.Octagon => [f.Polygon(Light, 0, 0, small / 2, 8, 22.5), f.Polygon(Dark, 0, 0, small * 0.28, 8, 22.5, false)],
            DecorShape.Rounded => [f.Rounded(Light, 0, 0, w, h, small * 0.22)],
            DecorShape.Blob => [Blob(role.Id, f, w, h)],
            DecorShape.Scatter => Scatter(role, f, w, h),
            // Um tapete é chão: sem contorno escuro, só uma moldura fina por dentro.
            DecorShape.Rug => [f.Rect(Light, 0, 0, w, h, false), f.Rect(Dark, 0, 0, w - 0.36, h - 0.36, false),
                               f.Rect(Light, 0, 0, w - 0.5, h - 0.5, false)],
            DecorShape.Bed => [f.Rounded(Light, 0, 0, w, h, 0.12),
                               f.Rounded(Dark, 0, -h / 2 + 0.26, Math.Max(0.2, w - 0.22), 0.3, 0.1, false)],
            DecorShape.Chair => [f.Rounded(Light, 0, 0, w, h, 0.1),
                                 f.Rect(Dark, 0, -h / 2 + h * 0.13, w, h * 0.26, false)],
            DecorShape.Pew => [f.Rect(Light, 0, 0, w, h), f.Rect(Dark, 0, -h / 2 + h * 0.18, w, h * 0.36, false)],
            DecorShape.Shelf => [f.Rect(Light, 0, 0, w, h), f.Rect(Dark, 0, -h / 2 + h * 0.3, w, h * 0.6, false)],
            DecorShape.Sarcophagus => [f.Rect(Light, 0, 0, w, h),
                                       f.Rounded(Dark, 0, 0, w * 0.62, Math.Max(0.3, h - w * 0.4), 0.14)],
            DecorShape.Altar => [f.Rect(Light, 0, 0, w, h), f.Rect(Dark, 0, 0, w * 0.36, h, false)],
            DecorShape.Statue => [f.Rect(Light, 0, 0, w, h), f.Disc(Dark, 0, 0, small * 0.3)],
            DecorShape.Throne => [f.Rect(Light, 0, 0, w, h),
                                  f.Rect(Dark, 0, -h / 2 + 0.42, Math.Min(1.0, w * 0.5), 0.84)],
            DecorShape.Cage => Bars(f, w, h),
            DecorShape.Fire => [f.Rounded(Light, 0, 0, w, h, small * 0.3), f.Disc(Dark, 0, 0, small * 0.28)],
            DecorShape.Well => [f.Disc(Light, 0, 0, small / 2), f.Disc(FlatRole.Hole, 0, 0, small * 0.3, false)],
            DecorShape.Rack => [f.Rounded(Dark, 0, 0, w, h, 0.08)],
            DecorShape.Torch => [f.Rect(Dark, 0, -h / 2 + 0.07, Math.Min(w, 0.36), 0.14),
                                 f.Disc(Light, 0, h * 0.08, Math.Min(0.17, small * 0.36))],
            DecorShape.Banner => [f.Rect(Dark, 0, 0, w, Math.Max(0.16, h))],
            DecorShape.Chains => Chains(f, w, h),
            _ => [f.Rect(Light, 0, 0, w, h)],
        };
    }

    /// <summary>Uma teia: um triângulo do canto nativo da imagem até as pontas dos dois fios.</summary>
    public static IReadOnlyList<FlatPart> Web(DecorArt art, Vec2 center, double width, double height, double turn)
    {
        var f = new Frame(center, turn);
        var native = Vec2.FromAngle(-art.Turn);
        double sx = Math.Sign(native.X), sy = Math.Sign(native.Y), hw = width / 2, hh = height / 2;
        Vec2[] points = [f.At(sx * hw, sy * hh), f.At(-sx * hw, sy * hh), f.At(sx * hw, -sy * hh)];
        return [new FlatPart(Light, points) { Outlined = false }];
    }

    /// <summary>Um contorno irregular, sempre o mesmo para o papel e o tamanho.</summary>
    private static FlatPart Blob(string id, Frame f, double w, double h)
    {
        const int Points = 11;
        var seed = PlacementContext.StableHash(0, f.Center, id);
        var contour = new List<Vec2>(Points);
        for (var k = 0; k < Points; k++)
        {
            var jitter = 0.82 + 0.18 * ((seed >> (k * 5)) & 31) / 31.0;
            var a = Vec2.FromAngle(360.0 * k / Points);
            contour.Add(f.At(a.X * w / 2 * jitter, a.Y * h / 2 * jitter));
        }
        return new FlatPart(Light, contour);
    }

    /// <summary>
    /// Miudezas espalhadas: velas e cogumelos em bolinhas; o que é rente ao chão (cascalho) em
    /// pontinhos, para não parecer uma pedra grande.
    /// </summary>
    private static List<FlatPart> Scatter(DecorRole role, Frame f, double w, double h)
    {
        (double X, double Y, double R)[] spots =
        [
            (-0.28, -0.2, 0.19), (0.16, -0.28, 0.15), (0.3, 0.1, 0.18), (-0.06, 0.08, 0.22),
            (-0.3, 0.26, 0.14), (0.12, 0.32, 0.15),
        ];
        var gravel = role.Flat || role.Id is "rubble-spill";
        var size = Math.Min(w, h) * (gravel ? 0.45 : 1);
        var turn = PlacementContext.StableHash(0, f.Center, role.Id) % 2 == 0 ? 1 : -1;
        return spots.Select(s => f.Disc(
                Light, s.X * w * turn, s.Y * h, Math.Max(0.07, s.R * size), outlined: !gravel))
            .ToList();
    }

    private static List<FlatPart> Bars(Frame f, double w, double h)
    {
        var parts = new List<FlatPart> { f.Rect(Light, 0, 0, w, h) };
        for (var k = 1; k <= 3; k++)
        {
            var x = -w / 2 + k * w / 4;
            parts.Add(f.Rect(Dark, x, 0, 0.09, h - 0.12, false));
        }
        parts.Add(f.Rect(Dark, 0, 0, w - 0.12, 0.09, false));
        return parts;
    }

    private static List<FlatPart> Chains(Frame f, double w, double h) =>
    [
        new FlatPart(Dark, FlatShapes.Capsule(f.At(-w * 0.35, -h * 0.35), f.At(w * 0.05, h * 0.1), 0.12)),
        new FlatPart(Dark, FlatShapes.Capsule(f.At(w * 0.05, h * 0.1), f.At(w * 0.36, h * 0.34), 0.12)),
        f.Disc(Dark, w * 0.3, -h * 0.3, 0.13),
    ];

    /// <summary>O referencial da peça: x ao longo da largura, y para a frente (as costas são -y).</summary>
    private readonly record struct Frame(Vec2 Center, double Angle)
    {
        public Vec2 At(double x, double y) => Center + new Vec2(x, y).Rotate(Angle);

        public FlatPart Rect(FlatRole role, double x, double y, double w, double h, bool outlined = true) =>
            new(role, FlatShapes.Rect(At(x, y), Math.Max(0.08, w), Math.Max(0.08, h), Angle)) { Outlined = outlined };

        public FlatPart Rounded(
            FlatRole role, double x, double y, double w, double h, double corner, bool outlined = true) =>
            new(role, FlatShapes.RoundedRect(At(x, y), Math.Max(0.08, w), Math.Max(0.08, h), Angle, corner))
            { Outlined = outlined };

        public FlatPart Disc(FlatRole role, double x, double y, double radius, bool outlined = true) =>
            new(role, FlatShapes.Circle(At(x, y), Math.Max(0.05, radius), 18)) { Outlined = outlined };

        public FlatPart Polygon(
            FlatRole role, double x, double y, double radius, int sides, double offset, bool outlined = true)
        {
            var middle = At(x, y);
            var turn = Angle + offset;
            var points = Enumerable.Range(0, sides)
                .Select(i => middle + Vec2.FromAngle(turn + 360.0 * i / sides) * radius)
                .ToList();
            return new FlatPart(role, points) { Outlined = outlined };
        }
    }
}
