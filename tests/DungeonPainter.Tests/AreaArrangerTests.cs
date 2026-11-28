using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

/// <summary>
/// O que se alastra ou se junta: poças, fogo, fossos de espinhos, gás, raio, estrepes, teias, redes e as
/// marcas. A maior parte dos testes roda só o passo das áreas, pondo portas, cercas e escadas à mão,
/// para não depender de como os outros passos arrumam as deles.
/// </summary>
public sealed class AreaArrangerTests : IDisposable
{
    private const int Cell = 40;

    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-areas-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly string[] AreaKinds =
    [
        "Lava", "Ácido", "Fogo", "Espinhos", "Gás venenoso", "Raio", "Estrepes", "Teia de aranha", "Runa mágica",
        "Explosão", "Rede",
    ];

    private static PlacementOptions Options => new() { Seed = 7 };

    private static FreeSketch Room(double right = 28, double bottom = 18)
    {
        var sketch = new FreeSketch(60, 40);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(right, 2), new(right, bottom), new(2, bottom)]));
        return sketch;
    }

    private static FreeSketch Corridor(double width)
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 8), new(28, 8)], width));
        return sketch;
    }

    private static List<SketchItem> Put(FreeSketch sketch, string kind, params (double X, double Y)[] spots)
    {
        var stroke = sketch.NextStroke();
        var added = new List<SketchItem>();
        foreach (var (x, y) in spots)
        {
            var item = new SketchItem(Tile.Trap, x, y, kind, Stroke: stroke);
            Assert.True(sketch.AddItem(item), $"Fora do chão: {kind} ({x}, {y}).");
            added.Add(item);
        }
        return added;
    }

    private static (double, double)[] Line(double x, double y, int count, double angle = 0) =>
        Enumerable.Range(0, count)
            .Select(i => (x + i * Math.Cos(angle * Math.PI / 180), y + i * Math.Sin(angle * Math.PI / 180)))
            .ToArray();

    private static (double, double)[] Ring(double x, double y, double radius, int count) =>
        Enumerable.Range(0, count)
            .Select(i => (x + radius * Math.Cos(i * 2 * Math.PI / count), y + radius * Math.Sin(i * 2 * Math.PI / count)))
            .ToArray();

    /// <summary>Só o passo das áreas, depois de pôr à mão o que for pedido.</summary>
    private static List<Piece> Areas(FreeSketch sketch, Action<PlacementContext>? before = null,
        PlacementOptions? options = null)
    {
        var context = new PlacementContext(sketch, options ?? Options);
        before?.Invoke(context);
        var placed = context.Pieces.Count;
        AreaArranger.Arrange(context);
        return context.Pieces.Skip(placed).ToList();
    }

    private static Action<PlacementContext> Door(Vec2 a, Vec2 b) => context => context.Add(
        new DoorPiece(new Chord(a, b), DoorForm.Single, "Porta", [])
        {
            Flat = [new FlatPart(FlatRole.Door, FlatShapes.Capsule(a, b, 0.2))],
        });

    private static Action<PlacementContext> Fence(Vec2 a, Vec2 b) => context => context.Add(
        new FencePiece(FenceStyle.Spikes, [new FenceRun([a, b], false)], "Cerca", [])
        {
            Flat = [new FlatPart(FlatRole.Trap, FlatShapes.Capsule(a, b, 0.2), "Barra com espinhos")],
        });

    private static IEnumerable<Vec2> Vertices(Piece piece) => piece.Flat.SelectMany(f => f.Contours).SelectMany(c => c);

    private static bool Covers(Piece piece, double x, double y) => piece.Contains(new Vec2(x, y), 0);

    // ---------- União, buracos e contornos ----------

    [Fact]
    public void VizinhasDoMesmoTipoViramUmaSoAreaComOContornoDelas()
    {
        var sketch = Room();
        var items = Put(sketch, "Lava", Line(6, 8, 4));

        var piece = Assert.IsType<AreaPiece>(Assert.Single(Areas(sketch)));

        Assert.Equal(PieceLayer.Area, piece.Layer);
        Assert.Equal("Poça de lava (4)", piece.Name);
        Assert.Equal(items, piece.Sources);
        Assert.False(piece.RemovesWhole);
        for (var x = 6.0; x <= 9.0; x += 0.25) Assert.True(Covers(piece, x, 8), $"Vão em x={x}.");
        Assert.False(Covers(piece, 7.5, 9.2));
        Assert.Equal(items[2], Assert.Single(piece.ItemsToRemoveAt(new Vec2(8.1, 8))));
    }

    [Theory]
    [InlineData("Lava")]
    [InlineData("Fogo")]
    [InlineData("Estrepes")]
    [InlineData("Espinhos")]
    [InlineData("Gás venenoso")]
    public void BlocoDeDoisPorDoisNaoDeixaBuracoNoMeio(string kind)
    {
        var sketch = Room();
        Put(sketch, kind, (6, 6), (7, 6), (6, 7), (7, 7));

        var piece = Assert.Single(Areas(sketch));

        for (var x = 6.0; x <= 7.0; x += 0.1)
            for (var y = 6.0; y <= 7.0; y += 0.1)
                Assert.True(Covers(piece, x, y), $"{kind}: buraco em ({x:F1}, {y:F1}).");
    }

    [Theory]
    [InlineData("Lava")]
    [InlineData("Fogo")]
    [InlineData("Espinhos")]
    [InlineData("Raio")]
    [InlineData("Estrepes")]
    public void UmAnelContinuaComOMeioLivre(string kind)
    {
        var sketch = Room();
        Put(sketch, kind, Ring(10, 10, 2.2, 14));

        var piece = Assert.Single(Areas(sketch));

        Assert.False(Covers(piece, 10, 10), $"{kind}: o meio do anel foi preenchido.");
        // Os pedaços chapados, um a um, também não têm o meio (nenhum contorno cobre o buraco).
        Assert.All(piece.Flat.SelectMany(f => f.Contours),
            c => Assert.False(Geo.PointInPolygon(c, new Vec2(10, 10))));
        foreach (var (x, y) in Ring(10, 10, 2.2, 14)) Assert.True(Covers(piece, x, y), $"{kind}: falta ({x:F1}, {y:F1}).");
    }

    // ---------- Paredes, portas, cercas e outros ----------

    [Fact]
    public void NadaSeUneNemEscorreAtravesDaRocha()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(9.8, 2), new(9.8, 18), new(2, 18)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(10.1, 2), new(20, 2), new(20, 18), new(10.1, 18)]));
        Put(sketch, "Lava", (9.35, 8));
        Put(sketch, "Lava", (10.55, 8));

        var pieces = Areas(sketch);

        Assert.Equal(2, pieces.Count);
        Assert.All(Vertices(pieces[0]), v => Assert.True(v.X < 9.8 + 0.01, $"Passou para o outro lado: {v}."));
        Assert.All(Vertices(pieces[1]), v => Assert.True(v.X > 10.1 - 0.01, $"Passou para o outro lado: {v}."));
    }

    /// <summary>Tudo encostado nas paredes de uma sala reta e de uma sala girada: nada passa delas.</summary>
    [Theory]
    [InlineData("Lava")]
    [InlineData("Ácido")]
    [InlineData("Fogo")]
    [InlineData("Espinhos")]
    [InlineData("Gás venenoso")]
    [InlineData("Raio")]
    [InlineData("Estrepes")]
    [InlineData("Teia de aranha")]
    [InlineData("Runa mágica")]
    [InlineData("Explosão")]
    [InlineData("Rede")]
    public void NenhumaPegadaPassaDasParedes(string kind)
    {
        var sketch = new FreeSketch(40, 30);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(18, 2), new(18, 14), new(2, 14)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(28, 3), new(37, 12), new(28, 21), new(19, 12)]));
        foreach (var spot in new (double, double)[] { (2.1, 2.1), (9, 2.1), (17.9, 8), (2.15, 13.9), (28, 3.2), (23, 8.1) })
            Put(sketch, kind, spot);
        Put(sketch, kind, Line(5, 13.9, 5));

        var pieces = Areas(sketch);

        var map = sketch.Map;
        Assert.All(pieces.SelectMany(Vertices), v =>
            Assert.True(map.IsFloor(v) || map.DistanceToWall(v) < 0.015, $"{kind}: na rocha em {v}."));
        Assert.All(sketch.Items, item => Assert.Contains(pieces, p => p.Sources.Contains(item)));
    }

    [Fact]
    public void PocaEscorreAteAParedeSoQuandoAFolgaEPequena()
    {
        // Com a parede padrão, a poça chega até 0,13 da linha e tem 0,56 de raio.
        var sketch = Room();
        Put(sketch, "Lava", (2 + 0.13 + 0.56 + 0.25, 6));
        Put(sketch, "Lava", (2 + 0.13 + 0.56 + 0.62, 12));

        var pieces = Areas(sketch);

        Assert.InRange(Vertices(pieces[0]).Min(v => v.X), 2.0, 2.2);
        Assert.True(Vertices(pieces[1]).Min(v => v.X) > 2.5, "A segunda escorreu com folga de mais de 0,35.");
    }

    [Theory]
    [InlineData("Lava")]
    [InlineData("Espinhos")]
    [InlineData("Estrepes")]
    [InlineData("Fogo")]
    public void NumCorredorDeDoisAAreaVaiDeParedeAParede(string kind)
    {
        var sketch = Corridor(2); // chão de y = 7 a y = 9
        Put(sketch, kind, Line(8, 8, 4));

        var piece = Assert.Single(Areas(sketch));

        for (var x = 8.0; x <= 11.0; x += 0.5)
        {
            Assert.True(Covers(piece, x, 7.2), $"{kind}: faixa seca em cima, x={x}.");
            Assert.True(Covers(piece, x, 8.8), $"{kind}: faixa seca embaixo, x={x}.");
        }
    }

    [Theory]
    [InlineData("Lava")]
    [InlineData("Fogo")]
    [InlineData("Gás venenoso")]
    [InlineData("Espinhos")]
    [InlineData("Estrepes")]
    [InlineData("Raio")]
    [InlineData("Teia de aranha")]
    public void AAreaParaNaPorta(string kind)
    {
        var sketch = Corridor(1);
        Put(sketch, kind, (8.5, 8), (9.4, 8));
        Put(sketch, kind, (10.6, 8));

        var pieces = Areas(sketch, Door(new Vec2(10, 7.4), new Vec2(10, 8.6)));

        Assert.Equal(2, pieces.Count);
        Assert.All(Vertices(pieces[0]), v => Assert.True(v.X <= 10.01, $"{kind}: passou da porta: {v}."));
        Assert.All(Vertices(pieces[1]), v => Assert.True(v.X >= 9.99, $"{kind}: passou da porta: {v}."));
    }

    [Theory]
    [InlineData("Lava")]
    [InlineData("Gás venenoso")]
    public void AAreaNaoSeUneNemCresceAtravesDeUmaCerca(string kind)
    {
        var sketch = Room();
        Put(sketch, kind, (9.45, 8), (10.55, 8));

        var pieces = Areas(sketch, Fence(new Vec2(10, 5), new Vec2(10, 11)));

        Assert.Equal(2, pieces.Count);
        Assert.All(Vertices(pieces[0]), v => Assert.True(v.X <= 10.03, $"Passou da cerca: {v}."));
        Assert.All(Vertices(pieces[1]), v => Assert.True(v.X >= 9.97, $"Passou da cerca: {v}."));
    }

    [Fact]
    public void LavaEAcidoQueSeEncostamNaoSeMisturam()
    {
        var sketch = Room();
        Put(sketch, "Lava", (6, 8), (7, 8));
        Put(sketch, "Ácido", (8, 8), (9, 8));

        var pieces = Areas(sketch);

        Assert.Equal(2, pieces.Count);
        for (var x = 5.5; x <= 9.5; x += 0.04)
            for (var y = 7.4; y <= 8.6; y += 0.04)
                Assert.False(Covers(pieces[0], x, y) && Covers(pieces[1], x, y), $"Misturadas em ({x:F2}, {y:F2}).");
        Assert.True(Covers(pieces[0], 7, 8));
        Assert.True(Covers(pieces[1], 8, 8));
    }

    [Fact]
    public void PocaEFossoNaoPassamPorCimaDaEscada()
    {
        var sketch = Room();
        Put(sketch, "Lava", (8.6, 8));
        Put(sketch, "Espinhos", (14.6, 8));
        Action<PlacementContext> stairs = context =>
        {
            foreach (var x in new[] { 8.0, 14.0 })
                context.Add(new StairsPiece(Tile.Entrance, new Vec2(x, 8), 0.9, 0.9, 0, "Entrada", [])
                {
                    Flat = [new FlatPart(FlatRole.Entrance, FlatShapes.Circle(new Vec2(x, 8), 0.45))],
                });
        };

        var pieces = Areas(sketch, stairs);

        Assert.False(Covers(pieces[0], 8.3, 8));
        Assert.False(Covers(pieces[1], 14.3, 8));
        Assert.True(Covers(pieces[0], 8.8, 8));
    }

    [Theory]
    [InlineData("Lava")]
    [InlineData("Espinhos")]
    public void PocaEFossoContornamOQueJaOcupaOChao(string kind)
    {
        var sketch = Room();
        Put(sketch, kind, (9, 9), (10, 9), (11, 9), (9, 10), (11, 10), (9, 11), (10, 11), (11, 11));
        var chest = new OrientedBox(new Vec2(10, 10), 0.9, 0.7, 20);

        var piece = Assert.Single(Areas(sketch, context => context.Block(chest)));

        for (var u = -0.4; u <= 0.4; u += 0.1)
            for (var v = -0.3; v <= 0.3; v += 0.1)
            {
                var at = chest.Center + chest.Along * u + chest.Across * v;
                Assert.False(Covers(piece, at.X, at.Y), $"{kind} em cima do baú em {at}.");
            }
        Assert.True(Covers(piece, 9, 9) && Covers(piece, 11, 11));
    }

    [Fact]
    public void PocasEEspinhosViramBuracosParaOsProximosPassos()
    {
        var sketch = Room();
        Put(sketch, "Lava", (6, 8), (7, 8));
        Put(sketch, "Espinhos", (12, 8));
        Put(sketch, "Fogo", (18, 8));
        var context = new PlacementContext(sketch, Options);

        AreaArranger.Arrange(context);

        Assert.Equal(
            new[] { new Vec2(6, 8), new Vec2(7, 8), new Vec2(12, 8) }, context.Holes.Select(h => h.Center));
    }

    [Fact]
    public void APonteCompridaEntreDuasPocasTambemEBuraco()
    {
        var sketch = Room();
        Put(sketch, "Ácido", (6, 8), (7.4, 8));
        var context = new PlacementContext(sketch, Options);

        AreaArranger.Arrange(context);

        // Nada que venha depois pode cair no meio da ponte.
        for (var x = 6.0; x <= 7.4; x += 0.05)
            Assert.Contains(context.Holes, h => Vec2.Distance(h.Center, new Vec2(x, 8)) <= h.Radius);
    }

    // ---------- Fossos de espinhos ----------

    /// <summary>Uma sala quadrada girada 30 graus.</summary>
    private static FreeSketch Tilted()
    {
        var sketch = new FreeSketch(40, 40);
        var middle = new Vec2(20, 20);
        var corners = new[] { new Vec2(-8, -6), new Vec2(8, -6), new Vec2(8, 6), new Vec2(-8, 6) }
            .Select(c => (middle + c.Rotate(30)).ToStrokePoint())
            .ToList();
        sketch.Add(new SketchShape(ShapeKind.Room, corners));
        return sketch;
    }

    [Theory]
    [InlineData(30)]
    [InlineData(33)] // um arraste um pouco torto ainda vira uma vala reta no eixo da sala
    public void ValaDeEspinhosFicaRetaNoEixoDaSala(double drag)
    {
        var sketch = Tilted();
        var start = new Vec2(20, 20) - Vec2.FromAngle(30) * 2.5;
        Put(sketch, "Espinhos",
            Enumerable.Range(0, 6).Select(i => start + Vec2.FromAngle(drag) * i).Select(p => (p.X, p.Y)).ToArray());

        var piece = Assert.IsType<AreaPiece>(Assert.Single(Areas(sketch)));

        Assert.Equal("Vala de espinhos (6)", piece.Name);
        Assert.Equal(PieceLayer.Pit, piece.Layer);
        Assert.InRange(Math.Abs(Math.IEEERemainder(piece.AxisDeg - 30, 90)), 0, 0.5);
        var across = Vec2.FromAngle(120);
        var offsets = Vertices(piece).Select(v => v.Dot(across)).ToList();
        Assert.InRange(offsets.Max() - offsets.Min(), 0.8, 1.05); // uma faixa reta de uns 0,94
    }

    // ---------- Raio ----------

    [Fact]
    public void RaioViraUmArcoContinuoEUmAnelViraGaiola()
    {
        var sketch = Room();
        Put(sketch, "Raio", Line(5, 6, 5));
        Put(sketch, "Raio", Ring(18, 10, 1.65, 10));

        var pieces = Areas(sketch);

        Assert.Equal(new[] { "Arco elétrico (5)", "Gaiola elétrica (10)" }, pieces.Select(p => p.Name));
        for (var x = 5.0; x <= 9.0; x += 0.2) Assert.True(Covers(pieces[0], x, 6), $"Arco partido em x={x:F1}.");
        Assert.False(Covers(pieces[1], 18, 10));
    }

    [Fact]
    public void RaioSozinhoNumCorredorVaiDeParedeAParede()
    {
        var sketch = Corridor(2);
        Put(sketch, "Raio", (10, 7.6));

        var piece = Assert.Single(Areas(sketch));

        Assert.True(Vertices(piece).Min(v => v.Y) < 7.25);
        Assert.True(Vertices(piece).Max(v => v.Y) > 8.75);
        Assert.All(Vertices(piece), v => Assert.InRange(v.X, 9.7, 10.3));
    }

    [Theory]
    [InlineData("Gás venenoso")]
    [InlineData("Teia de aranha")]
    public void NasCoresSimplesGasETeiaDeixamVerOQueEstaEmbaixo(string veil)
    {
        var sketch = Room();
        Put(sketch, "Lava", (8, 8));
        Put(sketch, veil, (8, 8.6));
        var alone = Room();
        Put(alone, veil, (8, 8.6));

        using var both = SKBitmap.Decode(
            DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = Cell }).Png);
        using var veilOnly = SKBitmap.Decode(
            DrawingRenderer.Render(alone, null, new DrawingOptions { CellSize = Cell }).Png);

        var piece = PlacementEngine.Arrange(sketch).Pieces.Single(p => p.Layer == PieceLayer.Veil);
        Assert.True(piece.Contains(new Vec2(8, 8.25), 0), "O ponto medido precisa estar sob o véu.");
        var over = both.GetPixel((int)(8 * Cell), (int)(8.25 * Cell));
        var bare = veilOnly.GetPixel((int)(8 * Cell), (int)(8.25 * Cell));
        Assert.NotEqual(bare, over);
        Assert.NotEqual(FlatPalette.Trap(veil), over);
    }

    [Theory]
    [InlineData("Lava", "Barra com espinhos", 7.9, 6.1)]
    [InlineData("Lava", "Barra com espinhos", 6.9, 5.75)]
    [InlineData("Lava", "Guilhotina", 7.0, 6.8)]
    [InlineData("Espinhos", "Barra com espinhos", 6.0, 6.75)]
    [InlineData("Ácido", "Grade de ferro", 6.0, 6.7)]
    public void UmaBarraOuGuilhotinaAoLadoNaoMordeAPoca(string pool, string neighbour, double x, double y)
    {
        FreeSketch With(bool other)
        {
            var sketch = Room();
            Put(sketch, pool, (5, 6), (6, 6), (7, 6));
            if (other) Put(sketch, neighbour, (x, y));
            return sketch;
        }

        AreaPiece Pool(FreeSketch sketch) =>
            PlacementEngine.Arrange(sketch, Options).Pieces.OfType<AreaPiece>().Single();

        var whole = Pool(With(false));
        var near = Pool(With(true));

        int area = 0, lost = 0;
        for (var px = 4.0; px <= 8.5; px += 0.05)
            for (var py = 4.5; py <= 8.0; py += 0.05)
            {
                if (!whole.Contains(new Vec2(px, py), 0)) continue;
                area++;
                if (!near.Contains(new Vec2(px, py), 0)) lost++;
            }
        Assert.True(lost <= 0.08 * area, $"A poça perdeu {(double)lost / area:P0}.");
    }

    // ---------- Teias ----------

    [Theory]
    [InlineData(10.5, 4.6, 4.5, 4.6)]   // arrastando para o canto
    [InlineData(4.5, 4.6, 10.5, 4.6)]   // saindo do canto
    [InlineData(8.0, 8.0, 4.6, 4.6)]    // na diagonal, para o canto
    public void TodaTeiaArrastadaApareceOndeFoiPintada(double x1, double y1, double x2, double y2)
    {
        var sketch = new FreeSketch(24, 24);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(4, 4), new(16, 4), new(16, 16), new(4, 16)]));
        var from = new Vec2(x1, y1);
        var to = new Vec2(x2, y2);
        var count = (int)Math.Floor(Vec2.Distance(from, to) + 1e-9) + 1;
        var spots = Enumerable.Range(0, count)
            .Select(i => from + (to - from).Unit * i)
            .Select(p => (p.X, p.Y))
            .ToArray();
        var items = Put(sketch, "Teia de aranha", spots);

        var pieces = Areas(sketch);

        foreach (var item in items)
            Assert.True(pieces.Any(p => p.Contains(new Vec2(item.X, item.Y), 0.5)),
                $"Nada da teia em ({item.X:F2}, {item.Y:F2}).");
    }

    [Fact]
    public void TeiasTomamAFormaDoLugar()
    {
        var sketch = Room();
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(28, 8), new(50, 8)], 2));
        Put(sketch, "Teia de aranha", (2.6, 2.6));      // canto
        Put(sketch, "Teia de aranha", (12, 2.5));       // parede
        Put(sketch, "Teia de aranha", (14, 10));        // solta
        Put(sketch, "Teia de aranha", (40, 7.8));       // corredor
        Put(sketch, "Teia de aranha", (20, 15), (20.9, 15.4), (20.2, 16)); // três juntas

        var pieces = Areas(sketch);

        Assert.Equal(
            new[]
            {
                "Teia no canto", "Teia na parede", "Teia de aranha", "Teia atravessando o corredor",
                "Teia grande (3)",
            },
            pieces.Select(p => p.Name));
        Assert.All(pieces, p => Assert.Equal(PieceLayer.Veil, p.Layer));
        // A de canto enche o canto; a do corredor vai de parede a parede.
        Assert.True(Covers(pieces[0], 2.4, 2.4));
        Assert.True(Vertices(pieces[0]).Max(v => v.X) > 3.4 && Vertices(pieces[0]).Max(v => v.Y) > 3.4);
        Assert.True(Vertices(pieces[3]).Min(v => v.Y) < 7.25 && Vertices(pieces[3]).Max(v => v.Y) > 8.75);
        // A da parede encosta nela e sai pouco para a sala.
        Assert.True(Vertices(pieces[1]).Min(v => v.Y) < 2.25 && Vertices(pieces[1]).Max(v => v.Y) < 3.2);
    }

    [Fact]
    public void TeiaNaPortaFicaDoLadoPintadoSemCobrirAPorta()
    {
        var sketch = Corridor(1);
        Put(sketch, "Teia de aranha", (10.5, 8));

        var piece = Assert.Single(Areas(sketch, Door(new Vec2(10, 7.4), new Vec2(10, 8.6))));

        Assert.Equal("Teia na passagem da porta", piece.Name);
        Assert.All(Vertices(piece), v => Assert.True(v.X > 10.1, $"Por cima da porta: {v}."));
        Assert.True(Vertices(piece).Min(v => v.Y) < 7.65 && Vertices(piece).Max(v => v.Y) > 8.35);
    }

    // ---------- Marcas ----------

    [Fact]
    public void MarcasCurtasViramUmaPecaSoQueSaiInteira()
    {
        var sketch = Room();
        var items = Put(sketch, "Runa mágica", (8.5, 8.5), (9.5, 8.5), (10.5, 8.5));

        var piece = Assert.IsType<MarkPiece>(Assert.Single(Areas(sketch)));

        Assert.Equal(PieceLayer.Decal, piece.Layer);
        Assert.Equal("Círculo mágico grande (3)", piece.Name);
        Assert.Equal(2.95, piece.Diameter, 6);
        Assert.Equal(new Vec2(9.5, 8.5), piece.Center);
        Assert.True(piece.RemovesWhole);
        Assert.Equal(items, piece.ItemsToRemoveAt(new Vec2(9.5, 7.2)));
    }

    /// <summary>A regra J: uma fileira comprida não passa de um quadrado das pontas.</summary>
    [Theory]
    [InlineData("Runa mágica", 10)]
    [InlineData("Rede", 8)]
    [InlineData("Explosão", 10)]
    [InlineData("Runa mágica", 30)]
    public void FileiraLongaViraTrilhaQueNaoPassaDeUmQuadradoDasPontas(string kind, int count)
    {
        var sketch = Room(40);
        var items = Put(sketch, kind, Line(5.5, 9.5, count));

        var pieces = Areas(sketch);

        Assert.True(pieces.Count > 2, $"Virou {pieces.Count} peça(s).");
        Assert.All(pieces, p => Assert.False(p.RemovesWhole));
        Assert.All(pieces, p => Assert.InRange(Assert.IsType<MarkPiece>(p).Diameter, 0.8, 1.4));
        Assert.Equal(items.Count, pieces.Sum(p => p.Sources.Count));
        Assert.All(items, i => Assert.Single(pieces, p => p.Sources.Contains(i)));
        double left = items.Min(i => i.X) - 1, right = items.Max(i => i.X) + 1;
        Assert.All(pieces.SelectMany(Vertices), v =>
        {
            Assert.InRange(v.X, left, right);
            Assert.InRange(v.Y, 8.5, 10.5);
        });
    }

    [Fact]
    public void AnelDeRunasViraUmCirculoEmVoltaEAreaCheiaFicaNoTamanhoMaximo()
    {
        var sketch = Room(40, 30);
        Put(sketch, "Runa mágica", Ring(10, 10, 1.9, 9));
        Put(sketch, "Runa mágica",
            Enumerable.Range(0, 25).Select(i => (22 + i % 5 * 1.0, 18 + i / 5 * 1.0)).ToArray());

        var pieces = Areas(sketch).Cast<MarkPiece>().ToList();

        Assert.Equal(2, pieces.Count);
        // O anel de 9 (ímpar) mede de ponta a ponta um pouco menos que o dobro do raio.
        Assert.InRange(pieces[0].Diameter, 4.6, 4.8);
        Assert.True(Covers(pieces[0], 10, 10));
        Assert.Equal(6, pieces[1].Diameter, 6);
        Assert.All(pieces, p => Assert.True(p.RemovesWhole));
    }

    [Theory]
    [InlineData("Runa mágica")]
    [InlineData("Explosão")]
    [InlineData("Rede")]
    public void MarcaPertoDaParedeEAfastadaOuEncolhidaParaCaber(string kind)
    {
        var sketch = Room();
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(28, 8.5), new(50, 8.5)]));
        Put(sketch, kind, (12, 2.3));
        Put(sketch, kind, (40, 8.5));

        var pieces = Areas(sketch).Cast<MarkPiece>().ToList();

        Assert.InRange(Vec2.Distance(pieces[0].Center, new Vec2(12, 2.3)), 0, 0.61);
        Assert.True(pieces[0].Center.Y - pieces[0].Diameter / 2 > 2.05);
        Assert.InRange(pieces[1].Diameter, 0.75, 1.05); // cabe na largura do corredor
        Assert.All(pieces.SelectMany(Vertices), v =>
            Assert.True(sketch.Map.IsFloor(v) || sketch.Map.DistanceToWall(v) < 0.015, $"Na rocha: {v}."));
    }

    [Fact]
    public void AnelDeRunasEmVoltaDeUmPilarContinuaEmVoltaDele()
    {
        var sketch = Room();
        sketch.Add(new SketchShape(ShapeKind.Rock, [new(9.4, 9.4), new(10.6, 9.4), new(10.6, 10.6), new(9.4, 10.6)]));
        var items = Put(sketch, "Runa mágica", Ring(10, 10, 1.7, 8));

        var piece = Assert.IsType<MarkPiece>(Assert.Single(Areas(sketch)));

        Assert.InRange(Vec2.Distance(piece.Center, new Vec2(10, 10)), 0, 0.05);
        Assert.Equal(4.35, piece.Diameter, 1);
        Assert.All(items, i => Assert.True(Covers(piece, i.X, i.Y), $"Falta ({i.X:F1}, {i.Y:F1})."));
        Assert.False(Covers(piece, 10, 10), "O círculo foi pintado em cima do pilar.");
        AssertOnFloor(sketch, [piece]);
    }

    [Fact]
    public void RunasEmVoltaDeUmaQuinaDeRochaFicamNoChao()
    {
        var sketch = Room();
        sketch.Add(new SketchShape(ShapeKind.Rock, [new(10, 10), new(30, 10), new(30, 20), new(10, 20)]));
        var items = Put(sketch, "Runa mágica", (9.4, 11.4), (9.4, 10.4), (9.4, 9.4), (10.4, 9.4), (11.4, 9.4));

        var pieces = Areas(sketch).Cast<MarkPiece>().ToList();

        Assert.All(pieces, p => Assert.True(sketch.Map.IsFloor(p.Center), $"Centro na rocha: {p.Center}."));
        Assert.All(items, i => Assert.Single(pieces, p => p.Sources.Contains(i)));
        AssertOnFloor(sketch, pieces);
    }

    [Fact]
    public void RedesDeUmArrasteQueCortaARochaFicamNoChao()
    {
        var sketch = Room();
        sketch.Add(new SketchShape(ShapeKind.Rock, [new(9.6, 2), new(14.4, 2), new(14.4, 9), new(9.6, 9)]));
        // Um braço, um pulo por cima da rocha até o outro, e a volta por baixo ligando os dois.
        var items = Put(sketch, "Rede",
            (9, 6), (9, 7), (9, 8), (15, 6), (15, 7), (15, 8), (15, 9.4),
            (13.8, 9.4), (12.6, 9.4), (11.4, 9.4), (10.2, 9.4), (9, 9.4));

        var pieces = Areas(sketch).Cast<MarkPiece>().ToList();

        Assert.All(pieces, p => Assert.True(sketch.Map.IsFloor(p.Center), $"Centro na rocha: {p.Center}."));
        Assert.All(items, i => Assert.Single(pieces, p => p.Sources.Contains(i)));
        AssertOnFloor(sketch, pieces);
    }

    private static void AssertOnFloor(FreeSketch sketch, IEnumerable<Piece> pieces) =>
        Assert.All(pieces.SelectMany(Vertices), v =>
            Assert.True(sketch.Map.IsFloor(v) || sketch.Map.DistanceToWall(v) < 0.015, $"Na rocha: {v}."));

    // ---------- Casos de arquivo e de outros passos ----------

    [Fact]
    public void ArmadilhaFundaNaRochaContinuaNoDesenhoSemSerPintadaNaRocha()
    {
        var json = JsonNode.Parse(Room().ToJson())!;
        json["Items"]!.AsArray().Add(new JsonObject { ["Type"] = "Trap", ["X"] = 0.9, ["Y"] = 25.0, ["TrapKind"] = "Lava" });
        json["Items"]!.AsArray().Add(new JsonObject { ["Type"] = "Trap", ["X"] = 1.8, ["Y"] = 8.0, ["TrapKind"] = "Lava" });
        var sketch = FreeSketch.FromJson(json.ToJsonString());

        var pieces = Areas(sketch);

        Assert.Equal(new[] { "Poça de lava (na rocha)", "Poça de lava" }, pieces.Select(p => p.Name));
        Assert.True(pieces[0].Contains(new Vec2(0.9, 25)), "A tela precisa mostrar o que está na rocha.");
        // O que estava a 0,2 dentro da rocha é puxado para o chão.
        Assert.All(Vertices(pieces[1]), v => Assert.True(v.X > 1.98));

        var art = new TrapArt(Solid("lava", SKColors.Magenta), TrapLayout.Pool, Spreads: true);
        using var image = Render(sketch, "Lava", art);
        Assert.False(IsMagenta(image.GetPixel((int)(0.9 * Cell), (int)(25.0 * Cell))));
    }

    [Fact]
    public void FossosAbertosComEscadaEAlcapoesNaoSaoDasAreas()
    {
        var sketch = Room();
        Put(sketch, "Fosso aberto (metal)", (6, 6), (7, 6));
        Put(sketch, "Fosso aberto (madeira)", (10, 6));
        Put(sketch, "Fosso com escada", (14, 6));
        Put(sketch, "Alçapão de madeira", (18, 6));

        Assert.Empty(Areas(sketch));
    }

    [Fact]
    public void SorteadaGanhaOTipoDoSorteioNoNome()
    {
        var sketch = Room();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Trap, 8, 8, Stroke: 1)));
        var options = new PlacementOptions { Seed = 3, RandomPool = [TrapProfiles.Named("Lava")!] };

        var piece = Assert.Single(Areas(sketch, options: options));

        Assert.Equal("Sorteada: Poça de lava", piece.Name);
    }

    [Fact]
    public void SoUmaMarcaCrescidaSaiInteira()
    {
        var sketch = Room(40, 30);
        var column = 0;
        foreach (var kind in AreaKinds) Put(sketch, kind, (4 + column++ * 3.2, 6), (4.8 + (column - 1) * 3.2, 6));

        Assert.All(Areas(sketch), p => Assert.Equal(p is MarkPiece, p.RemovesWhole));
    }

    // ---------- Estabilidade ----------

    private static string Describe(Piece piece)
    {
        static string N(double v) => v.ToString("F3", CultureInfo.InvariantCulture);
        return $"{piece.GetType().Name}|{piece.Layer}|{piece.Name}|" +
               string.Join(";", piece.Sources.Select(s => $"{N(s.X)},{N(s.Y)}")) + "|" +
               string.Join(";", Vertices(piece).Select(v => N(v.X) + "/" + N(v.Y)));
    }

    [Theory]
    [InlineData("Lava")]
    [InlineData("Ácido")]
    [InlineData("Fogo")]
    [InlineData("Espinhos")]
    [InlineData("Gás venenoso")]
    [InlineData("Raio")]
    [InlineData("Estrepes")]
    [InlineData("Teia de aranha")]
    [InlineData("Runa mágica")]
    [InlineData("Explosão")]
    [InlineData("Rede")]
    public void UmaArmadilhaLongeNaoMudaAsOutrasAreas(string kind)
    {
        var sketch = Room(28, 18);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(40, 24), new(55, 24), new(55, 36), new(40, 36)]));
        var column = 0;
        foreach (var other in AreaKinds) Put(sketch, other, Line(3.5 + column % 4 * 6.2, 4 + column++ / 4 * 5.5, 3, 35));
        var before = Areas(sketch).Select(Describe).ToList();

        var added = new SketchItem(Tile.Trap, 48, 30, kind, Stroke: sketch.NextStroke());
        Assert.True(sketch.AddItem(added));

        var after = Areas(sketch).Where(p => !p.Sources.Contains(added)).Select(Describe).ToList();
        Assert.Equal(before, after);
        Assert.Equal(before, Areas(FreeSketch.FromJson(sketch.ToJson()))
            .Where(p => !p.Sources.Any(s => s == added)).Select(Describe).ToList());
    }

    /// <summary>Salas, corredores diagonais, borracha, e muita coisa em cima de paredes e repetida.</summary>
    private static FreeSketch Chaos(int seed, int items)
    {
        var random = new Random(seed);
        var sketch = new FreeSketch(48, 36);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(20, 3), new(20, 16), new(3, 16)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(28, 5), new(40, 3), new(45, 14), new(33, 21), new(26, 15)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(18, 9.5), new(30, 9.5)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(8, 14), new(24, 30), new(40, 30)], 2));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(30, 18), new(10, 33)], 0.8));
        sketch.Add(new SketchShape(ShapeKind.Erase, [new(9, 6), new(12, 11), new(10, 13)], 0.7));
        var json = JsonNode.Parse(sketch.ToJson())!;
        var list = json["Items"]!.AsArray();
        for (var added = 0; added < items;)
        {
            var x = 1 + random.NextDouble() * 46;
            var y = 1 + random.NextDouble() * 34;
            // A maioria no chão (muitos rente às paredes), alguns na rocha, como um arquivo antigo.
            if (!sketch.Map.IsFloor(new Vec2(x, y)) && random.Next(20) > 0) continue;
            var kind = AreaKinds[random.Next(AreaKinds.Length)];
            var length = random.Next(3) == 0 ? 2 + random.Next(14) : 1;
            var angle = random.NextDouble() * 360;
            var stroke = added;
            for (var i = 0; i < length && added < items; i++, added++)
            {
                var step = random.Next(8) == 0 ? 0 : i; // uns repetidos no mesmo ponto
                var at = new Vec2(x, y) + Vec2.FromAngle(angle) * step;
                list.Add(new JsonObject
                {
                    ["Type"] = "Trap", ["X"] = Math.Round(at.X, 3), ["Y"] = Math.Round(at.Y, 3), ["TrapKind"] = kind,
                    ["Stroke"] = stroke + 1,
                });
            }
        }
        return FreeSketch.FromJson(json.ToJsonString());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void BagunciaNaoQuebraNemPassaDasParedes(int seed)
    {
        var sketch = Chaos(seed, 260);
        var context = new PlacementContext(sketch, Options);

        AreaArranger.Arrange(context);

        Assert.All(sketch.Items, item => Assert.Contains(context.Pieces, p => p.Sources.Contains(item)));
        Assert.All(context.Pieces, p =>
        {
            Assert.NotEmpty(p.Flat);
            Assert.NotEmpty(Vertices(p));
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
        });
        var map = sketch.Map;
        foreach (var piece in context.Pieces.Where(p => !p.Name.EndsWith("(na rocha)")))
            Assert.All(Vertices(piece), v =>
            {
                Assert.True(double.IsFinite(v.X) && double.IsFinite(v.Y));
                Assert.True(map.IsFloor(v) || map.DistanceToWall(v) < 0.015, $"{piece.Name}: na rocha em {v}.");
            });
        // Pintar com arte também não quebra, com e sem as figuras extras da biblioteca.
        var art = new TrapArt(Solid("qualquer", SKColors.Magenta), TrapLayout.Fit, Spreads: true);
        var tiles = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null,
            namedTraps: AreaKinds.ToDictionary(k => k, _ => (TrapArt?)art));
        var result = DrawingRenderer.Render(sketch, tiles, new DrawingOptions { CellSize = 16 });
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void MapaEnormeComMilharesDeArmadilhasEArrastesLongosAguenta()
    {
        var sketch = new FreeSketch(200, 200);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(198, 2), new(198, 198), new(2, 198)]));
        var random = new Random(11);
        // Uma serpentina comprida de lava e 2.000 armadilhas espalhadas em arrastes.
        Put(sketch, "Lava", Enumerable.Range(0, 500).Select(i => (4 + i % 190 * 1.0, 4 + i / 190 * 4.0)).ToArray());
        while (sketch.Items.Count < 2500)
        {
            var at = new Vec2(4 + random.NextDouble() * 180, 20 + random.NextDouble() * 170);
            var kind = AreaKinds[random.Next(AreaKinds.Length)];
            var angle = random.NextDouble() * 360;
            var stroke = sketch.NextStroke();
            for (var i = 0; i < 1 + random.Next(8); i++)
            {
                var p = at + Vec2.FromAngle(angle) * i;
                sketch.AddItem(new SketchItem(Tile.Trap, p.X, p.Y, kind, Stroke: stroke));
            }
        }
        _ = sketch.Map;
        var context = new PlacementContext(sketch, Options);

        var watch = Stopwatch.StartNew();
        AreaArranger.Arrange(context);
        watch.Stop();

        Assert.All(sketch.Items, item => Assert.True(context.IsClaimed(item)));
        // O limite é folgado (a máquina de testes pode estar ocupada); medido à parte, fica perto de 0,1 s.
        Assert.True(watch.ElapsedMilliseconds < 5000, $"Levou {watch.ElapsedMilliseconds} ms.");
    }

    // ---------- Desenho ----------

    private string Solid(string name, SKColor color)
    {
        var path = Path.Combine(_folder, name + ".png");
        if (File.Exists(path)) return path;
        using var bitmap = new SKBitmap(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static SKBitmap Render(FreeSketch sketch, string kind, TrapArt art)
    {
        var tiles = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null, showGrid: false,
            namedTraps: new Dictionary<string, TrapArt?> { [kind] = art });
        var result = DrawingRenderer.Render(sketch, tiles, new DrawingOptions { CellSize = Cell, AutomaticDoors = false });
        return SKBitmap.Decode(result.Png);
    }

    private static bool IsMagenta(SKColor c) => c is { Red: > 200, Green: < 60, Blue: > 200 };

    [Fact]
    public void OMesmoDesenhoPintaSempreOsMesmosPixels()
    {
        var sketch = Room(40, 30);
        var column = 0;
        foreach (var kind in AreaKinds) Put(sketch, kind, Line(4 + column % 5 * 7, 5 + column++ / 5 * 7, 3, 20));
        var art = new TrapArt(Solid("qualquer", SKColors.Magenta), TrapLayout.Fit, Spreads: true);
        var tiles = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null,
            namedTraps: AreaKinds.ToDictionary(k => k, _ => (TrapArt?)art));

        var first = DrawingRenderer.Render(sketch, tiles, new DrawingOptions { CellSize = 24 });
        var again = DrawingRenderer.Render(sketch.Clone(), tiles, new DrawingOptions { CellSize = 24 });

        Assert.Equal(first.Png, again.Png);
    }

    [Fact]
    public void NoModoDeCoresAsAreasPintamAPegadaDelas()
    {
        var sketch = Room();
        Put(sketch, "Lava", Ring(10, 10, 2.2, 14));

        var result = DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = Cell });

        using var image = SKBitmap.Decode(result.Png);
        var lava = FlatPalette.Trap("Lava");
        Assert.Equal(lava, image.GetPixel((int)(12.2 * Cell), 10 * Cell));
        Assert.NotEqual(lava, image.GetPixel(10 * Cell, 10 * Cell));
    }
}
