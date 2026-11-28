using System.Diagnostics;
using System.Globalization;
using DungeonPainter.Core;
using DungeonPainter.Core.Generation;
using SkiaSharp;

namespace DungeonPainter.Tests;

/// <summary>
/// Cercas, grades e barricadas: barras pintadas lado a lado viram uma cerca contínua que faz
/// sentido na mesa (fecha em volta, atravessa corredores, entra nas paredes, para nas portas).
/// </summary>
public sealed class BarrierArrangerTests : IDisposable
{
    private const string Spikes = "Barra com espinhos";
    private const string Grate = "Grade de ferro";
    private const string Stakes = "Barricada de estacas";

    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-cercas-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // ---------- Montagem ----------

    private static FreeSketch Room(double x0 = 2, double y0 = 2, double x1 = 28, double y1 = 22, int width = 30, int height = 24)
    {
        var sketch = new FreeSketch(width, height);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)]));
        return sketch;
    }

    private static FreeSketch Corridor(double width, params (double X, double Y)[] path)
    {
        var sketch = new FreeSketch(30, 24);
        sketch.Add(new SketchShape(
            ShapeKind.Corridor, path.Select(p => new StrokePoint(p.X, p.Y)).ToList(), width));
        return sketch;
    }

    private static SketchItem Add(FreeSketch sketch, string? kind, double x, double y, int? stroke = null)
    {
        var item = new SketchItem(Tile.Trap, x, y, kind, Stroke: stroke ?? sketch.NextStroke());
        Assert.True(sketch.AddItem(item), $"fora do chão: {x} {y}");
        return item;
    }

    /// <summary>Um arraste só pelos pontos dados.</summary>
    private static List<SketchItem> Drag(FreeSketch sketch, string kind, params (double X, double Y)[] points)
    {
        var stroke = sketch.NextStroke();
        return points.Select(p => Add(sketch, kind, p.X, p.Y, stroke)).ToList();
    }

    private static MapLayout Arrange(FreeSketch sketch)
    {
        var layout = PlacementEngine.Arrange(sketch);
        Assert.Empty(layout.Errors);
        // Nada some, e nenhum lado de cerca atravessa a rocha.
        Assert.All(sketch.Items, i => Assert.True(layout.PiecesOf(i).Any(), $"sumiu {i}"));
        foreach (var fence in layout.Pieces.OfType<FencePiece>().Where(f => !f.Name.Contains("rocha")))
            Assert.All(fence.Segments, s => Assert.True(
                sketch.Map.Visible(s.A, s.B), $"{fence.Name}: {s.A} -> {s.B} atravessa a rocha"));
        return layout;
    }

    private static List<FencePiece> Fences(MapLayout layout) => layout.Pieces.OfType<FencePiece>().ToList();

    private static Vec2 At(SketchItem item) => new(item.X, item.Y);

    private static double Distance(FencePiece fence, Vec2 point) =>
        fence.Segments.Min(s => Geo.DistanceToSegment(point, s.A, s.B));

    private static double LineAngle((Vec2 A, Vec2 B) side) => ((side.B - side.A).AngleDeg + 360) % 180;

    private static double LineDiff(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 180));

    // ---------- O desenho do usuário ----------

    // Os objetos 4 a 15 do desenho do usuário: um arraste em anel, numa sala torta (uns -36 graus).
    private static readonly (double X, double Y)[] UserRing =
    [
        (19.5333, 24.9436), (20.3813, 24.4136), (21.1698, 23.7985), (22.0783, 23.3807), (22.8378, 24.0311),
        (23.5076, 24.7737), (23.2884, 25.7494), (22.5063, 26.3726), (21.6539, 26.8955), (20.7606, 27.3449),
        (19.9761, 26.7248), (19.3826, 25.9200),
    ];

    // Os objetos 18 a 21: quatro cliques amontoados.
    private static readonly (double X, double Y)[] UserClump =
        [(21.872, 20.759), (22.692, 21.005), (21.872, 21.456), (21.421, 21.128)];

    private static FreeSketch UserRoom()
    {
        var sketch = new FreeSketch(34, 40);
        var center = new Vec2(21.4, 25.4);
        Vec2 u = Vec2.FromAngle(-36), v = u.Perp;
        sketch.Add(new SketchShape(ShapeKind.Room, new[] { u * -7 + v * -5.5, u * 7 + v * -5.5, u * 7 + v * 5.5, u * -7 + v * 5.5 }
            .Select(o => (center + o).ToStrokePoint()).ToList()));
        return sketch;
    }

    [Fact]
    public void AnelDoUsuarioViraUmaCercaFechadaDeDozeLados()
    {
        var sketch = UserRoom();
        // No arquivo antigo, sem número de arraste: o espaçamento de 1 quadrado diz que é um arraste.
        var ring = UserRing.Select(p => new SketchItem(Tile.Trap, p.X, p.Y, Spikes)).ToList();
        Assert.All(ring, i => Assert.True(sketch.AddItem(i)));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.Equal(ring, fence.Sources);
        var run = Assert.Single(fence.Runs);
        Assert.True(run.Closed);
        Assert.Equal(12, run.Points.Count);
        Assert.Equal("Cerca em volta (12)", fence.Name);
        // Um poste em cada barra, na ordem em que foram pintadas, a no máximo 0,3 do lugar.
        var start = Enumerable.Range(0, 12).MinBy(k => Vec2.Distance(run.Points[k], At(ring[0])));
        var direction = Vec2.Distance(run.Points[(start + 1) % 12], At(ring[1])) < 0.5 ? 1 : -1;
        for (var i = 0; i < 12; i++)
            Assert.True(Vec2.Distance(run.Points[((start + direction * i) % 12 + 12) % 12], At(ring[i])) <= 0.31,
                $"barra {i} longe do poste");
        // Os lados longos acompanham as paredes da sala torta (-36 graus ou a 90 graus delas).
        var aligned = fence.Segments.Count(s => LineDiff(LineAngle(s), -36) < 6 || LineDiff(LineAngle(s), 54) < 6);
        Assert.True(aligned >= 8, $"só {aligned} lados no eixo da sala");
    }

    [Fact]
    public void AmontoadoDoUsuarioViraUmPainelDeBarrasParalelas()
    {
        var sketch = UserRoom();
        var clump = UserClump.Select(p => Add(sketch, Spikes, p.X, p.Y)).ToList();

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.Equal(clump, fence.Sources);
        Assert.Equal(3, fence.Runs.Count);
        var angle = LineAngle(fence.Segments.First());
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), angle) < 1));
        Assert.True(LineDiff(angle, -36) < 8, $"fora do eixo da sala: {angle}");
        Assert.All(clump, i => Assert.True(Distance(fence, At(i)) <= 0.5));
        Assert.Equal("Grade (4 barras)", fence.Name);
    }

    // ---------- Ramos, blocos perto de outras barras e vãos ----------

    private static readonly (double X, double Y)[][] ShakenClumps =
    [
        UserClump,
        [(22.00, 20.86), (22.79, 20.96), (22.02, 21.42), (21.29, 21.17)], // virava um Z
        [(21.90, 20.87), (22.76, 21.10), (21.77, 21.46), (21.33, 21.03)], // virava um T
    ];

    private static bool AreParallelRows(IReadOnlyList<FencePiece> fences)
    {
        if (fences.Count != 1 || fences[0].Runs.Count < 2) return false;
        var angle = LineAngle(fences[0].Segments.First());
        return fences[0].Segments.All(s => LineDiff(LineAngle(s), angle) < 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AmontoadoUmPoucoDiferenteContinuaUmPainel(int which)
    {
        var sketch = UserRoom();
        foreach (var p in ShakenClumps[which]) Add(sketch, Spikes, p.X, p.Y);

        Assert.True(AreParallelRows(Fences(Arrange(sketch))));
    }

    [Fact]
    public void AmontoadoTremidoViraSempreUmPainel()
    {
        var random = new Random(7);
        var broken = 0;
        for (var round = 0; round < 150; round++)
        {
            var points = UserClump.Select(p => new Vec2(
                p.X + random.NextDouble() * 0.3 - 0.15, p.Y + random.NextDouble() * 0.3 - 0.15)).ToList();
            if (points.Any(a => points.Any(b => a != b && Vec2.Distance(a, b) < 0.56))) continue;
            var sketch = UserRoom();
            foreach (var p in points) Add(sketch, Spikes, p.X, p.Y);
            if (!AreParallelRows(Fences(PlacementEngine.Arrange(sketch)))) broken++;
        }
        Assert.Equal(0, broken);
    }

    [Fact]
    public void ArcoApertadoEQuinaDeCliquesNaoViramBloco()
    {
        foreach (var shape in new Vec2[][]
                 {
                     Enumerable.Range(0, 4).Select(k => new Vec2(10, 10) + Vec2.FromAngle(45 * k) * 0.9).ToArray(),
                     [new(9, 9), new(9.75, 9), new(10.5, 9), new(10.5, 9.75)],
                 })
        {
            var sketch = Room();
            foreach (var p in shape) Add(sketch, Spikes, p.X, p.Y);

            var fence = Assert.Single(Fences(Arrange(sketch)));

            Assert.Single(fence.Runs);
        }
    }

    [Fact]
    public void BarrasLongeNaMesmaCadeiaNaoDesmanchamOBloco()
    {
        var sketch = new FreeSketch(40, 40);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(38, 2), new(38, 38), new(2, 38)]));
        foreach (var p in UserClump) Add(sketch, Spikes, p.X - 14, p.Y - 10);
        var alone = Assert.Single(Fences(Arrange(sketch))).Segments.ToList();

        foreach (var x in new[] { 10.042, 11.392, 12.742, 14.092, 15.442, 16.792 })
        {
            Add(sketch, Spikes, x, 11.0);
            var rows = Fences(Arrange(sketch)).SelectMany(f => f.Segments).ToList();
            // As três fileiras continuam exatamente onde estavam.
            Assert.All(alone, a => Assert.True(
                rows.Any(s => Vec2.Distance(s.A, a.A) + Vec2.Distance(s.B, a.B) < 0.01 ||
                              Vec2.Distance(s.A, a.B) + Vec2.Distance(s.B, a.A) < 0.01),
                $"com a barra em {x}, a fileira {a.A} -> {a.B} mudou"));
        }
    }

    [Fact]
    public void DuasBarrasAoLadoDoAmontoadoDoUsuarioDeixamAsFileirasParalelas()
    {
        var sketch = UserRoom();
        foreach (var p in UserClump) Add(sketch, Spikes, p.X, p.Y);
        Add(sketch, Spikes, 20.121, 21.128);
        Add(sketch, Spikes, 18.821, 21.128);

        var fences = Fences(Arrange(sketch));

        // O bloco continua um bloco: o maior grupo tem fileiras paralelas, e nada se cruza.
        var block = fences.MaxBy(f => f.Sources.Count)!;
        Assert.True(block.Runs.Count >= 3, $"{block.Name}: {block.Runs.Count} trechos");
        Assert.True(AreParallelRows([block]), block.Name);
        var sides = fences.SelectMany(f => f.Segments).ToList();
        for (var i = 0; i < sides.Count; i++)
            for (var j = i + 1; j < sides.Count; j++)
                Assert.False(Geo.SegmentsCross(sides[i].A, sides[i].B, sides[j].A, sides[j].B), "fileiras cruzadas");
    }

    // Nenhum trecho passa duas vezes no mesmo poste, e nenhuma junção fica com dois postes quase juntos.
    private static void AssertCleanJunctions(IReadOnlyList<FencePiece> fences, string what)
    {
        var posts = fences.SelectMany(f => f.Runs).SelectMany(r => r.Points).ToList();
        for (var i = 0; i < posts.Count; i++)
            for (var j = i + 1; j < posts.Count; j++)
            {
                var d = Vec2.Distance(posts[i], posts[j]);
                Assert.False(d is > 0.05 and < 0.18, $"{what}: poste duplicado a {d:0.000} em {posts[i]}");
            }
    }

    [Theory]
    [InlineData(18.557, 24.727)]
    [InlineData(20.444, 28.293)]
    public void UmaBarraAoLadoDoAnelDoUsuarioDeixaOAnelFechado(double x, double y)
    {
        var sketch = UserRoom();
        Assert.All(UserRing.Select(p => new SketchItem(Tile.Trap, p.X, p.Y, Spikes)), i => Assert.True(sketch.AddItem(i)));
        Add(sketch, Spikes, x, y);

        var fences = Fences(Arrange(sketch));

        Assert.Contains(fences.SelectMany(f => f.Runs), r => r.Closed && r.Points.Count >= 12);
        AssertCleanJunctions(fences, "anel com ramo");
    }

    [Fact]
    public void CercadoComRaboTemUmaJuncaoLimpa()
    {
        foreach (var jitter in new[] { 0.08, 0.12 })
        {
            var random = new Random(11);
            for (var round = 0; round < 40; round++)
            {
                var sketch = Room();
                double J() => (random.NextDouble() * 2 - 1) * jitter;
                var pen = new List<Vec2>();
                for (var i = 0; i < 4; i++) pen.Add(new(8 + i, 8));
                for (var i = 0; i < 4; i++) pen.Add(new(12, 8 + i));
                for (var i = 0; i < 4; i++) pen.Add(new(12 - i, 12));
                for (var i = 0; i < 4; i++) pen.Add(new(8, 12 - i));
                pen.AddRange([new(13, 8), new(14, 8), new(15, 8)]);
                foreach (var p in pen) Add(sketch, Spikes, p.X + J(), p.Y + J());

                AssertCleanJunctions(Fences(Arrange(sketch)), $"tremor {jitter}, volta {round}");
            }
        }
    }

    [Theory]
    [InlineData(Spikes)]
    [InlineData(Grate)]
    [InlineData(Stakes)]
    public void ArrasteDeParedeAParedeNoCorredorNaoDeixaVao(string kind)
    {
        foreach (var width in new[] { 2, 3, 4, 5 })
        {
            var random = new Random(width);
            for (var round = 0; round < 25; round++)
            {
                double top = 6, bottom = top + width;
                var sketch = Corridor(width, (4, top + width / 2.0), (24, top + width / 2.0));
                var from = top + 0.05 + random.NextDouble() * 0.3;
                var to = bottom - 0.05 - random.NextDouble() * 0.3;
                // Como o pincel carimba: um a cada quadrado a partir de onde o mouse foi apertado.
                var stamps = new List<(double X, double Y)>();
                for (var y = from; y <= to + 1e-9; y += 1) stamps.Add((12.5, y));
                if (stamps.Count < 2) continue;
                Drag(sketch, kind, [.. stamps]);

                var points = Fences(Arrange(sketch)).SelectMany(f => f.Runs).SelectMany(r => r.Points).ToList();

                Assert.True(points.Min(p => p.Y) - top <= 0.25 && bottom - points.Max(p => p.Y) <= 0.25,
                    $"largura {width}, de {from:0.00} a {to:0.00}: vai de {points.Min(p => p.Y):0.00} a {points.Max(p => p.Y):0.00}");
            }
        }
    }

    // A jaula de um tesouro gerado é uma cerca só, com uma abertura junto à parede; antes o portão
    // ficava no meio e sobravam dois arcos soltos.
    [Fact]
    public void JaulaDeTesouroGeradaEUmaCercaSo()
    {
        var cages = 0;
        var split = new List<string>();
        for (var seed = 0; seed < 60; seed++)
        {
            var sketch = SketchGenerator.Generate(seed, new SketchGeneratorOptions
            {
                Width = 30, Height = 40, Style = LayoutStyle.Building, TrapKinds = [Spikes],
                RoomTrapChance = 1, TreasureChance = 0.8, TrapChance = 0,
            }).Sketch;
            var chests = sketch.Items.Where(i => i.Type == Tile.Treasure).Select(At).ToList();
            // A jaula é um arraste de quatro barras ou mais.
            foreach (var cage in sketch.Items.Where(i => i.Type == Tile.Trap).GroupBy(i => i.Stroke)
                         .Where(g => g.Key is > 0 && g.Count() >= 4 && chests.Any(c => g.Min(i => Vec2.Distance(At(i), c)) < 3.5)))
            {
                cages++;
                var runs = Fences(PlacementEngine.Arrange(sketch))
                    .SelectMany(f => f.Runs)
                    .Count(r => cage.Any(i => Enumerable.Range(0, r.Points.Count - (r.Closed ? 0 : 1)).Any(k =>
                        Geo.DistanceToSegment(At(i), r.Points[k], r.Points[(k + 1) % r.Points.Count]) < 0.35)));
                if (runs != 1) split.Add($"semente {seed}: {runs} trechos");
            }
        }
        Assert.True(cages >= 5, $"só {cages} jaulas");
        Assert.True(split.Count == 0, $"{split.Count} de {cages}: {string.Join("; ", split.Take(6))}");
    }

    // ---------- Linhas, quinas, voltas e blocos ----------

    [Fact]
    public void FileiraTremidaViraUmaRetaNoEixoDaSala()
    {
        var sketch = Room();
        var row = Drag(sketch, Spikes, (5, 10.06), (6, 9.95), (7, 10.04), (8, 9.93), (9, 10.08), (10, 9.97));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        var run = Assert.Single(fence.Runs);
        Assert.False(run.Closed);
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 0) < 0.5));
        Assert.All(row, i => Assert.True(Distance(fence, At(i)) <= 0.3));
        // As pontas soltas passam um pouco das barras das pontas.
        Assert.InRange(run.Points.Min(p => p.X), 4.4, 4.65);
        Assert.InRange(run.Points.Max(p => p.X), 10.35, 10.6);
    }

    [Fact]
    public void LComCantoPuladoPeloArrasteFechaOCanto()
    {
        var sketch = Room(width: 32);
        Drag(sketch, Spikes, (21, 4.5), (22, 4.5), (23, 4.5), (24, 4.5), (25, 4.5), (25.275, 5.462), (25.297, 6.461),
            (25.3, 7.461), (25.3, 8.461));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.Contains(fence.Runs.Single().Points, p => Vec2.Distance(p, new Vec2(25.29, 4.5)) < 0.08);
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 0) < 2 || LineDiff(LineAngle(s), 90) < 2));
    }

    [Fact]
    public void RetanguloArrastadoGanhaCantosVivosTambemNoLadoCurto()
    {
        var sketch = Room(x1: 34, width: 36);
        // Um arraste em retângulo de 7 x 3: o pincel pula os dois cantos de baixo, e os lados
        // curtos ficam com três barras só.
        Drag(sketch, Spikes, (24, 13.5), (25, 13.5), (26, 13.5), (27, 13.5), (28, 13.5), (29, 13.5), (30, 13.5),
            (30.995, 13.6), (31, 14.6), (31, 15.6), (30.553, 16.494), (29.553, 16.5), (28.553, 16.5),
            (27.553, 16.5), (26.553, 16.5), (25.553, 16.5), (24.553, 16.5), (24.008, 15.662), (24, 14.662));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        var run = fence.Runs.Single();
        Assert.True(run.Closed);
        foreach (var corner in new Vec2[] { new(31, 16.5), new(24, 16.5) })
            Assert.Contains(run.Points, p => Vec2.Distance(p, corner) < 0.08);
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 0) < 7 || LineDiff(LineAngle(s), 90) < 7));
    }

    [Fact]
    public void AnelDeCliquesFechaEUmArcoAbertoFicaAberto()
    {
        var sketch = Room();
        for (var k = 0; k < 13; k++)
            Add(sketch, Spikes, 8 + 2.2 * Math.Cos(k * 2 * Math.PI / 13), 8 + 2.2 * Math.Sin(k * 2 * Math.PI / 13));
        Drag(sketch, Spikes, Enumerable.Range(0, 11)
            .Select(k => (20 + 3 * Math.Cos(k * 0.335), 12 + 3 * Math.Sin(k * 0.335))).ToArray());

        var fences = Fences(Arrange(sketch));

        Assert.Equal(2, fences.Count);
        Assert.True(Assert.Single(fences[0].Runs).Closed);
        Assert.Equal("Cerca em volta (13)", fences[0].Name);
        Assert.False(Assert.Single(fences[1].Runs).Closed);
    }

    [Fact]
    public void PortaoDaJaulaDoGeradorNuncaFecha()
    {
        // A jaula do gerador: vizinhas a até 0,98, num arraste só, com um portão de uns 3 quadrados.
        var sketch = Room();
        const double radius = 2.2;
        var count = (int)Math.Ceiling(2 * Math.PI * radius / 0.98);
        var cage = Enumerable.Range(1, count - 2)
            .Select(k => k * 2 * Math.PI / count + Math.PI / count)
            .Select(a => (14 + radius * Math.Cos(a), 12 + radius * Math.Sin(a)))
            .ToArray();
        var items = Drag(sketch, Grate, cage);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        var run = Assert.Single(fence.Runs);
        Assert.False(run.Closed);
        Assert.True(Vec2.Distance(run.Points[0], run.Points[^1]) >= 1.4, "o portão fechou");
        Assert.All(items, i => Assert.True(Distance(fence, At(i)) <= 0.3));
    }

    [Fact]
    public void ApagarUmaBarraDoAnelAbreUmPortao()
    {
        var sketch = UserRoom();
        var ring = UserRing.Select(p => new SketchItem(Tile.Trap, p.X, p.Y, Spikes)).ToList();
        foreach (var i in ring) sketch.AddItem(i);
        var fence = Assert.Single(Fences(Arrange(sketch)));
        var side = fence.Segments.ElementAt(5);

        var removed = fence.ItemsToRemoveAt(Vec2.Lerp(side.A, side.B, 0.4));

        var one = Assert.Single(removed);
        Assert.True(sketch.Remove(removed));
        var open = Assert.Single(Fences(Arrange(sketch)));
        Assert.False(Assert.Single(open.Runs).Closed);
        Assert.Equal(11, open.Sources.Count);
        Assert.True(Distance(open, At(one)) > 0.4, "o portão não abriu onde a barra foi apagada");
    }

    [Fact]
    public void FileirasDuplasViramDuasRetasSemZigueZague()
    {
        var sketch = Room();
        var top = Drag(sketch, Spikes, (5, 9), (6, 9), (7, 9), (8, 9), (9, 9), (10, 9));
        var bottom = Drag(sketch, Spikes, (5, 10), (6, 10), (7, 10), (8, 10), (9, 10), (10, 10));

        var fences = Fences(Arrange(sketch));

        var runs = fences.SelectMany(f => f.Runs).ToList();
        Assert.Equal(2, runs.Count);
        Assert.All(fences.SelectMany(f => f.Segments), s => Assert.True(LineDiff(LineAngle(s), 0) < 0.5));
        Assert.All(top.Concat(bottom), i => Assert.True(fences.Min(f => Distance(f, At(i))) <= 0.05));
    }

    [Fact]
    public void FileirasAfastadasNaoViramUmU()
    {
        var sketch = Room();
        Drag(sketch, Spikes, (5, 9), (6, 9), (7, 9), (8, 9), (9, 9));
        Drag(sketch, Spikes, (5, 10.45), (6, 10.45), (7, 10.45), (8, 10.45), (9, 10.45));

        var fences = Fences(Arrange(sketch));

        Assert.Equal(2, fences.Count);
        Assert.All(fences, f => Assert.False(Assert.Single(f.Runs).Closed));
    }

    [Fact]
    public void AmontoadoDeCliquesNaoViraEmaranhado()
    {
        var sketch = Room();
        (double, double)[] jumble =
            [(5, 13), (6.1, 12.6), (7, 13.3), (5.5, 13.9), (6.5, 14.2), (7.6, 14), (5.1, 14.8), (6.9, 15.1)];
        foreach (var (x, y) in jumble) Add(sketch, Spikes, x, y);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.True(fence.Runs.Count >= 3);
        var angle = LineAngle(fence.Segments.First());
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), angle) < 1));
        Assert.All(fence.Sources, i => Assert.True(Distance(fence, At(i)) <= 0.5));
    }

    [Fact]
    public void QuatroBarrasEmVoltaDeUmBauNaoViramBlocoPorCimaDele()
    {
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Treasure, 14, 13));
        foreach (var (x, y) in new[] { (13.3, 12.4), (14.7, 12.35), (13.2, 13.6), (14.8, 13.65) })
            Add(sketch, Spikes, x, y);

        var fences = Fences(Arrange(sketch));

        Assert.All(fences.SelectMany(f => f.Segments),
            s => Assert.True(Geo.DistanceToSegment(new Vec2(14, 13), s.A, s.B) > 0.5, "cerca em cima do baú"));
    }

    [Fact]
    public void CruzamentoETViramTrechosRetosComUmPosteComum()
    {
        var sketch = Room();
        Drag(sketch, Spikes, (5, 8.5), (6, 8.5), (7, 8.5), (8, 8.5), (9, 8.5), (10, 8.5), (11, 8.5));
        Drag(sketch, Spikes, (8, 5.5), (8, 6.5), (8, 7.5));
        Drag(sketch, Spikes, (8, 9.5), (8, 10.5), (8, 11.5));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.Equal(13, fence.Sources.Count);
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 0) < 1 || LineDiff(LineAngle(s), 90) < 1));
        Assert.True(fence.Runs.Count >= 2);
        Assert.All(fence.Runs.SelectMany(r => r.Points).Where(p => Vec2.Distance(p, new Vec2(8, 8.5)) < 0.3),
            p => Assert.True(Vec2.Distance(p, new Vec2(8, 8.5)) < 0.05));
    }

    // ---------- Passagens e paredes ----------

    [Theory]
    [InlineData(1, 9.8, 5.05)]
    [InlineData(1, 12.0, 4.95)]
    [InlineData(2, 10.0, 5.4)]
    public void UmaBarraNumCorredorAtravessaDeParedeAParede(int width, double x, double y)
    {
        var sketch = Corridor(width, (2, 5), (26, 5));
        Add(sketch, Spikes, x, y);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        var ends = fence.Runs.Single().Points;
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 90) < 1));
        Assert.True(sketch.Map.DistanceToWall(ends[0]) < 0.01 && sketch.Map.DistanceToWall(ends[^1]) < 0.01);
        Assert.Equal(width, Vec2.Distance(ends[0], ends[^1]), 2);
        Assert.Equal("Barra com espinhos", fence.Name);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)] // o corredor mais largo do pincel
    public void GradeSozinhaFechaUmVaoLargoComoUmaPorta(int width)
    {
        var sketch = Corridor(width, (2, 10), (26, 10));
        Add(sketch, Grate, 12, 10 - width / 2.0 + 1.2);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        var ends = fence.Runs.Single().Points;
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 90) < 1));
        Assert.Equal(width, Vec2.Distance(ends[0], ends[^1]), 2);
    }

    [Fact]
    public void GradeSozinhaNumaSalinhaNaoAParteAoMeio()
    {
        var sketch = Room(4, 4, 8, 10);
        Add(sketch, Grate, 6, 7);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.InRange(Vec2.Distance(fence.Segments.First().A, fence.Segments.Last().B), 0.9, 1.2);
    }

    [Fact]
    public void BarricadaSozinhaNumCorredorLargoEncostaNaParedeDoLadoPintado()
    {
        var sketch = Corridor(2.5, (2, 10), (26, 10));
        Add(sketch, Stakes, 12, 9.5); // do lado de cima

        var fence = Assert.Single(Fences(Arrange(sketch)));

        var points = fence.Runs.Single().Points;
        Assert.InRange(points.Min(p => p.Y), 8.74, 8.76);       // na parede de cima
        Assert.InRange(points.Max(p => p.Y) - points.Min(p => p.Y), 1.0, 1.4); // uma peça só, não o vão todo
    }

    [Fact]
    public void BarricadaSozinhaNoMeioDeUmCorredorLargoFicaDeTraves()
    {
        var sketch = Corridor(3, (2, 10), (26, 10));
        Add(sketch, Stakes, 12, 10);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 90) < 1));
        Assert.True(Distance(fence, new Vec2(12, 10)) < 0.01);
    }

    [Fact]
    public void BarrasNoMesmoLugarDividemUmPosteNoMeioDelas()
    {
        var sketch = Room();
        Drag(sketch, Spikes, (8, 8), (9, 8), (10, 8), (11, 8));
        // Um clique repetido quase em cima da ponta: o poste vai para o meio das duas.
        var twin = Add(sketch, Spikes, 11.0, 8.36);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.True(Distance(fence, At(twin)) <= 0.3, $"{Distance(fence, At(twin))}");
        Assert.All(sketch.Items, i => Assert.True(Distance(fence, At(i)) <= 0.3));
    }

    [Fact]
    public void BarraEmCorredorDiagonalAtravessaAEsquadro()
    {
        var sketch = Corridor(1, (3, 3), (18, 18));
        Add(sketch, Grate, 10.1, 9.9);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 135) < 3, $"torta: {LineAngle(s)}"));
        Assert.Equal("Grade de ferro", fence.Name);
    }

    [Fact]
    public void BarrasDesencontradasNumCorredorDeDoisViramUmaBarreiraReta()
    {
        var sketch = Corridor(2, (2, 5), (26, 5));
        Add(sketch, Spikes, 13.85, 4.5);
        Add(sketch, Spikes, 14.2, 5.5);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        var run = Assert.Single(fence.Runs);
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 90) < 0.5));
        Assert.All(new[] { run.Points[0], run.Points[^1] }, p => Assert.True(sketch.Map.DistanceToWall(p) < 0.01));
    }

    [Fact]
    public void CorrenteAoLongoDoCorredorContinuaAoLongo()
    {
        var sketch = Corridor(1, (2, 11.5), (28, 11.5));
        Drag(sketch, Spikes, (8, 11.5), (9, 11.5), (10, 11.5), (11, 11.5), (12, 11.5));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 0) < 0.5));
    }

    [Fact]
    public void PontaPertoDaParedeEntraNela()
    {
        var sketch = Room();
        Drag(sketch, Spikes, (27.5, 7), (26.5, 7), (25.5, 7), (24.5, 7));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        var xs = fence.Runs.Single().Points.Select(p => p.X).ToList();
        Assert.Equal(28, xs.Max(), 3);                    // embutida na parede
        Assert.InRange(xs.Min(), 24.0, 24.1);             // a outra ponta passa 0,45
    }

    [Fact]
    public void BarraSozinhaPertoDaParedeDeitaJuntoDelaTodaNoChao()
    {
        var sketch = Room();
        Add(sketch, Spikes, 2.15, 12); // encostada na parede da esquerda

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), 90) < 0.5));
        Assert.All(fence.Runs.Single().Points, p => Assert.True(p.X >= 2 + MapCatalog.DefaultWallHalf + 0.15));
        Assert.All(fence.Sources, i => Assert.True(Distance(fence, At(i)) <= 0.31));
    }

    [Fact]
    public void BarraSozinhaNoMeioDaSalaTortaSegueOEixoDela()
    {
        var sketch = UserRoom();
        Add(sketch, Spikes, 24.5, 24.0);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.All(fence.Segments, s => Assert.True(
            LineDiff(LineAngle(s), -36) < 4 || LineDiff(LineAngle(s), 54) < 4, $"fora do eixo: {LineAngle(s)}"));
    }

    [Fact]
    public void FileiraEspacadaDemaisSegueARetaDela()
    {
        var sketch = Room();
        for (var k = 0; k < 4; k++) Add(sketch, Spikes, 8 + 0.5 * k, 6 + 1.55 * k);

        var fences = Fences(Arrange(sketch));

        Assert.Equal(4, fences.Count); // afastadas demais para se ligar (um portão entre cada)
        Assert.All(fences.SelectMany(f => f.Segments),
            s => Assert.True(LineDiff(LineAngle(s), Math.Atan2(1.55, 0.5) * 180 / Math.PI) < 5));
    }

    [Fact]
    public void BarraDuplaFicaComDuasBarrasParalelas()
    {
        var sketch = Room();
        Add(sketch, Spikes, 20, 5);
        Add(sketch, Spikes, 20.43, 5.43);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.Equal(2, fence.Runs.Count);
        Assert.All(fence.Segments, s => Assert.True(LineDiff(LineAngle(s), -45) < 1));
        Assert.All(fence.Sources, i => Assert.True(Distance(fence, At(i)) <= 0.01));
    }

    // ---------- Portas ----------

    [Fact]
    public void CercaNuncaAtravessaUmaPortaESaiDeCimaDela()
    {
        var sketch = new FreeSketch(30, 24);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(14, 2), new(14, 16), new(2, 16)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(13.5, 9.5), new(26, 9.5)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(25, 4), new(29, 4), new(29, 15), new(25, 15)]));
        var onDoor = Add(sketch, Spikes, 14.05, 9.5); // em cima da porta automática
        var through = Drag(sketch, Spikes, (22.8, 9.5), (23.8, 9.5), (24.8, 9.5), (25.8, 9.5), (26.8, 9.5));

        var layout = Arrange(sketch);

        var doors = layout.Pieces.OfType<DoorPiece>().Select(d => d.Chord).ToList();
        Assert.NotEmpty(doors);
        foreach (var fence in Fences(layout))
            Assert.All(fence.Segments, s => Assert.All(doors, d =>
                Assert.False(Geo.SegmentsCross(s.A, s.B, d.A, d.B), $"{fence.Name} atravessa a porta")));
        var moved = layout.PiecesOf(onDoor).OfType<FencePiece>().Single();
        Assert.All(moved.Segments, s => Assert.All(doors, d =>
            Assert.True(Geo.SegmentDistance(s.A, s.B, d.A, d.B) > 0.3, "em cima da porta")));
        Assert.All(through, i => Assert.Single(layout.PiecesOf(i).OfType<FencePiece>()));
    }

    [Fact]
    public void PortaNoMeioDaCercaViraUmPortaoComAsPontasNosBatentes()
    {
        var sketch = Room();
        Assert.True(sketch.Place(new SketchItem(Tile.Door, 10, 12, Angle: 0))); // solta, de 9,5 a 10,5
        Drag(sketch, Spikes, (6, 12), (7, 12), (8, 12), (8.9, 12));
        Drag(sketch, Spikes, (11.1, 12), (12, 12), (13, 12), (14, 12));

        var layout = Arrange(sketch);

        var door = Assert.Single(layout.Pieces.OfType<DoorPiece>()).Chord;
        var points = Fences(layout).SelectMany(f => f.Runs).SelectMany(r => r.Points).ToList();
        Assert.Contains(points, p => Vec2.Distance(p, door.A) < 0.05);
        Assert.Contains(points, p => Vec2.Distance(p, door.B) < 0.05);
    }

    // ---------- Barricadas e misturas ----------

    private static Vec2 Left((Vec2 A, Vec2 B) side) => -(side.B - side.A).Unit.Perp;

    [Fact]
    public void BarricadaEmVoltaApontaAsEstacasParaFora()
    {
        var sketch = Room();
        for (var k = 0; k < 16; k++)
            Add(sketch, Stakes, 14 + 2.5 * Math.Cos(-k * Math.PI / 8), 12 + 2.5 * Math.Sin(-k * Math.PI / 8));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.True(Assert.Single(fence.Runs).Closed);
        Assert.Equal("Barricada em volta (16)", fence.Name);
        Assert.All(fence.Segments, s => Assert.True(
            Left(s).Dot(Vec2.Lerp(s.A, s.B, 0.5) - new Vec2(14, 12)) > 0, "estaca para dentro"));
    }

    [Fact]
    public void BarricadaNoCorredorEncaraUmLadoSoParaOndeVemOCorredor()
    {
        var sketch = Corridor(3, (2, 14), (26, 14));
        Drag(sketch, Stakes, (8, 13), (8, 14), (8, 15));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.All(fence.Segments, s => Assert.True(Left(s).X > 0.99, "para o lado mais comprido do corredor"));
        Assert.Equal("Barricada de estacas (3)", fence.Name);
    }

    [Fact]
    public void BarricadaEncostadaNaParedeFicaDeCostasParaEla()
    {
        var sketch = Room();
        Drag(sketch, Stakes, (8, 2.5), (9, 2.5), (10, 2.5), (11, 2.5));

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.All(fence.Segments, s => Assert.True(Left(s).Y > 0.99, "estaca para dentro da parede"));
    }

    [Fact]
    public void FileiraMisturadaContinuaUmaLinhaSo()
    {
        var sketch = Room();
        var items = Enumerable.Range(0, 6)
            .Select(k => Add(sketch, k % 2 == 0 ? Spikes : Stakes, 6 + k, 9))
            .ToList();

        var fences = Fences(Arrange(sketch));

        Assert.Equal(2, fences.Count);
        Assert.All(fences.SelectMany(f => f.Segments), s =>
        {
            Assert.True(LineDiff(LineAngle(s), 0) < 0.5);
            Assert.Equal(9, s.A.Y, 2);
        });
        // As duas partes se encostam: poste no meio do caminho entre uma barra e a outra.
        Assert.Contains(fences[0].Runs.SelectMany(r => r.Points), p => Math.Abs(p.X - 6.5) < 0.01);
        Assert.Contains(fences[1].Runs.SelectMany(r => r.Points), p => Math.Abs(p.X - 6.5) < 0.01);
        Assert.All(items, i => Assert.Single(fences, f => f.Sources.Contains(i)));
    }

    // ---------- Peças ----------

    [Fact]
    public void PegadaCobreCadaBarraEOEspacoFicaReservado()
    {
        var sketch = Room();
        var row = Drag(sketch, Grate, (5, 10), (6, 10), (7, 10), (8, 10));
        Add(sketch, Stakes, 20, 10);

        var context = new PlacementContext(sketch, new PlacementOptions());
        BarrierArranger.Arrange(context);
        var layout = Arrange(sketch);

        Assert.All(row, i => Assert.IsType<FencePiece>(layout.PieceAt(At(i))));
        Assert.Contains(context.Solids, box => box.Contains(new Vec2(6.5, 10)));
        var barricade = layout.PiecesOf(sketch.Items[^1]).OfType<FencePiece>().Single();
        Assert.Contains(barricade.Flat, p => p.Role == FlatRole.TrapShade && !p.Outlined); // a frente
        Assert.All(barricade.Flat, p => Assert.Equal(Stakes, p.Kind));
    }

    [Fact]
    public void SorteadasQueViramCercaAvisamNoNome()
    {
        var sketch = Room();
        var stroke = sketch.NextStroke();
        for (var k = 0; k < 4; k++) Add(sketch, null, 5 + k, 10, stroke);
        var options = PlacementOptions.For(new MapStyle { Trap = Spikes }, 3, false);

        var layout = PlacementEngine.Arrange(sketch, options);

        var fence = Assert.Single(layout.Pieces.OfType<FencePiece>());
        Assert.Equal("Sorteada: Grade (4 barras)", fence.Name);
    }

    [Fact]
    public void ItemNoFundoDaRochaNaoSomeNemEPintado()
    {
        var json = Room().ToJson().Replace(
            "\"Items\":[]", "\"Items\":[{\"Type\":\"Trap\",\"X\":29.5,\"Y\":12,\"TrapKind\":\"Grade de ferro\"}]");
        var sketch = FreeSketch.FromJson(json);

        var fence = Assert.Single(Fences(Arrange(sketch)));

        Assert.True(fence.HiddenInArt);
        Assert.EndsWith("(na rocha)", fence.Name);
        Assert.NotEmpty(fence.Flat);
    }

    // ---------- A arte ----------

    /// <summary>Arte sintética nos caminhos do catálogo: cada peça da cerca uma cor, no formato da original.</summary>
    private Tileset FakeArt(params string[] missing)
    {
        string FileFor(string catalogPath)
        {
            var name = Path.GetFileName(catalogPath);
            var file = Path.Combine(_folder, name);
            if (File.Exists(file) || missing.Any(name.Contains)) return file;
            var (width, height) = name.Contains("2x1") || name.Contains("_Path") ? (400, 200)
                : name.Contains("1x2") ? (200, 400) : (200, 200);
            using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                using var paint = new SKPaint { Color = SKColors.Magenta };
                // uma faixa na altura certa (barras, rastrilho e tronco) ou um pau em pé (estaca)
                canvas.DrawRect(height == 400 ? new SKRect(75, 40, 135, 370) : new SKRect(0, 82, width, 120), paint);
            }
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(file, data.ToArray());
            return file;
        }
        return Tileset.Create(200, new Dictionary<Tile, string?>(), walls: null, showGrid: false, artPaths: FileFor);
    }

    [Theory]
    [InlineData(Spikes)]
    [InlineData(Grate)]
    [InlineData(Stakes)]
    public void AArteSegueOTracadoDaCerca(string kind)
    {
        var sketch = Room();
        Drag(sketch, kind, (6, 12), (7, 12), (8, 12), (9, 12), (10, 12));
        Drag(sketch, kind, (16, 8), (16.7, 8.71), (17.4, 9.42), (18.1, 10.13));

        var result = DrawingRenderer.Render(sketch, FakeArt(), new DrawingOptions { CellSize = 48 });

        Assert.Empty(result.Warnings);
        using var image = SKBitmap.Decode(result.Png);
        bool Art(Vec2 at) =>
            image.GetPixel((int)(at.X * 48), (int)(at.Y * 48)) is { Red: > 120, Blue: > 120, Green: < 80 };
        foreach (var fence in PlacementEngine.Arrange(sketch).Pieces.OfType<FencePiece>())
            foreach (var (a, b) in fence.Segments)
            {
                // Perto do meio: na grade, os topos das barras são desenhados por cima do varão.
                var seen = Enumerable.Range(0, 13).Any(k => Art(Vec2.Lerp(a, b, 0.35 + k * 0.025)));
                Assert.True(seen, $"{kind}: sem arte no meio de {a} -> {b}");
            }
    }

    [Fact]
    public void SemOArquivoDaArteACercaSaiEmCorChapada()
    {
        var sketch = Room();
        Drag(sketch, Spikes, (6, 12), (7, 12), (8, 12), (9, 12), (10, 12));

        var result = DrawingRenderer.Render(sketch, FakeArt("Rack_Spikes"), new DrawingOptions { CellSize = 48 });

        Assert.Contains(result.Warnings, w => w.Contains("Rack_Spikes"));
        using var image = SKBitmap.Decode(result.Png);
        Assert.Equal(FlatPalette.Trap(Spikes), image.GetPixel((int)(7.6 * 48), 12 * 48));
    }

    // ---------- Robustez ----------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void DesenhosTortosNuncaFalhamNemAtravessamARocha(int seed)
    {
        var random = new Random(seed);
        string[] kinds = [Spikes, Grate, Stakes];
        for (var round = 0; round < 40; round++)
        {
            var sketch = new FreeSketch(30, 20);
            sketch.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(14, 3), new(14, 15), new(3, 15)]));
            sketch.Add(new SketchShape(ShapeKind.Corridor, [new(13, 9), new(26, 9)]));
            sketch.Add(new SketchShape(ShapeKind.Room, [new(22, 5), new(28, 5), new(28, 17), new(22, 17)]));
            var anchor = new Vec2(3 + random.NextDouble() * 24, 3 + random.NextDouble() * 12);
            var items = new List<string>();
            for (var i = random.Next(1, 60); i > 0; i--)
            {
                var q = random.Next(6) switch
                {
                    0 => anchor,                                                   // no mesmo ponto
                    1 => anchor + new Vec2(random.NextDouble() - 0.5, random.NextDouble() - 0.5),
                    2 => new Vec2(3, 3 + random.NextDouble() * 12),                // na linha da parede
                    3 => new Vec2(random.NextDouble() * 30, random.NextDouble() * 20), // até na rocha
                    4 => new Vec2(13.5 + random.NextDouble(), 8.8 + random.NextDouble() * 0.4), // na porta
                    _ => anchor + new Vec2(i % 12, 0),                             // fileira comprida
                };
                var inv = CultureInfo.InvariantCulture;
                items.Add($"{{\"Type\":\"Trap\",\"X\":{q.X.ToString(inv)},\"Y\":{q.Y.ToString(inv)}," +
                          $"\"TrapKind\":\"{kinds[random.Next(3)]}\",\"Stroke\":{random.Next(8)}}}");
            }
            sketch = FreeSketch.FromJson(sketch.ToJson().Replace("\"Items\":[]", $"\"Items\":[{string.Join(",", items)}]"));

            var layout = Arrange(sketch);

            Assert.All(layout.Pieces.SelectMany(p => p.Flat).SelectMany(f => f.Contours).SelectMany(c => c),
                v => Assert.True(double.IsFinite(v.X) && double.IsFinite(v.Y)));
        }
    }

    [Fact]
    public void MapaGrandeCheioDeCercasContinuaRapido()
    {
        var sketch = new FreeSketch(200, 200);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(198, 2), new(198, 198), new(2, 198)]));
        // 2.500 barras: serpentina comprida, anéis e blocos.
        var stroke = sketch.NextStroke();
        for (var i = 0; i < 1500; i++)
            sketch.AddItem(new SketchItem(Tile.Trap, 4 + i % 150, 5 + 3 * (i / 150), Spikes, Stroke: stroke));
        for (var r = 0; r < 50; r++)
            for (var k = 0; k < 12; k++)
                sketch.AddItem(new SketchItem(Tile.Trap, 10 + r % 10 * 18 + 1.9 * Math.Cos(k * Math.PI / 6),
                    60 + r / 10 * 12 + 1.9 * Math.Sin(k * Math.PI / 6), Stakes, Stroke: stroke + 1 + r));
        for (var b = 0; b < 400; b++)
            sketch.AddItem(new SketchItem(Tile.Trap, 10 + b % 40 * 4.5, 150 + b / 40 * 4, Grate, Stroke: 1000 + b));
        _ = sketch.Map;
        var context = new PlacementContext(sketch, new PlacementOptions());

        var watch = Stopwatch.StartNew();
        BarrierArranger.Arrange(context);
        watch.Stop();

        Assert.Equal(sketch.Items.Count, context.Pieces.SelectMany(p => p.Sources).Distinct().Count());
        // O alvo é 150 ms numa máquina comum; o limite aqui é folgado e só pega voltas quadráticas.
        Assert.True(watch.ElapsedMilliseconds < 3000, $"{watch.ElapsedMilliseconds} ms");
    }
}
