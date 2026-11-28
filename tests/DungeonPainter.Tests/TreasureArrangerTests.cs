using System.Diagnostics;
using System.Globalization;
using DungeonPainter.Core;
using SkiaSharp;
using Xunit.Abstractions;

namespace DungeonPainter.Tests;

/// <summary>
/// Os tesouros: baús juntos viram um baú maior ou um tesouro; perto da parede ficam de costas para
/// ela; nunca atravessam rocha, grade, porta ou buraco; e o resultado é sempre o mesmo.
/// </summary>
public sealed class TreasureArrangerTests(ITestOutputHelper output) : IDisposable
{
    private static readonly string[] Styles =
        ["Baú com ouro", "Baú fechado", "Baú de madeira escura", "Losango dourado"];

    private readonly List<string> _folders = [];

    public void Dispose()
    {
        foreach (var folder in _folders) Directory.Delete(folder, recursive: true);
    }

    // ---------- Ajudas ----------

    private static PlacementOptions Options(string style = "Baú fechado") => PlacementOptions.For(
        new MapStyle { Treasure = style, Wall = "Madeira" }, 541027, automaticDoors: false);

    private static SketchShape Polygon(params (double X, double Y)[] points) =>
        new(ShapeKind.Room, points.Select(p => new StrokePoint(p.X, p.Y)).ToList());

    private static SketchShape Rect(double x0, double y0, double x1, double y1) =>
        Polygon((x0, y0), (x1, y0), (x1, y1), (x0, y1));

    private static SketchShape Corridor(double width, params (double X, double Y)[] points) =>
        new(ShapeKind.Corridor, points.Select(p => new StrokePoint(p.X, p.Y)).ToList(), width);

    /// <summary>Uma sala de (2, 2) a (2 + largura, 2 + altura).</summary>
    private static FreeSketch Room(int width = 14, int height = 12)
    {
        var sketch = new FreeSketch(width + 4, height + 4);
        sketch.Add(Rect(2, 2, 2 + width, 2 + height));
        return sketch;
    }

    private static SketchItem Chest(FreeSketch sketch, double x, double y)
    {
        var item = new SketchItem(Tile.Treasure, x, y);
        Assert.True(sketch.AddItem(item), $"Baú fora do chão em {x}, {y}");
        return item;
    }

    private static FenceRun Ring(Vec2 center, double radius, int bars) => new(
        Enumerable.Range(0, bars).Select(i => center + Vec2.FromAngle(360.0 * i / bars) * radius).ToList(), true);

    /// <summary>Só o passo dos tesouros, com cercas, portas, buracos e escadas dados à mão.</summary>
    private static (PlacementContext Context, List<TreasurePiece> Treasure) Arrange(
        FreeSketch sketch, string style = "Baú fechado", IEnumerable<FenceRun>? fences = null,
        IEnumerable<Chord>? doors = null, IEnumerable<(Vec2 Center, double Radius)>? holes = null,
        Action<PlacementContext>? before = null)
    {
        var context = new PlacementContext(sketch, Options(style));
        foreach (var run in fences ?? []) context.Add(new FencePiece(FenceStyle.Spikes, [run], "Grade", []));
        foreach (var chord in doors ?? []) context.Add(new DoorPiece(chord, DoorForm.Single, "Porta", []));
        foreach (var (center, radius) in holes ?? []) context.BlockHole(center, radius);
        before?.Invoke(context);
        TreasureArranger.Arrange(context);
        return (context, context.Pieces.OfType<TreasurePiece>().ToList());
    }

    /// <summary>Pontos ao longo dos contornos chapados (de um papel, ou de todos).</summary>
    private static IEnumerable<Vec2> Outline(Piece piece, FlatRole? role = null) =>
        from part in piece.Flat
        where role is null || part.Role == role
        from contour in part.Contours
        from i in Enumerable.Range(0, contour.Count)
        from k in Enumerable.Range(0, 6)
        select Vec2.Lerp(contour[i], contour[(i + 1) % contour.Count], k / 6.0);

    private static IEnumerable<Vec2> Corners(ChestBox box) =>
        new OrientedBox(box.Center, box.Width, box.Depth, box.AngleDeg).Corners();

    private static double ToSegments(Vec2 p, IEnumerable<(Vec2 A, Vec2 B)> segments) =>
        segments.Select(s => Geo.DistanceToSegment(p, s.A, s.B)).DefaultIfEmpty(double.MaxValue).Min();

    private static double AngleGap(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360));

    private static void AssertEachChestOnce(FreeSketch sketch, IReadOnlyList<TreasurePiece> treasure)
    {
        foreach (var item in sketch.Items.Where(i => i.Type == Tile.Treasure))
            Assert.True(
                treasure.Sum(p => p.Sources.Count(s => ReferenceEquals(s, item))) == 1, $"Sumiu ou repetiu: {item}");
    }

    private static string Describe(TreasurePiece piece)
    {
        static string N(double v) => v.ToString("F3", CultureInfo.InvariantCulture);
        var sources = string.Join(";", piece.Sources.Select(s => $"{N(s.X)},{N(s.Y)}").Order(StringComparer.Ordinal));
        var flat = string.Join(";", piece.Flat.Select(f =>
            $"{f.Role}:{string.Join(",", f.Contours.SelectMany(c => c).Select(v => N(v.X) + "/" + N(v.Y)))}"));
        var stamps = string.Join(";", piece.Stamps.Select(s =>
            $"{s.Art}@{N(s.At.X)}/{N(s.At.Y)}/{N(s.AngleDeg)}/{N(s.Scale)}"));
        return $"{piece.Name}|{sources}|{flat}|{stamps}";
    }

    private static List<string> Describe(IEnumerable<TreasurePiece> pieces) =>
        pieces.Select(Describe).Order(StringComparer.Ordinal).ToList();

    // Um cacho compacto (a menos de 0,84 uns dos outros): nunca uma fileira.
    private static readonly (double X, double Y)[] Cluster =
        [(0, 0), (0.7, 0), (0.35, 0.62), (-0.35, 0.62), (1.05, 0.62), (0, 1.24), (0.7, 1.24), (-0.7, 0), (1.4, 0)];

    // ---------- Quantos juntos, que tesouro ----------

    [Theory]
    [InlineData(1, TreasureTier.Chest, "Baú")]
    [InlineData(2, TreasureTier.BigChest, "Baú grande (2)")]
    [InlineData(3, TreasureTier.Trove, "Tesouro (3 baús)")]
    [InlineData(5, TreasureTier.Trove, "Tesouro (5 baús)")]
    [InlineData(6, TreasureTier.Hoard, "Monte de tesouro (6 baús)")]
    [InlineData(9, TreasureTier.Hoard, "Monte de tesouro (9 baús)")]
    public void BausJuntosViramUmBauMaiorOuUmTesouro(int count, TreasureTier tier, string name)
    {
        var sketch = Room();
        foreach (var (x, y) in Cluster.Take(count)) Chest(sketch, 8 + x, 7 + y);

        var (context, treasure) = Arrange(sketch);

        var piece = Assert.Single(treasure);
        Assert.Equal(tier, piece.Tier);
        Assert.Equal(name, piece.Name);
        Assert.Equal(count, piece.Sources.Count);
        // Um baú sozinho tem uns 0,8; dois viram um claramente maior.
        var biggest = piece.Chests.Max(c => c.Width);
        if (count == 1) Assert.InRange(biggest, 0.75, 0.85);
        else Assert.True(biggest >= 1.0, $"O maior baú tem {biggest:0.00}");
        Assert.Equal(count >= 3, piece.Flat.Any(p => p.Role == FlatRole.Gold && p.Layer == PieceLayer.Gold));
        if (count >= 6) Assert.True(piece.Chests.Count >= 3, "Um monte tem baús menores em volta");
        // Todo baú desenhado fica registrado para os próximos passos desviarem.
        Assert.Equal(piece.Chests.Count, context.Solids.Count);
        Assert.Equal(count >= 3, piece.PaintLayers.Contains(PieceLayer.Gold));
        Assert.Equal(count >= 3, piece.PaintLayers.Contains(PieceLayer.Ornament));
    }

    [Theory]
    [InlineData("Baú com ouro", "Wood_Ashen")]
    [InlineData("Baú fechado", "Wood_Ashen")]
    [InlineData("Baú de madeira escura", "Wood_Dark")]
    [InlineData("Losango dourado", "")]
    public void OsQuatroEstilosMontamTodosOsTamanhos(string style, string art)
    {
        foreach (var count in new[] { 1, 2, 4, 8 })
        {
            var sketch = Room();
            foreach (var (x, y) in Cluster.Take(count)) Chest(sketch, 8 + x, 7 + y);

            var piece = Assert.Single(Arrange(sketch, style).Treasure);

            Assert.Equal(count, piece.Sources.Count);
            var chests = piece.Flat.Where(p => p.Role == FlatRole.Chest).ToList();
            Assert.Equal(piece.Chests.Count, chests.Count);
            if (style == "Losango dourado")
            {
                // Losangos em cor chapada, sem arte nenhuma, mesmo com arte.
                Assert.All(chests, p => Assert.Equal(4, p.Contours[0].Count));
                Assert.Empty(piece.Stamps);
                Assert.Equal(TreasureLook.Diamond, piece.Look);
            }
            else
            {
                Assert.All(piece.Stamps.Where(s => s.Layer == PieceLayer.Chest), s => Assert.Contains(art, s.Art));
                Assert.All(piece.Stamps, s => Assert.Contains(s.Art, TreasureArt.Files));
                // O baú abaulado de três aros lia como um barril: nenhum estilo fechado o usa mais.
                Assert.All(piece.Stamps, s => Assert.DoesNotContain("Treasure_Chest_Wood_Ashen_A1_1x1", s.Art));
            }
        }
    }

    // ---------- Paredes ----------

    [Theory]
    [InlineData(8, 2.5, 0)]     // parede de cima: a frente para baixo
    [InlineData(15.5, 7, 90)]   // direita
    [InlineData(8, 13.5, 180)]  // de baixo
    [InlineData(2.5, 7, -90)]   // esquerda
    public void BauPertoDaParedeFicaDeCostasParaEla(double x, double y, double angle)
    {
        var sketch = Room();
        Chest(sketch, x, y);

        var box = Assert.Single(Arrange(sketch).Treasure).Chests.Single();

        Assert.True(AngleGap(box.AngleDeg, angle) < 1, $"Ângulo {box.AngleDeg}");
        // O fundo encosta na arte da parede (meia espessura 0,11 na madeira), sem passar por cima.
        var gap = Corners(box).Min(c => sketch.Map.DistanceToWall(c));
        Assert.InRange(gap, 0.12, 0.16);
    }

    [Fact]
    public void TesouroEncostadoNaParedeFicaTodoNoChao()
    {
        var sketch = Room();
        for (var i = 0; i < 5; i++) Chest(sketch, 7 + i * 0.7, 2.45);

        var piece = Assert.Single(Arrange(sketch).Treasure);

        Assert.Equal(0, AngleGap(piece.Chests[0].AngleDeg, 0), 1.0);
        Assert.All(piece.Chests.SelectMany(Corners), c => Assert.True(sketch.Map.Clearance(c) >= 0.1));
        Assert.All(Outline(piece, FlatRole.Gold), p => Assert.True(sketch.Map.Clearance(p) >= -0.01));
    }

    // ---------- O que separa ----------

    [Fact]
    public void ParedeFinaSeparaOsBaus()
    {
        var sketch = new FreeSketch(20, 14);
        sketch.Add(Rect(2, 2, 9, 11));
        sketch.Add(Rect(9.2, 2, 16, 11));
        Chest(sketch, 8.6, 6);
        Chest(sketch, 9.6, 6);

        var (_, treasure) = Arrange(sketch);

        Assert.Equal(2, treasure.Count);
        Assert.All(treasure.SelectMany(p => p.Chests).SelectMany(Corners), c => Assert.True(sketch.Map.IsFloor(c)));
        Assert.All(treasure, p => Assert.All(p.Chests, c => Assert.True((c.Center.X < 9) == (p.Sources[0].X < 9))));
    }

    [Theory]
    [InlineData("nada")]
    [InlineData("grade")]
    [InlineData("porta")]
    [InlineData("fosso")]
    public void GradePortaEFossoSeparamOsBaus(string between)
    {
        var sketch = Room();
        Chest(sketch, 6.9, 7);
        Chest(sketch, 8.1, 7);
        var wall = new FenceRun([new Vec2(7.5, 5), new Vec2(7.5, 9)], false);

        var (context, treasure) = Arrange(
            sketch,
            fences: between == "grade" ? [wall] : null,
            doors: between == "porta" ? [new Chord(new Vec2(7.5, 6.5), new Vec2(7.5, 7.5))] : null,
            holes: between == "fosso" ? [(new Vec2(7.5, 7), 0.4)] : null);

        Assert.Equal(between == "nada" ? 1 : 2, treasure.Count);
        if (between == "nada") return;
        // Cada baú do seu lado, sem passar por cima do que separa.
        foreach (var piece in treasure)
            Assert.All(piece.Chests, c => Assert.True((c.Center.X < 7.5) == (piece.Sources[0].X < 7.5)));
        if (between == "grade")
            Assert.All(treasure.SelectMany(p => Outline(p)),
                v => Assert.True(ToSegments(v, context.FenceSegments) >= 0.15));
        if (between == "porta") // meio quadrado livre de cada lado da porta
            Assert.All(treasure.SelectMany(p => p.Chests).SelectMany(Corners),
                c => Assert.True(Math.Abs(c.X - 7.5) >= 0.49 || c.Y < 6.5 || c.Y > 7.5));
    }

    // ---------- O desenho do usuário (critério de aceitação B) ----------

    /// <summary>A sala do desenho do usuário em que ficam o anel de 12 barras e os 3 baús.</summary>
    private static (FreeSketch Sketch, FenceRun Ring, List<SketchItem> Chests) UserDrawing()
    {
        var sketch = new FreeSketch(30, 40);
        sketch.Add(Polygon(
            (11.15, 24.93), (15.66, 21.63), (15.48, 21.24), (16.6, 20.72), (16.9, 20.3), (17.5, 20.34),
            (17.9, 19.9), (22.2, 16.71), (24.05, 18.02), (25.3, 19.35), (26.6, 20.99), (28.53, 23.76),
            (28.57, 24.0), (23.1, 27.52), (20.88, 29.16), (19.17, 30.52), (16.71, 32.98), (14.3, 30.16),
            (12.39, 27.7), (11.85, 26.67)));
        sketch.Add(Corridor(1.1, (5.9, 8.3), (15, 18.4), (16.9, 20.5)));

        List<SketchItem> chests =
            [Chest(sketch, 20.641, 25.231), Chest(sketch, 21.379, 25.108), Chest(sketch, 20.887, 25.846)];
        Vec2[] bars =
        [
            new(19.533, 24.944), new(20.381, 24.414), new(21.17, 23.798), new(22.078, 23.381),
            new(22.838, 24.031), new(23.508, 24.774), new(23.288, 25.749), new(22.506, 26.373),
            new(21.654, 26.895), new(20.761, 27.345), new(19.976, 26.725), new(19.383, 25.92),
        ];
        foreach (var bar in bars)
            Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, bar.X, bar.Y, "Barra com espinhos")));
        return (sketch, new FenceRun(bars, true), chests);
    }

    [Theory]
    [InlineData("Baú fechado")]
    [InlineData("Baú com ouro")]
    [InlineData("Baú de madeira escura")]
    [InlineData("Losango dourado")]
    public void NoDesenhoDoUsuarioOsTresBausViramUmTesouroDentroDoAnel(string style)
    {
        var (sketch, ring, chests) = UserDrawing();

        var (context, treasure) = Arrange(sketch, style, fences: [ring]);

        var piece = Assert.Single(treasure);
        Assert.Equal(TreasureTier.Trove, piece.Tier);
        Assert.Equal("Tesouro (3 baús)", piece.Name);
        Assert.Equal(chests.OrderBy(c => c.X), piece.Sources.OrderBy(c => c.X));
        var outline = Outline(piece).ToList();
        Assert.All(outline, p =>
        {
            Assert.True(ToSegments(p, context.FenceSegments) >= 0.15, $"Encosta na grade em {p}");
            Assert.True(sketch.Map.DistanceToWall(p) >= 0.15, $"Encosta na parede em {p}");
            Assert.True(Geo.PointInPolygon(ring.Points, p), $"Saiu do anel em {p}");
        });
        // O baú grande não anda mais que o permitido a partir do meio dos três.
        var middle = new Vec2(chests.Average(c => c.X), chests.Average(c => c.Y));
        Assert.True(Vec2.Distance(piece.Chests[0].Center, middle) <= 0.9);
    }

    [Fact]
    public void NaJaulaApertadaOTesouroEncolheEFicaDentro()
    {
        // O anel apertado do caso 27: 11 barras num raio de 1,75 em volta de 5 baús em cruz.
        var sketch = new FreeSketch(20, 16);
        sketch.Add(Rect(2, 2, 18, 14));
        var center = new Vec2(9, 8);
        foreach (var (x, y) in new (double, double)[] { (0, 0), (-0.6, 0), (0.6, 0), (0, -0.6), (0, 0.6) })
            Chest(sketch, center.X + x, center.Y + y);
        var ring = Ring(center, 1.75, 11);

        var (context, treasure) = Arrange(sketch, "Baú com ouro", fences: [ring]);

        var piece = Assert.Single(treasure);
        Assert.Equal("Tesouro (5 baús)", piece.Name);
        Assert.All(Outline(piece), p =>
        {
            Assert.True(ToSegments(p, context.FenceSegments) >= 0.15, $"Encosta na grade em {p}");
            Assert.True(Geo.PointInPolygon(ring.Points, p));
        });
        Assert.All(piece.Stamps.Where(s => s.Layer != PieceLayer.Gold),
            s => Assert.True(Geo.PointInPolygon(ring.Points, s.At)));
    }

    [Fact]
    public void UmRetanguloRegistradoEmVoltaDaJaulaNaoExpulsaOTesouro()
    {
        // Se quem monta as cercas registrar o retângulo do anel inteiro, o meio continua livre.
        var sketch = Room();
        var center = new Vec2(9, 8);
        foreach (var (x, y) in new (double, double)[] { (-0.35, 0), (0.35, 0.1), (0, -0.55) })
            Chest(sketch, center.X + x, center.Y + y);
        var ring = Ring(center, 2, 12);

        var (_, treasure) = Arrange(
            sketch, fences: [ring], before: context => context.Block(new OrientedBox(center, 4.2, 4.2, 0)));

        var piece = Assert.Single(treasure);
        Assert.Equal("Tesouro (3 baús)", piece.Name);
        Assert.All(piece.Placed, c => Assert.False(c.Tight));
        Assert.All(Outline(piece), p => Assert.True(Geo.PointInPolygon(ring.Points, p)));
    }

    [Fact]
    public void NumaJaulaMinusculaOsBausFicamSeparadosLaDentro()
    {
        var sketch = Room();
        var center = new Vec2(9, 8);
        foreach (var (x, y) in new (double, double)[] { (-0.2, 0), (0.2, 0), (0, 0.25) })
            Chest(sketch, center.X + x, center.Y + y);

        var (_, treasure) = Arrange(sketch, fences: [Ring(center, 0.75, 6)]);

        AssertEachChestOnce(sketch, treasure);
        Assert.All(treasure.SelectMany(p => p.Chests),
            c => Assert.True(Vec2.Distance(c.Center, center) < 0.6, $"Saiu da jaula: {c.Center}"));
    }

    // ---------- Fileiras ----------

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(0.8, 0.6)]
    public void FileiraDePropositoContinuaFileira(double dx, double dy)
    {
        var sketch = Room();
        var stroke = sketch.NextStroke();
        for (var i = 0; i < 4; i++)
            Assert.True(sketch.AddItem(new SketchItem(Tile.Treasure, 7 + i * dx, 6 + i * dy, Stroke: stroke)));

        var piece = Assert.Single(Arrange(sketch).Treasure);

        Assert.Equal("Fileira de baús (4)", piece.Name);
        Assert.Equal(4, piece.Chests.Count);
        Assert.DoesNotContain(piece.Flat, p => p.Role == FlatRole.Gold);
        Assert.All(piece.Chests, c => Assert.True(AngleGap(c.AngleDeg, piece.Chests[0].AngleDeg) < 0.1));
        // Em linha, no mesmo passo e cada um perto de onde foi pintado.
        var along = new Vec2(dx, dy).Unit;
        var line = piece.Chests.Select(c => c.Center).OrderBy(c => c.Dot(along)).ToList();
        Assert.All(line, c => Assert.True(Math.Abs((c - line[0]).Dot(along.Perp)) < 0.02));
        var steps = line.Zip(line.Skip(1), Vec2.Distance).ToList();
        Assert.True(steps.Max() - steps.Min() < 0.02);
        Assert.All(piece.Chests,
            c => Assert.True(piece.Sources.Min(s => Vec2.Distance(new Vec2(s.X, s.Y), c.Center)) < 0.2));
    }

    [Fact]
    public void FileirasEmLEncostamCadaUmaNaSuaParede()
    {
        var sketch = Room();
        for (var i = 0; i < 4; i++) Chest(sketch, 2.45 + i, 2.45);
        for (var i = 1; i < 4; i++) Chest(sketch, 2.45, 2.45 + i);

        var piece = Assert.Single(Arrange(sketch).Treasure);

        Assert.Equal("Fileira de baús (7)", piece.Name);
        Assert.Equal(7, piece.Chests.Count);
        foreach (var box in piece.Chests)
        {
            Assert.InRange(Corners(box).Min(c => sketch.Map.DistanceToWall(c)), 0.1, 0.17);
            if (box.Center.Y > 3.2) Assert.True(AngleGap(box.AngleDeg, -90) < 1, $"Na esquerda: {box}");
            if (box.Center.X > 3.2) Assert.True(AngleGap(box.AngleDeg, 0) < 1, $"Em cima: {box}");
        }
        var boxes = piece.Chests.Select(b => new OrientedBox(b.Center, b.Width, b.Depth, b.AngleDeg)).ToList();
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(boxes[i].Overlaps(boxes[j], -0.03), $"{boxes[i]} em cima de {boxes[j]}");
    }

    // ---------- Corredores ----------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    public void NoCorredorEstreitoNadaFicaMaisLargoQueAPassagem(int count)
    {
        var sketch = new FreeSketch(24, 12);
        sketch.Add(Corridor(1, (2, 6), (22, 6)));
        for (var i = 0; i < count; i++) Chest(sketch, 8 + i * 0.6, 6.05);

        var piece = Assert.Single(Arrange(sketch).Treasure);

        Assert.All(piece.Chests.SelectMany(Corners), c => Assert.True(sketch.Map.Clearance(c) >= 0.1, $"{c}"));
        if (count == 2) Assert.True(piece.Chests.Single().Width >= 1.0, "O par é um baú maior, ao longo do corredor");
        if (count < 3) return;
        // De três em diante, em fila de um lado, sem monte que tape a passagem.
        Assert.Equal($"Fileira de baús ({count})", piece.Name);
        Assert.Equal(count, piece.Chests.Count);
        Assert.DoesNotContain(piece.Flat, p => p.Role == FlatRole.Gold);
        Assert.All(piece.Chests, c => Assert.True(AngleGap(c.AngleDeg, piece.Chests[0].AngleDeg) < 1));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void NoFundoDoCorredorOBauOlhaParaQuemChega(int width, int count)
    {
        var sketch = new FreeSketch(24, 12);
        sketch.Add(Corridor(width, (6, 6), (20, 6)));
        var cap = sketch.Map.Raycast(new Vec2(10, 6), new Vec2(-1, 0), 20)!.Value.Point.X;
        if (count == 1) Chest(sketch, cap + 0.5, 6);
        else
        {
            Chest(sketch, cap + 0.5, 5.65);
            Chest(sketch, cap + 0.5, 6.35);
        }

        var box = Assert.Single(Arrange(sketch).Treasure).Chests.Single();

        var front = Vec2.FromAngle(box.AngleDeg + 90); // a fechadura é o lado de baixo da arte
        Assert.True(front.X > 0.95, $"A frente aponta para {front}");
        Assert.All(Corners(box), c => Assert.True(sketch.Map.Clearance(c) >= 0.1));
        if (count == 2) Assert.True(box.Width >= 1.0);
    }

    // ---------- Perigos ----------

    [Fact]
    public void OOuroNaoCobreALavaQueAindaVemDepois()
    {
        var sketch = Room();
        Vec2[] lava = [new(7, 6), new(8, 6), new(9, 6), new(10, 6)];
        foreach (var p in lava) Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, p.X, p.Y, "Lava")));
        foreach (var (x, y) in new (double, double)[] { (7.9, 6.9), (8.6, 6.95), (9.3, 6.9) }) Chest(sketch, x, y);

        var piece = Assert.Single(Arrange(sketch, "Baú com ouro").Treasure);

        var pool = lava.Zip(lava.Skip(1)).ToList();
        Assert.All(Outline(piece, FlatRole.Gold), p => Assert.True(ToSegments(p, pool) >= 0.4, $"Ouro na lava: {p}"));
        Assert.All(piece.Chests.SelectMany(Corners), c => Assert.True(ToSegments(c, pool) >= 0.4));
    }

    [Fact]
    public void FossoEmpurraOTesouroEAlcapaoFechadoFicaEmbaixoDoBau()
    {
        var sketch = Room();
        foreach (var (x, y) in new (double, double)[] { (8, 7), (8.6, 7.2), (8.2, 7.7) }) Chest(sketch, x, y);
        var pit = (Center: new Vec2(9.4, 7.2), Radius: 0.55);

        var piece = Assert.Single(Arrange(sketch, holes: [pit]).Treasure);

        Assert.All(Outline(piece), p => Assert.True(Vec2.Distance(p, pit.Center) >= 0.5, $"No fosso: {p}"));

        // Um baú em cima de um alçapão fechado é um baú com armadilha: fica onde está.
        var trapped = Room();
        Chest(trapped, 8, 7);
        var (_, treasure) = Arrange(trapped, before: context =>
        {
            context.Add(new PitPiece(TrapProfiles.Named("Alçapão de madeira")!, new Vec2(8, 7), 1, 1, 0, "Alçapão", []));
            context.Block(new OrientedBox(new Vec2(8, 7), 1, 1, 0));
            context.BlockHole(new Vec2(8, 7), 0.5);
        });
        Assert.True(Vec2.Distance(Assert.Single(treasure).Chests.Single().Center, new Vec2(8, 7)) < 0.05);
    }
    // Um tesouro pintado em volta de um alçapão fechado (nada em cima dele) não pode enterrá-lo.
    [Fact]
    public void TesouroEmVoltaDeUmAlcapaoFechadoNaoOEnterra()
    {
        var random = new Random(3);
        var worst = 0.0;
        var buried = 0;
        for (var round = 0; round < 60; round++)
        {
            var sketch = Room();
            var hatch = new Vec2(8.5, 7.5);
            Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, hatch.X, hatch.Y, "Alçapão de madeira")));
            for (var i = 0; i < 2 + round % 6; i++)
            {
                var spot = hatch + Vec2.FromAngle(random.NextDouble() * 360) * (0.75 + random.NextDouble() * 0.7);
                sketch.AddItem(new SketchItem(Tile.Treasure, spot.X, spot.Y));
            }
            var layout = PlacementEngine.Arrange(sketch, Options(round % 2 == 0 ? "Baú fechado" : "Baú com ouro"));
            Assert.Empty(layout.Errors);
            var pit = Assert.Single(layout.Pieces.OfType<PitPiece>());
            var box = new OrientedBox(pit.Center, pit.Length, pit.Width, pit.AngleDeg);
            var boxes = layout.Pieces.OfType<TreasurePiece>().SelectMany(p => p.Chests)
                .Select(c => new OrientedBox(c.Center, c.Width, c.Depth, c.AngleDeg)).ToList();
            var inside = (from i in Enumerable.Range(0, 20)
                          from j in Enumerable.Range(0, 20)
                          select box.Center + box.Along * (box.Width * ((i + 0.5) / 20 - 0.5)) +
                                 box.Across * (box.Height * ((j + 0.5) / 20 - 0.5))).ToList();
            var covered = (double)inside.Count(p => boxes.Any(b => b.Contains(p))) / inside.Count;
            worst = Math.Max(worst, covered);
            if (covered > 0.35) buried++;
        }
        Assert.True(buried == 0, $"{buried} de 60 com o alçapão mais de 35% coberto (pior: {worst:0.00})");
    }


    [Fact]
    public void OTesouroDesviaDasEscadas()
    {
        var sketch = Room();
        foreach (var (x, y) in new (double, double)[] { (8.7, 7), (9.4, 7.1), (9.1, 7.7) }) Chest(sketch, x, y);
        var stairs = new OrientedBox(new Vec2(8, 7.1), 0.9, 0.9, 0);

        var (_, treasure) = Arrange(sketch, before: context => context.Add(
            new StairsPiece(Tile.Entrance, stairs.Center, 0.9, 0.9, 0, "Entrada", [])));

        var piece = Assert.Single(treasure);
        Assert.All(piece.Chests,
            c => Assert.False(new OrientedBox(c.Center, c.Width, c.Depth, c.AngleDeg).Overlaps(stairs, -0.02)));
        Assert.All(Outline(piece, FlatRole.Gold), p => Assert.False(stairs.Contains(p, -0.03), $"Ouro na escada: {p}"));
    }

    // ---------- Casos estranhos ----------

    [Fact]
    public void BauFundoNaRochaSoApareceNaTelaDeDesenho()
    {
        var sketch = Room();
        Chest(sketch, 8, 7);
        // Só um arquivo consegue pôr um objeto na rocha.
        var json = sketch.ToJson().Replace("\"Items\":[", "\"Items\":[{\"Type\":\"Treasure\",\"X\":0.6,\"Y\":7},");
        var loaded = FreeSketch.FromJson(json);
        Assert.Equal(2, loaded.Items.Count);

        var (context, treasure) = Arrange(loaded);

        AssertEachChestOnce(loaded, treasure);
        var buried = Assert.Single(treasure, p => p.Look == TreasureLook.Hidden);
        Assert.Equal("Baú (dentro da rocha)", buried.Name);
        Assert.NotEmpty(buried.Flat);
        Assert.Single(context.Solids); // só o baú do chão
    }

    [Fact]
    public void RepetidosEArrastesEnormesNaoQuebram()
    {
        var piled = Room();
        for (var i = 0; i < 7; i++) Assert.True(piled.AddItem(new SketchItem(Tile.Treasure, 8, 7)));
        var one = Assert.Single(Arrange(piled).Treasure);
        Assert.Equal(7, one.Sources.Count);

        var longRoom = new FreeSketch(130, 12);
        longRoom.Add(Rect(2, 2, 128, 10));
        longRoom.Add(Corridor(1, (2, 11), (128, 11)));
        var drag = longRoom.NextStroke();
        for (var i = 0; i < 120; i++)
        {
            Assert.True(longRoom.AddItem(new SketchItem(Tile.Treasure, 4 + i, 6, Stroke: drag)));
            Assert.True(longRoom.AddItem(new SketchItem(Tile.Treasure, 4 + i, 11, Stroke: drag + 1)));
        }
        var treasure = Arrange(longRoom).Treasure;
        AssertEachChestOnce(longRoom, treasure);
        Assert.Contains(treasure, p => p.Name == "Fileira de baús (120)");
    }

    [Fact]
    public void NoMotorCompletoNadaFalhaNemSome()
    {
        var (sketch, _, _) = UserDrawing();

        var layout = PlacementEngine.Arrange(sketch, Options("Baú com ouro"));

        Assert.Empty(layout.Errors);
        AssertEachChestOnce(sketch, layout.Pieces.OfType<TreasurePiece>().ToList());
    }

    // ---------- Sempre igual e local ----------

    [Fact]
    public void MexerLongeNaoMudaOsOutrosTesouros()
    {
        var sketch = new FreeSketch(50, 20);
        sketch.Add(Rect(2, 2, 18, 18));
        sketch.Add(Rect(30, 2, 48, 18));
        foreach (var (x, y) in Cluster.Take(4)) Chest(sketch, 8 + x, 7 + y);
        Chest(sketch, 2.5, 12);
        Chest(sketch, 14, 14);
        var before = Describe(Arrange(sketch, "Baú com ouro").Treasure);

        var far = Chest(sketch, 40, 9);
        Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, 44, 14, "Lava")));
        var after = Arrange(sketch, "Baú com ouro").Treasure.Where(p => !p.Sources.Contains(far));

        Assert.Equal(before, Describe(after));
    }

    // ---------- Estresse (do protótipo do motor) ----------

    /// <summary>Salas tortas e corredores sorteados, cercas, fossos e cachos e arrastes de baús.</summary>
    private static (FreeSketch Sketch, List<FenceRun> Fences, List<(Vec2, double)> Holes) Scene(int seed)
    {
        var rng = new Random(seed);
        var sketch = new FreeSketch(40, 30);
        var centers = new List<Vec2>();
        for (var r = 0; r < 4; r++)
        {
            var c = new Vec2(rng.Next(6, 34), rng.Next(6, 24));
            centers.Add(c);
            var sides = rng.Next(3, 8);
            var spin = rng.NextDouble() * 360;
            sketch.Add(new SketchShape(ShapeKind.Room, Enumerable.Range(0, sides)
                .Select(i => (c + Vec2.FromAngle(spin + 360.0 * i / sides) * (2 + rng.NextDouble() * 3)).ToStrokePoint())
                .ToList()));
        }
        for (var r = 1; r < centers.Count; r++)
            sketch.Add(new SketchShape(ShapeKind.Corridor,
                [centers[r - 1].ToStrokePoint(), centers[r].ToStrokePoint()], 1 + rng.Next(3) * 0.5));

        var floor = new List<Vec2>();
        for (var y = 1.0; y < 29; y += 0.25)
            for (var x = 1.0; x < 39; x += 0.25)
                if (sketch.Map.IsFloor(new Vec2(x, y))) floor.Add(new Vec2(x, y));

        for (var g = 0; g < 6; g++)
        {
            var at = floor[rng.Next(floor.Count)];
            var n = rng.Next(1, 10);
            for (var i = 0; i < n; i++)
                sketch.Place(new SketchItem(
                    Tile.Treasure, at.X + rng.NextDouble() * 2.4 - 1.2, at.Y + rng.NextDouble() * 2.4 - 1.2));
        }
        for (var d = 0; d < 2; d++) // arrastes: um a cada quadrado
        {
            var start = floor[rng.Next(floor.Count)];
            var direction = Vec2.FromAngle(rng.NextDouble() * 360);
            var stroke = sketch.NextStroke();
            var length = rng.Next(2, 8);
            for (var i = 0; i < length; i++)
            {
                var p = start + direction * i;
                sketch.Place(new SketchItem(Tile.Treasure, p.X, p.Y, Stroke: stroke));
            }
        }

        var fences = new List<FenceRun>();
        var holes = new List<(Vec2, double)>();
        for (var f = 0; f < 3; f++)
        {
            var p = floor[rng.Next(floor.Count)];
            var a = rng.NextDouble() * 360;
            var points = new List<Vec2> { p };
            var count = rng.Next(1, 6);
            for (var k = 0; k < count; k++)
            {
                p += Vec2.FromAngle(a);
                points.Add(p);
                a += 30;
            }
            fences.Add(new FenceRun(points, false));
            holes.Add((floor[rng.Next(floor.Count)], 0.55));
        }
        return (sketch, fences, holes);
    }

    [Fact]
    public void EstresseCenasSorteadasObedecemAsRegras()
    {
        const int rounds = 300;
        int groups = 0, chests = 0, tight = 0, overlaps = 0, rows = 0;
        var slowest = 0.0;
        var problems = new List<string>();
        for (var seed = 0; seed < rounds; seed++)
        {
            var (sketch, fences, holes) = Scene(seed);
            var style = Styles[seed % Styles.Length];
            var watch = Stopwatch.StartNew();
            var (context, treasure) = Arrange(sketch, style, fences, holes: holes);
            slowest = Math.Max(slowest, watch.Elapsed.TotalMilliseconds);

            AssertEachChestOnce(sketch, treasure);
            groups += treasure.Count;
            var segments = context.FenceSegments.ToList();
            var placed = new List<OrientedBox>();
            foreach (var piece in treasure)
            {
                Assert.NotEmpty(piece.Flat);
                Assert.All(piece.Flat.SelectMany(p => p.Contours).SelectMany(c => c),
                    v => Assert.True(double.IsFinite(v.X) && double.IsFinite(v.Y)));
                if (piece.Look == TreasureLook.Hidden) continue;
                if (piece.Name.StartsWith("Fileira", StringComparison.Ordinal)) rows++;

                foreach (var chest in piece.Placed)
                {
                    chests++;
                    if (chest.Tight)
                    {
                        tight++;
                        continue;
                    }
                    var corners = chest.Box.Corners();
                    for (var i = 0; i < 4; i++)
                        for (var k = 0; k <= 4; k++)
                        {
                            var p = Vec2.Lerp(corners[i], corners[(i + 1) % 4], k / 4.0);
                            if (sketch.Map.Clearance(p, 2) < -0.08)
                                problems.Add($"{seed}: baú na rocha em {p}");
                        }
                    foreach (var (a, b) in segments)
                        for (var t = 0.0; t <= 1; t += 0.05)
                            if (chest.Box.Contains(Vec2.Lerp(a, b, t), -0.04))
                            {
                                problems.Add($"{seed}: baú em cima da grade em {chest.Box.Center}");
                                break;
                            }
                    if (placed.Any(o => o.Overlaps(chest.Box, -0.12))) overlaps++;
                    placed.Add(chest.Box);
                }

                foreach (var p in Outline(piece, FlatRole.Gold))
                {
                    if (sketch.Map.Clearance(p, 2) < -0.05) problems.Add($"{seed}: ouro na rocha em {p}");
                    if (ToSegments(p, segments) < 0.14) problems.Add($"{seed}: ouro na grade em {p}");
                }
                foreach (var stamp in piece.Stamps.Where(s => s.Layer == PieceLayer.Ornament))
                    if (!sketch.Map.IsFloor(stamp.At)) problems.Add($"{seed}: enfeite na rocha em {stamp.At}");

                // Um baú sozinho ou numa fileira não sai de perto de onde foi pintado.
                if (piece.Name == "Baú" || piece.Name.StartsWith("Fileira", StringComparison.Ordinal))
                    foreach (var chest in piece.Placed.Where(c => !c.Tight))
                        if (piece.Sources.Min(s => Vec2.Distance(new Vec2(s.X, s.Y), chest.Box.Center)) > 0.61)
                            problems.Add($"{seed}: andou demais em {chest.Box.Center}");
            }

            // Os mesmos baús postos em outra ordem dão exatamente o mesmo resultado.
            var shuffled = new FreeSketch(sketch.Width, sketch.Height);
            foreach (var shape in sketch.Shapes) shuffled.Add(shape);
            var random = new Random(seed + 1);
            foreach (var item in sketch.Items.OrderBy(_ => random.Next())) Assert.True(shuffled.AddItem(item));
            if (!Describe(treasure).SequenceEqual(Describe(Arrange(shuffled, style, fences, holes: holes).Treasure)))
                problems.Add($"{seed}: o resultado mudou com a ordem dos baús");
        }

        output.WriteLine(
            $"{rounds} cenas, {groups} peças ({rows} fileiras), {chests} baús desenhados, {tight} no aperto, " +
            $"{overlaps} sobrepostos; arranjo mais lento: {slowest:0} ms");
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(20)) + $"\n({problems.Count} problemas)");
        Assert.True(tight <= chests / 50, $"{tight} de {chests} baús no aperto");
        Assert.True(overlaps <= chests / 50, $"{overlaps} de {chests} baús sobrepostos");
    }

    // ---------- Pintura ----------

    private static SKColor PixelAt(byte[] png, Vec2 at, int cell)
    {
        using var image = SKBitmap.Decode(png);
        return image.GetPixel((int)(at.X * cell), (int)(at.Y * cell));
    }

    /// <summary>A mesma cor, com folga para a sombra de um vizinho.</summary>
    private static void AssertColor(SKColor expected, SKColor actual) => Assert.True(
        Math.Abs(expected.Red - actual.Red) <= 40 && Math.Abs(expected.Green - actual.Green) <= 40 &&
        Math.Abs(expected.Blue - actual.Blue) <= 40, $"Esperava {expected}, veio {actual}");

    /// <summary>Um ponto bem no ouro, longe dos baús, dos enfeites e das paredes.</summary>
    private static Vec2 GoldSpot(FreeSketch sketch, TreasurePiece piece)
    {
        var gold = piece.Flat.Single(p => p.Role == FlatRole.Gold);
        for (var radius = 0.3; radius < 3; radius += 0.05)
            for (var turn = 0; turn < 360; turn += 5)
            {
                var p = piece.Center + Vec2.FromAngle(turn) * radius;
                if (gold.Contours.Any(c => Geo.PointInPolygon(c, p) &&
                                           Enumerable.Range(0, c.Count).All(i =>
                                               Geo.DistanceToSegment(p, c[i], c[(i + 1) % c.Count]) > 0.1)) &&
                    piece.Placed.All(c => !c.Box.Contains(p, 0.15)) &&
                    piece.Stamps.Where(s => s.Layer == PieceLayer.Ornament).All(s => Vec2.Distance(s.At, p) > 0.3) &&
                    sketch.Map.DistanceToWall(p) > 0.4)
                    return p;
            }
        throw new InvalidOperationException("Não há um ponto livre no ouro.");
    }

    [Fact]
    public void SemArteApareceEmCoresChapadas()
    {
        var sketch = Room();
        foreach (var (x, y) in Cluster.Take(4)) Chest(sketch, 8 + x, 7 + y);
        var options = Options();
        var piece = Assert.Single(PlacementEngine.Arrange(sketch, options).Pieces.OfType<TreasurePiece>());

        var result = DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = 40, Placement = options });

        Assert.Empty(result.Warnings);
        Assert.Equal(FlatPalette.Gold, PixelAt(result.Png, GoldSpot(sketch, piece), 40));
        var main = piece.Chests[0];
        Assert.Equal(FlatPalette.Chest, PixelAt(result.Png, main.Center, 40));
    }

    /// <summary>
    /// Uma pasta de arte de mentira: em cada arquivo de tesouro, um retângulo de uma cor com uma borda
    /// transparente (em pixels de uma imagem de 200), como a arte de verdade. Null = o arquivo falta.
    /// </summary>
    private string Library(Func<string, (SKColor Color, int Border)?> art)
    {
        var root = Directory.CreateTempSubdirectory("masmorra-tesouro-").FullName;
        _folders.Add(root);
        var core = Path.Combine(root, "webp", "!Core_Settlements");
        Directory.CreateDirectory(core);
        foreach (var file in TreasureArt.Files)
        {
            Assert.StartsWith("1|", file);
            if (art(file) is not var (color, border)) continue;
            var (width, height) = file.Contains("_3x3") ? (600, 600)
                : file.Contains("_2x2") ? (400, 400)
                : file.Contains("_2x1") ? (400, 200)
                : (200, 200);
            var path = Path.Combine(core, file[2..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var bitmap = new SKBitmap(width, height);
            bitmap.Erase(SKColors.Transparent);
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = color })
                canvas.DrawRect(SKRect.Create(border, border, width - 2 * border, height - 2 * border), paint);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
        }
        return root;
    }

    private static readonly SKColor ChestInk = new(255, 0, 255), GoldInk = new(0, 255, 255), GemInk = new(255, 0, 0);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ComArteCadaCamadaSaiNoLugarEOQueFaltarViraCorChapada(bool semOuro)
    {
        var library = Library(file =>
            file.Contains("/Chests/") ? (ChestInk, 40)
            : !file.Contains("Coins/") && !file.Contains("Treasure_Piles/") ? (GemInk, 70)
            : semOuro ? null : (GoldInk, 0));
        var style = new MapStyle { Treasure = "Baú com ouro", Wall = "Madeira" };
        var tileset = MapCatalog.CreateTileset(style, library);
        var sketch = Room();
        foreach (var (x, y) in Cluster.Take(4)) Chest(sketch, 8 + x, 7 + y);
        var options = new DrawingOptions { CellSize = 40, Seed = 541027, AutomaticDoors = false };
        var piece = Assert.Single(PlacementEngine
            .Arrange(sketch, DrawingRenderer.PlacementFor(tileset, options)).Pieces.OfType<TreasurePiece>());

        var result = DrawingRenderer.Render(sketch, tileset, options);

        Assert.Equal(semOuro, result.Warnings.Any(w => w.Contains("Coin", StringComparison.Ordinal)));
        Assert.DoesNotContain(result.Warnings, w => w.Contains("Chests", StringComparison.Ordinal));
        AssertColor(ChestInk, PixelAt(result.Png, piece.Chests[0].Center, 40));
        AssertColor(semOuro ? FlatPalette.Gold : GoldInk, PixelAt(result.Png, GoldSpot(sketch, piece), 40));
        // Os enfeites vêm por cima de tudo.
        var gem = piece.Stamps.Last(s => s.Layer == PieceLayer.Ornament);
        AssertColor(GemInk, PixelAt(result.Png, gem.At, 40));
    }

    [Fact]
    public void LosangoDouradoFicaChapadoMesmoComArte()
    {
        var tileset = MapCatalog.CreateTileset(
            new MapStyle { Treasure = "Losango dourado" }, Library(_ => (new SKColor(255, 0, 255), 0)));
        var sketch = Room();
        Chest(sketch, 8, 7);

        var result = DrawingRenderer.Render(sketch, tileset, new DrawingOptions { CellSize = 40 });

        Assert.Equal(FlatPalette.Chest, PixelAt(result.Png, new Vec2(8, 6.9), 40));
    }

    [Fact]
    public void TilesetProprioUsaAImagemDeBauDele()
    {
        var folder = Directory.CreateTempSubdirectory("masmorra-tesouro-").FullName;
        _folders.Add(folder);
        var chest = Path.Combine(folder, "bau.png");
        using (var bitmap = new SKBitmap(200, 200))
        {
            bitmap.Erase(SKColors.Red);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(chest, data.ToArray());
        }
        var tileset = Tileset.Create(200, new Dictionary<Tile, string?> { [Tile.Treasure] = chest }, walls: null);
        var sketch = Room();
        Chest(sketch, 5, 7);
        foreach (var (x, y) in Cluster.Take(4)) Chest(sketch, 10 + x, 7 + y);

        var result = DrawingRenderer.Render(sketch, tileset, new DrawingOptions { CellSize = 32 });

        Assert.Empty(result.Warnings);
        var pieces = PlacementEngine.Arrange(sketch, DrawingRenderer.PlacementFor(tileset, new DrawingOptions()))
            .Pieces.OfType<TreasurePiece>().ToList();
        Assert.All(pieces, p => Assert.Equal(SKColors.Red, PixelAt(result.Png, p.Chests[0].Center, 32)));
    }

    // ---------- Escadas ----------

    // Uma sala com um corredor sem saída; a escada num canto da sala ou no fundo do corredor.
    private static (FreeSketch Sketch, Vec2 Stairs) StairsPlace(string place)
    {
        var sketch = new FreeSketch(24, 16);
        sketch.Add(Rect(2, 4, 9, 12));
        sketch.Add(Corridor(place == "corredor 1" ? 1 : 2, (8, 8), (16, 8)));
        return (sketch, place == "canto" ? new Vec2(2.7, 4.7) : new Vec2(15.945, 7.922));
    }

    [Theory]
    [InlineData("corredor 2", Tile.Entrance)]
    [InlineData("corredor 1", Tile.Entrance)]
    [InlineData("canto", Tile.Entrance)]
    [InlineData("corredor 2", Tile.Exit)]
    public void BauPertoDaEscadaNuncaSomeDebaixoDela(string place, Tile stairs)
    {
        var tested = 0;
        var hidden = new List<string>();
        for (var distance = 0.6; distance <= 1.75; distance += 0.1)
            for (var turn = 0; turn < 360; turn += 20)
            {
                var (sketch, at) = StairsPlace(place);
                Assert.True(sketch.Place(new SketchItem(stairs, at.X, at.Y)));
                var spot = at + Vec2.FromAngle(turn) * distance;
                if (!sketch.Map.IsFloor(spot) || !sketch.Place(new SketchItem(Tile.Treasure, spot.X, spot.Y))) continue;
                tested++;

                var layout = PlacementEngine.Arrange(sketch, Options());
                Assert.Empty(layout.Errors);

                // O baú aparece por cima: o botão direito nele nunca leva a escada.
                foreach (var box in layout.Pieces.OfType<TreasurePiece>().SelectMany(p => p.Chests))
                    if (layout.PieceAt(box.Center, 0) is not TreasurePiece) hidden.Add($"{spot}");
            }
        Assert.True(tested > 10, $"só {tested} posições");
        Assert.True(hidden.Count == 0, $"{hidden.Count} de {tested} debaixo de outra peça: {string.Join(" ", hidden.Take(5))}");
    }

    // ---------- Corredor estreito ----------

    [Theory]
    [InlineData("Baú fechado")]
    [InlineData("Baú com ouro")]
    public void DoisBausNumCorredorEstreitoDeixamPassagem(string style)
    {
        var sketch = new FreeSketch(20, 12);
        sketch.Add(Corridor(1, (2, 3.5), (18, 3.5)));
        Chest(sketch, 9, 3.5);
        Chest(sketch, 9.7, 3.5);

        var piece = Assert.Single(Arrange(sketch, style).Treasure);

        // O chão entre a arte das paredes tem 0,78: tem de sobrar um pouco de passagem.
        var box = Assert.Single(piece.Chests);
        var taken = Corners(box).Max(p => p.Y) - Corners(box).Min(p => p.Y);
        Assert.True(taken <= 0.78 - 0.17, $"ocupa {taken:0.00} dos 0,78");
        Assert.True(box.Width >= 0.98, $"largura {box.Width:0.00}");
    }

    // ---------- Desempenho ----------

    [Fact]
    public void MapaDe200Por200Com2500ObjetosEhRapido()
    {
        var rng = new Random(5);
        var sketch = new FreeSketch(200, 200);
        for (var gx = 0; gx < 9; gx++)
            for (var gy = 0; gy < 9; gy++)
            {
                double x = 3 + gx * 21.5, y = 3 + gy * 21.5;
                sketch.Add(Rect(x, y, x + 10 + rng.Next(7), y + 10 + rng.Next(7)));
                if (gx < 8) sketch.Add(Corridor(1, (x + 9, y + 4), (x + 22, y + 4)));
                if (gy < 8) sketch.Add(Corridor(1.5, (x + 4, y + 9), (x + 4, y + 22)));
            }
        string[] kinds = ["Lava", "Barra com espinhos", "Estrepes", "Runa mágica", "Besta"];
        while (sketch.Items.Count < 2500)
        {
            var at = new Vec2(3 + rng.NextDouble() * 194, 3 + rng.NextDouble() * 194);
            if (!sketch.Map.IsFloor(at)) continue;
            var chest = rng.Next(4) == 0;
            var stroke = sketch.NextStroke();
            var direction = Vec2.FromAngle(rng.NextDouble() * 360);
            for (var i = rng.Next(1, 4); i > 0 && sketch.Items.Count < 2500; i--)
            {
                sketch.AddItem(new SketchItem(
                    chest ? Tile.Treasure : Tile.Trap, at.X, at.Y, chest ? null : kinds[rng.Next(kinds.Length)],
                    Stroke: stroke));
                at += direction * (chest ? 0.7 : 1);
            }
        }

        var times = new List<double>();
        for (var round = 0; round < 3; round++)
        {
            var context = new PlacementContext(sketch, Options("Baú com ouro"));
            var watch = Stopwatch.StartNew();
            TreasureArranger.Arrange(context);
            times.Add(watch.Elapsed.TotalMilliseconds);
            if (round == 0) AssertEachChestOnce(sketch, context.Pieces.OfType<TreasurePiece>().ToList());
        }

        var chests = sketch.Items.Count(i => i.Type == Tile.Treasure);
        output.WriteLine($"{chests} baús em 2500 objetos num mapa 200x200: {string.Join(", ", times.Select(t => $"{t:0} ms"))}");
        // Folga grande para máquinas ocupadas: o medido num computador livre fica abaixo de 150 ms.
        Assert.True(times.Min() < 1500, $"Levou {times.Min():0} ms");
    }
}
