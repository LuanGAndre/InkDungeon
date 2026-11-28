using SkiaSharp;

namespace DungeonPainter.Core;

public sealed partial class AreaPiece
{
    /// <summary>O contorno da área, o mesmo das cores chapadas (com os buracos).</summary>
    internal AreaOutline Outline { get; init; } = AreaOutline.Empty;

    /// <summary>Um contorno um pouco maior: o brilho e o que passa da borda ficam dentro dele.</summary>
    internal Lazy<AreaOutline> HaloShape { get; init; } = new(AreaOutline.Empty);
    internal AreaOutline Halo => HaloShape.Value;

    /// <summary>O fundo de um fosso de espinhos.</summary>
    internal AreaOutline Inner { get; init; } = AreaOutline.Empty;

    /// <summary>Onde cada armadilha está.</summary>
    internal IReadOnlyList<Vec2> Anchors { get; init; } = [];

    internal AreaForm Form { get; init; }

    /// <summary>O eixo do fosso de espinhos, em graus.</summary>
    internal double AxisDeg { get; init; }

    /// <summary>Onde a grade das estacas começa: o primeiro quadrado, já alinhado.</summary>
    internal Vec2 PitOrigin { get; init; }

    /// <summary>Por onde passam os arcos de raio ou a parede de fogo.</summary>
    internal IReadOnlyList<IReadOnlyList<Vec2>> Lines { get; init; } = [];

    internal IReadOnlyList<AreaWeb> Webs { get; init; } = [];

    /// <summary>Fundo na rocha: nada é pintado.</summary>
    internal bool OffFloor { get; init; }

    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        if (layer != Layer) return;
        if (context.Tileset is null) base.Paint(context, layer);
        else if (OffFloor) return;
        else if (Profile.Art is { } art) new AreaPainter(context, art).Area(this);
        else
            foreach (var at in Anchors)
                context.Cross(at);
    }
}

public sealed partial class MarkPiece
{
    /// <summary>A pegada, já cortada pelas paredes quando precisa.</summary>
    internal AreaOutline Outline { get; init; } = AreaOutline.Empty;

    /// <summary>Onde a arte pode ser pintada; null = em todo lugar (a marca está longe das paredes).</summary>
    internal Lazy<AreaOutline>? PaintClip { get; init; }

    /// <summary>Uma das marcas de uma fileira comprida.</summary>
    internal bool Trail { get; init; }

    internal bool OffFloor { get; init; }

    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        if (layer != Layer) return;
        if (context.Tileset is null) base.Paint(context, layer);
        else if (OffFloor) return;
        else if (Profile.Art is { } art) new AreaPainter(context, art).Mark(this);
        else context.Cross(Center);
    }
}

/// <summary>
/// Pinta uma área ou uma marca com a arte. A variedade vem de uma grade presa ao mapa, então o mesmo
/// lugar recebe sempre as mesmas figuras. Quando uma figura extra da biblioteca falta, usa a do tipo.
/// </summary>
internal sealed class AreaPainter(PaintContext context, TrapArt art)
{
    private const string Fire = "3|!Effects/Fire/";
    private const string Lightning = "3|!Effects/Lightning/";
    private const string Cobwebs = "3|!Effects/Webs/Cobwebs/";
    private const string Spiderwebs = "3|!Effects/Webs/Spiderwebs/";
    private const string Clouds = "3|!Effects/Spore_Clouds/";
    private const string Blasts = "3|!Effects/Blast_Marks/";
    private const string Caltrop = "1|Clutter/Adventuring_Gear/Thieves_Tools/";

    /// <summary>Com tantas armadilhas, uma poça é um lago.</summary>
    internal const int LakeSize = 6;

    private ArtBrush Brush => context.Brush;
    private float Cell => context.Cell;
    private string FileName => Path.GetFileName(art.File);

    private bool Catalog(string prefix) => FileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>As figuras que existirem; sem nenhuma, a do próprio tipo.</summary>
    private SKImage[] Variants(params string[] paths)
    {
        var found = paths.Select(context.ArtFile).OfType<string>().Select(Brush.Image).ToArray();
        return found.Length > 0 ? found : [Brush.Image(art.File)];
    }

    private static T Pick<T>(IReadOnlyList<T> list, double chance) =>
        list[Math.Clamp((int)(chance * list.Count), 0, list.Count - 1)];

    private SKPoint Pixels(Vec2 at) => context.Pixels(at);
    private float Pixels(double cells) => context.Pixels(cells);

    /// <summary>Um ponto em cada quadrado de uma grade presa ao mapa, meio fora do lugar, dentro da área.</summary>
    private IEnumerable<(Vec2 At, double A, double B, double C)> Scatter(
        AreaOutline area, double spacing, double jitter, double margin, string salt)
    {
        if (area.IsEmpty) yield break;
        var seed = PlacementContext.StableHash(context.Options.Seed, Vec2.Zero, "arte|" + salt);
        var (left, top, right, bottom) = area.Bounds;
        for (var row = (long)Math.Floor(top / spacing); row <= (long)Math.Floor(bottom / spacing); row++)
        {
            for (var column = (long)Math.Floor(left / spacing); column <= (long)Math.Floor(right / spacing); column++)
            {
                var at = new Vec2(
                    (column + 0.5 + jitter * (2 * AreaNoise.Unit(column, row, seed) - 1)) * spacing,
                    (row + 0.5 + jitter * (2 * AreaNoise.Unit(column, row, seed + 1) - 1)) * spacing);
                if (!area.Inside(at, margin)) continue;
                yield return (at, AreaNoise.Unit(column, row, seed + 2), AreaNoise.Unit(column, row, seed + 3),
                    AreaNoise.Unit(column, row, seed + 4));
            }
        }
    }

    private double Chance(Vec2 at, string salt) =>
        (PlacementContext.StableHash(context.Options.Seed, at, salt) >> 11) * (1.0 / (1UL << 53));

    public void Area(AreaPiece piece)
    {
        using var shape = piece.Outline.ToPath(context);
        using var halo = piece.Halo.ToPath(context);
        switch (piece.Profile.Behavior)
        {
            case TrapBehavior.Pool: Pool(piece, shape, halo); break;
            case TrapBehavior.Fire: Flames(piece, shape, halo); break;
            case TrapBehavior.Gas: Gas(piece, shape, halo); break;
            case TrapBehavior.Scatter: Caltrops(piece, shape, halo); break;
            case TrapBehavior.SpikePit: SpikePit(piece, shape, halo); break;
            case TrapBehavior.Lightning: Arcs(piece, halo); break;
            case TrapBehavior.Web: Webs(piece, shape, halo); break;
            default: Stamps(piece, halo); break;
        }
    }

    // ---------- Poças ----------

    private void Pool(AreaPiece piece, SKPath shape, SKPath halo)
    {
        var lava = piece.Profile.Name == "Lava";
        var acid = piece.Profile.Name == "Ácido";

        // O calor (ou o vapor) no chão em volta.
        if (lava) Brush.Within(halo, () => Brush.Fill(shape, new SKColor(255, 92, 8, 150), Cell * 0.11f));
        else if (acid) Brush.Within(halo, () => Brush.Fill(shape, new SKColor(128, 214, 20, 110), Cell * 0.09f));

        Brush.FillTexture(art.File, shape);

        Brush.Within(shape, () =>
        {
            if (lava)
            {
                // A crosta escura na beirada, com um fio incandescente por dentro.
                Brush.Stroke(shape, new SKColor(255, 190, 52, 185), Cell * 0.22f, Cell * 0.016f);
                Brush.Stroke(shape, new SKColor(52, 18, 6, 240), Cell * 0.13f, Cell * 0.01f);
                // Num lago, manchas largas mais quentes e mais frias (a textura que se repete some) e
                // pedaços de crosta boiando; uma pocinha fica limpa.
                if (piece.Anchors.Count >= LakeSize)
                {
                    foreach (var (at, a, b, _) in Scatter(piece.Outline, 2.3, 0.45, 0.2, "calor"))
                        Brush.Glow(
                            Pixels(at), Pixels(0.8 + 0.9 * b),
                            a < 0.55 ? new SKColor(110, 6, 0, 105) : new SKColor(255, 196, 36, 70));
                    foreach (var (at, a, b, c) in Scatter(piece.Outline, 1.5, 0.4, 0.45, "crosta"))
                        if (a < 0.34) Crust(piece.Outline, at, 0.17 + 0.14 * b, c);
                }
            }
            else if (acid)
            {
                Brush.Stroke(shape, new SKColor(204, 255, 78, 170), Cell * 0.2f, Cell * 0.016f);
                Brush.Stroke(shape, new SKColor(24, 44, 8, 230), Cell * 0.11f, Cell * 0.009f);
                foreach (var (at, a, b, _) in Scatter(piece.Outline, 0.4, 0.42, 0.15, "bolha"))
                    if (a < 0.4) Bubble(at, 0.03 + 0.055 * b);
            }
            else Brush.Stroke(shape, new SKColor(20, 14, 10, 235), Math.Max(1.5f, Cell * 0.09f));
        });

        Brush.Within(halo, () =>
            Brush.Stroke(shape, new SKColor(16, 9, 4, 215), Math.Max(1.2f, Cell * 0.045f)));
    }

    /// <summary>Crosta esfriando em cima da lava: uma placa e uns cacos que se soltaram dela.</summary>
    private void Crust(AreaOutline pool, Vec2 at, double radius, double turn)
    {
        Plate(at, radius, turn * 360);
        var shards = 1 + (int)(Chance(at, "cacos") * 3);
        for (var k = 0; k < shards; k++)
        {
            var around = turn * 360 + 137 * k + 50 * Chance(at, "caco-lado" + k);
            var spot = at + Vec2.FromAngle(around) * (radius * (1.45 + 0.45 * Chance(at, "caco-longe" + k)));
            if (pool.Inside(spot, 0.25))
                Plate(spot, radius * (0.26 + 0.24 * Chance(at, "caco-tamanho" + k)), around + 90);
        }
    }

    /// <summary>
    /// Uma placa quebrada, comprida, com a beirada em brasa e a pele manchada; as maiores têm rachaduras
    /// por onde a lava aparece, para não parecerem buracos.
    /// </summary>
    private void Plate(Vec2 at, double radius, double angle)
    {
        var along = Vec2.FromAngle(angle);
        Vec2 World(double x, double y) => at + along * (x * radius) + along.Perp * (y * radius);
        var points = Enumerable.Range(0, 11).Select(k =>
        {
            var direction = Vec2.FromAngle(k * 360 / 11.0);
            var wobble = 0.66 + 0.62 * Chance(at, "pedra" + k);
            return Pixels(World(direction.X * 1.3 * wobble, direction.Y * 0.8 * wobble));
        }).ToArray();
        using var builder = new SKPathBuilder();
        builder.AddPoly(points, close: true);
        using var plate = builder.Detach();
        Brush.Stroke(plate, new SKColor(255, 170, 36, 240), Cell * 0.13f, Cell * 0.04f);
        Brush.Fill(plate, new SKColor(92, 30, 10, 225));
        Brush.Within(plate, () =>
        {
            for (var k = 0; k < 7; k++)
            {
                var spot = World(2.2 * Chance(at, "mancha-x" + k) - 1.1, 1.3 * Chance(at, "mancha-y" + k) - 0.65);
                Brush.Circle(
                    Pixels(spot), Pixels(radius * (0.16 + 0.22 * Chance(at, "mancha" + k))),
                    k % 2 == 0 ? new SKColor(146, 52, 14, 150) : new SKColor(40, 12, 6, 150));
            }
            if (radius < 0.15) return;
            // Uma rachadura de ponta a ponta, e um galho saindo do meio.
            double Bend(int k) => 0.5 * Chance(at, "racha" + k) - 0.25;
            Vec2[] crack = [World(-1.5, Bend(0)), World(-0.5, Bend(1)), World(0.15, Bend(2)), World(1.5, Bend(3))];
            Vec2[] branch = [crack[2], World(0.45 + Bend(4), Chance(at, "galho") < 0.5 ? -0.9 : 0.9)];
            foreach (var line in new[] { crack, branch })
                for (var i = 1; i < line.Length; i++)
                {
                    Brush.Line(Pixels(line[i - 1]), Pixels(line[i]), new SKColor(236, 84, 8, 190), Cell * 0.045f);
                    Brush.Line(
                        Pixels(line[i - 1]), Pixels(line[i]), new SKColor(255, 190, 64, 220),
                        Math.Max(1, Cell * 0.016f));
                }
        });
        Brush.Stroke(plate, new SKColor(46, 14, 4, 175), Math.Max(1, Cell * 0.022f));
    }

    private void Bubble(Vec2 at, double radius)
    {
        var center = Pixels(at);
        var r = Pixels(radius);
        Brush.Circle(center, r, new SKColor(190, 240, 66, 105));
        Brush.Circle(center, r, new SKColor(38, 70, 10, 185), Math.Max(1, Cell * 0.017f));
        Brush.Circle(new SKPoint(center.X - r * 0.36f, center.Y - r * 0.36f), r * 0.28f, new SKColor(240, 255, 190, 235));
    }

    // ---------- Fogo ----------

    private void Flames(AreaPiece piece, SKPath shape, SKPath halo)
    {
        Brush.Within(halo, () =>
        {
            Brush.Fill(shape, new SKColor(255, 118, 6, 95), Cell * 0.17f);  // a luz laranja
            Brush.Fill(shape, new SKColor(38, 8, 0, 140), Cell * 0.07f);    // o chão queimado
        });
        var big = Variants(
            Fire + "Fire_Red_A43_2x2.png", Fire + "Fire_Red_A46_2x2.png", Fire + "Fire_Red_A47_2x2.png",
            Fire + "Fire_Red_Area_A6_2x2.png", Fire + "Fire_Red_Area_A7_2x2.png");
        var small = Variants(
            Fire + "Fire_Red_A1_1x1.png", Fire + "Fire_Red_A9_1x1.png", Fire + "Fire_Red_A30_1x1.png",
            Fire + "Fire_Red_A6_1x1.png", Fire + "Fire_Red_A2_1x1.png");
        var ribbon = piece.Lines.Count > 0 ? context.Art(Fire + "Paths/Fire_Red_Line_C_Path.png") : null;

        Brush.Within(halo, () =>
        {
            if (ribbon is not null)
                foreach (var line in piece.Lines)
                    Brush.DrawRibbon(
                        ribbon, Curve(line).Select(Pixels).ToList(),
                        (float)(Chance(line[0], "fogo-faixa") * ribbon.Width), 1.0f);
            foreach (var (at, a, b, c) in Scatter(piece.Outline, 0.74, 0.3, 0.22, "fogo-grande"))
                Brush.DrawFitted(Pick(big, a), Pixels(at), Pixels(0.88 + 0.34 * b), (float)(c * 360));
            // Em cada armadilha, uma labareda, para uma sozinha não sumir.
            foreach (var at in piece.Anchors.Where(piece.Outline.Contains))
                Brush.DrawFitted(
                    Pick(big, Chance(at, "labareda")), Pixels(at), Pixels(0.74),
                    (float)(Chance(at, "labareda-giro") * 360));
            foreach (var (at, a, b, c) in Scatter(piece.Outline, 0.36, 0.42, 0.03, "fogo-miudo"))
                Brush.DrawFitted(Pick(small, a), Pixels(at), Pixels(0.34 + 0.28 * b), (float)(c * 360));
            foreach (var (at, a, b, _) in Scatter(piece.Halo, 0.34, 0.46, 0.02, "faisca"))
                if (a < 0.3)
                {
                    Brush.Circle(Pixels(at), Pixels(0.026 + 0.02 * b), new SKColor(255, 112, 8, 150));
                    Brush.Circle(Pixels(at), Pixels(0.012 + 0.01 * b), new SKColor(255, 214, 90, 240));
                }
        });
    }

    // ---------- Gás ----------

    private void Gas(AreaPiece piece, SKPath shape, SKPath halo)
    {
        var clouds = Variants(
            Clouds + "Spore_Cloud_Green_A14_2x2.png", Clouds + "Spore_Cloud_Green_A13_1x1.png",
            Clouds + "Spore_Cloud_Green_A12_1x1.png", Clouds + "Spore_Cloud_Green_A11_1x1.png");
        Brush.Within(halo, () =>
        {
            // Um véu verde, bem visível, mas que ainda deixa ver o que está embaixo.
            Brush.Fill(shape, new SKColor(132, 166, 22, 82), Cell * 0.11f);
            using var stronger = ArtBrush.Stronger(1.45f);
            foreach (var (at, a, b, c) in Scatter(piece.Outline, 0.62, 0.36, 0.12, "nuvem"))
                Brush.DrawFitted(Pick(clouds, a), Pixels(at), Pixels(0.72 + 0.46 * b), (float)(c * 360), 0.85f, stronger);
            // Uma nuvem em cada armadilha, para um cantinho não ficar só tingido. Uma sozinha vai no
            // meio da mancha, para a parede não esconder a metade dela.
            var (left, top, right, bottom) = piece.Outline.Bounds;
            var middle = new Vec2((left + right) / 2, (top + bottom) / 2);
            var puffs = piece.Anchors.Count == 1 && piece.Outline.Contains(middle) ? [middle] : piece.Anchors;
            foreach (var at in puffs.Where(piece.Outline.Contains))
                Brush.DrawFitted(
                    Pick(clouds, Chance(at, "baforada")), Pixels(at), Pixels(0.96),
                    (float)(Chance(at, "baforada-giro") * 360), 0.9f, stronger);
            foreach (var (at, a, b, _) in Scatter(piece.Outline, 0.3, 0.45, 0.12, "esporo"))
                if (a < 0.22)
                    Brush.Circle(Pixels(at), Pixels(0.016 + 0.022 * b), new SKColor(226, 238, 104, 165));
            Brush.Stroke(shape, new SKColor(84, 102, 6, 85), Cell * 0.11f, Cell * 0.06f);
        });
    }

    // ---------- Estrepes ----------

    private void Caltrops(AreaPiece piece, SKPath shape, SKPath halo)
    {
        var catalog = Catalog("Caltrops_Metal_Gray");
        var single = catalog ? Variants(Caltrop + "Caltrops_Metal_Gray_A_1x1.png") : [Brush.Image(art.File)];
        var few = catalog ? Variants(Caltrop + "Caltrops_Metal_Gray_B_1x1.png") : single;
        var pile = catalog ? Variants(Caltrop + "Caltrops_Metal_Gray_C_1x1.png") : single;
        Brush.Within(halo, () =>
        {
            if (catalog) Brush.Fill(shape, new SKColor(28, 22, 16, 34), Cell * 0.08f);
            using var black = ArtBrush.Silhouette();
            foreach (var (at, a, b, c) in Scatter(piece.Outline, 0.22, 0.42, 0.05, "estrepe"))
            {
                if (a > 0.86) continue;
                var turn = (float)(c * 360);
                var center = Pixels(at);
                if (!catalog)
                {
                    Brush.DrawCentered(single[0], center.X, center.Y, turn);
                    continue;
                }
                var (image, size) = b < 0.62 ? (single[0], 0.19) : b < 0.92 ? (few[0], 0.23) : (pile[0], 0.25);
                var shadow = new SKPoint(center.X + Pixels(0.025), center.Y + Pixels(0.035));
                Brush.DrawFitted(image, shadow, Pixels(size), turn, 0.4f, black);
                Brush.DrawFitted(image, center, Pixels(size), turn);
            }
        });
    }

    // ---------- Fosso de espinhos ----------

    private const double StakeStep = 0.34;

    private void SpikePit(AreaPiece piece, SKPath shape, SKPath halo)
    {
        var catalog = Catalog("Palisade_Pillar_Spike");
        Brush.Within(halo, () => Brush.Fill(shape, new SKColor(30, 20, 12)));
        Brush.Within(shape, () =>
        {
            if (!piece.Inner.IsEmpty)
            {
                using var floor = piece.Inner.ToPath(context);
                Brush.Fill(floor, new SKColor(74, 54, 34, 235), Cell * 0.1f);
            }
            // A sombra funda junto das beiradas.
            Brush.Stroke(shape, new SKColor(0, 0, 0, 220), Cell * 0.36f, Cell * 0.085f);

            Vec2 u = Vec2.FromAngle(piece.AxisDeg), v = u.Perp;
            var origin = piece.PitOrigin;
            var corners = piece.Outline.Loops.SelectMany(l => l).Select(p => p - origin).ToList();
            double u0 = corners.Min(p => p.Dot(u)), u1 = corners.Max(p => p.Dot(u));
            double v0 = corners.Min(p => p.Dot(v)), v1 = corners.Max(p => p.Dot(v));
            // As estacas apontam para o lado do eixo da sala mais "para cima".
            var up = new[] { u, -u, v, -v }.OrderBy(d => d.Y).ThenBy(d => d.X).First();
            var stakes = new List<Vec2>();
            for (var j = (int)Math.Floor(v0 / StakeStep); j <= (int)Math.Ceiling(v1 / StakeStep); j++)
                for (var i = (int)Math.Floor(u0 / StakeStep); i <= (int)Math.Ceiling(u1 / StakeStep); i++)
                {
                    var at = origin + u * ((i + 0.5) * StakeStep) + v * ((j + 0.5) * StakeStep);
                    if (piece.Outline.Inside(at, 0.15)) stakes.Add(at);
                }
            // De trás para a frente: a ponta de uma passa por cima da base da de trás.
            foreach (var at in stakes.OrderByDescending(p => p.Dot(up)))
            {
                if (!catalog)
                {
                    var center = Pixels(at);
                    Brush.DrawCentered(Brush.Sized(art.File, 0.8f), center.X, center.Y, 0);
                    continue;
                }
                var lean = up.Rotate((Chance(at, "estaca-giro") - 0.5) * 20);
                Stake(at, lean, 0.9 + 0.2 * Chance(at, "estaca-tamanho"));
            }
        });
        Brush.Within(halo, () =>
        {
            Brush.Stroke(shape, new SKColor(18, 11, 6), Math.Max(1.5f, Cell * 0.13f));
            Brush.Stroke(shape, new SKColor(128, 96, 62), Math.Max(1f, Cell * 0.052f));
        });
    }

    /// <summary>
    /// Uma estaca pontuda vista um pouco de lado, um cone: a base achatada, os dois lados retos até a
    /// ponta, uma face na luz e outra na sombra.
    /// </summary>
    private void Stake(Vec2 at, Vec2 lean, double scale)
    {
        double radius = 0.082 * scale, height = 0.3 * scale;
        var side = lean.Perp;
        var foot = at - lean * (height * 0.36);
        var tip = at + lean * (height * 0.64);
        Vec2 Rim(double degrees)
        {
            var angle = degrees * Math.PI / 180;
            return foot + side * (Math.Cos(angle) * radius) + lean * (Math.Sin(angle) * radius * 0.5);
        }

        // A sombra no fundo do fosso.
        var drop = new Vec2(0.045, 0.06);
        Brush.Polygon([Pixels(tip + drop), Pixels(Rim(0) + drop), Pixels(Rim(270) + drop), Pixels(Rim(180) + drop)],
            new SKColor(0, 0, 0, 140));
        // A base do toco.
        var ring = Enumerable.Range(0, 14).Select(k => Pixels(Rim(k * 360 / 14.0))).ToArray();
        Brush.Polygon(ring, new SKColor(74, 47, 24), new SKColor(28, 15, 6), Math.Max(1, Cell * 0.02f));

        // As duas faces do cone, da base de trás até a ponta; a luz vem de cima, à esquerda.
        var one = new[] { tip, Rim(0), Rim(315), Rim(270) };
        var other = new[] { tip, Rim(270), Rim(225), Rim(180) };
        var oneIsLit = side.Dot(new Vec2(-1, -0.6)) > 0;
        Brush.Polygon(one.Select(Pixels).ToArray(), oneIsLit ? new SKColor(214, 172, 114) : new SKColor(128, 88, 50));
        Brush.Polygon(other.Select(Pixels).ToArray(), oneIsLit ? new SKColor(128, 88, 50) : new SKColor(214, 172, 114));
        using var builder = new SKPathBuilder();
        builder.AddPoly(new[] { tip, Rim(0), Rim(315), Rim(270), Rim(225), Rim(180) }.Select(Pixels).ToArray(), close: true);
        using var edge = builder.Detach();
        Brush.Stroke(edge, new SKColor(30, 16, 6), Math.Max(1, Cell * 0.02f));
        // A ponta afiada, mais clara.
        Brush.Line(
            Pixels(tip), Pixels(Vec2.Lerp(tip, foot, 0.42)), new SKColor(252, 236, 200), Math.Max(1, Cell * 0.02f));
    }

    // ---------- Raio ----------

    private void Arcs(AreaPiece piece, SKPath halo)
    {
        var color = LightningColor();
        var ribbons = new[] { "A", "B", "C" }
            .Select(letter => context.Art($"{Lightning}Paths/Lightning_{color}_{letter}_Path.png"))
            .OfType<SKImage>()
            .ToList();
        var spark = context.Art($"{Lightning}Lightning_{color}_Spark_A1_1x1.png");
        var lines = piece.Lines.Select(line => Jagged(Curve(line)).Select(Pixels).ToList()).ToList();

        Brush.Within(halo, () =>
        {
            // O clarão azulado no chão por baixo dos arcos.
            foreach (var line in lines)
            {
                using var builder = new SKPathBuilder();
                builder.AddPoly(line.ToArray(), close: false);
                using var path = builder.Detach();
                Brush.Stroke(path, new SKColor(40, 110, 220, 105), Cell * 0.3f, Cell * 0.11f);
                Brush.Stroke(path, new SKColor(170, 220, 255, 120), Cell * 0.09f, Cell * 0.04f);
            }

            for (var i = 0; i < lines.Count; i++)
            {
                if (ribbons.Count == 0)
                {
                    StampBolt(piece.Lines[i]);
                    continue;
                }
                var start = piece.Lines[i][0];
                // Um raio sozinho sai mais ramificado; os de um traço, mais limpos.
                var main = piece.Anchors.Count == 1 ? ribbons[^1] : Pick(ribbons.Take(2).ToList(), Chance(start, "arco"));
                var offset = (float)(Chance(start, "arco-inicio") * main.Width);
                Brush.DrawRibbon(main, lines[i], offset, 0.98f);
                var second = ribbons[0];
                Brush.DrawRibbon(second, lines[i], offset + second.Width * 0.43f, 0.74f, 0.9f);
            }

            if (spark is null) return;
            foreach (var end in piece.Lines.SelectMany(l => new[] { l[0], l[^1] }).Distinct())
                Brush.DrawFitted(spark, Pixels(end), Pixels(0.42), (float)(Chance(end, "centelha") * 360));
        });
    }

    /// <summary>Faz o arco serpentear de leve, preso ao mapa (o mesmo lugar, o mesmo desvio).</summary>
    private List<Vec2> Jagged(List<Vec2> curve)
    {
        var salt = PlacementContext.StableHash(context.Options.Seed, Vec2.Zero, "arco-serpente");
        return curve.Select((p, i) =>
        {
            if (i == 0 || i == curve.Count - 1) return p;
            var tangent = (curve[i + 1] - curve[i - 1]).Unit;
            return p + tangent.Perp * (0.1 * AreaNoise.At(p * 1.3, salt));
        }).ToList();
    }

    private string LightningColor()
    {
        var parts = FileName.Split('_');
        return parts.Length > 1 && parts[0] == "Lightning" ? parts[1] : "Blue";
    }

    /// <summary>Sem as faixas: a figura do raio, girada e esticada em cada trecho (a do catálogo é na diagonal).</summary>
    private void StampBolt(IReadOnlyList<Vec2> line)
    {
        var image = Brush.Image(art.File);
        for (var i = 1; i < line.Count; i++)
        {
            var delta = line[i] - line[i - 1];
            var center = Pixels(Vec2.Lerp(line[i - 1], line[i], 0.5));
            Brush.DrawFitted(image, center, Pixels(delta.Length + 0.12), (float)delta.AngleDeg + 45);
        }
    }

    /// <summary>Uma curva suave passando pelos pontos (Catmull-Rom), com um ponto a cada pedacinho.</summary>
    internal static List<Vec2> Curve(IReadOnlyList<Vec2> points)
    {
        if (points.Count < 2) return points.ToList();
        var closed = points.Count > 3 && Vec2.Distance(points[0], points[^1]) < 1e-9;
        var curve = new List<Vec2>();
        for (var i = 0; i + 1 < points.Count; i++)
        {
            Vec2 p1 = points[i], p2 = points[i + 1];
            var p0 = i > 0 ? points[i - 1] : closed ? points[^2] : p1 * 2 - p2;
            var p3 = i + 2 < points.Count ? points[i + 2] : closed ? points[1] : p2 * 2 - p1;
            var steps = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(p1, p2) / 0.12));
            for (var k = 0; k < steps; k++)
            {
                double t = (double)k / steps, t2 = t * t, t3 = t2 * t;
                curve.Add(0.5 * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 +
                                 (3 * p1 - p0 - 3 * p2 + p3) * t3));
            }
        }
        curve.Add(points[^1]);
        return curve;
    }

    // ---------- Teias ----------

    private void Webs(AreaPiece piece, SKPath shape, SKPath halo)
    {
        var corner = context.Art(Cobwebs + "Cobweb_White_A10_2x2.png");
        var orb = Variants(Spiderwebs + "Spiderweb_White_B4_2x2.png");
        var small = Variants(Spiderwebs + "Spiderweb_White_B3_1x1.png");
        // Uma passagem estreita usa as cortinas curtas, para os fios não se amontoarem.
        var shortCurtains = Variants(
            Cobwebs + "Cobweb_White_B5_1x2.png", Cobwebs + "Cobweb_White_B6_1x2.png",
            Cobwebs + "Cobweb_White_B11_1x2.png");
        var longCurtains = Variants(
            Cobwebs + "Cobweb_White_B16_1x3.png", Cobwebs + "Cobweb_White_B17_1x3.png",
            Cobwebs + "Cobweb_White_B18_1x3.png", Cobwebs + "Cobweb_White_B15_1x3.png");

        Brush.Within(halo, () =>
        {
            Brush.Fill(shape, new SKColor(226, 226, 236, 16), Cell * 0.06f);
            foreach (var web in piece.Webs)
            {
                switch (web.Kind)
                {
                    case AreaWebKind.Corner:
                        if (corner is not null) Silk(corner, CornerMatrix(corner, web));
                        else Silk(orb[0], Centered(orb[0], web.At, web.LegU + web.LegV, 0));
                        break;
                    case AreaWebKind.Wall:
                        Silk(orb[0], Centered(orb[0], web.At, web.Size, web.Turn));
                        Silk(small[0], Centered(
                            small[0], web.At + web.U * (web.Size * 0.16), web.Size * 0.5, web.Turn + 40));
                        break;
                    case AreaWebKind.Curtain or AreaWebKind.Doorway:
                    {
                        var curtains = Vec2.Distance(web.From, web.To) < 1.7 ? shortCurtains : longCurtains;
                        var first = Pick(curtains, web.Turn % 1000 / 1000);
                        var second = Pick(curtains, (web.Turn + 370) % 1000 / 1000);
                        Silk(first, Stretched(first, web.From, web.To, web.Size, flip: false));
                        Silk(second, Stretched(second, web.From, web.To, web.Size * 0.72, flip: true));
                        break;
                    }
                    case AreaWebKind.Big:
                        Silk(orb[0], Centered(orb[0], web.At, web.Size * 1.03, web.Turn));
                        var off = web.At + Vec2.FromAngle(web.Turn + 140) * (web.Size * 0.2);
                        Silk(small[0], Centered(small[0], off, web.Size * 0.55, web.Turn + 70));
                        break;
                    default:
                        Silk(orb[0], Centered(orb[0], web.At, web.Size, web.Turn));
                        break;
                }
                foreach (var (a, b) in web.Threads) Thread(a, b);
            }
        });
    }

    /// <summary>
    /// A teia com a sombra fina por baixo, para aparecer no chão claro, mas ainda deixando ver o que
    /// está embaixo dela.
    /// </summary>
    private void Silk(SKImage image, SKMatrix matrix)
    {
        using var black = ArtBrush.Silhouette();
        using var strong = ArtBrush.Stronger(1.3f);
        var shadow = matrix.PostConcat(SKMatrix.CreateTranslation(Pixels(0.035), Pixels(0.05)));
        Brush.DrawMapped(image, shadow, 0.32f, black);
        Brush.DrawMapped(image, matrix, 0.92f, strong);
    }

    private SKMatrix Centered(SKImage image, Vec2 at, double size, double degrees)
    {
        var part = ArtBrush.VisiblePart(image);
        var scale = Pixels(size) / Math.Max(part.Width, part.Height);
        var center = Pixels(at);
        return SKMatrix.CreateTranslation(-part.MidX, -part.MidY)
            .PostConcat(SKMatrix.CreateScale(scale, scale))
            .PostConcat(SKMatrix.CreateRotationDegrees((float)degrees))
            .PostConcat(SKMatrix.CreateTranslation(center.X, center.Y));
    }

    /// <summary>
    /// A teia de canto da biblioteca tem o canto em cima à direita: ele vai ao canto da sala, a borda de
    /// cima (para a esquerda) vai por uma parede e a da direita (para baixo) pela outra, mesmo que o
    /// canto não seja de 90 graus.
    /// </summary>
    private SKMatrix CornerMatrix(SKImage image, AreaWeb web)
    {
        var part = ArtBrush.VisiblePart(image);
        float kx = part.Right, ky = part.Top;
        var hub = Pixels(web.At);
        // Quanto cada pixel da figura anda ao longo de cada parede.
        var a = web.U * (web.LegU * Cell / part.Width);
        var b = web.V * (web.LegV * Cell / part.Height);
        return new SKMatrix(
            (float)-a.X, (float)b.X, (float)(hub.X + a.X * kx - b.X * ky),
            (float)-a.Y, (float)b.Y, (float)(hub.Y + a.Y * kx - b.Y * ky),
            0, 0, 1);
    }

    /// <summary>Uma cortina em pé na figura, esticada de uma parede à outra.</summary>
    private SKMatrix Stretched(SKImage image, Vec2 from, Vec2 to, double width, bool flip)
    {
        var part = ArtBrush.VisiblePart(image);
        var direction = (to - from).Unit;
        var length = Vec2.Distance(from, to) + 0.08;
        var along = direction * (length * Cell / part.Height);
        var across = direction.Perp * (-(flip ? -1 : 1) * width * Cell / part.Width);
        var middle = Pixels(Vec2.Lerp(from, to, 0.5));
        float mx = part.MidX, my = part.MidY;
        return new SKMatrix(
            (float)across.X, (float)along.X, (float)(middle.X - across.X * mx - along.X * my),
            (float)across.Y, (float)along.Y, (float)(middle.Y - across.Y * mx - along.Y * my),
            0, 0, 1);
    }

    /// <summary>Um fio de teia até a parede, aberto em dois na ponta.</summary>
    private void Thread(Vec2 a, Vec2 b)
    {
        var direction = (b - a).Unit;
        var knot = Vec2.Lerp(a, b, 0.72);
        var spread = direction.Perp * 0.09;
        var width = Math.Max(1, Cell * 0.018f);
        var drop = new SKPoint(Pixels(0.03), Pixels(0.045));
        foreach (var (from, to) in new[] { (a, b), (knot, b + spread), (knot, b - spread) })
        {
            SKPoint p = Pixels(from), q = Pixels(to);
            Brush.Line(p + drop, q + drop, new SKColor(0, 0, 0, 80), width);
            Brush.Line(p, q, new SKColor(222, 222, 230, 165), width);
        }
    }

    // ---------- Carimbos ----------

    /// <summary>Um tipo desconhecido que se alastra: a figura em cada ponto e no meio entre os vizinhos.</summary>
    private void Stamps(AreaPiece piece, SKPath halo)
    {
        var spots = piece.Anchors.ToList();
        var anchors = piece.Anchors;
        for (var i = 0; i < anchors.Count; i++)
            for (var j = i + 1; j < anchors.Count; j++)
                if (Vec2.Distance(anchors[i], anchors[j]) is > 0.05 and <= TrapClusters.Reach &&
                    piece.Outline.Contains(Vec2.Lerp(anchors[i], anchors[j], 0.5)))
                    spots.Add(Vec2.Lerp(anchors[i], anchors[j], 0.5));

        Brush.Within(halo, () =>
        {
            foreach (var at in spots)
            {
                var center = Pixels(at);
                var turn = (float)(Chance(at, "carimbo") * 360);
                if (art.Layout == TrapLayout.Layered)
                    for (var layer = 0; layer < 3; layer++)
                        Brush.DrawCentered(Brush.Sized(art.File, 1.25f), center.X, center.Y, turn + layer * 120);
                else if (art.Layout == TrapLayout.AsIs)
                    Brush.DrawCentered(Brush.Image(art.File), center.X, center.Y, turn);
                else Brush.DrawTrap(art, center.X, center.Y);
            }
        });
    }

    // ---------- Marcas ----------

    public void Mark(MarkPiece mark)
    {
        using var clip = mark.PaintClip?.Value.ToPath(context);
        if (clip is null) Draw();
        else Brush.Within(clip, Draw);
        return;

        void Draw()
        {
            var at = Pixels(mark.Center);
            var size = Pixels(mark.Diameter);
            var turn = (float)mark.AngleDeg;
            if (mark.Profile.Behavior == TrapBehavior.Net && Catalog("Fishing_Net") && FileName.Contains("_Trap_"))
            {
                var net = Brush.Handleless(art.File);
                using var black = ArtBrush.Silhouette();
                using var rope = ArtBrush.Tinted(2.4f, 2.15f, 1.7f); // cor de corda, que se vê no piso de madeira
                Brush.DrawFitted(net, new SKPoint(at.X + Pixels(0.04), at.Y + Pixels(0.06)), size, turn, 0.5f, black);
                Brush.DrawFitted(net, at, size, turn, 1, rope);
                return;
            }
            if (Catalog("MagicCircle"))
            {
                var glow = FileName.Contains("_Blue") ? new SKColor(40, 120, 255, 78)
                    : FileName.Contains("_Green") ? new SKColor(60, 220, 60, 70)
                    : FileName.Contains("_Purple") ? new SKColor(170, 60, 255, 75)
                    : new SKColor(255, 34, 22, 72);
                Brush.Glow(at, size * 0.6f, glow);
                var circle = Brush.ForSize(art.File, mark.Diameter);
                Brush.DrawFitted(circle, at, size, turn);
                Brush.DrawFitted(circle, at, size, turn, 0.55f);
                return;
            }
            if (Catalog("Blast_Mark"))
            {
                // Numa fileira, cada marca tem uma figura; sozinha, a do tipo; grande, com detritos.
                var file = art.File;
                if (mark.Trail)
                    file = Pick(
                        new[] { "A1_2x2", "A2_2x2", "B1_2x2", "B2_2x2" }
                            .Select(v => context.ArtFile($"{Blasts}Blast_Mark_{v}.png"))
                            .OfType<string>()
                            .DefaultIfEmpty(art.File)
                            .ToList(),
                        Chance(mark.Center, "explosao-figura"));
                else if (context.ArtFile(Blasts + "Blast_Mark_Debris_A1_2x2.png") is { } debris)
                    Brush.DrawFitted(Brush.ForSize(debris, mark.Diameter * 1.04), at, size * 1.04f, turn + 90);
                Brush.DrawFitted(Brush.ForSize(file, mark.Diameter), at, size, turn);
                return;
            }
            Brush.DrawFitted(Brush.ForSize(art.File, mark.Diameter), at, size, turn);
        }
    }
}
