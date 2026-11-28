using DungeonPainter.Core;
using DungeonPainter.Core.Generation;
using SkiaSharp;

namespace DungeonPainter.Tests;

/// <summary>As portas do motor de encaixe: presas de parede a parede, na parede ou soltas, e as automáticas.</summary>
public sealed class DoorArrangerTests : IDisposable
{
    private const double WoodHalf = 0.11;

    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-portas-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // ---------- Ajudantes ----------

    private static SketchShape Room(params (double X, double Y)[] points) =>
        new(ShapeKind.Room, points.Select(p => new StrokePoint(p.X, p.Y)).ToList());

    private static SketchShape Corridor(double width, params (double X, double Y)[] points) =>
        new(ShapeKind.Corridor, points.Select(p => new StrokePoint(p.X, p.Y)).ToList(), width);

    private static FreeSketch Sketch(params SketchShape[] shapes)
    {
        var sketch = new FreeSketch(40, 34);
        foreach (var shape in shapes) sketch.Add(shape);
        return sketch;
    }

    /// <summary>Uma sala à direita e um corredor entrando nela pela esquerda, com o vão em x = 20.</summary>
    private static FreeSketch Entry(double width = 1) =>
        Sketch(Room((20, 4), (32, 4), (32, 20), (20, 20)), Corridor(width, (3, 10.5), (20.5, 10.5)));

    private static void Click(FreeSketch sketch, double x, double y, double? angle = null) =>
        Assert.True(sketch.AddItem(new SketchItem(Tile.Door, x, y, Angle: angle)), $"Fora do chão: ({x}, {y}).");

    private static MapLayout Arrange(FreeSketch sketch, double wallHalf = WoodHalf, bool automatic = true)
    {
        var layout = PlacementEngine.Arrange(
            sketch, new PlacementOptions { Seed = 3, WallHalf = wallHalf, AutomaticDoors = automatic });
        Assert.Empty(layout.Errors);
        return layout;
    }

    private static List<DoorPiece> Doors(FreeSketch sketch, bool automatic = true) =>
        Arrange(sketch, automatic: automatic).Pieces.OfType<DoorPiece>().ToList();

    private static double Turned(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 180));

    private static void AssertOnWalls(FloorMap map, DoorPiece door)
    {
        Assert.True(map.DistanceToWall(door.Chord.A, 1) < 0.03, $"Ponta {door.Chord.A} fora da parede.");
        Assert.True(map.DistanceToWall(door.Chord.B, 1) < 0.03, $"Ponta {door.Chord.B} fora da parede.");
    }

    private static void AssertAt(Vec2 expected, Vec2 actual, double tolerance = 0.05) =>
        Assert.True(Vec2.Distance(expected, actual) <= tolerance, $"Em {actual}, esperado {expected}.");

    /// <summary>Quanto a pegada passa da face de dentro da parede, para dentro dela.</summary>
    private static double PastInnerFace(FloorMap map, DoorPiece door, double wallHalf) =>
        door.Flat.SelectMany(f => f.Contours).SelectMany(c => c)
            .Max(v => wallHalf - (map.IsFloor(v) ? map.DistanceToWall(v, 5) : -map.DistanceToWall(v, 5)));

    // ---------- O desenho do usuário ----------

    /// <summary>
    /// Como o desenho do usuário: um corredor torto que entra numa sala inclinada, com um quadrado
    /// apagado e redesenhado por cima em riscos desalinhados.
    /// </summary>
    private const string UserLike = """
        {"Version":2,"Width":30,"Height":40,"Shapes":[
        {"Kind":"Room","Points":[{"X":28.5,"Y":23.75},{"X":26.62,"Y":20.9},{"X":25.26,"Y":19.23},{"X":24.1,"Y":18.1},
        {"X":22.22,"Y":16.79},{"X":11.2,"Y":24.94},{"X":11.93,"Y":26.73},{"X":12.49,"Y":27.69},{"X":13,"Y":28.43},
        {"X":14.21,"Y":29.95},{"X":16.72,"Y":32.88},{"X":19.26,"Y":30.48},{"X":20.9,"Y":29.08},{"X":23.1,"Y":27.41},
        {"X":28.55,"Y":23.88}],"Width":1},
        {"Kind":"Corridor","Points":[{"X":6.33,"Y":8.39},{"X":19,"Y":22.13}],"Width":1},
        {"Kind":"Erase","Points":[{"X":16.9,"Y":20.475}],"Width":2},
        {"Kind":"Corridor","Points":[{"X":15.32,"Y":18.69},{"X":16.9,"Y":20.48}],"Width":1},
        {"Kind":"Corridor","Points":[{"X":17.54,"Y":21.9},{"X":18.45,"Y":23.68}],"Width":3}],
        "Items":[]}
        """;

    [Theory]
    [InlineData(16.80, 20.38)] // o clique do usuário, um pouco fora do eixo
    [InlineData(16.60, 20.15)]
    [InlineData(17.45, 20.75)] // já dentro da sala
    public void PortaDoDesenhoDoUsuarioFicaNoEsquadroDeParedeAParede(double x, double y)
    {
        var sketch = FreeSketch.FromJson(UserLike);
        Click(sketch, x, y);

        var layout = Arrange(sketch);

        var door = Assert.Single(layout.Pieces.OfType<DoorPiece>()); // nenhuma automática a mais
        Assert.False(door.Automatic);
        Assert.Equal("Porta", door.Name);
        var corridor = new Vec2(19 - 6.33, 22.13 - 8.39).AngleDeg;
        Assert.True(Turned(door.Chord.AngleDeg, corridor + 90) < 2, $"Torta: {door.Chord.AngleDeg:F1}.");
        Assert.InRange(door.Chord.Width, 0.95, 1.15);
        AssertOnWalls(sketch.Map, door);
        Assert.True(PastInnerFace(sketch.Map, door, WoodHalf) <= 0.15);
        // Na boca do corredor, não solta no meio da sala.
        Assert.True(sketch.Map.Openings.Single().DistanceTo(door.Chord.Middle) < 0.3);
    }

    // ---------- Larguras ----------

    [Theory]
    [InlineData(1, DoorForm.Single, "Porta")]
    [InlineData(2, DoorForm.Double, "Porta dupla")]
    [InlineData(3, DoorForm.Gate, "Portão")]
    [InlineData(4, DoorForm.Gate, "Portão")]
    [InlineData(5, DoorForm.Gate, "Portão")]
    public void PortaNoMeioDoCorredorVaiDeParedeAParede(double width, DoorForm form, string name)
    {
        var sketch = Sketch(Corridor(width, (3, 16.5), (37, 16.5)));
        Click(sketch, 15.3, 16.5 + width * 0.35);

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(form, door.Form);
        Assert.Equal(name, door.Name);
        Assert.Equal(width, door.Chord.Width, 2);
        AssertAt(new Vec2(15.3, 16.5), door.Chord.Middle);
        Assert.True(Turned(door.Chord.AngleDeg, 90) < 1);
        AssertOnWalls(sketch.Map, door);
    }

    [Fact]
    public void PortaNuncaAtravessaMaisQueOCorredorMaisLargoDoPincel()
    {
        var sketch = Sketch(Corridor(6, (3, 16.5), (37, 16.5)));
        Click(sketch, 12, 16.7);  // no meio de um espaço de 6
        Click(sketch, 25, 14.3);  // encostada numa parede dele

        var doors = Doors(sketch);

        Assert.All(doors, d => Assert.True(d.Chord.Width <= DoorSnapper.MaxSpan));
        var middle = Assert.Single(doors, d => d.Form == DoorForm.Loose);
        Assert.Equal("Porta solta (sem paredes dos lados)", middle.Name);
        AssertAt(new Vec2(12, 16.7), middle.Chord.Middle);
        Assert.True(Turned(middle.Chord.AngleDeg, 90) < 1, "A porta solta fica atravessada no corredor.");
        var wall = Assert.Single(doors, d => d.Form == DoorForm.InWall);
        AssertAt(new Vec2(25, 13.5), wall.Chord.Middle);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(35)]
    [InlineData(45)]
    [InlineData(62)]
    [InlineData(115)]
    [InlineData(160)]
    public void PortaNumCorredorTortoFicaNoEsquadroDele(double direction)
    {
        var center = new Vec2(20, 17);
        Vec2 u = Vec2.FromAngle(direction), a = center - u * 12, b = center + u * 12;
        var sketch = Sketch(Corridor(1, (a.X, a.Y), (b.X, b.Y)));
        var click = center + u * 2.3 + u.Perp * 0.38;
        Click(sketch, click.X, click.Y);

        var door = Assert.Single(Doors(sketch));

        Assert.True(Turned(door.Chord.AngleDeg, direction + 90) < 1.5, $"Torta: {door.Chord.AngleDeg:F1}.");
        Assert.Equal(1, door.Chord.Width, 2);
        AssertAt(center + u * 2.3, door.Chord.Middle);
        AssertOnWalls(sketch.Map, door);
    }

    [Fact]
    public void CliquesEmCorredoresRiscadosAMaoViramPortaAtravessada()
    {
        var clicks = 0;
        for (var seed = 1; seed <= 12; seed++)
        {
            var sketch = new FreeSketch(60, 40);
            var width = seed % 3 + 1;
            sketch.Draw(Draw.Hand(seed, 0.07, (5, 8 + seed), (24, 12), (45, 30 - seed)), width);
            var line = sketch.Shapes[^1].Points.Select(p => new Vec2(p.X, p.Y)).ToList();
            var map = sketch.Map;
            for (var i = 1; i < line.Count; i++)
            {
                // No meio de cada trecho reto comprido, um clique fora do eixo.
                Vec2 a = line[i - 1], b = line[i];
                if (Vec2.Distance(a, b) < 5) continue;
                var u = (b - a).Unit;
                var click = Vec2.Lerp(a, b, 0.5) + u.Perp * (0.3 * width);
                if (!map.IsFloor(click)) continue;
                var one = sketch.Clone();
                Click(one, click.X, click.Y);

                var door = Assert.Single(Doors(one));

                Assert.True(door.Form is DoorForm.Single or DoorForm.Double or DoorForm.Gate, door.Name);
                Assert.True(Turned(door.Chord.AngleDeg, u.AngleDeg + 90) < 10, $"Semente {seed}: {door.Chord.AngleDeg:F0}.");
                Assert.InRange(door.Chord.Width, width * 0.8, width * 1.35);
                AssertOnWalls(map, door);
                clicks++;
            }
        }
        Assert.True(clicks >= 12, $"Só {clicks} cliques.");
    }

    // ---------- Vãos ----------

    [Theory]
    [InlineData(19.6, 10.9)]  // um pouco antes do vão
    [InlineData(20.3, 10.2)]  // um pouco depois, já na sala
    [InlineData(21.4, 10.5)]  // na sala, bem em frente ao vão
    public void CliquePertoDeUmVaoVaiParaEle(double x, double y)
    {
        var sketch = Entry();
        Click(sketch, x, y);

        var door = Assert.Single(Doors(sketch)); // e a automática não nasce

        AssertAt(new Vec2(20, 10.5), door.Chord.Middle);
        Assert.True(Turned(door.Chord.AngleDeg, 90) < 1);
        Assert.Equal("Porta", door.Name);
    }

    [Theory]
    [InlineData(19, 1)]    // uma casa antes do vão: fica ali
    [InlineData(18.5, 1)]  // uma e meia: ainda faz as vezes da automática
    [InlineData(16, 2)]    // longe: o vão ganha a porta dele (eclusa)
    public void PortaNoCorredorFicaOndeFoiPintada(double x, int doors)
    {
        var sketch = Entry();
        Click(sketch, x, 10.8);

        var pieces = Doors(sketch);

        Assert.Equal(doors, pieces.Count);
        AssertAt(new Vec2(x, 10.5), pieces.Single(d => !d.Automatic).Chord.Middle);
    }

    [Fact]
    public void PortaNoMeioDeUmaLigacaoCurtaNaoEscorregaParaUmaPonta()
    {
        var sketch = Sketch(
            Room((2, 8), (10, 8), (10, 15), (2, 15)),
            Room((13, 8), (22, 8), (22, 15), (13, 15)),
            Corridor(1, (9.5, 11.5), (13.5, 11.5)));
        Click(sketch, 11.5, 11.5);

        var door = Assert.Single(Doors(sketch));

        AssertAt(new Vec2(11.5, 11.5), door.Chord.Middle);
    }

    [Fact]
    public void NumaBocaTortaELargaAPortaFicaDentroDoCorredorMesmoClicadaNaSala()
    {
        // Caso 30 do corpus: um corredor diagonal de 3 entra torto na parede de cima.
        var sketch = Sketch(Room((12, 10), (26, 10), (26, 22), (12, 22)), Corridor(3, (8, 3), (18, 13)));
        Click(sketch, 15.4, 10.3);

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(DoorForm.Gate, door.Form);
        Assert.True(Turned(door.Chord.AngleDeg, 135) < 2, $"{door.Chord.AngleDeg:F1}");
        AssertAt(new Vec2(13.85, 8.85), door.Chord.Middle, 0.15);
        AssertOnWalls(sketch.Map, door);
    }

    [Fact]
    public void PortaNuncaPulaParaUmVaoDistanteCujaAreaPassaPeloClique()
    {
        // Um corredor torto de 3 que sai pela esquerda da sala: a área do vão dele desce pela parede
        // toda, passando ao lado de um corredor de 1. O clique ali embaixo não é a porta dele, 3 acima.
        var sketch = Sketch(
            Corridor(3, (13.143, 14.568), (33.243, 28)),
            Corridor(1, (19.096, 8.574), (14.714, 20.461)),
            Room((15.471, 12.292), (25.896, 12.292), (25.896, 19.796), (15.471, 19.796)));
        Click(sketch, 15.81, 18.372);

        var door = Assert.Single(Doors(sketch, automatic: false));

        Assert.True(Vec2.Distance(door.Chord.Middle, new Vec2(15.81, 18.372)) < 1.6, $"Pulou para {door.Chord.Middle}.");
    }

    // ---------- Portas repetidas ----------

    [Fact]
    public void DoisCliquesNaMesmaPassagemViramUmaPortaSoQueSaiInteira()
    {
        var sketch = Sketch(Corridor(1, (3, 16.5), (37, 16.5)));
        Click(sketch, 15, 16.5);
        Click(sketch, 15.7, 16.6);

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(2, door.Sources.Count);
        Assert.True(door.RemovesWhole);
        Assert.Equal(2, door.ItemsToRemoveAt(door.Chord.Middle).Count);
        AssertAt(new Vec2(15, 16.5), door.Chord.Middle); // a primeira manda
    }

    [Fact]
    public void DuasPortasAUmQuadradoOuMaisSaoDuas()
    {
        var sketch = Sketch(Corridor(1, (3, 16.5), (37, 16.5)));
        Click(sketch, 15, 16.5);
        Click(sketch, 16.0, 16.5);
        Click(sketch, 20, 16.5);

        Assert.Equal(3, Doors(sketch).Count);
    }

    [Fact]
    public void DoisCliquesLadoALadoNumVaoLargoViramUmaPortaDupla()
    {
        var sketch = Entry(2);
        Click(sketch, 19.9, 10.0);
        Click(sketch, 19.9, 11.0);

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(DoorForm.Double, door.Form);
        Assert.Equal(2, door.Sources.Count);
        AssertAt(new Vec2(20, 10.5), door.Chord.Middle);
    }

    // ---------- Na parede ----------

    [Theory]
    [InlineData(26, 4.25, 26, 4, 0)]     // parede de cima
    [InlineData(31.7, 12, 32, 12, 90)]   // parede da direita
    [InlineData(24, 19.9, 24, 20, 0)]    // parede de baixo
    public void CliqueRenteAParedeDeSalaFazUmaPortaNaParede(double x, double y, double wallX, double wallY, double angle)
    {
        var sketch = Entry();
        Click(sketch, x, y);

        var door = Assert.Single(Doors(sketch), d => !d.Automatic);

        Assert.Equal(DoorForm.InWall, door.Form);
        Assert.Equal("Porta na parede", door.Name);
        Assert.Equal(1, door.Chord.Width, 2);
        AssertAt(new Vec2(wallX, wallY), door.Chord.Middle, 0.01);
        Assert.True(Turned(door.Chord.AngleDeg, angle) < 1);
        // A porta de parede não faz as vezes da porta do vão.
        Assert.Single(Doors(sketch), d => d.Automatic);
    }

    [Fact]
    public void PortaNaParedePertoDaQuinaNaoSobraNoAr()
    {
        var sketch = Entry();
        Click(sketch, 31.85, 4.1); // quase no canto de cima à direita

        var door = Assert.Single(Doors(sketch), d => !d.Automatic);

        Assert.Equal(DoorForm.InWall, door.Form);
        AssertOnWalls(sketch.Map, door);
        Assert.True(sketch.Map.DistanceToWall(door.Chord.Middle, 1) < 0.01);
    }

    [Fact]
    public void PortaEncostadaNoFundoDeUmCorredorFicaNaParedeDoFundo()
    {
        var sketch = Sketch(Corridor(1, (3, 16.5), (30, 16.5)));
        Click(sketch, 30.3, 16.6); // o corredor acaba em x = 30,5

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(DoorForm.InWall, door.Form);
        AssertAt(new Vec2(30.5, 16.5), door.Chord.Middle, 0.01);
    }

    // ---------- Soltas ----------

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(-37)]
    public void PortaSoltaSegueOsEixosDaSalaETemDoisPostes(double tilt)
    {
        var center = new Vec2(20, 17);
        var corners = new[] { (-8.0, -6.0), (8, -6), (8, 6), (-8, 6) }
            .Select(c => center + new Vec2(c.Item1, c.Item2).Rotate(tilt))
            .Select(p => (p.X, p.Y))
            .ToArray();
        var sketch = Sketch(Room(corners));
        Click(sketch, 21.3, 17.4);

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(DoorForm.Loose, door.Form);
        Assert.Equal("Porta solta (sem paredes dos lados)", door.Name);
        AssertAt(new Vec2(21.3, 17.4), door.Chord.Middle, 0.001); // nunca sai do lugar
        Assert.True(Math.Abs(Math.IEEERemainder(door.Chord.AngleDeg - tilt, 90)) < 1, $"{door.Chord.AngleDeg:F1}");
        var posts = Assert.Single(door.Flat, f => f.Role == FlatRole.DoorShade);
        Assert.Equal(2, posts.Contours.Count);
    }

    [Fact]
    public void ParedesDeOutraSalaAtrasDaRochaNaoEntortamAPortaSolta()
    {
        // Uma sala reta e grande; do outro lado de 0,8 de rocha, uma sala girada 45 graus.
        var sketch = Sketch(
            Room((1, 1), (9, 1), (9, 9), (1, 9)),
            Room((12.5, 1), (17, 5.5), (13.5, 9), (9.8, 5.3)));
        Click(sketch, 5, 5);

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(DoorForm.Loose, door.Form);
        Assert.True(Math.Abs(Math.IEEERemainder(door.Chord.AngleDeg, 90)) < 0.01, $"{door.Chord.AngleDeg:F2}");
    }

    // ---------- Ângulo gravado (gerador e mapas em grade) ----------

    [Fact]
    public void AnguloGravadoValeNoVaoENaoEscorrega()
    {
        var sketch = Entry();
        Click(sketch, 19.5, 10.5, angle: 90); // a meio quadrado do vão: o gerador sabe onde pôs

        var door = Assert.Single(Doors(sketch), d => !d.Automatic);

        AssertAt(new Vec2(19.5, 10.5), door.Chord.Middle);
        Assert.True(Turned(door.Chord.AngleDeg, 90) < 0.5);
    }

    [Fact]
    public void AnguloGravadoNaLinhaDaSalaTambemEncaixa()
    {
        var sketch = Entry(3);
        Click(sketch, 20, 10.5, angle: 90); // bem na linha da parede da sala

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(3, door.Chord.Width, 2);
        AssertAt(new Vec2(20, 10.5), door.Chord.Middle);
        AssertOnWalls(sketch.Map, door);
    }

    [Fact]
    public void AnguloQueContradizAPassagemEhIgnorado()
    {
        var sketch = Sketch(Corridor(1, (3, 16.5), (37, 16.5)));
        Click(sketch, 15, 16.5, angle: 0); // deitado no sentido do corredor

        var door = Assert.Single(Doors(sketch));

        Assert.True(Turned(door.Chord.AngleDeg, 90) < 1);
        Assert.Equal(1, door.Chord.Width, 2);
    }

    [Fact]
    public void PortaSoltaGuardaOAnguloGravado()
    {
        var sketch = Sketch(Room((4, 4), (24, 4), (24, 24), (4, 24)));
        Click(sketch, 14, 14, angle: 45);

        var door = Assert.Single(Doors(sketch));

        Assert.Equal(DoorForm.Loose, door.Form);
        Assert.True(Turned(door.Chord.AngleDeg, 45) < 0.5);
    }

    [Fact]
    public void PortasDoGeradorFicamNoAnguloGravadoDeParedeAParede()
    {
        var total = 0;
        foreach (var style in new[] { LayoutStyle.Dungeon, LayoutStyle.Crypt, LayoutStyle.Temple, LayoutStyle.Fortress })
            for (var seed = 1; seed <= 4; seed++)
            {
                var sketch = SketchGenerator.Generate(seed, new SketchGeneratorOptions { Style = style }).Sketch;
                var doors = Doors(sketch);
                Assert.DoesNotContain(doors, d => d.Automatic);
                foreach (var item in sketch.Items.Where(i => i.Type == Tile.Door))
                {
                    var door = doors.Single(d => d.Sources.Contains(item));
                    Assert.True(door.Form is DoorForm.Single or DoorForm.Double or DoorForm.Gate, $"{style} {seed}: {door.Name}");
                    Assert.True(Turned(door.Chord.AngleDeg, item.Angle!.Value) < 3, $"{style} {seed}: {item}");
                    Assert.True(Vec2.Distance(door.Chord.Middle, new Vec2(item.X, item.Y)) < 0.6, $"{style} {seed}: {item}");
                    AssertOnWalls(sketch.Map, door);
                    total++;
                }
            }
        Assert.True(total > 30, $"Só {total} portas.");
    }

    // ---------- Rocha, quinas e lugares ocupados ----------

    [Fact]
    public void PortaUmPoucoNaRochaVoltaAoCorredorEFundoNaRochaSoApareceNaTelaDeDesenho()
    {
        var sketch = Entry();
        var json = sketch.ToJson().Replace(
            "\"Items\":[]",
            "\"Items\":[{\"Type\":\"Door\",\"X\":12,\"Y\":11.35},{\"Type\":\"Door\",\"X\":8,\"Y\":28}]");
        var loaded = FreeSketch.FromJson(json);
        Assert.Equal(2, loaded.Items.Count);

        var doors = Doors(loaded, automatic: false);

        var near = doors.Single(d => d.Sources[0].Y < 20);
        AssertAt(new Vec2(12, 10.5), near.Chord.Middle);
        Assert.Equal(DoorForm.Single, near.Form);
        var deep = doors.Single(d => d.Sources[0].Y > 20);
        Assert.Equal("Porta na rocha (sem chão por perto)", deep.Name);
        Assert.NotEmpty(deep.Flat); // dá para apagar na tela de desenho

        using var image = SKBitmap.Decode(
            DrawingRenderer.Render(loaded, null, new DrawingOptions { CellSize = 32, AutomaticDoors = false }).Png);
        Assert.Equal(PngRenderer.Void, image.GetPixel(8 * 32, 28 * 32)); // e nunca vai para o mapa
    }

    [Fact]
    public void PortaDeixaAEntradaEmPazDeslizandoNaPassagem()
    {
        var sketch = Sketch(Corridor(1, (3, 16.5), (30, 16.5)));
        Click(sketch, 15, 16.5);
        var context = new PlacementContext(sketch, new PlacementOptions { AutomaticDoors = false });
        var stairs = new OrientedBox(new Vec2(15.1, 16.5), 0.9, 0.9, 0);
        context.Block(stairs); // como o passo da entrada faz

        DoorArranger.Arrange(context);

        var door = Assert.IsType<DoorPiece>(Assert.Single(context.Pieces));
        var bar = new OrientedBox(door.Chord.Middle, door.Chord.Width - 0.3, 0.3, door.Chord.AngleDeg);
        Assert.False(bar.Overlaps(stairs), $"Em cima da entrada: {door.Chord.Middle}.");
        Assert.True(Math.Abs(door.Chord.Middle.X - 15) <= 0.76);
        AssertOnWalls(sketch.Map, door);
        Assert.Contains(context.Solids, s => s.Center == door.Chord.Middle);
    }

    [Fact]
    public void CentenasDePortasEmQualquerLugarNaoQuebramNemSomem()
    {
        var sketch = Sketch(
            Room((4, 4), (20, 4), (20, 16), (4, 16)),
            Corridor(1, (19, 10), (36, 10)),
            Corridor(2, (8, 15), (30, 30)));
        var random = new Random(5);
        var items = Enumerable.Range(0, 300).Select(i =>
        {
            var (x, y) = i % 9 == 0 ? (4.0, 4.0) : i % 5 == 0 ? (20.0, 10.0) : (random.NextDouble() * 40, random.NextDouble() * 34);
            var angle = i % 4 == 0 ? $",\"Angle\":{random.Next(360)}" : "";
            return $"{{\"Type\":\"Door\",\"X\":{x.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"Y\":{y.ToString(System.Globalization.CultureInfo.InvariantCulture)}{angle}}}";
        });
        var loaded = FreeSketch.FromJson(sketch.ToJson().Replace("\"Items\":[]", $"\"Items\":[{string.Join(',', items)}]"));

        var layout = Arrange(loaded);

        Assert.All(loaded.Items, i => Assert.NotEmpty(layout.PiecesOf(i)));
        Assert.All(layout.Pieces.OfType<DoorPiece>(), d =>
        {
            Assert.InRange(d.Chord.Width, 0.35, DoorSnapper.MaxSpan);
            Assert.All(d.Flat.SelectMany(f => f.Contours).SelectMany(c => c),
                v => Assert.True(double.IsFinite(v.X) && double.IsFinite(v.Y)));
        });
        var again = Arrange(loaded).Pieces.OfType<DoorPiece>().Select(d => (d.Chord, d.Name, d.Sources.Count));
        Assert.Equal(layout.Pieces.OfType<DoorPiece>().Select(d => (d.Chord, d.Name, d.Sources.Count)), again);
    }

    // ---------- Automáticas ----------

    [Fact]
    public void PortaNoCorredorVizinhoNaoTiraAAutomaticaDesteCorredor()
    {
        var sketch = Sketch(
            Room((14, 4), (26, 4), (26, 16), (14, 16)),
            Corridor(1, (2, 9.5), (14.5, 9.5)),
            Corridor(1, (2, 10.7), (14.5, 10.7))); // 0,2 de rocha entre eles
        Click(sketch, 13.8, 9.5);

        var doors = Doors(sketch);

        Assert.Equal(2, doors.Count);
        AssertAt(new Vec2(14, 10.7), Assert.Single(doors, d => d.Automatic).Chord.Middle);
    }

    [Fact]
    public void SemPortaAutomaticaEmCimaDaEntradaOuDaSaida()
    {
        var sketch = Entry();
        Assert.True(sketch.AddItem(new SketchItem(Tile.Entrance, 19.6, 10.5)));

        Assert.DoesNotContain(Arrange(sketch).Pieces, p => p is DoorPiece);
        Assert.Empty(DrawingRenderer.AutomaticDoorSpots(sketch));
    }

    [Fact]
    public void LigacaoRetaCurtaLevaUmaPortaSoETirarNaoFazNascerNaOutraPonta()
    {
        var sketch = Sketch(
            Room((2, 8), (10, 8), (10, 15), (2, 15)),
            Room((12, 8), (21, 8), (21, 15), (12, 15)),
            Corridor(1, (9.5, 11.5), (12.5, 11.5)));

        var door = Assert.Single(Doors(sketch));
        Assert.True(sketch.SuppressDoor(door.Chord.Middle.ToStrokePoint()));

        Assert.Empty(Doors(sketch));
    }

    [Fact]
    public void PortaAutomaticaUsaOMesmoEncaixeDaPostaAMao()
    {
        var sketch = FreeSketch.FromJson(UserLike);

        var spot = Assert.Single(DrawingRenderer.AutomaticDoorSpots(sketch));
        var door = Assert.Single(Doors(sketch));

        Assert.True(door.Automatic);
        Assert.Equal("Porta automática", door.Name);
        AssertAt(new Vec2(spot.X, spot.Y), door.Chord.Middle, 0.001);
        Assert.True(Turned(spot.Angle, door.Chord.AngleDeg) < 0.001);
        var corridor = new Vec2(19 - 6.33, 22.13 - 8.39).AngleDeg;
        Assert.True(Turned(spot.Angle, corridor + 90) < 2, $"Torta: {spot.Angle:F1}.");
        Assert.Equal(FlatRole.AutomaticDoor, door.Flat[0].Role);
    }

    // ---------- Pegada em cores chapadas ----------

    [Theory]
    [InlineData(0.11)]
    [InlineData(0.16)]
    [InlineData(0.18)]
    [InlineData(0.23)]
    public void PontasDaPegadaFicamDentroDaParede(double wallHalf)
    {
        var sketch = Sketch(Corridor(1, (3, 8.5), (37, 8.5)), Corridor(2, (3, 16), (37, 16)), Corridor(3, (3, 25.5), (37, 25.5)));
        Click(sketch, 12, 8.6);
        Click(sketch, 18, 16.2);
        Click(sketch, 24, 25.0);

        foreach (var door in Arrange(sketch, wallHalf).Pieces.OfType<DoorPiece>())
        {
            var past = PastInnerFace(sketch.Map, door, wallHalf);
            Assert.InRange(past, 0.0, 0.15); // entra na parede, sem passar demais
        }
    }

    [Fact]
    public void PegadaMostraAsFolhasEAGrade()
    {
        var sketch = Sketch(Corridor(2, (3, 8), (37, 8)), Corridor(4, (3, 20), (37, 20)));
        Click(sketch, 12, 8);
        Click(sketch, 24, 20);

        var doors = Doors(sketch);

        var two = doors.Single(d => d.Form == DoorForm.Double);
        var leaves = two.Flat.Single(f => f.Role == FlatRole.Door);
        Assert.Equal(2, leaves.Contours.Count);
        Assert.DoesNotContain(leaves.Contours, c => Geo.PointInPolygon(c, two.Chord.Middle)); // o vão entre as folhas
        Assert.True(two.Contains(two.Chord.Middle));                                          // mas o mouse acerta
        Assert.True(doors.Single(d => d.Form == DoorForm.Gate).Flat.Single(f => f.Role == FlatRole.Door).Contours.Count >= 4);
    }

    // ---------- Arte (sintética: os testes nunca usam arte da Forgotten Adventures) ----------

    private string Image(string name, int width, int height, params (SKRectI Area, SKColor Color)[] areas)
    {
        var path = Path.Combine(_folder, name + ".png");
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            foreach (var (area, color) in areas)
            {
                using var paint = new SKPaint { Color = color };
                canvas.DrawRect(area, paint);
            }
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static bool Near(SKColor a, SKColor b) =>
        Math.Abs(a.Red - b.Red) <= 8 && Math.Abs(a.Green - b.Green) <= 8 && Math.Abs(a.Blue - b.Blue) <= 8;

    private static SKColor At(SKBitmap image, Vec2 at) => image.GetPixel((int)(at.X * 64), (int)(at.Y * 64));

    private static FreeSketch ThreeDoors()
    {
        var sketch = Sketch(Corridor(1, (3, 8.5), (37, 8.5)), Corridor(2, (3, 16), (37, 16)), Corridor(3, (3, 25.5), (37, 25.5)));
        Click(sketch, 12, 8.5);
        Click(sketch, 18, 16);
        Click(sketch, 24, 25.5);
        return sketch;
    }

    private static SKBitmap Paint(FreeSketch sketch, Tileset tileset, List<string>? warnings = null)
    {
        var result = DrawingRenderer.Render(sketch, tileset, new DrawingOptions { CellSize = 64 });
        warnings?.AddRange(result.Warnings);
        return SKBitmap.Decode(result.Png);
    }

    [Theory]
    [InlineData(false)] // sem a folha grande na pasta, o vão largo é a grade
    [InlineData(true)]  // com ela, uma porta de madeira larga são duas folhas grandes
    public void ArteDaAparenciaComFolhasBatentesEGrade(bool largeLeaf)
    {
        SKColor leaf = new(20, 200, 40), frame = new(250, 250, 0), grate = new(0, 220, 220), large = new(220, 40, 200);
        var band = new SKRectI(0, 70, 200, 130);
        var files = new Dictionary<string, string>
        {
            ["Door_Wood_Dark_I_1x1"] = Image("folha", 200, 200, (band, leaf)),
            ["Portcullis_Wood_Dark_A_2x1"] = Image("grade", 400, 200, (new SKRectI(0, 72, 400, 128), grate)),
            ["Door_Frame_Wood_Dark_C_3x1"] = Image(
                "batente", 600, 200, (new SKRectI(168, 72, 201, 128), frame), (new SKRectI(399, 72, 431, 128), frame)),
        };
        if (largeLeaf)
            files["Door_Large_Wood_Dark_A_2x1"] = Image("grande", 400, 200, (new SKRectI(0, 72, 400, 128), large));
        var asked = new List<string>();
        var tileset = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null, showGrid: false,
            style: new MapStyle { Door = "Madeira simples", Wall = "Madeira", WallColor = "Escura" },
            artPaths: path =>
            {
                asked.Add(path);
                return files.GetValueOrDefault(Path.GetFileNameWithoutExtension(path), Path.Combine(_folder, "sumiu"));
            });
        var warnings = new List<string>();
        var sketch = ThreeDoors();

        using var image = Paint(sketch, tileset, warnings);

        Assert.Empty(warnings);
        Assert.All(asked, p => Assert.StartsWith("2|Structures/Building/Doors/", p));
        void AssertColor(SKColor color, Vec2 at) => Assert.True(Near(color, At(image, at)), $"Em {at}: {At(image, at)}");
        AssertColor(leaf, new(12, 8.5));
        // A porta dupla usa a mesma folha da simples, a da direita espelhada: as duas parecem a mesma porta.
        var two = Doors(sketch).Single(d => d.Form == DoorForm.Double).Chord;
        AssertColor(leaf, two.A + two.Direction * 0.5);
        AssertColor(leaf, two.B - two.Direction * 0.5);
        AssertColor(largeLeaf ? large : grate, new(24, 25));
        AssertColor(largeLeaf ? large : grate, new(24, 26));
        AssertColor(frame, new(12, 8.05)); // os batentes entram na parede
        AssertColor(frame, new(12, 8.95));
    }

    [Fact]
    public void ImagemDeUmTilesetProprioEsticaDeParedeAParede()
    {
        var red = SKColors.Red;
        var tileset = Tileset.Create(
            200, new Dictionary<Tile, string?> { [Tile.Door] = Image("porta", 200, 200, (new SKRectI(0, 70, 200, 130), red)) },
            walls: null, showGrid: false);

        using var image = Paint(ThreeDoors(), tileset);

        foreach (var point in new Vec2[] { new(12, 8.25), new(12, 8.75), new(18, 15.3), new(18, 16.7), new(24, 24.4), new(24, 26.6) })
            Assert.True(Near(red, At(image, point)), $"Sem porta em {point}: {At(image, point)}");
    }

    [Theory]
    [InlineData("Madeira simples")]
    [InlineData("Marcador simples")]
    public void SemArteAPortaViraCorChapada(string door)
    {
        var tileset = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null, showGrid: false,
            style: new MapStyle { Door = door }, artPaths: _ => Path.Combine(_folder, "nada", "sumiu.png"));
        var warnings = new List<string>();

        using var image = Paint(ThreeDoors(), tileset, warnings);

        Assert.Equal(FlatPalette.Door, At(image, new(12, 8.5)));
        if (door == "Marcador simples") Assert.Empty(warnings);
        else Assert.Contains(warnings, w => w.Contains("Door_Wood_Dark_I"));
    }
}
