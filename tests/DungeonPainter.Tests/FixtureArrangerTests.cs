using System.Text.Json.Nodes;
using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

/// <summary>As peças que se orientam sozinhas: escadas, buracos, guilhotinas, bestas e o resto.</summary>
public sealed class FixtureArrangerTests : IDisposable
{
    private const double W = 0.11; // parede de madeira, a do usuário

    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-pecas-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static PlacementOptions Options(int seed = 7) => new() { Seed = seed, WallHalf = W };

    private static MapLayout Arrange(FreeSketch sketch, PlacementOptions? options = null)
    {
        var layout = PlacementEngine.Arrange(sketch, options ?? Options());
        Assert.Empty(layout.Errors);
        Assert.All(sketch.Items, item => Assert.True(layout.PiecesOf(item).Any(), $"Sumiu: {item}"));
        return layout;
    }

    // ---------- Desenhos de teste ----------

    private static void Room(FreeSketch sketch, double x, double y, double width, double height, double angle = 0)
    {
        var center = new Vec2(x + width / 2, y + height / 2);
        sketch.Add(new SketchShape(ShapeKind.Room,
            FlatShapes.Rect(center, width, height, angle).Select(v => v.ToStrokePoint()).ToList()));
    }

    private static void Corridor(FreeSketch sketch, Vec2 a, Vec2 b, double width = 1) =>
        sketch.Add(new SketchShape(ShapeKind.Corridor, [a.ToStrokePoint(), b.ToStrokePoint()], width));

    private static FreeSketch Hall(double angle = 0)
    {
        var sketch = new FreeSketch(40, 30);
        Room(sketch, 8, 6, 22, 16, angle);
        return sketch;
    }

    private static SketchItem Trap(FreeSketch sketch, string? kind, double x, double y, int? stroke = null)
    {
        var item = new SketchItem(Tile.Trap, x, y, kind, Stroke: stroke);
        Assert.True(sketch.AddItem(item), $"fora do chão: {x} {y}");
        return item;
    }

    /// <summary>Um ponto dado no referencial de uma sala girada em volta do centro dela.</summary>
    private static Vec2 InRoom(double angle, double u, double v) => new Vec2(19, 14) + new Vec2(u, v).Rotate(angle);

    /// <summary>Objetos que só um arquivo consegue ter (por exemplo, com o centro na rocha).</summary>
    private static FreeSketch WithFileItems(FreeSketch sketch, params SketchItem[] items)
    {
        var json = JsonNode.Parse(sketch.ToJson())!.AsObject();
        var list = json["Items"]!.AsArray();
        foreach (var item in items)
            list.Add(new JsonObject
            {
                ["Type"] = item.Type.ToString(), ["X"] = item.X, ["Y"] = item.Y, ["TrapKind"] = item.TrapKind,
            });
        return FreeSketch.FromJson(json.ToJsonString());
    }

    // ---------- Ajudas ----------

    private static IReadOnlyList<OrientedBox> Boxes(Piece piece) => piece switch
    {
        PitPiece pit => pit.Footprint(),
        ObjectPiece o => [new OrientedBox(o.Center, o.Width, o.Height, o.AngleDeg)],
        StairsPiece s => [new OrientedBox(s.Center, s.Width, s.Height, s.AngleDeg)],
        _ => [],
    };

    private static double Overlap(Piece a, Piece b) =>
        Boxes(a).Sum(x => Boxes(b).Sum(y => FixtureMath.OverlapArea(x, y)));

    private static void NoPitOverlaps(MapLayout layout)
    {
        var pits = layout.Pieces.OfType<PitPiece>().ToList();
        for (var i = 0; i < pits.Count; i++)
            for (var j = i + 1; j < pits.Count; j++)
                Assert.True(Overlap(pits[i], pits[j]) < 0.02, $"{pits[i].Name} cobre {pits[j].Name}");
    }

    private static T Single<T>(MapLayout layout) where T : Piece => Assert.Single(layout.Pieces.OfType<T>());

    private static double Mod(double a, double b, double period) => Math.Abs(Math.IEEERemainder(a - b, period));

    /// <summary>A pegada chapada inteira no chão, sem passar da face da parede (fora o que é embutido).</summary>
    private static void OnFloor(FreeSketch sketch, Piece piece, double clearance = W - 0.085)
    {
        foreach (var contour in piece.Flat.SelectMany(f => f.Contours))
            for (var i = 0; i < contour.Count; i++)
                foreach (var t in new[] { 0.0, 0.5 })
                {
                    var v = Vec2.Lerp(contour[i], contour[(i + 1) % contour.Count], t);
                    Assert.True(sketch.Map.Clearance(v, 1) >= clearance - 0.006,
                        $"{piece.Name} passa da parede em {v}: {sketch.Map.Clearance(v, 1):F3}");
                }
    }

    // ---------- Entrada e saída ----------

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(-37)]
    public void EscadaEncostaNaParedeInclinadaComOFundoNela(double angle)
    {
        var sketch = Hall(angle);
        var near = InRoom(angle, 0, -7.4); // 0,6 da parede de cima (no referencial da sala)
        Assert.True(sketch.AddItem(new SketchItem(Tile.Entrance, near.X, near.Y)));

        var stairs = Single<StairsPiece>(Arrange(sketch));

        // O lado alto (o de cima da arte) fica virado para a parede.
        var back = Vec2.FromAngle(stairs.AngleDeg - 90);
        Assert.True(back.Dot(new Vec2(0, -1).Rotate(angle)) > 0.99, $"Fundo para {back}.");
        var wallGap = sketch.Map.Raycast(stairs.Center, back, 3)!.Value.Distance - stairs.Height / 2;
        Assert.InRange(wallGap, -0.01, W);
        Assert.True(Vec2.Distance(stairs.Center, near) <= 0.76);
        OnFloor(sketch, stairs);
    }

    [Fact]
    public void EscadaNoFimDoCorredorOcupaALarguraEDesceDeVolta()
    {
        var sketch = new FreeSketch(30, 20);
        Room(sketch, 16, 4, 10, 10);
        Corridor(sketch, new(3, 9), new(17, 9));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Exit, 3.8, 9)));

        var stairs = Single<StairsPiece>(Arrange(sketch));

        var back = Vec2.FromAngle(stairs.AngleDeg - 90);
        Assert.True(back.X < -0.99, $"Fundo para {back}."); // o fundo do corredor fica à esquerda
        Assert.InRange(stairs.Width, 0.75, 0.95);           // a largura do corredor, entre as paredes
        OnFloor(sketch, stairs);
    }

    [Fact]
    public void SaidaTemArteBemDiferenteDosAlcapoes()
    {
        var sketch = Hall();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Exit, 19, 6.6)));
        var steps = Solid("degraus", SKColors.Yellow);
        var hatch = Solid("alcapao", SKColors.Magenta);
        var tiles = Tileset.Create(
            200, new Dictionary<Tile, string?> { [Tile.Exit] = hatch, [Tile.Entrance] = hatch }, walls: null,
            showGrid: false, artPaths: path => path == FixtureArt.ExitStairs ? steps : Path.Combine(_folder, "nada"));

        using var image = Render(sketch, tiles);

        var stairs = Single<StairsPiece>(Arrange(sketch));
        var front = stairs.Center + Vec2.FromAngle(stairs.AngleDeg + 90) * (stairs.Height * 0.3);
        Assert.Equal(SKColors.Yellow, At(image, front)); // os degraus da saída, não o alçapão do tileset
        var door = stairs.Center + Vec2.FromAngle(stairs.AngleDeg - 90) * (stairs.Height / 2 - 0.05);
        var light = At(image, door);
        Assert.True(light is { Red: > 240, Green: > 230 }, $"Sem a luz do dia no vão: {light}.");
    }

    private Tileset ExitTiles()
    {
        var steps = Solid("degraus", SKColors.Gray);
        var hatch = Solid("alcapao", SKColors.Magenta);
        return Tileset.Create(
            200, new Dictionary<Tile, string?> { [Tile.Exit] = hatch, [Tile.Entrance] = hatch }, walls: null,
            showGrid: false, artPaths: path => path == FixtureArt.ExitStairs ? steps : Path.Combine(_folder, "nada"));
    }

    [Fact]
    public void ClaridadeDaSaidaNaoPintaAParedeNemARocha()
    {
        var sketch = Hall();
        var empty = Hall();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Exit, 19, 6.6)));
        var tiles = ExitTiles();

        using var with = Render(sketch, tiles);
        using var without = Render(empty, tiles);

        var stairs = Single<StairsPiece>(Arrange(sketch));
        var box = new OrientedBox(stairs.Center, stairs.Width, stairs.Height, stairs.AngleDeg);
        var changed = 0;
        for (var y = 4.0; y < 9; y += 0.05)
            for (var x = 15.0; x < 23; x += 0.05)
            {
                var at = new Vec2(x, y);
                var onRockOrWall = !sketch.Map.IsFloor(at) || sketch.Map.DistanceToWall(at, 0.2) < W - 0.03;
                if (onRockOrWall && !box.Contains(at, 0.1) && At(with, at) != At(without, at)) changed++;
            }
        Assert.True(changed == 0, $"{changed} pontos da parede ou da rocha mudaram.");
    }

    [Fact]
    public void SaidaNoMeioDaSalaNaoDesenhaUmVaoSoltoNoChao()
    {
        var sketch = Hall();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Exit, 19, 14)));

        using var image = Render(sketch, ExitTiles());

        var stairs = Single<StairsPiece>(Arrange(sketch));
        var back = stairs.Center + Vec2.FromAngle(stairs.AngleDeg - 90) * (stairs.Height / 2 - 0.05);
        var color = At(image, back);
        Assert.False(color is { Red: > 250, Green: > 225 }, $"Vão de luz sem parede atrás: {color}.");
    }

    /// <summary>Quanto da peça fica por baixo da escada, pela pegada chapada.</summary>
    private static double Buried(Piece piece, StairsPiece stairs)
    {
        var points = piece.Flat.SelectMany(f => f.Contours).SelectMany(c => c).ToList();
        int inside = 0, covered = 0;
        for (var x = points.Min(p => p.X); x <= points.Max(p => p.X); x += 0.04)
            for (var y = points.Min(p => p.Y); y <= points.Max(p => p.Y); y += 0.04)
            {
                if (!piece.Contains(new Vec2(x, y), 0)) continue;
                inside++;
                if (stairs.Contains(new Vec2(x, y), 0)) covered++;
            }
        return inside == 0 ? 0 : (double)covered / inside;
    }

    /// <summary>Um desenho só com uma sala de 2,2 a 14,12.</summary>
    private static FreeSketch SmallHall()
    {
        var sketch = new FreeSketch(16, 14);
        Room(sketch, 2, 2, 12, 10);
        return sketch;
    }

    [Theory]
    [InlineData(Tile.Exit, 12.658, 9.927, null, 13.584, 9.783)]
    [InlineData(Tile.Entrance, 8.115, 2.821, "Besta", 7.833, 2.286)]
    [InlineData(Tile.Exit, 11.821, 10.847, "Fosso aberto (metal)", 11.982, 11.552)]
    public void EscadaNaoEngoleOObjetoPintadoAoLado(
        Tile stairsType, double x, double y, string? trap, double otherX, double otherY)
    {
        var sketch = SmallHall();
        Assert.True(sketch.AddItem(new SketchItem(stairsType, x, y)));
        var other = new SketchItem(trap is null ? Tile.Treasure : Tile.Trap, otherX, otherY, trap);
        Assert.True(sketch.AddItem(other));

        var layout = Arrange(sketch);

        var stairs = Single<StairsPiece>(layout);
        var piece = Assert.Single(layout.PiecesOf(sketch.Items[^1]));
        Assert.True(Buried(piece, stairs) < 0.4, $"{piece.Name}: {Buried(piece, stairs):P0} embaixo da escada.");
        Assert.True(Vec2.Distance(stairs.Center, new Vec2(x, y)) <= 0.76);
    }

    [Fact]
    public void EntradaESaidaPintadasPertoUmaDaOutraNaoSeSobrepoem()
    {
        var sketch = SmallHall();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Entrance, 6.5, 5.5)));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Exit, 7.2, 5.5)));

        var stairs = Arrange(sketch).Pieces.OfType<StairsPiece>().ToList();

        Assert.Equal(2, stairs.Count);
        Assert.True(Overlap(stairs[0], stairs[1]) < 0.05, $"Sobra {Overlap(stairs[0], stairs[1]):F2}.");
    }

    [Fact]
    public void EscadaNaoPulaACercaPintadaParaEncostarNaParede()
    {
        var sketch = SmallHall();
        var stroke = sketch.NextStroke();
        for (var x = 3.5; x <= 12.6; x += 1)
            Trap(sketch, "Barra com espinhos", x, 2.7, stroke);
        Assert.True(sketch.AddItem(new SketchItem(Tile.Entrance, 8, 3.3)));

        var layout = Arrange(sketch);

        var stairs = Single<StairsPiece>(layout);
        var fence = Single<FencePiece>(layout);
        Assert.True(stairs.Center.Y > 2.7, $"A escada pulou a cerca: {stairs.Center}.");
        Assert.True(Buried(fence, stairs) < 0.05, $"{Buried(fence, stairs):P0} da cerca embaixo da escada.");
    }

    // ---------- Fossos ----------

    [Theory]
    [InlineData(0)]
    [InlineData(-37)]
    public void DoisFossosComEscadaViramUmPocoDeEscada(double angle)
    {
        var sketch = Hall(angle);
        var a = InRoom(angle, -0.5, 0);
        var b = InRoom(angle, 0.5, 0);
        Trap(sketch, "Fosso com escada", b.X, b.Y);
        Trap(sketch, "Fosso com escada", a.X, a.Y);

        var pit = Single<PitPiece>(Arrange(sketch));

        Assert.Equal(2, pit.Sources.Count);
        Assert.Equal(PitLook.Stairwell, pit.Look);
        Assert.InRange(pit.Length, 1.9, 2.1);
        Assert.InRange(pit.Width, 0.95, 1.2);
        Assert.True(Mod(pit.AngleDeg, angle, 180) < 5, $"Poço a {pit.AngleDeg} numa sala a {angle}.");
        Assert.Equal(2, pit.ItemsToRemoveAt(a).Count + pit.ItemsToRemoveAt(b).Count);
    }

    [Fact]
    public void OsDoisFossosDoUsuarioViramUmPocoNoEixoDaParede()
    {
        // As duas paredes inclinadas em volta deles e os pontos exatos do desenho do usuário.
        var sketch = new FreeSketch(30, 40);
        sketch.Add(new SketchShape(ShapeKind.Room,
            [new(8.9, 23.8), new(18.6, 16.4), new(26.9, 27.1), new(17.2, 34.6)]));
        Trap(sketch, "Fosso com escada", 16.210, 24.574);
        Trap(sketch, "Fosso com escada", 15.419, 25.186);

        var pit = Single<PitPiece>(Arrange(sketch));

        Assert.Equal(2, pit.Sources.Count);
        Assert.True(Mod(pit.AngleDeg, -37.5, 90) < 4, $"Ângulo {pit.AngleDeg}.");
        NoPitOverlaps(Arrange(sketch));
    }

    [Theory]
    [InlineData(3, new[] { 3 })]
    [InlineData(4, new[] { 2, 2 })]
    [InlineData(5, new[] { 2, 3 })]
    public void FileiraCompridaDeEscadasViraPocosDeDoisOuTres(int count, int[] sizes)
    {
        var sketch = Hall();
        for (var i = 0; i < count; i++) Trap(sketch, "Fosso com escada", 12 + i, 14, stroke: 1);

        var layout = Arrange(sketch);

        var pits = layout.Pieces.OfType<PitPiece>().OrderBy(p => p.Center.X).ToList();
        Assert.Equal(sizes, pits.Select(p => p.Sources.Count).Order().ToArray());
        NoPitOverlaps(layout);
    }

    [Fact]
    public void QuatroEscadasEmQuadradoViramUmaAberturaDupla()
    {
        var sketch = Hall();
        foreach (var (x, y) in new[] { (12, 12), (13, 12), (12, 13), (13, 13) }) Trap(sketch, "Fosso com escada", x, y);

        var pit = Single<PitPiece>(Arrange(sketch));

        Assert.Equal(PitLook.StairBlock, pit.Look);
        Assert.InRange(pit.Length, 1.9, 2.1);
        Assert.InRange(pit.Width, 1.9, 2.1);
    }

    [Fact]
    public void FossosAbertosViramUmBuracoSoNoEixoDaSalaGirada()
    {
        var sketch = Hall(25);
        foreach (var (u, v) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
        {
            var at = InRoom(25, u - 0.5, v - 0.5);
            Trap(sketch, u == 0 ? "Fosso aberto (metal)" : "Fosso aberto (madeira)", at.X, at.Y);
        }

        var pit = Single<PitPiece>(Arrange(sketch));

        Assert.Equal(4, pit.Sources.Count);
        Assert.Equal(PitLook.Hole, pit.Look);
        Assert.True(Mod(pit.AngleDeg, 25, 90) < 3, $"Buraco a {pit.AngleDeg}.");
        Assert.InRange(pit.Length, 1.9, 2.15);
        Assert.InRange(pit.Width, 1.9, 2.15);
    }

    [Fact]
    public void FossoAbertoEEscadaViramUmBuracoComEscada()
    {
        var sketch = Hall();
        Trap(sketch, "Fosso aberto (metal)", 14, 14);
        Trap(sketch, "Fosso com escada", 15, 14);

        var pit = Single<PitPiece>(Arrange(sketch));

        Assert.Equal(2, pit.Sources.Count);
        Assert.Single(pit.Ladders);
        Assert.Equal("Fosso com escada", pit.Profile.Name);
    }

    [Fact]
    public void DoisAlcapoesViramUmAlcapaoDuploEUmaFileiraFicaCerta()
    {
        var sketch = Hall();
        Trap(sketch, "Alçapão de madeira", 11, 10);
        Trap(sketch, "Alçapão de madeira", 12, 10);
        for (var i = 0; i < 4; i++) Trap(sketch, "Alçapão de madeira", 11 + i, 17.0 + 0.1 * (i % 2), stroke: 5);

        var layout = Arrange(sketch);

        var pits = layout.Pieces.OfType<PitPiece>().ToList();
        var pair = Assert.Single(pits, p => p.Sources.Count == 2);
        Assert.Equal(PitLook.DoubleTrapdoor, pair.Look);
        var row = pits.Where(p => p.Sources.Count == 1).ToList();
        Assert.Equal(4, row.Count);
        Assert.All(row, p => Assert.True(Mod(p.AngleDeg, row[0].AngleDeg, 360) < 0.1, "dobradiças diferentes"));
        Assert.All(row, p => Assert.InRange(p.Center.Y, row[0].Center.Y - 0.01, row[0].Center.Y + 0.01));
        NoPitOverlaps(layout);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void BuracosNuncaSeSobrepoem(int seed)
    {
        var random = new Random(seed);
        var sketch = Hall(seed * 17);
        string[] kinds = ["Fosso aberto (metal)", "Fosso com escada", "Alçapão de madeira"];
        for (var i = 0; i < 60; i++)
        {
            var at = InRoom(seed * 17, random.NextDouble() * 8 - 4, random.NextDouble() * 6 - 3);
            if (i % 7 == 0 && sketch.Items.Count > 0) at = new(sketch.Items[^1].X, sketch.Items[^1].Y); // duplicado
            sketch.AddItem(new SketchItem(Tile.Trap, at.X, at.Y, kinds[random.Next(kinds.Length)]));
        }

        NoPitOverlaps(Arrange(sketch));
    }

    [Fact]
    public void BuracoNoCorredorDiagonalGiraECabeEntreAsParedes()
    {
        var sketch = new FreeSketch(30, 30);
        Corridor(sketch, new(3, 3), new(25, 25));
        Trap(sketch, "Fosso com escada", 10.1, 9.9);
        Trap(sketch, "Alçapão de madeira", 17, 17.1);

        var layout = Arrange(sketch);

        Assert.All(layout.Pieces.OfType<PitPiece>(), p =>
        {
            Assert.True(Mod(p.AngleDeg, 45, 90) < 4, $"{p.Name} a {p.AngleDeg}.");
            Assert.All(p.Footprint(), b => Assert.True(
                sketch.Map.RectOnFloor(b.Center, b.Width, b.Height, b.AngleDeg, -0.03), "passa da parede"));
        });
    }

    /// <summary>Um arraste como o do aplicativo: um carimbo a cada quadrado ao longo do traço.</summary>
    private static List<SketchItem> Drag(FreeSketch sketch, string kind, params (double X, double Y)[] path)
    {
        var stroke = sketch.NextStroke();
        var painted = new List<SketchItem>();
        var last = new Vec2(path[0].X, path[0].Y);
        void Stamp(Vec2 at)
        {
            var item = new SketchItem(Tile.Trap, at.X, at.Y, kind, Stroke: stroke);
            if (sketch.Place(item)) painted.Add(item);
        }
        Stamp(last);
        for (var i = 1; i < path.Length; i++)
        {
            Vec2 from = new(path[i - 1].X, path[i - 1].Y), to = new(path[i].X, path[i].Y);
            var steps = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(from, to) / 0.12));
            for (var k = 1; k <= steps; k++)
            {
                var mouse = Vec2.Lerp(from, to, (double)k / steps);
                while (Vec2.Distance(mouse, last) >= 1.0)
                {
                    last += (mouse - last).Unit;
                    Stamp(last);
                }
            }
        }
        return painted;
    }

    /// <summary>Cada carimbo continua debaixo de um buraco, e nada encolhe nem some na rocha.</summary>
    private static void HolesStayWhereTheyWerePainted(FreeSketch sketch, MapLayout layout, List<SketchItem> painted)
    {
        var pits = layout.Pieces.OfType<PitPiece>().ToList();
        foreach (var item in painted)
        {
            var at = new Vec2(item.X, item.Y);
            Assert.True(pits.Any(p => p.Contains(at, 0.3)), $"O carimbo {at} ficou sem buraco.");
        }
        var cells = pits.SelectMany(p => p.Footprint()).ToList();
        var onFloor = cells.Count(c => sketch.Map.IsFloor(c.Center));
        Assert.True(onFloor >= 0.9 * cells.Count, $"Só {onFloor} de {cells.Count} quadrados no chão.");
        NoPitOverlaps(layout);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void BuracoArrastadoNumCorredorEmLFicaOndeFoiPintado(double width)
    {
        var sketch = new FreeSketch(24, 24);
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(3, 6), new(15, 6), new(15, 20)], width));
        var painted = Drag(sketch, "Fosso aberto (metal)", (11.2, 6.1), (15, 6), (15, 11.3));

        HolesStayWhereTheyWerePainted(sketch, Arrange(sketch), painted);
    }

    [Fact]
    public void BuracoEmVoltaDeUmCorredorEmAnelOuEmUNaoVaiParaARocha()
    {
        var ring = new FreeSketch(24, 24);
        ring.Add(new SketchShape(ShapeKind.Corridor, [new(6, 6), new(14, 6), new(14, 14), new(6, 14), new(6, 6)], 1));
        var around = Drag(ring, "Fosso aberto (metal)", (6, 6), (14, 6), (14, 14), (6, 14), (6, 7));
        HolesStayWhereTheyWerePainted(ring, Arrange(ring), around);

        var u = new FreeSketch(24, 24);
        u.Add(new SketchShape(ShapeKind.Corridor, [new(6, 3), new(6, 14), new(14, 14), new(14, 3)], 1));
        var bend = Drag(u, "Fosso aberto (madeira)", (6, 11.2), (6, 14), (14, 14), (14, 11));
        HolesStayWhereTheyWerePainted(u, Arrange(u), bend);
    }

    [Theory]
    [InlineData(Tile.Door)]
    [InlineData(Tile.Entrance)]
    public void PortaOuEscadaNoVaoDeUmBuracoEmLNaoEncolheOBuraco(Tile inTheNotch)
    {
        var sketch = Hall();
        var painted = Drag(sketch, "Fosso aberto (metal)", (12.5, 9.5), (12.5, 15.5), (18.5, 15.5));
        Assert.True(sketch.AddItem(new SketchItem(inTheNotch, 17, 11.5)));

        var layout = Arrange(sketch);

        HolesStayWhereTheyWerePainted(sketch, layout, painted);
        Assert.All(layout.Pieces.OfType<PitPiece>().SelectMany(p => p.Footprint()),
            cell => Assert.True(Math.Max(cell.Width, cell.Height) > 0.95, $"Quadrado encolhido: {cell}"));
    }

    [Theory]
    [InlineData("Barricada de estacas", 6.0, "Fosso aberto (metal)", 7.0, 6.7)]
    [InlineData("Barra com espinhos", 10.0, "Alçapão de madeira", 6.0, 10.4)]
    public void CercaPintadaAoLadoNaoPassaPorCimaDoBuraco(
        string bars, double row, string pit, double pitX, double pitY)
    {
        var sketch = new FreeSketch(20, 16);
        Room(sketch, 2, 2, 14, 12);
        var stroke = sketch.NextStroke();
        for (var x = 5.0; x <= 7.0; x += 1) Trap(sketch, bars, x, row, stroke);
        Trap(sketch, pit, pitX, pitY);

        var layout = Arrange(sketch);

        var hole = Single<PitPiece>(layout);
        var fence = Single<FencePiece>(layout);
        Assert.True(Vec2.Distance(hole.Center, new Vec2(pitX, pitY)) <= 0.601);
        foreach (var (a, b) in fence.Segments)
        {
            // As estacas passam bem para a frente do tronco; a barra é fina.
            var stakes = fence.Style == FenceStyle.Stakes;
            var band = new OrientedBox(
                Vec2.Lerp(a, b, 0.5) + (stakes ? BarrierFacing.Left(a, b) * 0.15 : Vec2.Zero),
                Vec2.Distance(a, b), stakes ? 0.6 : 0.2, (b - a).AngleDeg);
            var covered = FixtureMath.OverlapArea(hole.Footprint()[0], band);
            Assert.True(covered < 0.05, $"A cerca cobre {covered:F2} de {hole.Name}.");
        }
    }

    // ---------- Bestas ----------

    private static ObjectPiece[] Crossbows(MapLayout layout) =>
        layout.Pieces.OfType<ObjectPiece>().Where(p => p.Profile?.Behavior == TrapBehavior.Crossbow).ToArray();

    private static double Ahead(FreeSketch sketch, ObjectPiece crossbow) =>
        sketch.Map.Raycast(crossbow.Center, Vec2.FromAngle(crossbow.AngleDeg - 90), 20)?.Distance ?? 20;

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(-20)]
    public void BestaNaParedeAtiraParaDentroComACoronhaNela(double angle)
    {
        var sketch = Hall(angle);
        // Encostadas em cada parede e uma em cada canto.
        var spots = new[]
        {
            (0.0, -7.5), (0.0, 7.5), (-10.5, 0.0), (10.5, 0.0),
            (-10.4, -7.4), (10.4, -7.4), (10.4, 7.4), (-10.4, 7.4),
        };
        foreach (var (u, v) in spots)
        {
            var at = InRoom(angle, u, v);
            Trap(sketch, "Besta", at.X, at.Y);
        }

        var crossbows = Crossbows(Arrange(sketch));

        Assert.Equal(8, crossbows.Length);
        Assert.All(crossbows, c =>
        {
            Assert.True(Ahead(sketch, c) >= 1.5, $"Sem 1,5 à frente: {c.Center}.");
            var aim = Vec2.FromAngle(c.AngleDeg - 90);
            var butt = c.Center - aim * (c.Height / 2);
            Assert.True(sketch.Map.DistanceToWall(butt, 1) <= W + 0.03, $"Coronha solta em {c.Center}.");
            var inward = (InRoom(angle, 0, 0) - c.Center).Unit;
            Assert.True(aim.Dot(inward) > 0.2, $"Atira para a parede em {c.Center}.");
            Assert.Contains("parede", c.Name);
        });
    }

    [Fact]
    public void BestaNoCorredorEstreitoAtiraAoLongoENoLargoAtravessa()
    {
        var sketch = new FreeSketch(40, 24);
        Corridor(sketch, new(2, 5), new(36, 5), 3);
        Corridor(sketch, new(2, 14), new(36, 14), 1);
        Trap(sketch, "Besta", 12, 3.9);   // 3 de largura, do lado de cima: atravessa
        Trap(sketch, "Besta", 12, 13.7);  // 1 de largura: ao longo
        Trap(sketch, "Besta", 34.8, 14);  // quase no fundo: atira de volta

        var layout = Arrange(sketch);

        var crossbows = Crossbows(layout).OrderBy(c => c.Center.Y).ThenBy(c => c.Center.X).ToList();
        Assert.True(Mod(crossbows[0].AngleDeg, 180, 360) < 5, $"{crossbows[0].AngleDeg}");
        Assert.True(Mod(crossbows[1].AngleDeg, 90, 180) < 5, $"{crossbows[1].AngleDeg}");
        Assert.True(Mod(crossbows[2].AngleDeg, 270, 360) < 5, $"{crossbows[2].AngleDeg}");
        Assert.All(crossbows, c => Assert.True(Ahead(sketch, c) >= 1.5));
        Assert.All(crossbows, c => OnFloor(sketch, c));
    }

    [Fact]
    public void BateriaNaMesmaParedeFicaParalelaEAlinhada()
    {
        var sketch = Hall();
        for (var i = 0; i < 4; i++) Trap(sketch, "Besta", 12 + 1.5 * i, 6.45 + 0.07 * (i % 2));

        var crossbows = Crossbows(Arrange(sketch));

        Assert.All(crossbows, c => Assert.True(Mod(c.AngleDeg, 180, 360) < 0.5));
        Assert.All(crossbows, c => Assert.InRange(c.Center.Y, crossbows[0].Center.Y - 0.01, crossbows[0].Center.Y + 0.01));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void NenhumaBestaAtiraNumaParede(int seed)
    {
        var random = new Random(seed);
        var sketch = new FreeSketch(40, 30);
        Room(sketch, 3, 3, 12, 9, seed * 7);
        Room(sketch, 22, 12, 13, 12);
        Corridor(sketch, new(8, 8), new(28, 18), 2);
        Corridor(sketch, new(4, 25), new(20, 25), 1);
        var added = 0;
        while (added < 40)
        {
            var at = new Vec2(2 + random.NextDouble() * 36, 2 + random.NextDouble() * 26);
            if (sketch.AddItem(new SketchItem(Tile.Trap, at.X, at.Y, "Besta"))) added++;
        }

        var layout = Arrange(sketch);

        Assert.All(Crossbows(layout), c => Assert.True(Ahead(sketch, c) >= 1.5, $"Besta em {c.Center}."));
    }

    [Theory]
    [InlineData("Besta", 8.1, 12.45)]
    [InlineData("Besta", 7.9, 12.3)]
    [InlineData("Ratoeira grande", 8.3, 12.35)]
    [InlineData("Armadilha de caça", 8.2, 12.4)]
    public void PecaDeParedeNaoFicaPresaNaContinuacaoDeUmaQuinaDeFora(string kind, double x, double y)
    {
        var sketch = new FreeSketch(24, 24);
        Room(sketch, 3, 3, 18, 18);
        sketch.Add(new SketchShape(ShapeKind.Rock, [new(9, 9), new(12, 9), new(12, 12), new(9, 12)]));
        Trap(sketch, kind, x, y);

        var piece = Single<ObjectPiece>(Arrange(sketch));

        // Encostada de verdade (há rocha logo atrás) ou solta onde foi pintada, sem se dizer presa.
        var attached = piece.Name.Contains("na parede");
        var moved = Vec2.Distance(piece.Center, new Vec2(x, y));
        if (attached)
            Assert.True(sketch.Map.Raycast(piece.Center, -Vec2.FromAngle(piece.AngleDeg + 90), 0.75) is not null,
                $"{piece.Name} em {piece.Center} sem parede atrás.");
        // Nunca na linha da parede estendida para dentro do chão aberto, à esquerda do pilar.
        var floating = piece.Center.X < 8.9 && Math.Abs(piece.Center.Y - 12.54) < 0.06;
        Assert.False(floating, $"{piece.Name} solta na continuação da parede: {piece.Center} (andou {moved:F2}).");
    }

    [Theory]
    [InlineData("Ratoeira grande")]
    [InlineData("Ratoeira pequena")]
    [InlineData("Armadilha de caça")]
    [InlineData("Armadilha enferrujada")]
    public void ArmadilhasIguaisEmFileiraNoMeioDaSalaViramParaOMesmoLado(string kind)
    {
        for (var row = 0; row < 12; row++)
        {
            var sketch = Hall();
            var stroke = sketch.NextStroke();
            for (var i = 0; i < 4; i++) Trap(sketch, kind, 16 + i * 1.1, 10.3 + row * 0.6, stroke);

            var angles = Arrange(sketch).Pieces.OfType<ObjectPiece>().Select(p => p.AngleDeg).ToList();

            Assert.All(angles, a => Assert.True(Mod(a, angles[0], 360) <= 41, $"{kind}: {a:F0} e {angles[0]:F0}."));
        }
    }

    // ---------- Guilhotinas ----------

    [Fact]
    public void GuilhotinasEmFileiraDividemAFrenteESeEncostam()
    {
        var sketch = Hall();
        for (var i = 0; i < 5; i++) Trap(sketch, "Guilhotina", 12 + i, 14, stroke: 1);

        var row = Arrange(sketch).Pieces.OfType<ObjectPiece>().ToList();

        Assert.Equal(5, row.Count);
        Assert.All(row, g => Assert.True(Mod(g.AngleDeg, row[0].AngleDeg, 360) < 0.5, "frentes diferentes"));
        Assert.True(Mod(row[0].AngleDeg, 0, 180) < 3, "a travessa segue a fileira");
        Assert.All(row, g => Assert.InRange(g.Width, 0.95, 1.05)); // encostadas, sem se cobrir
        Assert.All(row.Zip(row.Skip(1)), p => Assert.True(Overlap(p.First, p.Second) < 0.05));
    }

    [Fact]
    public void GuilhotinaSozinhaEGrandeENoCorredorAtravessaCabendo()
    {
        var sketch = Hall();
        Corridor(sketch, new(30, 14), new(39, 14), 1);
        Trap(sketch, "Guilhotina", 19, 14);
        Trap(sketch, "Guilhotina", 35, 14.1);

        var pieces = Arrange(sketch).Pieces.OfType<ObjectPiece>().OrderBy(p => p.Center.X).ToList();

        Assert.InRange(pieces[0].Width, 1.2, 1.3);   // tamanho cheio, não mais meio tamanho
        Assert.InRange(pieces[0].Height, 1.45, 1.55);
        Assert.True(Mod(pieces[1].AngleDeg, 90, 180) < 3, "a travessa atravessa o corredor");
        Assert.True(pieces[1].Width <= 1 - 2 * W + 0.05);
        OnFloor(sketch, pieces[1]);
    }

    // ---------- Peças soltas ----------

    [Fact]
    public void ArteEDesenhadaNoTamanhoDaParteVisivel()
    {
        // Uma arte de 2x2 com um miolo de 1,29 x 1,57 (como a guilhotina): antes encolhia a tela toda.
        var art = Solid("guilhotina", SKColors.Magenta, 400, 400, new SKRectI(71, 43, 330, 357));
        var sketch = Hall();
        Trap(sketch, "Guilhotina", 19, 14);
        var tiles = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null, showGrid: false,
            namedTraps: new Dictionary<string, TrapArt?> { ["Guilhotina"] = new TrapArt(art, TrapLayout.Fit) });

        using var image = Render(sketch, tiles);

        var piece = Single<ObjectPiece>(Arrange(sketch));
        var top = piece.Center + new Vec2(0, -piece.Height / 2 + 0.08).Rotate(piece.AngleDeg);
        var side = piece.Center + new Vec2(piece.Width / 2 - 0.08, 0).Rotate(piece.AngleDeg);
        Assert.Equal(SKColors.Magenta, At(image, top));
        Assert.Equal(SKColors.Magenta, At(image, side));
    }

    [Fact]
    public void RatoeiraNaParedeFicaAtravessadaComAIscaNela()
    {
        var sketch = Hall();
        Trap(sketch, "Ratoeira pequena", 8.4, 14);

        var trap = Single<ObjectPiece>(Arrange(sketch));

        var bait = Vec2.FromAngle(trap.AngleDeg + 90); // embaixo, na arte
        Assert.True(bait.X < -0.99, $"Isca para {bait}.");
        Assert.InRange(trap.Height, 0.4, 0.5);
        OnFloor(sketch, trap);
    }

    [Fact]
    public void ArmadilhasDeCacaGiramUmPoucoSempreDoMesmoJeito()
    {
        var sketch = Hall();
        for (var i = 0; i < 6; i++) Trap(sketch, "Armadilha de caça", 12 + 1.5 * i, 14);

        var first = Arrange(sketch).Pieces.OfType<ObjectPiece>().Select(p => p.AngleDeg).ToList();
        var again = Arrange(sketch).Pieces.OfType<ObjectPiece>().Select(p => p.AngleDeg).ToList();

        Assert.Equal(first, again);
        Assert.True(first.Distinct().Count() > 3, "parecem carimbadas");
    }

    [Fact]
    public void XEImagemPropriaNuncaGiramESoEntramNoChao()
    {
        var sketch = Hall(30);
        var near = InRoom(30, 0, -7.9); // quase em cima da parede
        Trap(sketch, "X vermelho (bem visível)", near.X, near.Y);
        var left = InRoom(30, -10.9, 0);
        Trap(sketch, MapCatalog.CustomTrap, left.X, left.Y);

        var pieces = Arrange(sketch).Pieces.OfType<ObjectPiece>().ToList();

        Assert.All(pieces, p => Assert.Equal(0, p.AngleDeg));
        var mark = Assert.Single(pieces, p => p.Profile!.Behavior == TrapBehavior.Marker);
        Assert.Equal(PieceLayer.Marker, mark.Layer);
        Assert.True(sketch.Map.Clearance(mark.Center, 1) >= 0.3);
        Assert.All(pieces, p => Assert.True(Vec2.Distance(p.Center, new(p.Sources[0].X, p.Sources[0].Y)) <= 0.5));
    }

    [Fact]
    public void ObjetosNaRochaEDuplicadosDeArquivoNaoSomemNemQuebram()
    {
        var sketch = Hall();
        var items = new List<SketchItem>
        {
            new(Tile.Entrance, 6.8, 5.0), new(Tile.Exit, 20, 29), // fundo na rocha
        };
        foreach (var kind in MapCatalog.Traps.Select(t => t.Name))
        {
            items.Add(new SketchItem(Tile.Trap, 7.7, 10, kind));       // 0,3 na rocha
            items.Add(new SketchItem(Tile.Trap, 19, 14, kind));        // todos no mesmo ponto
            items.Add(new SketchItem(Tile.Trap, 2, 2, kind));          // longe de qualquer chão
        }
        items.Add(new SketchItem(Tile.Trap, 4e7, -4e7, "Besta")); // arquivo estragado: a quilômetros
        var loaded = WithFileItems(sketch, items.ToArray());

        var layout = Arrange(loaded);

        Assert.All(layout.Pieces.SelectMany(p => p.Flat).SelectMany(f => f.Contours).SelectMany(c => c),
            v => Assert.True(double.IsFinite(v.X) && double.IsFinite(v.Y)));
        NoPitOverlaps(layout);
        _ = Render(loaded, null);
    }

    [Theory]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    public void PecasSoltasFicamNoChaoPertoDeOndeForamPintadas(int seed)
    {
        var random = new Random(seed);
        var sketch = new FreeSketch(50, 34);
        Room(sketch, 3, 3, 16, 12, seed);
        Room(sketch, 28, 5, 16, 14);
        Corridor(sketch, new(17, 9), new(30, 9), 2);
        Corridor(sketch, new(10, 13), new(22, 29));
        string[] kinds =
        [
            "Besta", "Guilhotina", "Planta carnívora", "Covo de pesca", "Ratoeira grande", "Ratoeira pequena",
            "Armadilha de caça", "Fosso com escada", "Fosso aberto (metal)", "Alçapão de madeira",
        ];
        var added = 0;
        while (added < 90)
        {
            var at = new Vec2(3 + random.NextDouble() * 42, 3 + random.NextDouble() * 28);
            if (sketch.AddItem(new SketchItem(Tile.Trap, at.X, at.Y, kinds[random.Next(kinds.Length)]))) added++;
        }

        var layout = Arrange(sketch);

        NoPitOverlaps(layout);
        Assert.All(layout.Pieces.OfType<ObjectPiece>(), p =>
        {
            Assert.True(Vec2.Distance(p.Center, new(p.Sources[0].X, p.Sources[0].Y)) <= 0.601, $"{p.Name} andou demais");
            if (p.Name.Contains("sem espaço")) return;
            OnFloor(sketch, p, p.Profile!.Behavior == TrapBehavior.Plant ? -0.02 : W - 0.085);
        });
    }

    [Fact]
    public void SemTiposMarcadosASorteadaViraUmXComAviso()
    {
        var sketch = Hall();
        Trap(sketch, null, 19, 14);

        var piece = Single<ObjectPiece>(Arrange(sketch));

        Assert.Null(piece.Profile);
        Assert.Contains("marque os tipos", piece.Name);
    }

    [Theory]
    [InlineData("Planta carnívora", 0.25, 0.94)]
    [InlineData("Armadilha de caça", 0.8, 0.1)]
    [InlineData("Covo de pesca", 0.78, 0.35)]
    public void ArmadilhaPintadaAoLadoDeUmaPocaNaoTerminaDentroDela(string kind, double dx, double dy)
    {
        var sketch = Hall();
        Trap(sketch, "Lava", 15, 14);
        var item = Trap(sketch, kind, 15 - dx, 14 - dy);
        // Um baú do outro lado empurraria a armadilha para dentro da poça.
        var chest = new Vec2(15 - dx, 14 - dy) - new Vec2(dx, dy).Unit * 0.62;
        Assert.True(sketch.AddItem(new SketchItem(Tile.Treasure, chest.X, chest.Y)));

        var layout = Arrange(sketch);

        var pool = Single<AreaPiece>(layout);
        var trap = Assert.Single(layout.PiecesOf(item));
        var points = trap.Flat.SelectMany(f => f.Contours).SelectMany(c => c).ToList();
        int inside = 0, wet = 0;
        for (var x = points.Min(p => p.X); x <= points.Max(p => p.X); x += 0.04)
            for (var y = points.Min(p => p.Y); y <= points.Max(p => p.Y); y += 0.04)
            {
                if (!trap.Contains(new Vec2(x, y), 0)) continue;
                inside++;
                if (pool.Contains(new Vec2(x, y), 0)) wet++;
            }
        Assert.True(wet < 0.25 * inside, $"{trap.Name}: {(double)wet / inside:P0} dentro da lava.");
        Assert.True(Vec2.Distance(((ObjectPiece)trap).Center, new Vec2(15 - dx, 14 - dy)) <= 0.601);
    }

    [Fact]
    public void XDaSorteadaSemTipoSaiDeCimaDaParede()
    {
        var sketch = Hall();
        Trap(sketch, null, 19, 6.05);

        var piece = Single<ObjectPiece>(Arrange(sketch));

        OnFloor(sketch, piece);
        Assert.True(Vec2.Distance(piece.Center, new Vec2(19, 6.05)) <= 0.5);
    }

    // ---------- Portas ----------

    private static FreeSketch RoomWithCorridor()
    {
        var sketch = new FreeSketch(30, 20);
        Room(sketch, 3, 3, 9, 12);
        Corridor(sketch, new(11, 9), new(26, 9), 1);
        return sketch;
    }

    [Fact]
    public void EntradaNaBocaDoCorredorLiberaOVaoESemPortaAutomatica()
    {
        var sketch = RoomWithCorridor();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Entrance, 12.1, 9)));
        var mouth = Assert.Single(sketch.Map.Openings).Chord;

        var layout = Arrange(sketch);

        // A entrada fica no lugar da porta: nada de porta automática em cima dela.
        var stairs = Single<StairsPiece>(layout);
        Assert.Empty(layout.Pieces.OfType<DoorPiece>());
        var box = new OrientedBox(stairs.Center, stairs.Width, stairs.Height, stairs.AngleDeg);
        Assert.False(box.Contains(mouth.Middle, -0.02), $"A escada tampa o vão: {stairs.Center}");
        Assert.True(Vec2.Distance(stairs.Center, new(12.1, 9)) <= 0.76);
    }

    [Fact]
    public void EntradaPintadaEmCimaDeUmaPortaPostaAMaoSaiDaFrenteDela()
    {
        var sketch = RoomWithCorridor();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, 12.4, 9)));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Entrance, 12.1, 9)));

        var layout = Arrange(sketch);

        var stairs = Single<StairsPiece>(layout);
        var door = Single<DoorPiece>(layout, p => !p.Automatic);
        var box = new OrientedBox(stairs.Center, stairs.Width, stairs.Height, stairs.AngleDeg);
        Assert.False(box.Contains(door.Chord.Middle, -0.02), $"A escada cobre a porta: {stairs.Center}");
    }

    [Fact]
    public void FossoEmCimaDaPortaNaoCobreABarra()
    {
        var sketch = RoomWithCorridor();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, 17, 9)));
        Trap(sketch, "Fosso aberto (metal)", 16.8, 9);

        var layout = Arrange(sketch);

        var pit = Single<PitPiece>(layout);
        var door = Single<DoorPiece>(layout, p => !p.Automatic);
        var bar = new OrientedBox(door.Chord.Middle, door.Chord.Width, 0.3, door.Chord.AngleDeg);
        Assert.True(pit.Footprint().All(b => FixtureMath.OverlapArea(b, bar) < 0.01), $"Fosso na porta: {pit.Center}");
    }

    [Fact]
    public void BestaAoLadoDeUmaPortaAtiraAtravessandoA()
    {
        var sketch = new FreeSketch(40, 20);
        Room(sketch, 3, 3, 12, 12);
        Room(sketch, 17, 3, 12, 12);
        Corridor(sketch, new(14, 9), new(18, 9), 3); // um vão largo no meio, sem parede ao lado
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, 16, 9)));
        Trap(sketch, "Besta", 15.3, 9.3);

        var crossbow = Assert.Single(Crossbows(Arrange(sketch)));

        Assert.True(Vec2.FromAngle(crossbow.AngleDeg - 90).X > 0.7, $"Mira {crossbow.AngleDeg}.");
        Assert.True(Ahead(sketch, crossbow) >= 1.5);
    }

    [Fact]
    public void SaidaPertoDemaisDaEntradaAvisaNoNome()
    {
        var sketch = Hall();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Entrance, 12, 14)));
        Assert.True(sketch.AddItem(new SketchItem(Tile.Exit, 14, 14)));

        var pieces = Arrange(sketch).Pieces.OfType<StairsPiece>().ToList();

        Assert.Contains("perto da entrada", pieces.Single(p => p.Type == Tile.Exit).Name);
        Assert.Equal("Entrada", pieces.Single(p => p.Type == Tile.Entrance).Name);
    }

    private static T Single<T>(MapLayout layout, Func<T, bool> which) where T : Piece =>
        Assert.Single(layout.Pieces.OfType<T>().Where(which));

    [Theory]
    [InlineData(41)]
    [InlineData(42)]
    [InlineData(43)]
    public void NinguemAtravessaPortaAoSeAjeitar(int seed)
    {
        // Um corredor cheio de portas, com um amontoado de armadilhas colado em cada uma.
        var random = new Random(seed);
        var sketch = new FreeSketch(40, 20);
        Corridor(sketch, new(2, 10), new(38, 10), 2);
        string[] kinds = ["Ratoeira grande", "Armadilha de caça", "Covo de pesca", "Fosso com escada"];
        for (var x = 6; x <= 34; x += 4)
        {
            Assert.True(sketch.AddItem(new SketchItem(Tile.Door, x, 10)));
            for (var i = 0; i < 6; i++)
            {
                var side = random.Next(2) == 0 ? -1 : 1;
                Trap(sketch, kinds[random.Next(kinds.Length)],
                    x + side * (0.2 + 0.25 * random.NextDouble()), 9.3 + 1.4 * random.NextDouble());
            }
        }

        var layout = Arrange(sketch);

        var doors = layout.Pieces.OfType<DoorPiece>().Select(d => d.Chord).ToList();
        Assert.All(layout.Pieces.Where(p => p is ObjectPiece or PitPiece && p.Sources.Count == 1), p =>
        {
            var from = new Vec2(p.Sources[0].X, p.Sources[0].Y);
            var to = p is PitPiece pit ? pit.Center : ((ObjectPiece)p).Center;
            Assert.False(
                doors.Any(d => d.DistanceTo(from) > 0.15 && Geo.SegmentsCross(from, to, d.A, d.B)),
                $"{p.Name} atravessou a porta: {from} -> {to}");
        });
    }

    [Fact]
    public void FossoEmpurradoPorOutroContinuaVisivel()
    {
        // Dois fossos com escada (longe demais para virar um) no fundo de um corredor diagonal.
        var sketch = new FreeSketch(40, 30);
        Corridor(sketch, new(11.57, 12.84), new(16.67, 5.72), 2);
        Trap(sketch, "Fosso com escada", 16.389, 5.611);
        Trap(sketch, "Fosso com escada", 17.699, 5.255);

        var layout = Arrange(sketch);

        NoPitOverlaps(layout);
        Assert.All(
            layout.Pieces.OfType<PitPiece>().SelectMany(p => p.Footprint()),
            b => Assert.True(
                sketch.Map.RectOnFloor(b.Center, b.Width * 0.5, b.Height * 0.5, b.AngleDeg, 0),
                $"fosso escondido na parede em {b.Center}"));
    }

    [Fact]
    public void PecaQueNaoCabeFicaAVistaENaoMetidaNaParede()
    {
        // Uma armadilha de caça na ponta de uma sala em triângulo: não há onde ela caiba.
        var sketch = new FreeSketch(40, 20);
        sketch.Add(new SketchShape(ShapeKind.Room,
            new Vec2[] { new(20, 10), new(31.28, 5.9), new(31.28, 14.1) }.Select(v => v.ToStrokePoint()).ToList()));
        var anchor = new Vec2(20.3, 10);
        Trap(sketch, "Armadilha de caça", anchor.X, anchor.Y);

        var trap = Single<ObjectPiece>(Arrange(sketch));

        Assert.True(Vec2.Distance(trap.Center, anchor) <= 0.61);
        Assert.True(sketch.Map.IsFloor(trap.Center));
        Assert.True(sketch.Map.DistanceToWall(trap.Center, 1) >= 0.2,
            $"metida na parede: folga {sketch.Map.DistanceToWall(trap.Center, 1):F3} em {trap.Center}");
    }

    // ---------- Localidade ----------

    private static string Describe(Piece piece) =>
        $"{piece.Name}|{string.Join(';', piece.Sources.Select(s => $"{s.X:F3},{s.Y:F3}"))}|" +
        string.Join(';', piece.Flat.SelectMany(f => f.Contours).SelectMany(c => c).Select(v => $"{v.X:F3}/{v.Y:F3}"));

    [Theory]
    [InlineData("Besta")]
    [InlineData("Guilhotina")]
    [InlineData("Fosso aberto (metal)")]
    [InlineData("Fosso com escada")]
    [InlineData("Alçapão de madeira")]
    [InlineData("Planta carnívora")]
    [InlineData("Ratoeira grande")]
    [InlineData("Armadilha de caça")]
    public void UmaPecaOrientadaNovaLongeNaoMudaAsOutras(string kind)
    {
        for (var seed = 31; seed < 36; seed++)
        {
            var random = new Random(seed);
            var sketch = new FreeSketch(60, 34);
            Room(sketch, 3, 3, 18, 14, seed * 9);
            Room(sketch, 26, 6, 16, 14);
            Room(sketch, 47, 20, 10, 10);
            Corridor(sketch, new(15, 10), new(28, 11), 1);
            Corridor(sketch, new(34, 18), new(50, 24), 2);
            string[] kinds =
            [
                "Besta", "Guilhotina", "Fosso aberto (metal)", "Fosso com escada", "Alçapão de madeira",
                "Planta carnívora", "Covo de pesca", "Ratoeira grande", "Armadilha de caça",
            ];
            var added = 0;
            while (added < 50)
            {
                var at = new Vec2(3 + random.NextDouble() * 38, 3 + random.NextDouble() * 24);
                if (sketch.AddItem(new SketchItem(Tile.Trap, at.X, at.Y, kinds[random.Next(kinds.Length)], Stroke: added)))
                    added++;
            }
            var before = Arrange(sketch).Pieces.Select(Describe).ToList();
            var extra = new SketchItem(Tile.Trap, 52, 25, kind, Stroke: 999);
            Assert.All(sketch.Items, i => Assert.True(Vec2.Distance(new(i.X, i.Y), new(extra.X, extra.Y)) > 3));
            Assert.True(sketch.AddItem(extra));

            var after = Arrange(sketch).Pieces.Where(p => !p.Sources.Contains(extra)).Select(Describe).ToList();

            Assert.Equal(before, after);
        }
    }

    // ---------- Arte sintética ----------

    private string Solid(string name, SKColor color, int width = 200, int height = 200, SKRectI? area = null)
    {
        var path = Path.Combine(_folder, name + ".png");
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = color };
            canvas.DrawRect(area ?? new SKRectI(0, 0, width, height), paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private const int Cell = 40;

    private static SKBitmap Render(FreeSketch sketch, Tileset? tiles) =>
        SKBitmap.Decode(DrawingRenderer.Render(sketch, tiles,
            new DrawingOptions { CellSize = Cell, Placement = Options() }).Png);

    private static SKColor At(SKBitmap image, Vec2 point) =>
        image.GetPixel((int)(point.X * Cell), (int)(point.Y * Cell));
}
