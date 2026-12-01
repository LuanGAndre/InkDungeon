using System.Diagnostics;
using InkDungeon.Core;
using InkDungeon.Core.Generation;
using SkiaSharp;

namespace InkDungeon.Tests;

/// <summary>
/// Os móveis: o que o motor de encaixe faz com os itens (encostar na parede de verdade, teia no canto,
/// variações em grupo, arte posta pela caixa do que se vê) e o mobiliador, que obedece às regras de
/// mesa (portas livres, nada junto de baús e armadilhas, nenhum caminho fechado).
/// </summary>
public sealed class DecorTests : IDisposable
{
    private const int Cell = 40;

    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-moveis-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Uma sala de 2 a 18 x 2 a 14, com um corredor saindo para a direita.</summary>
    private static FreeSketch Room()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(18, 2), new(18, 14), new(2, 14)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(17.5, 8), new(28, 8)]));
        return sketch;
    }

    private static List<DecorPiece> Pieces(FreeSketch sketch, PlacementOptions? options = null)
    {
        var layout = PlacementEngine.Arrange(sketch, options ?? new PlacementOptions { Seed = 7 });
        Assert.Empty(layout.Errors);
        return layout.Pieces.OfType<DecorPiece>().ToList();
    }

    // ---------- Catálogo ----------

    [Fact]
    public void TodoPapelTemNomeArteETamanho()
    {
        Assert.True(DecorCatalog.All.Count >= 90, $"só {DecorCatalog.All.Count} papéis");
        Assert.All(DecorCatalog.All, role =>
        {
            Assert.False(string.IsNullOrWhiteSpace(role.Name), role.Id);
            Assert.NotEmpty(role.Parts);
            var (width, height) = role.MaxSize;
            // A "Biblioteca" é tudo o que há, no tamanho natural: ali há miudezas, caminhos finos e texturas.
            var library = role.Id.StartsWith("bib-");
            Assert.InRange(width, library ? 0.001 : 0.2, 5.001);
            Assert.InRange(height, library ? 0.001 : 0.15, 5.001);
            foreach (var part in role.Parts)
            {
                Assert.NotEmpty(part.Art);
                foreach (var art in part.Art)
                {
                    Assert.Matches(library ? @"^[13]\|.+\.(webp|jpg)$" : @"^[13]\|.+\.webp$", art.File);
                    if (library) continue; // há imagens sem o tamanho no nome
                    var (cw, ch) = art.Canvas;
                    // A caixa do que se vê cabe na imagem.
                    Assert.True(art.Width <= cw + 0.01 && art.Height <= ch + 0.01, $"{role.Id}: {art.File}");
                }
            }
        });
    }

    // ---------- Peças ----------

    [Fact]
    public void CadaMovelViraUmaPecaComNomeEPegada()
    {
        var sketch = Room();
        var props = new[] { "barrel", "table", "rug", "cobweb", "wall-torch", "papel-do-futuro" };
        for (var i = 0; i < props.Length; i++)
            sketch.AddItem(new SketchItem(Tile.Decor, 4 + 2.5 * i, 8, Angle: 0, Prop: props[i]));

        var pieces = Pieces(sketch);

        Assert.Equal(props.Length, pieces.Count);
        Assert.All(sketch.Items, item => Assert.Single(pieces, p => p.Sources.Contains(item)));
        Assert.All(pieces, p =>
        {
            Assert.NotEmpty(p.Flat);
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.All(p.Flat, f => Assert.True(f.Role is FlatRole.Decor or FlatRole.DecorShade or FlatRole.Hole));
        });
        Assert.Equal("Barril", pieces.Single(p => p.Role == "barrel").Name);
        Assert.Equal("Móvel", pieces.Single(p => p.Role == "papel-do-futuro").Name);
        Assert.Equal(PieceLayer.Decal, pieces.Single(p => p.Role == "rug").Layer);
        Assert.Equal(PieceLayer.Veil, pieces.Single(p => p.Role == "cobweb").Layer);
        // A pegada é o que o mouse acerta.
        var barrel = pieces.Single(p => p.Role == "barrel");
        Assert.True(barrel.Contains(barrel.Center));
        Assert.Equal(sketch.Items[0], Assert.Single(barrel.ItemsToRemoveAt(barrel.Center)));
    }

    [Theory]
    [InlineData(0.11)] // parede de madeira
    [InlineData(0.17)]
    [InlineData(0.23)] // parede maciça
    public void MovelDeParedeEncostaNaFaceDaParedeEscolhida(double wallHalf)
    {
        var sketch = Room();
        // Estante na parede de cima, de costas para ela, na posição que o mobiliador grava (0,17).
        var role = DecorCatalog.Get("bookcase");
        var depth = role.MaxSize.Height;
        sketch.AddItem(new SketchItem(Tile.Decor, 8, 2 + 0.17 - 0.02 + depth / 2, Angle: 0, Prop: "bookcase"));

        var piece = Assert.Single(Pieces(sketch, new PlacementOptions { Seed = 3, WallHalf = wallHalf }));

        var back = piece.Center.Y - piece.Height / 2;
        Assert.Equal(2 + wallHalf - role.Overlap, back, 2);
        Assert.Equal(0, piece.AngleDeg, 1);
    }

    [Fact]
    public void MovelDeParedeNumaParedeInclinadaFicaParalelo()
    {
        var sketch = new FreeSketch(30, 30);
        // Um losango: paredes a 45 graus.
        sketch.Add(new SketchShape(ShapeKind.Room, [new(15, 3), new(27, 15), new(15, 27), new(3, 15)]));
        var wallMiddle = new Vec2(21, 9); // parede de cima à direita
        var inward = new Vec2(-1, 1).Unit;
        var at = wallMiddle + inward * 0.5;
        // O giro gravado erra um pouco (7 graus): a parede acerta.
        sketch.AddItem(new SketchItem(Tile.Decor, at.X, at.Y, Angle: 52, Prop: "wardrobe"));

        var piece = Assert.Single(Pieces(sketch));

        Assert.Equal(45, piece.AngleDeg, 0);
        var backDistance = (piece.Center - wallMiddle).Dot(inward) - piece.Height / 2;
        Assert.InRange(backDistance, 0.1, 0.2);
    }

    [Fact]
    public void MovelDeParedeSemParedePertoFicaOndeEsta()
    {
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: 0, Prop: "bookcase"));

        var piece = Assert.Single(Pieces(sketch));

        Assert.Equal(new Vec2(10, 8), piece.Center);
    }

    [Theory]
    [InlineData(2, 2, -135)]  // canto de cima à esquerda
    [InlineData(18, 2, -45)]  // de cima à direita
    [InlineData(2, 14, 135)]  // de baixo à esquerda
    [InlineData(18, 14, 45)]  // de baixo à direita
    public void TeiaVaiParaOCantoDaSala(double x, double y, double outward)
    {
        for (var seed = 0; seed < 8; seed++)
        {
            var sketch = Room();
            var into = -Vec2.FromAngle(outward);
            var at = new Vec2(x, y) + into * 0.5;
            sketch.AddItem(new SketchItem(Tile.Decor, at.X, at.Y, Angle: outward, Prop: "cobweb"));

            var web = Assert.Single(Pieces(sketch, new PlacementOptions { Seed = seed }));

            // Uma ponta do triângulo fica no canto (um pouco para dentro da parede) e o resto na sala.
            var points = web.Flat.SelectMany(f => f.Contours).SelectMany(c => c).ToList();
            var nearest = points.Min(p => Vec2.Distance(p, new Vec2(x, y)));
            Assert.True(nearest < 0.5, $"semente {seed}: a teia ficou a {nearest:0.00} do canto");
            Assert.All(points, p => Assert.True(p.X > 1.5 && p.X < 18.5 && p.Y > 1.5 && p.Y < 14.5, $"{p}"));
            Assert.True(Vec2.Distance(web.Center, new Vec2(x, y)) < 1.2);
        }
    }

    [Fact]
    public void PecasDoMesmoGrupoSaemIguaisEAsSoltasVariam()
    {
        var sketch = Room();
        for (var i = 0; i < 4; i++)
            sketch.AddItem(new SketchItem(Tile.Decor, 4 + 3 * i, 5, Angle: 0, Stroke: 9, Prop: "statue"));
        for (var i = 0; i < 12; i++)
            sketch.AddItem(new SketchItem(Tile.Decor, 3.5 + 1.2 * i, 11, Angle: 0, Prop: "barrel"));

        var pieces = Pieces(sketch);

        var statues = pieces.Where(p => p.Role == "statue").Select(p => p.Chosen[1]).Distinct().ToList();
        Assert.Single(statues);
        Assert.True(pieces.Where(p => p.Role == "barrel").Select(p => p.Chosen[0]).Distinct().Count() > 1);
        // Mesma semente, mesmas variações; o desenho não muda.
        Assert.Equal(pieces.Select(p => string.Join(",", p.Chosen)), Pieces(sketch).Select(p => string.Join(",", p.Chosen)));
    }

    [Fact]
    public void MovelNaRochaVoltaParaOChaoOuNaoEPintado()
    {
        var sketch = Room();
        // Um pouco na rocha (vem de arquivo): volta para o chão. Fundo na rocha: fica, mas não é pintado.
        var json = sketch.ToJson().Replace("\"Items\":[]",
            "\"Items\":[{\"Type\":\"Decor\",\"X\":1.8,\"Y\":5,\"Prop\":\"barrel\"}," +
            "{\"Type\":\"Decor\",\"X\":25,\"Y\":17,\"Prop\":\"barrel\"}]");
        var loaded = FreeSketch.FromJson(json);

        var pieces = Pieces(loaded);

        var near = pieces.Single(p => p.Sources[0].X < 2);
        Assert.True(loaded.IsFloor(near.Center.X, near.Center.Y));
        Assert.False(near.Buried);
        var deep = pieces.Single(p => p.Sources[0].Y > 16);
        Assert.True(deep.Buried);
        // Nem o modo de cores simples pinta na rocha.
        using var image = SKBitmap.Decode(DrawingRenderer.Render(loaded, null, new DrawingOptions { CellSize = Cell }).Png);
        Assert.Equal(image.GetPixel(25 * Cell, 17 * Cell), image.GetPixel(27 * Cell, 17 * Cell));
    }

    // ---------- Arte ----------

    /// <summary>Arte sintética com a caixa do que se vê no mesmo lugar da arte de verdade.</summary>
    private void FakeArt(DecorArt art, SKColor color)
    {
        var (cw, ch) = art.Canvas;
        int w = (int)(cw * 200), h = (int)(ch * 200);
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = color };
            float cx = (float)(w / 2.0 + art.OffsetX * 200), cy = (float)(h / 2.0 + art.OffsetY * 200);
            float bw = (float)(art.Width * 200), bh = (float)(art.Height * 200);
            canvas.DrawRect(SKRect.Create(cx - bw / 2, cy - bh / 2, bw, bh), paint);
        }
        var path = Path.Combine(_folder, art.File.Replace('|', '/'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private Tileset FakeTiles(WallColor? color = null) => Tileset.Create(
        200, new Dictionary<Tile, string?>(), walls: null, showGrid: false, wallColor: color,
        artPaths: path => Path.Combine(_folder, path.Replace('|', '/')));

    /// <summary>O retângulo (em células) dos pixels de uma cor.</summary>
    private static (double X0, double Y0, double X1, double Y1) Bounds(SKBitmap image, Func<SKColor, bool> match)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                if (match(image.GetPixel(x, y)))
                {
                    x0 = Math.Min(x0, x);
                    y0 = Math.Min(y0, y);
                    x1 = Math.Max(x1, x + 1);
                    y1 = Math.Max(y1, y + 1);
                }
        return (x0 / (double)Cell, y0 / (double)Cell, x1 / (double)Cell, y1 / (double)Cell);
    }

    private static bool Reddish(SKColor c) => c is { Red: > 200, Green: < 60, Blue: < 60 };

    [Theory]
    [InlineData("bed", 0)]      // imagem com o que se vê bem fora do centro
    [InlineData("bed", 90)]
    [InlineData("forge", -90)]
    [InlineData("wall-torch", 0)] // as costas na borda direita da arte
    public void AArteEPostaPelaCaixaDoQueSeVe(string prop, double angle)
    {
        var role = DecorCatalog.Get(prop);
        foreach (var part in role.Parts)
            foreach (var art in part.Art)
                FakeArt(art, SKColors.Red);
        var sketch = Room();
        // No meio da sala, longe das paredes: nada é encostado.
        sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: angle, Prop: prop));
        var piece = Assert.Single(Pieces(sketch, new PlacementOptions { Seed = 1 }));

        var result = DrawingRenderer.Render(sketch, FakeTiles(), new DrawingOptions { CellSize = Cell, Seed = 1 });

        using var image = SKBitmap.Decode(result.Png);
        var (x0, y0, x1, y1) = Bounds(image, Reddish);
        var corners = new OrientedBox(piece.Center, piece.Width, piece.Height, piece.AngleDeg).Corners();
        Assert.Equal(corners.Min(c => c.X), x0, 1);
        Assert.Equal(corners.Max(c => c.X), x1, 1);
        Assert.Equal(corners.Min(c => c.Y), y0, 1);
        Assert.Equal(corners.Max(c => c.Y), y1, 1);
    }

    [Fact]
    public void QuartoGrandeViraDormitorioComCamasEmFileira()
    {
        var sketch = new FreeSketch(24, 18);
        Vec2[] outline = [new(4, 4), new(18, 4), new(18, 11), new(4, 11)];
        sketch.Add(new SketchShape(ShapeKind.Room, [new(4, 4), new(18, 4), new(18, 11), new(4, 11)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(11, 10.5), new(11, 16)]));
        var hints = new DecorHints(LayoutStyle.Building,
            [new DecorRoomHint(0, RoomRole.Bedroom, "retângulo", [outline], false)], -1, -1, null, []);

        for (var seed = 1; seed <= 8; seed++)
        {
            var furnished = sketch.Clone();
            Furnisher.Furnish(furnished, seed, hints);

            // Três ou mais camas de costas para a mesma parede, alinhadas.
            var row = furnished.Items.Where(i => i.Prop == "bed")
                .GroupBy(b => (Angle: b.Angle!.Value, Line: Math.Round(Math.Abs(b.Angle.Value % 180) < 1 ? b.Y : b.X, 1)))
                .Max(g => (int?)g.Count()) ?? 0;
            Assert.True(row >= 3, $"Semente {seed}: a maior fileira tem {row} camas.");
        }
    }

    [Theory]
    [InlineData(3, 10)] // estreito: antes virava quarto, com uma cama só
    [InlineData(4, 4)]  // pequeno: antes virava posto de guarda, sem cama
    [InlineData(3, 5)]
    [InlineData(6, 6)]
    [InlineData(10, 6)]
    public void AlojamentoSempreTemPeloMenosDuasCamas(int width, int height)
    {
        Vec2[] outline = [new(4, 4), new(4 + width, 4), new(4 + width, 4 + height), new(4, 4 + height)];
        var sketch = new FreeSketch(24, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, outline.Select(p => p.ToStrokePoint()).ToList()));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(3.5 + width, 5.5), new(20, 5.5)]));
        var hints = new DecorHints(LayoutStyle.Fortress,
            [new DecorRoomHint(0, RoomRole.Barracks, "retângulo", [outline], false)], -1, -1, null, []);

        for (var seed = 1; seed <= 20; seed++)
        {
            var furnished = sketch.Clone();
            var report = Furnisher.Run(furnished, seed, hints);

            Assert.Empty(report.Errors);
            var beds = furnished.Items.Count(i => i.Prop is "bed" or "bedroll");
            Assert.True(beds >= 2, $"{width}x{height}, semente {seed}: {beds} cama(s)");
            var problems = FurnitureOracle.Check(furnished, seed);
            Assert.True(problems.Count == 0, $"semente {seed}: {string.Join("; ", problems)}");
        }
    }

    [Fact]
    public void OSalaoDaTavernaTemLuz()
    {
        var dark = new List<int>();
        for (var seed = 1; seed <= 8; seed++)
        {
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
            {
                Width = 30, Height = 40, Style = LayoutStyle.Building, Furnish = true,
            });
            var halls = map.Layout.Rooms.Where(r => r.Outdoor).SelectMany(r => r.Parts).ToList();
            if (halls.Count == 0) continue;
            // Uma tocha encostada no salão, e dentro dele (não a de uma sala do outro lado da parede).
            var lit = map.Sketch.Items.Any(i => i.Prop is "wall-torch" or "sconce" && halls.Any(
                h => Geo.PointInPolygon(h, new Vec2(i.X, i.Y))));
            if (!lit) dark.Add(seed);
        }
        Assert.True(dark.Count == 0, $"salão no escuro nas sementes {string.Join(", ", dark)}");
    }

    [Fact]
    public void TapeteNaoPassaPorBaixoDeUmPilar()
    {
        // Uma nave com quatro pilares bem onde iria o tapete do meio.
        var sketch = new FreeSketch(22, 22);
        Vec2[] outline = [new(4, 4), new(18, 4), new(18, 18), new(4, 18)];
        sketch.Add(new SketchShape(ShapeKind.Room, [new(4, 4), new(18, 4), new(18, 18), new(4, 18)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(1, 11), new(4.5, 11)], 2));
        foreach (var (x, y) in new[] { (9.0, 9.5), (13.0, 9.5), (9.0, 12.5), (13.0, 12.5) })
            sketch.Add(new SketchShape(ShapeKind.Rock,
                [new(x - 0.5, y - 0.5), new(x + 0.5, y - 0.5), new(x + 0.5, y + 0.5), new(x - 0.5, y + 0.5)]));
        var hints = new DecorHints(LayoutStyle.Temple,
            [new DecorRoomHint(0, RoomRole.Nave, "retângulo", [outline], false)], -1, -1, new Vec2(1, 0), []);

        for (var seed = 1; seed <= 4; seed++)
        {
            var furnished = sketch.Clone();
            Furnisher.Furnish(furnished, seed, hints);

            var problems = FurnitureOracle.Check(furnished, seed);
            Assert.True(problems.Count == 0, $"Semente {seed}: {string.Join("; ", problems)}");
            Assert.Contains(furnished.Items, i => i.Type == Tile.Decor);
        }
    }

    [Fact]
    public void ParedeDeCavernaFicaComABordaNoChaoEARochaParaFora()
    {
        // A faixa de verdade só tem pedra nas linhas 121 a 293 de 400; a 260 vai em cima do contorno.
        var assets = Path.Combine(_folder, "assets", "webp");
        Directory.CreateDirectory(Path.Combine(assets, "!Core_Settlements"));
        var strip = Path.Combine(assets, "Mountain", "!Wilderness", "Elevation", "Cliff_Paths",
            "Burrows_Cave_Stone_Earthy_Path_A1.png");
        Directory.CreateDirectory(Path.GetDirectoryName(strip)!);
        using (var bitmap = new SKBitmap(new SKImageInfo(800, 400, SKColorType.Rgba8888, SKAlphaType.Premul)))
        {
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                using var paint = new SKPaint { Color = SKColors.Red };
                canvas.DrawRect(SKRect.Create(0, 121, 800, 173), paint);
            }
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(strip, data.ToArray());
        }
        var cave = MapCatalog.Presets.Single(p => p.Name == "Caverna natural").Style;
        var tileset = MapCatalog.CreateTileset(cave with { ShowGrid = false }, _folder);
        var sketch = new FreeSketch(20, 16);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(4, 4), new(14, 4), new(14, 12), new(4, 12)]));
        sketch.Add(new SketchShape(ShapeKind.Rock, [new(8, 7), new(10, 7), new(10, 9), new(8, 9)]));

        using var image = SKBitmap.Decode(
            DrawingRenderer.Render(sketch, tileset, new DrawingOptions { CellSize = Cell }).Png);

        bool Wall(double x, double y) => Reddish(image.GetPixel((int)(x * Cell), (int)(y * Cell)));
        // Em cada lado (e no pilar): pedra na beirada do chão e na rocha, nada mais para dentro do chão.
        (double X, double Y, double InX, double InY)[] edges =
        [
            (7, 4, 0, 1), (7, 12, 0, -1), (4, 10, 1, 0), (14, 10, -1, 0), (9, 7, 0, -1), (9, 9, 0, 1),
        ];
        foreach (var (x, y, inX, inY) in edges)
        {
            Assert.True(Wall(x + 0.08 * inX, y + 0.08 * inY), $"Sem parede na beirada do chão em ({x},{y}).");
            Assert.False(Wall(x + 0.35 * inX, y + 0.35 * inY), $"A parede cobre o chão em ({x},{y}).");
            Assert.True(Wall(x - 0.4 * inX, y - 0.4 * inY), $"Sem rocha do lado de fora em ({x},{y}).");
        }
        Assert.False(Wall(9, 8)); // o meio do pilar
    }

    [Fact]
    public void PedraTrocaParaACorDaParedeQuandoOArquivoExiste()
    {
        var role = DecorCatalog.Get("statue-lion");
        var earthy = role.Parts[0].Art[0];
        FakeArt(earthy, SKColors.Red);
        FakeArt(earthy with { File = earthy.File.Replace("_Earthy_", "_Slate_") }, SKColors.Blue);
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: 0, Prop: "statue-lion"));

        using var slate = SKBitmap.Decode(DrawingRenderer.Render(
            sketch, FakeTiles(new WallColor("Ardósia", "Slate")), new DrawingOptions { CellSize = Cell }).Png);
        using var volcanic = SKBitmap.Decode(DrawingRenderer.Render(
            sketch, FakeTiles(new WallColor("Vulcânica", "Volcanic")), new DrawingOptions { CellSize = Cell }).Png);

        var at = new SKPointI(10 * Cell, 8 * Cell);
        Assert.True(slate.GetPixel(at.X, at.Y).Blue > 200);
        Assert.True(Reddish(volcanic.GetPixel(at.X, at.Y))); // sem a vulcânica, fica a original
    }

    [Fact]
    public void SemArteOMovelEPuladoSemAvisoNemX()
    {
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: 0, Prop: "sarcophagus-open"));
        sketch.AddItem(new SketchItem(Tile.Decor, 6, 8, Angle: 0, Prop: "mushrooms"));

        var empty = DrawingRenderer.Render(sketch, FakeTiles(), new DrawingOptions { CellSize = Cell });
        var bare = DrawingRenderer.Render(Room(), FakeTiles(), new DrawingOptions { CellSize = Cell });

        Assert.Empty(empty.Warnings);
        Assert.Equal(bare.Png, empty.Png);
    }

    [Fact]
    public void EmCoresSimplesOMovelAparece()
    {
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: 0, Prop: "table"));

        using var image = SKBitmap.Decode(DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = Cell }).Png);

        Assert.Equal(FlatPalette.Decor, image.GetPixel(10 * Cell - 20, 8 * Cell));
    }

    // ---------- Ceder a vez ----------

    /// <summary>Quanto da menor pegada duas listas de peças dividem (de 0 a 1).</summary>
    private static double Shared(IEnumerable<Piece> first, IEnumerable<Piece> second)
    {
        const double Step = 0.06;
        List<Piece> a = first.ToList(), b = second.ToList();
        int inA = 0, inB = 0, both = 0;
        for (var y = Step / 2; y < 20; y += Step)
            for (var x = Step / 2; x < 30; x += Step)
            {
                var p = new Vec2(x, y);
                bool one = a.Any(q => q.Contains(p, 0)), two = b.Any(q => q.Contains(p, 0));
                if (one) inA++;
                if (two) inB++;
                if (one && two) both++;
            }
        return inA == 0 || inB == 0 ? 0 : both / (double)Math.Min(inA, inB);
    }

    [Theory]
    [InlineData(Tile.Exit, null)]
    [InlineData(Tile.Trap, "Guilhotina")]
    [InlineData(Tile.Trap, "Fosso aberto (metal)")]
    [InlineData(Tile.Trap, "Alçapão de madeira")]
    [InlineData(Tile.Trap, "Lava")]
    [InlineData(Tile.Treasure, null)]
    public void MovelCedeAVezAoQueEPintadoDepois(Tile type, string? kind)
    {
        foreach (var offset in new[] { new Vec2(0.7, 0), new Vec2(0, 0.75), new Vec2(-0.6, -0.5) })
        {
            var sketch = Room();
            sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: 0, Prop: "bed"));
            sketch.AddItem(new SketchItem(Tile.Decor, 5, 5, Angle: 0, Prop: "table"));
            var before = Pieces(sketch);
            var items = sketch.Items.ToList();

            // Um clique em chão livre, perto da cama (longe demais para o clique tirá-la).
            var options = new PlacementOptions { Seed = 7 };
            var now = PlacementEngine.Arrange(sketch, options);
            var click = new SketchItem(type, 10 + offset.X, 8 + offset.Y, kind);
            var ghost = InkDungeon.App.CanvasRules.GhostFor(sketch, now, click, options)!;
            Assert.True(sketch.Place(click));

            var layout = PlacementEngine.Arrange(sketch, new PlacementOptions { Seed = 7 });
            Assert.Empty(layout.Errors);
            Assert.Equal(items, sketch.Items.Take(items.Count)); // nada no desenho muda
            var added = sketch.Items[^1];
            var bed = layout.PiecesOf(items[0]).Cast<DecorPiece>().Single();
            var shared = Shared([bed], layout.PiecesOf(added));
            Assert.True(shared <= 0.17, $"{offset}: a cama divide {shared:P0} com o objeto novo");
            Assert.True(Vec2.Distance(bed.Center, before[0].Center) <= 0.61, $"andou demais: {bed.Center}");
            Assert.Equal(bed.Buried, bed.Flat.Count == 0);
            // Antes do clique, o fantasma já apaga a cama se ela for sair da frente.
            Assert.Equal(
                bed.Buried || bed.Center != before[0].Center,
                ghost.Superseded.Any(p => p.Sources.Contains(items[0])));
            // A mesa, longe, não se mexe.
            Assert.Equal(before[1].Center, layout.PiecesOf(items[1]).Cast<DecorPiece>().Single().Center);

            // Tirando o que a cobriu, volta para o lugar.
            Assert.True(sketch.Remove([added]));
            Assert.Equal(before.Select(p => (p.Center, p.Buried)), Pieces(sketch).Select(p => (p.Center, p.Buried)));
        }
    }

    [Theory]
    [InlineData("Grade de ferro")]
    [InlineData("Barra com espinhos")]
    public void NenhumaCercaAtravessaUmMovel(string kind)
    {
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: 0, Prop: "bed"));
        for (var k = 0; k < 5; k++)
            sketch.AddItem(new SketchItem(Tile.Trap, 8.2 + k, 8.2, kind, Stroke: 3));

        var layout = PlacementEngine.Arrange(sketch, new PlacementOptions { Seed = 7 });

        var bed = layout.Pieces.OfType<DecorPiece>().Single();
        if (bed.Buried) return;
        var core = new OrientedBox(bed.Center, bed.Width - 0.3, bed.Height - 0.3, bed.AngleDeg);
        foreach (var (a, b) in layout.Pieces.OfType<FencePiece>().SelectMany(f => f.Segments))
            for (var t = 0.0; t <= 1; t += 0.02)
                Assert.False(core.Contains(Vec2.Lerp(a, b, t)), $"a cerca passa por dentro da cama em {Vec2.Lerp(a, b, t)}");
    }

    [Fact]
    public void MovelSemLugarSaiDeVistaMasContinuaNoDesenho()
    {
        var sketch = Room();
        sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: 0, Prop: "bed"));
        var before = Assert.Single(Pieces(sketch));
        for (var y = 6; y <= 10; y++)
            for (var x = 8; x <= 12; x++)
                sketch.AddItem(new SketchItem(Tile.Trap, x, y, "Lava", Stroke: 4));

        var layout = PlacementEngine.Arrange(sketch, new PlacementOptions { Seed = 7 });

        var bed = layout.Pieces.OfType<DecorPiece>().Single();
        Assert.True(bed.Buried);
        Assert.Empty(bed.Flat);
        Assert.False(bed.Contains(before.Center));
        Assert.True(sketch.Remove(sketch.Items.Where(i => i.Type == Tile.Trap).ToList()));
        Assert.Equal(before.Center, Assert.Single(Pieces(sketch)).Center);
    }

    [Theory]
    [InlineData("bed", 1)]
    [InlineData("table", 1)]
    [InlineData("sarcophagus", 2)]
    [InlineData("storage", 2)]
    public void MovelNaoFicaPintadoNaRochaQuandoAParedeMuda(string prop, double eraser)
    {
        var hidden = 0;
        foreach (var gap in new[] { 0.1, 0.25, 0.4 })
        {
            var sketch = Room();
            sketch.AddItem(new SketchItem(Tile.Decor, 10, 8, Angle: 0, Prop: prop));
            // A borracha passa ao lado, sem pegar o centro do móvel.
            var x = 10 + gap + eraser / 2;
            Assert.True(sketch.Erase([new(x, 5), new(x, 11)], eraser));
            Assert.Single(sketch.Items);

            var piece = Assert.Single(Pieces(sketch));

            if (piece.Buried) hidden++;
            foreach (var point in piece.Flat.SelectMany(f => f.Contours).SelectMany(c => c))
                Assert.True(
                    sketch.IsFloor(point.X, point.Y) || sketch.Map.DistanceToWall(point, 1) < 0.3,
                    $"folga {gap}: {prop} passa {sketch.Map.DistanceToWall(point, 1):0.00} para a rocha");
        }
        Assert.True(hidden < 3, "nunca achou lugar");
    }

    [Fact]
    public void NumMapaGeradoSemEdicaoNenhumMovelCedeAVez()
    {
        foreach (var style in Enum.GetValues<LayoutStyle>())
            for (var seed = 1; seed <= 3; seed++)
            {
                var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
                {
                    Width = 40, Height = 32, Style = style, Furnish = true, TrapChance = 0.03, RoomTrapChance = 0.25,
                });

                var pieces = Pieces(map.Sketch, new PlacementOptions { Seed = seed });

                var moved = pieces.Where(p => p.GaveWay).Select(p => $"{p.Role} em {p.Center}").ToList();
                Assert.True(moved.Count == 0, $"{style} {seed}: {string.Join("; ", moved)}");
            }
    }

    // ---------- Robustez e desempenho ----------

    [Fact]
    public void ItensEmQualquerLugarNaoDerrubamOMotor()
    {
        var random = new Random(8);
        var props = DecorCatalog.All.Select(r => r.Id).Append("").Append("nada").ToArray();
        var items = new List<string>();
        for (var i = 0; i < 600; i++)
        {
            // Na parede, na rocha, repetidos no mesmo ponto, com e sem giro.
            double x = i % 7 == 0 ? 2 : Math.Round(random.NextDouble() * 30, 1);
            double y = i % 11 == 0 ? 14 : Math.Round(random.NextDouble() * 20, 1);
            var angle = i % 3 == 0 ? "" : $",\"Angle\":{random.Next(-400, 400)}";
            var prop = i % 13 == 0 ? "" : $",\"Prop\":\"{props[random.Next(props.Length)]}\"";
            var one = $"{{\"Type\":\"Decor\",\"X\":{x.ToString(System.Globalization.CultureInfo.InvariantCulture)}," +
                      $"\"Y\":{y.ToString(System.Globalization.CultureInfo.InvariantCulture)}{angle}{prop}}}";
            items.Add(one);
            if (i % 17 == 0) items.Add(one);
        }
        var sketch = FreeSketch.FromJson(Room().ToJson().Replace("\"Items\":[]", $"\"Items\":[{string.Join(",", items)}]"));

        var layout = PlacementEngine.Arrange(sketch, new PlacementOptions { Seed = 5 });

        Assert.Empty(layout.Errors);
        Assert.All(sketch.Items, item => Assert.True(layout.PiecesOf(item).Any(), $"sumiu {item}"));
        _ = DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = 12 });
        _ = Furnisher.Furnish(sketch, 1); // com móveis por toda parte, nada quebra
    }

    [Fact]
    public void ArrumarMilharesDeMoveisEhRapido()
    {
        var sketch = new FreeSketch(200, 200);
        for (var gy = 0; gy < 10; gy++)
            for (var gx = 0; gx < 10; gx++)
                sketch.Add(new SketchShape(ShapeKind.Room,
                    [new(gx * 20 + 2, gy * 20 + 2), new(gx * 20 + 18, gy * 20 + 2),
                     new(gx * 20 + 18, gy * 20 + 18), new(gx * 20 + 2, gy * 20 + 18)]));
        var props = new[] { "barrel", "bookcase", "wall-torch", "cobweb", "table", "pebbles", "crate" };
        var random = new Random(3);
        while (sketch.Items.Count < 2500)
        {
            var gx = random.Next(10);
            var gy = random.Next(10);
            sketch.AddItem(new SketchItem(Tile.Decor, gx * 20 + 2.6 + random.NextDouble() * 14.8,
                gy * 20 + 2.6 + random.NextDouble() * 14.8, Angle: 90 * random.Next(4),
                Prop: props[random.Next(props.Length)]));
        }
        _ = sketch.Map;
        PlacementEngine.Arrange(sketch); // aquece o JIT
        var watch = Stopwatch.StartNew();

        var layout = PlacementEngine.Arrange(sketch);

        watch.Stop();
        Assert.Empty(layout.Errors);
        Assert.Equal(2500, layout.Pieces.OfType<DecorPiece>().Count());
        // A meta é 150 ms; a folga cobre máquinas lentas e ocupadas.
        Assert.True(watch.ElapsedMilliseconds < 600, $"{watch.ElapsedMilliseconds} ms");
    }

    // ---------- Mobiliador (desenhos à mão) ----------

    /// <summary>Três salas desenhadas, ligadas por corredores, com portas, um anel de grades e um monte de baús.</summary>
    private static FreeSketch HandDrawn()
    {
        var sketch = new FreeSketch(48, 30);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 3), new(14, 3), new(14, 13), new(2, 13)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(22, 2), new(34, 5), new(32, 17), new(20, 14)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(36, 18), new(46, 18), new(46, 28), new(36, 28)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(13.5, 8), new(22, 8)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(30, 15), new(30, 23), new(36.5, 23)], 2));
        sketch.AddItem(new SketchItem(Tile.Entrance, 4, 5));
        sketch.AddItem(new SketchItem(Tile.Exit, 44, 26));
        sketch.AddItem(new SketchItem(Tile.Door, 21.5, 8, Angle: 90));
        // Um anel de grades em volta de três baús, na sala torta.
        var middle = new Vec2(27, 9.5);
        for (var k = 0; k < 10; k++)
        {
            var at = middle + Vec2.FromAngle(36 * k) * 2.2;
            sketch.AddItem(new SketchItem(Tile.Trap, at.X, at.Y, "Barra com espinhos", Stroke: 1));
        }
        foreach (var dx in new[] { -0.7, 0.0, 0.7 })
            sketch.AddItem(new SketchItem(Tile.Treasure, middle.X + dx, middle.Y));
        return sketch;
    }

    [Fact]
    public void MobiliarSoAcrescentaMoveisERepeteComAMesmaSemente()
    {
        var sketch = HandDrawn();
        var before = sketch.Items.ToList();
        var twin = sketch.Clone();

        var added = Furnisher.Furnish(sketch, 11);

        Assert.True(added >= 8, $"só {added} móveis");
        Assert.Equal(before, sketch.Items.Take(before.Count));
        Assert.All(sketch.Items.Skip(before.Count), i =>
        {
            Assert.Equal(Tile.Decor, i.Type);
            Assert.NotNull(DecorCatalog.Find(i.Prop));
        });
        Assert.Equal(added, sketch.Items.Count - before.Count);
        Assert.Equal(added, Furnisher.Furnish(twin, 11));
        Assert.Equal(sketch.ToJson(), twin.ToJson());
        Assert.NotEqual(sketch.ToJson(), Furnished(HandDrawn(), 12).ToJson());
        // De novo: as salas já mobiliadas ficam como estão.
        var json = sketch.ToJson();
        Assert.Equal(0, Furnisher.Furnish(sketch, 11));
        Assert.Equal(json, sketch.ToJson());
        // E o desenho salvo guarda os móveis.
        Assert.Equal(json, FreeSketch.FromJson(json).ToJson());

        static FreeSketch Furnished(FreeSketch s, int seed)
        {
            Furnisher.Furnish(s, seed);
            return s;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void MobiliaRespeitaAsRegrasDeMesa(int seed)
    {
        var sketch = HandDrawn();

        var report = Furnisher.Run(sketch, seed, null);

        Assert.Empty(report.Errors);
        Assert.Equal(0, report.RemovedForPath);
        var problems = FurnitureOracle.Check(sketch, seed);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
        // Nada dentro do anel de grades.
        Assert.DoesNotContain(sketch.Items, i => i.Type == Tile.Decor && Vec2.Distance(new(i.X, i.Y), new(27, 9.5)) < 2.2);
    }

    [Fact]
    public void DesenhoVazioOuSoComCorredorNaoGanhaMovelSolido()
    {
        Assert.Equal(0, Furnisher.Furnish(new FreeSketch(20, 20), 1));

        var corridor = new FreeSketch(40, 12);
        corridor.Add(new SketchShape(ShapeKind.Corridor, [new(2, 6), new(38, 6)], 2));
        Furnisher.Furnish(corridor, 1);

        Assert.All(corridor.Items, i => Assert.False(DecorCatalog.Get(i.Prop!).Solid, i.Prop));
    }

    [Fact]
    public void UmaSalaComMoveisPintadosNaoGanhaOutros()
    {
        var sketch = HandDrawn();
        sketch.AddItem(new SketchItem(Tile.Decor, 8, 10, Angle: 0, Prop: "table"));

        Furnisher.Furnish(sketch, 3);

        Assert.DoesNotContain(
            sketch.Items.Where(i => i.Type == Tile.Decor).Skip(1), i => i.X < 14.5 && i.Y < 13.5);
        Assert.Contains(sketch.Items, i => i.Type == Tile.Decor && i.X > 19);
    }
}

/// <summary>
/// Confere a mobília de fora, só com as peças públicas e o catálogo: portas livres, nada junto de
/// baús, armadilhas e escadas, nada que feche caminho, sólidos sem se atravessar.
/// </summary>
internal static class FurnitureOracle
{
    private const int S = 4;

    private static readonly HashSet<string> Blocking =
    [
        "Lava", "Ácido", "Espinhos", "Fosso aberto (metal)", "Fosso aberto (madeira)",
        "Barra com espinhos", "Barricada de estacas", "Grade de ferro",
    ];

    public static List<string> Check(FreeSketch sketch, int seed)
    {
        var problems = new List<string>();
        var layout = PlacementEngine.Arrange(sketch, new PlacementOptions { Seed = seed });
        var decor = layout.Pieces.OfType<DecorPiece>().ToList();
        var solids = decor.Where(d => d.Solid).ToList();

        // Portas: 1 quadrado de cada lado da porta fica sem móvel sólido.
        foreach (var door in layout.Pieces.OfType<DoorPiece>())
        {
            var zone = new OrientedBox(door.Chord.Middle, door.Chord.Width + 0.6, 2.2, door.Chord.AngleDeg);
            foreach (var piece in solids)
                if (zone.Overlaps(Box(piece), -0.02))
                    problems.Add($"{piece.Role} na frente da porta em {door.Chord.Middle}");
        }

        // Objetos de jogo: nenhum móvel em cima ou colado (teias de canto à parte).
        foreach (var item in sketch.Items.Where(i => i.Type is Tile.Treasure or Tile.Entrance or Tile.Exit or Tile.Trap))
        {
            var at = new Vec2(item.X, item.Y);
            var keep = item.Type is Tile.Entrance or Tile.Exit ? 0.75 : 0.6;
            foreach (var piece in decor.Where(p => p.Layer != PieceLayer.Veil))
                if (DecorSpace.DistanceTo(Box(piece), at) < keep)
                    problems.Add($"{piece.Role} junto de {item.Type} em {at}");
        }

        for (var a = 0; a < solids.Count; a++)
            for (var b = a + 1; b < solids.Count; b++)
                if (Vec2.Distance(solids[a].Center, solids[b].Center) < 6 &&
                    Box(solids[a]).Overlaps(Box(solids[b]), -0.3) && solids[a].Role != "sack")
                    problems.Add($"{solids[a].Role} atravessa {solids[b].Role} em {solids[a].Center}");

        foreach (var piece in decor)
            if (!sketch.Map.IsFloor(piece.Center) && sketch.Map.DistanceToWall(piece.Center, 2) > 0.45)
                problems.Add($"{piece.Role} na rocha em {piece.Center}");

        // Um tapete cabe inteiro no chão: não passa por baixo de parede nem de pilar.
        foreach (var rug in decor.Where(d => d.Role.StartsWith("rug", StringComparison.Ordinal)))
            if (!sketch.Map.RectOnFloor(rug.Center, rug.Width, rug.Height, rug.AngleDeg, 0.1))
                problems.Add($"{rug.Role} passa para a rocha em {rug.Center}");

        // Caminhos: da entrada, tudo o que se alcançava continua alcançável (passagem de 0,75, e os
        // móveis com 0,2 de folga em volta).
        var entrance = sketch.Items.FirstOrDefault(i => i.Type == Tile.Entrance);
        if (entrance is null) return problems;
        var (walk, cols, rows) = Walkable(sketch);
        var furnished = (bool[])walk.Clone();
        foreach (var piece in solids)
        {
            var wide = Box(piece) with { Width = piece.Width + 0.4, Height = piece.Height + 0.4 };
            var corners = wide.Corners();
            for (var j = Math.Max(0, (int)(corners.Min(c => c.Y) * S)); j <= Math.Min(rows - 1, (int)(corners.Max(c => c.Y) * S)); j++)
                for (var i = Math.Max(0, (int)(corners.Min(c => c.X) * S)); i <= Math.Min(cols - 1, (int)(corners.Max(c => c.X) * S)); i++)
                    if (wide.Contains(new Vec2((i + 0.5) / S, (j + 0.5) / S))) furnished[j * cols + i] = false;
        }
        var before = Reach(walk, cols, rows, entrance);
        var after = Reach(furnished, cols, rows, entrance);
        foreach (var target in sketch.Items.Where(i => i.Type is Tile.Treasure or Tile.Exit or Tile.Door))
            if (Near(before, cols, rows, new(target.X, target.Y)) && !Near(after, cols, rows, new(target.X, target.Y)))
                problems.Add($"caminho fechado até {target.Type} em ({target.X}, {target.Y})");
        return problems;
    }

    private static OrientedBox Box(DecorPiece p) => new(p.Center, p.Width, p.Height, p.AngleDeg);

    private static (bool[], int, int) Walkable(FreeSketch sketch)
    {
        int cols = sketch.Width * S, rows = sketch.Height * S;
        using var bitmap = new SKBitmap(new SKImageInfo(cols, rows, SKColorType.Alpha8, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(S);
            using var paint = new SKPaint { IsAntialias = false, Color = SKColors.White };
            canvas.DrawPath(sketch.Geometry.Floor, paint);
        }
        var pixels = bitmap.GetPixelSpan();
        var floor = new bool[cols * rows];
        for (var j = 0; j < rows; j++)
            for (var i = 0; i < cols; i++)
                floor[j * cols + i] = pixels[j * bitmap.RowBytes + i] > 127;
        var walk = new bool[floor.Length];
        for (var j = 1; j < rows - 1; j++)
            for (var i = 1; i < cols - 1; i++)
            {
                var all = true;
                for (var dy = -1; dy <= 1 && all; dy++)
                    for (var dx = -1; dx <= 1 && all; dx++)
                        all = floor[(j + dy) * cols + i + dx];
                walk[j * cols + i] = all;
            }
        foreach (var item in sketch.Items.Where(i => i.Type == Tile.Trap && Blocking.Contains(i.TrapKind ?? "")))
            for (var j = (int)item.Y * S; j < ((int)item.Y + 1) * S; j++)
                for (var i = (int)item.X * S; i < ((int)item.X + 1) * S; i++)
                    if (i >= 0 && j >= 0 && i < cols && j < rows) walk[j * cols + i] = false;
        return (walk, cols, rows);
    }

    private static bool[] Reach(bool[] open, int cols, int rows, SketchItem from)
    {
        var seen = new bool[open.Length];
        var queue = new Queue<int>();
        for (var dy = -3; dy <= 3; dy++)
            for (var dx = -3; dx <= 3; dx++)
            {
                int i = (int)(from.X * S) + dx, j = (int)(from.Y * S) + dy;
                if (i >= 0 && j >= 0 && i < cols && j < rows && open[j * cols + i] && !seen[j * cols + i])
                {
                    seen[j * cols + i] = true;
                    queue.Enqueue(j * cols + i);
                }
            }
        while (queue.TryDequeue(out var p))
            foreach (var q in new[] { p % cols > 0 ? p - 1 : -1, p % cols < cols - 1 ? p + 1 : -1, p - cols, p + cols })
                if (q >= 0 && q < open.Length && open[q] && !seen[q])
                {
                    seen[q] = true;
                    queue.Enqueue(q);
                }
        return seen;
    }

    private static bool Near(bool[] reach, int cols, int rows, Vec2 at)
    {
        for (var j = Math.Max(0, (int)((at.Y - 1.2) * S)); j <= Math.Min(rows - 1, (int)((at.Y + 1.2) * S)); j++)
            for (var i = Math.Max(0, (int)((at.X - 1.2) * S)); i <= Math.Min(cols - 1, (int)((at.X + 1.2) * S)); i++)
                if (reach[j * cols + i] && Vec2.Distance(new((i + 0.5) / S, (j + 0.5) / S), at) <= 1.2)
                    return true;
        return false;
    }
}
