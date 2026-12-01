using System.Diagnostics;
using InkDungeon.Core;
using InkDungeon.Core.Generation;
using SkiaSharp;

namespace InkDungeon.Tests;

/// <summary>
/// Confere o gerador de fora: rasteriza o desenho pronto (4 pontos por quadrado) e verifica ligações,
/// limites, portas e objetos, sem usar as estruturas internas do gerador.
/// </summary>
public class SketchGeneratorTests
{
    private static readonly string[] AllTraps =
        MapCatalog.Traps.Select(t => t.Name).Where(n => n != MapCatalog.CustomTrap).ToArray();

    private static readonly LayoutStyle[] Styles =
        Enum.GetValues<LayoutStyle>().Where(s => s is not (LayoutStyle.Auto or LayoutStyle.Village)).ToArray();

    // Armadilhas que não se atravessam (as mesmas que o gerador considera bloqueio).
    private static readonly HashSet<string> Blocking =
    [
        "Lava", "Ácido", "Espinhos", "Fosso aberto (metal)", "Fosso aberto (madeira)",
        "Barra com espinhos", "Barricada de estacas", "Grade de ferro",
        // O motor desenha as duas como obstáculos inteiros (a guilhotina atravessa o corredor).
        "Guilhotina", "Fosso com escada",
    ];

    private static readonly (int W, int H)[] Sizes =
        [(12, 12), (13, 40), (20, 16), (30, 40), (40, 30), (60, 40), (64, 14), (80, 80)];

    public static IEnumerable<object[]> Cases =>
        from style in Styles
        from size in Enumerable.Range(0, Sizes.Length)
        from seed in Enumerable.Range(1, 6)
        select new object[] { style, Sizes[size].W, Sizes[size].H, seed * 1009 + size };

    private static SketchGeneratorOptions Options(LayoutStyle style, int w, int h, int seed) => new()
    {
        Width = w, Height = h, Style = style, TrapKinds = AllTraps,
        AreaSize = new[] { 6, 8, 10, 14, 20, 40 }[seed % 6],
        ExtraCorridorChance = new[] { 0.0, 0.15, 0.5, 1.0 }[seed % 4],
        TrapChance = seed % 5 == 0 ? 0.2 : 0.03,
        RoomTrapChance = seed % 7 == 0 ? 1 : 0.4,
        TreasureChance = seed % 9 == 0 ? 1 : 0.35,
        Doors = seed % 13 != 3,
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void MapaGeradoRespeitaTodasAsRegras(LayoutStyle style, int w, int h, int seed)
    {
        var options = Options(style, w, h, seed);

        var map = SketchGenerator.Generate(seed, options);

        var problems = Check(map, options);
        Assert.True(problems.Count == 0, $"{style} {w}x{h} semente {seed}: {string.Join("; ", problems)}");
    }

    [Fact]
    public void TamanhosSorteadosAte200NaoQuebram()
    {
        var rng = new Random(2024);
        for (var i = 0; i < 70; i++)
        {
            var style = Styles[i % Styles.Length];
            int w = rng.Next(12, i % 5 == 0 ? 201 : 100), h = rng.Next(12, i % 5 == 0 ? 201 : 100);
            var options = Options(style, w, h, i);

            var problems = Check(SketchGenerator.Generate(i * 31, options), options);

            Assert.True(problems.Count == 0, $"{style} {w}x{h} semente {i * 31}: {string.Join("; ", problems)}");
        }
    }

    [Theory]
    [InlineData(LayoutStyle.Dungeon)]
    [InlineData(LayoutStyle.Cave)]
    [InlineData(LayoutStyle.Crypt)]
    [InlineData(LayoutStyle.Temple)]
    [InlineData(LayoutStyle.Fortress)]
    [InlineData(LayoutStyle.Building)]
    [InlineData(LayoutStyle.Ruins)]
    public void MesmaSementeGeraOMesmoMapaESementesDiferentesNao(LayoutStyle style)
    {
        var options = Options(style, 60, 48, 1);
        for (var seed = 1; seed <= 10; seed++)
        {
            var a = SketchGenerator.Generate(seed, options);
            var b = SketchGenerator.Generate(seed, options);
            Assert.Equal(a.Sketch.ToJson(), b.Sketch.ToJson());
            Assert.NotEqual(a.Sketch.ToJson(), SketchGenerator.Generate(seed + 100, options).Sketch.ToJson());
        }
    }

    [Theory]
    [InlineData(LayoutStyle.Dungeon)]
    [InlineData(LayoutStyle.Temple)]
    [InlineData(LayoutStyle.Building)]
    public void MudarObjetosNaoMudaAsSalasEZeroPorCentoNaoPoeNada(LayoutStyle style)
    {
        for (var seed = 1; seed <= 15; seed++)
        {
            var full = SketchGenerator.Generate(seed, Options(style, 60, 40, seed));
            var calm = SketchGenerator.Generate(seed, Options(style, 60, 40, seed) with
            {
                TrapChance = 0, RoomTrapChance = 0, TreasureChance = 0,
            });
            var noKinds = SketchGenerator.Generate(seed, Options(style, 60, 40, seed) with { TrapKinds = [] });

            Assert.Equal(Shapes(full.Sketch), Shapes(calm.Sketch));
            Assert.Equal(Shapes(full.Sketch), Shapes(noKinds.Sketch));
            Assert.DoesNotContain(calm.Sketch.Items, i => i.Type is Tile.Trap or Tile.Treasure);
            Assert.DoesNotContain(noKinds.Sketch.Items, i => i.Type == Tile.Trap);
        }
    }

    [Fact]
    public void BausVaoMaisParaSalasSemSaida()
    {
        int chestRooms = 0, chestDeadEnds = 0, rooms = 0, deadEnds = 0;
        for (var seed = 1; seed <= 150; seed++)
        {
            var style = seed % 2 == 0 ? LayoutStyle.Dungeon : LayoutStyle.Crypt;
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions { Style = style });
            var raster = new Raster(map.Sketch);
            var chests = map.Sketch.Items.Where(i => i.Type == Tile.Treasure).ToList();
            foreach (var room in RealRooms(map).Where(r => r.Id != map.EntranceRoom))
            {
                var dead = raster.Openings(room) <= 1;
                rooms++;
                if (dead) deadEnds++;
                if (!chests.Any(c => InRoom(room, c.X, c.Y))) continue;
                chestRooms++;
                if (dead) chestDeadEnds++;
            }
        }
        Assert.True(chestDeadEnds / (double)chestRooms > 1.3 * deadEnds / rooms,
            $"{chestDeadEnds}/{chestRooms} contra {deadEnds}/{rooms}");
    }

    [Theory]
    [InlineData(LayoutStyle.Dungeon)]
    [InlineData(LayoutStyle.Cave)]
    [InlineData(LayoutStyle.Crypt)]
    [InlineData(LayoutStyle.Temple)]
    [InlineData(LayoutStyle.Fortress)]
    [InlineData(LayoutStyle.Building)]
    [InlineData(LayoutStyle.Ruins)]
    public void BestasEEscadasFicamEncostadasNaParede(LayoutStyle style)
    {
        for (var seed = 1; seed <= 12; seed++)
        {
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
            {
                Width = 30 + seed * 4, Height = 24 + seed * 3, Style = style, TrapKinds = ["Besta"],
                TrapChance = 0.06, RoomTrapChance = 0.6,
            });
            foreach (var item in map.Sketch.Items.Where(
                         i => i.TrapKind == "Besta" || i.Type is Tile.Entrance or Tile.Exit))
                Assert.True(map.Sketch.Map.DistanceToWall(new Vec2(item.X, item.Y), 20) <= 0.75,
                    $"{style} semente {seed}: {item.Type} longe da parede em ({item.X}, {item.Y})");
        }
    }

    [Theory]
    [InlineData(100, 1500)] // a meta é 1 s; a folga cobre máquinas lentas
    [InlineData(200, 5000)]
    public void GeraDepressa(int side, int limit)
    {
        SketchGenerator.Generate(0, new SketchGeneratorOptions { Width = 40, Height = 40 }); // aquece o JIT
        foreach (var style in Styles)
        {
            var watch = Stopwatch.StartNew();
            var map = SketchGenerator.Generate(7, new SketchGeneratorOptions
            {
                Width = side, Height = side, Style = style, TrapKinds = AllTraps, RoomTrapChance = 0.4,
            });
            _ = map.Sketch.Geometry;
            Assert.True(watch.ElapsedMilliseconds < limit, $"{style} {side}x{side}: {watch.ElapsedMilliseconds} ms");
        }
    }

    /// <summary>
    /// Rabiscar e apagar por cima de mapas gerados (cavernas, círculos) não pode quebrar a união de
    /// formas do Skia: com o recorte na borda só no fim, isso acontecia algumas vezes a cada mil traços.
    /// </summary>
    [Fact]
    public void RabiscarPorCimaDeMapasGeradosNaoQuebraAUniao()
    {
        var rng = new Random(99);
        foreach (var style in Styles)
            for (var seed = 1; seed <= 15; seed++)
            {
                int w = seed % 5 == 0 ? 120 : 40, h = seed % 5 == 0 ? 100 : 30;
                var sketch = SketchGenerator.Generate(seed, new SketchGeneratorOptions { Width = w, Height = h, Style = style })
                    .Sketch.Clone();
                for (var k = 0; k < 12; k++)
                {
                    var from = new StrokePoint(rng.NextDouble() * w, rng.NextDouble() * h);
                    var to = new StrokePoint(from.X + rng.NextDouble() * 14 - 7, from.Y + rng.NextDouble() * 14 - 7);
                    var kind = rng.Next(3);
                    if (kind == 0)
                        sketch.Draw(Enumerable.Range(0, 30).Select(i => new StrokePoint(
                            from.X + 3.5 * Math.Cos(i * 0.22) + rng.NextDouble() * 0.3,
                            from.Y + 3 * Math.Sin(i * 0.22) + rng.NextDouble() * 0.3)).ToList());
                    else if (kind == 1)
                        sketch.Draw([from, new((from.X + to.X) / 2 + 1, (from.Y + to.Y) / 2), to], rng.Next(1, 4));
                    else sketch.Erase([from, to], rng.Next(1, 4));
                    Assert.NotNull(sketch.FloorContours());
                }
            }
    }

    /// <summary>A união em blocos dá o mesmo chão que somar forma por forma, com apagadas no meio.</summary>
    [Fact]
    public void UniaoEmBlocosRespeitaAOrdemDasApagadas()
    {
        var rng = new Random(5);
        for (var round = 0; round < 25; round++)
        {
            var sketch = new FreeSketch(40, 30);
            var steps = new List<(bool Cut, SketchShape Shape)>();
            for (var k = 0; k < 18; k++)
            {
                double x = rng.Next(0, 34), y = rng.Next(0, 24), w = rng.Next(2, 8), h = rng.Next(2, 8);
                var kind = (ShapeKind)new[] { (int)ShapeKind.Room, (int)ShapeKind.CorridorArea, (int)ShapeKind.Rock }[rng.Next(3)];
                var shape = new SketchShape(kind, [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)]);
                sketch.Add(shape);
                steps.Add((kind == ShapeKind.Rock, shape));
            }
            // Modelo por pontos: no meio de cada quarto de quadrado, aplica as formas na ordem.
            for (var py = 0.125; py < 30; py += 0.25)
                for (var px = 0.125; px < 40; px += 0.25)
                {
                    var floor = false;
                    foreach (var (cut, shape) in steps)
                        if (Inside(shape.Points.Select(p => new Vec2(p.X, p.Y)).ToArray(), px, py)) floor = !cut;
                    var expected = floor && px > 1 && px < 39 && py > 1 && py < 29;
                    Assert.Equal(expected, sketch.IsFloor(px, py));
                }
        }
    }

    [Theory]
    [InlineData(LayoutStyle.Cave, 63, 53, 123218)]  // escada presa num canto agudo
    [InlineData(LayoutStyle.Cave, 80, 80, 1016)]    // barreira trancava a escada de saída
    public void CasosQueJaFalharam(LayoutStyle style, int w, int h, int seed)
    {
        var options = Options(style, w, h, seed);

        var problems = Check(SketchGenerator.Generate(seed, options), options);

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public void UmCorredorCurtoNaoLevaDuasPortas()
    {
        for (var seed = 1; seed <= 80; seed++)
        {
            var style = seed % 2 == 0 ? LayoutStyle.Dungeon : LayoutStyle.Ruins;
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions { Style = style, Width = 50, Height = 40 });
            var doors = map.Sketch.Items.Where(i => i.Type == Tile.Door).ToList();
            foreach (var link in map.Layout.Doorways.Where(d => d.Link >= 0).GroupBy(d => d.Link))
            {
                var ends = link.ToList();
                if (ends.Count != 2 || Vec2.Distance(ends[0].At, ends[1].At) >= 10) continue;
                var used = ends.Count(d => doors.Any(i => Vec2.Distance(new Vec2(i.X, i.Y), d.At) < 0.01));
                Assert.True(used <= 1, $"{style} semente {seed}: duas portas num corredor curto");
            }
        }
    }

    [Theory]
    [InlineData(LayoutStyle.Dungeon)]
    [InlineData(LayoutStyle.Cave)]
    [InlineData(LayoutStyle.Crypt)]
    [InlineData(LayoutStyle.Temple)]
    [InlineData(LayoutStyle.Fortress)]
    [InlineData(LayoutStyle.Building)]
    [InlineData(LayoutStyle.Ruins)]
    public void OsTiposMarcadosAparecemNoMapa(LayoutStyle style)
    {
        string[] kinds = ["Lava", "Barra com espinhos", "Besta", "Teia de aranha", "Runa mágica", "Armadilha de caça"];
        var seen = 0.0;
        for (var seed = 1; seed <= 20; seed++)
        {
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
            {
                Width = 70, Height = 56, Style = style, TrapKinds = kinds, RoomTrapChance = 0.6, TrapChance = 0.04,
            });
            seen += map.Sketch.Items.Where(i => i.Type == Tile.Trap).Select(i => i.TrapKind).Distinct().Count();
        }
        Assert.True(seen / 20 >= 4.5, $"{style}: em média só {seen / 20:0.0} dos 6 tipos por mapa");
    }

    [Theory]
    [InlineData(LayoutStyle.Dungeon)]
    [InlineData(LayoutStyle.Cave)]
    [InlineData(LayoutStyle.Crypt)]
    [InlineData(LayoutStyle.Temple)]
    [InlineData(LayoutStyle.Fortress)]
    [InlineData(LayoutStyle.Building)]
    [InlineData(LayoutStyle.Ruins)]
    public void FormasSaoExatasCorredoresSaoRiscosESemPortaAutomatica(LayoutStyle style)
    {
        for (var seed = 1; seed <= 8; seed++)
        {
            var sketch = SketchGenerator.Generate(seed, new SketchGeneratorOptions { Style = style }).Sketch;

            Assert.All(sketch.Shapes, s => Assert.True(s.Exact));
            if (style != LayoutStyle.Cave)
                Assert.Contains(sketch.Shapes, s => s.Kind == ShapeKind.Corridor);
            Assert.Empty(DrawingRenderer.AutomaticDoorSpots(sketch));
            var reopened = FreeSketch.FromJson(sketch.ToJson());
            Assert.Equal(sketch.ToJson(), reopened.ToJson());
        }
    }

    [Fact]
    public void TemploTemColunasDeRochaSimetricas()
    {
        var total = 0;
        for (var seed = 1; seed <= 12; seed++)
        {
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
            {
                Style = LayoutStyle.Temple, Width = 40, Height = 56,
            });
            var columns = map.Sketch.Shapes.Where(s => s.Kind == ShapeKind.Rock)
                .Select(s => (X: s.Points.Average(p => p.X), Y: s.Points.Average(p => p.Y))).ToList();
            total += columns.Count;
            foreach (var (x, y) in columns) // mapa em pé: o eixo do templo é vertical, no meio
                Assert.Contains(columns, c => Math.Abs(c.X - (40 - x)) < 0.01 && Math.Abs(c.Y - y) < 0.01);
        }
        Assert.True(total >= 24, $"poucas colunas: {total}");
    }

    [Theory]
    [InlineData(LayoutStyle.Dungeon)]
    [InlineData(LayoutStyle.Cave)]
    [InlineData(LayoutStyle.Crypt)]
    [InlineData(LayoutStyle.Temple)]
    [InlineData(LayoutStyle.Fortress)]
    [InlineData(LayoutStyle.Building)]
    [InlineData(LayoutStyle.Ruins)]
    public void RabiscarNumCantoNaoMexeNasParedesLonge(LayoutStyle style)
    {
        for (var seed = 1; seed <= 6; seed++)
        {
            var sketch = SketchGenerator.Generate(seed, new SketchGeneratorOptions { Width = 72, Height = 56, Style = style })
                .Sketch;
            var before = new Raster(sketch);
            var edited = sketch.Clone();
            edited.Draw([new(6, 6), new(11, 8), new(14, 13)], 2);
            var after = new Raster(edited);

            var changed = 0;
            for (var y = 0.125; y < 56; y += 0.25)
                for (var x = 0.125; x < 72; x += 0.25)
                    if ((x > 24 || y > 23) && before.Floor(x, y) != after.Floor(x, y)) changed++;
            Assert.True(changed <= 4, $"{style} semente {seed}: {changed / 16.0:0.0} quadrados mudaram longe do traço");
        }
    }

    // ---------- Móveis ----------

    public static IEnumerable<object[]> Furnished =>
        from style in Styles
        from seed in new[] { 3, 17, 40 }
        select new object[] { style, seed };

    private static (int W, int H) FurnishedSize(LayoutStyle style, int seed) => style switch
    {
        LayoutStyle.Temple => (36 + seed % 5, 52),
        LayoutStyle.Fortress => (48, 42 + seed % 4),
        LayoutStyle.Building => (30 + seed % 3, 40),
        _ => (44 + seed % 5, 34),
    };

    /// <summary>
    /// Ligar os móveis não muda nada do mapa (salas e objetos iguais), o mobiliador não falha nem
    /// precisa tirar nada para abrir caminho, e o mapa mobiliado continua jogável pelo oráculo.
    /// </summary>
    [Theory]
    [MemberData(nameof(Furnished))]
    public void MoveisEntramPorUltimoSemMudarOMapaNemFecharCaminhos(LayoutStyle style, int seed)
    {
        var (w, h) = FurnishedSize(style, seed);
        var options = Options(style, w, h, seed);

        var plain = SketchGenerator.Generate(seed, options);
        var furnished = SketchGenerator.Generate(seed, options with { Furnish = true });

        Assert.Equal(Shapes(plain.Sketch), Shapes(furnished.Sketch));
        Assert.Equal(plain.Sketch.Items, furnished.Sketch.Items.Where(i => i.Type != Tile.Decor));
        var decor = furnished.Sketch.Items.Count(i => i.Type == Tile.Decor);
        Assert.True(decor >= 10, $"só {decor} móveis"); // um mapa pequeno com áreas enormes vira um salão só
        Assert.Equal(furnished.Sketch.ToJson(), SketchGenerator.Generate(seed, options with { Furnish = true }).Sketch.ToJson());

        // O mesmo que o gerador fez, olhando o relatório do mobiliador.
        var copy = plain.Sketch.Clone();
        var report = Furnisher.Run(copy, seed, GenFurnishing.Hints(plain.Layout, plain.EntranceRoom, plain.ExitRoom));
        Assert.Empty(report.Errors);
        Assert.Equal(0, report.RemovedForPath);
        Assert.Equal(furnished.Sketch.ToJson(), copy.ToJson());

        var problems = Check(furnished, options);
        problems.AddRange(FurnitureOracle.Check(furnished.Sketch, seed));
        Assert.True(problems.Count == 0, $"{style} {w}x{h} semente {seed}: {string.Join("; ", problems.Take(12))}");
    }

    /// <summary>Cada formato ganha os móveis que dizem para que servem as salas.</summary>
    [Theory]
    [InlineData(LayoutStyle.Temple, "altar|pew|brazier")]
    [InlineData(LayoutStyle.Building, "bed|table|barrel")]
    [InlineData(LayoutStyle.Fortress, "bed|weapon-rack|throne")]
    [InlineData(LayoutStyle.Crypt, "sarcophagus|urn|skulls")]
    [InlineData(LayoutStyle.Cave, "stalagmite|mushrooms|campfire")]
    [InlineData(LayoutStyle.Dungeon, "barrel|bed|bookcase")]
    [InlineData(LayoutStyle.Ruins, "cobweb|rubble|pebbles")]
    public void CadaFormatoGanhaOsSeusMoveis(LayoutStyle style, string expected)
    {
        var seen = new Dictionary<string, int>();
        var maps = 0;
        for (var seed = 1; seed <= 6; seed++)
        {
            var (w, h) = FurnishedSize(style, seed);
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions { Style = style, Width = w, Height = h, Furnish = true });
            maps++;
            foreach (var group in map.Sketch.Items.Where(i => i.Type == Tile.Decor).GroupBy(i => i.Prop!))
                seen[group.Key] = seen.GetValueOrDefault(group.Key) + group.Count();
        }

        foreach (var family in expected.Split('|'))
            Assert.True(seen.Where(s => s.Key.StartsWith(family)).Sum(s => s.Value) >= maps / 2,
                $"{style}: faltou {family}: {string.Join(", ", seen.OrderByDescending(s => s.Value).Take(15))}");
        // Cavernas são naturais: nada de móveis de casa nem tochas na parede.
        if (style == LayoutStyle.Cave)
            Assert.DoesNotContain(seen.Keys, k => k is "bed" or "table" or "wall-torch" or "sconce" or "bookcase" or "wardrobe");
    }

    /// <summary>
    /// Num templo, o santuário é planejado aos pares: o altar fica no eixo, com tudo o que é par
    /// espelhado dos dois lados dele.
    /// </summary>
    [Fact]
    public void SantuarioDoTemploEhSimetrico()
    {
        var checkedMaps = 0;
        for (var seed = 1; seed <= 10; seed++)
        {
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
            {
                Style = LayoutStyle.Temple, Width = 40, Height = 56, TrapKinds = [], TreasureChance = 0, Furnish = true,
            });
            var sanctum = map.Layout.Rooms.FirstOrDefault(r => r.Role == RoomRole.Sanctum);
            if (sanctum is null) continue;
            var inside = map.Sketch.Items.Where(i => i.Type == Tile.Decor && InRoom(sanctum, i.X, i.Y)).ToList();
            var altar = inside.FirstOrDefault(i => i.Prop == "altar");
            if (altar is null) continue;
            checkedMaps++;
            Assert.Equal(20, altar.X, 1); // o eixo vertical no meio do mapa em pé
            foreach (var item in inside.Where(i => i.Prop is "brazier-large" or "brazier" or "pew" or "statue" or "candles"))
                Assert.True(inside.Any(o => o.Prop == item.Prop && Math.Abs(o.X - (40 - item.X)) < 0.05 && Math.Abs(o.Y - item.Y) < 0.05),
                    $"semente {seed}: {item.Prop} em ({item.X}, {item.Y}) sem o par");
        }
        Assert.True(checkedMaps >= 6, $"só {checkedMaps} santuários com altar");
    }

    [Fact]
    public void MobiliarMapasGrandesEhRapido()
    {
        SketchGenerator.Generate(0, new SketchGeneratorOptions { Width = 40, Height = 40, Furnish = true }); // aquece o JIT
        foreach (var style in new[] { LayoutStyle.Dungeon, LayoutStyle.Fortress, LayoutStyle.Cave })
        {
            var watch = Stopwatch.StartNew();
            var map = SketchGenerator.Generate(7, new SketchGeneratorOptions
            {
                Width = 200, Height = 200, Style = style, TrapKinds = AllTraps, RoomTrapChance = 0.4, Furnish = true,
            });
            _ = map.Sketch.Geometry;
            Assert.True(watch.ElapsedMilliseconds < 12000, $"{style}: {watch.ElapsedMilliseconds} ms");
        }
    }

    // ---------- Oráculo ----------

    private static string Shapes(FreeSketch sketch) => string.Join("|",
        sketch.Shapes.Select(s => s.Kind + ":" + string.Join(";", s.Points.Select(p => $"{p.X},{p.Y}"))));

    private static IEnumerable<GenRoom> RealRooms(GeneratedMap map) =>
        map.Layout.Rooms.Where(r => !r.IsJunction && !r.Outdoor && r.Parts.Count > 0);

    private static bool InRoom(GenRoom room, double x, double y) =>
        room.Parts.Any(p => Inside(p, x, y));

    private static bool Inside(Vec2[] polygon, double x, double y)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            if (polygon[i].Y > y != polygon[j].Y > y &&
                x < (polygon[j].X - polygon[i].X) * (y - polygon[i].Y) / (polygon[j].Y - polygon[i].Y) + polygon[i].X)
                inside = !inside;
        return inside;
    }

    private static List<string> Check(GeneratedMap map, SketchGeneratorOptions o)
    {
        var problems = new List<string>();
        var sketch = map.Sketch;
        int w = o.Width, h = o.Height;
        if (sketch.Width != w || sketch.Height != h) problems.Add("tamanho");
        if (sketch.Shapes.Any(s => s.Points.Any(p => p.X < 0.49 || p.Y < 0.49 || p.X > w - 0.49 || p.Y > h - 0.49)))
            problems.Add("forma fora do mapa");
        // Os móveis (Furnish) entram depois, além dos objetos planejados.
        if (sketch.Items.Count(i => i.Type != Tile.Decor) != map.PlannedItems.Count)
            problems.Add("objetos sumiram ao colocar");
        if (sketch.Items.Count(i => i.Type == Tile.Entrance) != 1 || sketch.Items.Count(i => i.Type == Tile.Exit) != 1)
            problems.Add("entrada/saída");
        if (sketch.Items.Any(i => !sketch.IsFloor(i.X, i.Y))) problems.Add("objeto fora do chão");
        if (!o.Doors && sketch.Items.Any(i => i.Type == Tile.Door)) problems.Add("porta com portas desligadas");
        if (sketch.Items.Any(i => i.Type == Tile.Trap && !o.TrapKinds.Contains(i.TrapKind))) problems.Add("tipo não marcado");

        var raster = new Raster(sketch);
        if (raster.Components() != 1) problems.Add("chão em pedaços");
        if (raster.ThinWalls() > (map.Layout.Style == LayoutStyle.Ruins ? 4 : 0)) problems.Add("paredes finas demais");

        var entrance = sketch.Items.First(i => i.Type == Tile.Entrance);
        var exit = sketch.Items.First(i => i.Type == Tile.Exit);
        var open = raster.Reach(entrance.X, entrance.Y, null);
        var blocked = Blocked(map, sketch.Items);
        // A grade de guarda é um portão que o grupo abre: sem ela, até a sala guardada se alcança, e nada
        // além dela fica atrás de um portão.
        var gateOpen = Blocked(map, sketch.Items.Where(i => !IsGuardGrate(map, i)));
        var opened = raster.Reach(entrance.X, entrance.Y, gateOpen);
        foreach (var room in RealRooms(map))
            if (raster.Touches(room, open, null) && !raster.Touches(room, opened, gateOpen))
                problems.Add($"sala {room.Id} ({room.Role}) fechada mesmo abrindo a grade de guarda");
        if (!opened[raster.Sub(exit.X, exit.Y)]) problems.Add("saída bloqueada mesmo abrindo a grade de guarda");
        var closed = raster.Reach(entrance.X, entrance.Y, blocked);
        foreach (var room in RealRooms(map))
        {
            if (!raster.Touches(room, open, null)) problems.Add($"sala {room.Id} inalcançável");
            else if (!map.GuardedRooms.Contains(room.Id) && !raster.Touches(room, closed, blocked))
                problems.Add($"armadilhas isolam a sala {room.Id} ({room.Role})");
        }
        if (!closed[raster.Sub(exit.X, exit.Y)] && !map.GuardedRooms.Contains(map.ExitRoom)) problems.Add("saída bloqueada");

        var entranceRoom = map.Layout.Rooms[map.EntranceRoom];
        if (!entranceRoom.IsJunction &&
            sketch.Items.Any(i => i.Type == Tile.Trap && InRoom(entranceRoom, i.X, i.Y) &&
                                  !RealRooms(map).Any(r => r.Id != entranceRoom.Id && InRoom(r, i.X, i.Y))))
            problems.Add("armadilha na sala da entrada");

        foreach (var door in sketch.Items.Where(i => i.Type == Tile.Door))
        {
            var a = (door.Angle ?? 0) * Math.PI / 180;
            double bx = Math.Cos(a), by = Math.Sin(a), ax = -by, ay = bx;
            if (!raster.Floor(door.X + ax * 0.35, door.Y + ay * 0.35) || !raster.Floor(door.X - ax * 0.35, door.Y - ay * 0.35))
                problems.Add($"porta sem passagem ({door.X},{door.Y})");
            // De parede a parede: andando ao longo da barra, a rocha aparece dos dois lados em até 3 quadrados.
            var span = 0.0;
            foreach (var s in new[] { 1, -1 })
            {
                var k = 0.0;
                while (k < 3 && (raster.Floor(door.X + bx * s * k + ax * 0.2, door.Y + by * s * k + ay * 0.2) &&
                                 raster.Floor(door.X + bx * s * k - ax * 0.2, door.Y + by * s * k - ay * 0.2)))
                    k += 0.1;
                span += k;
                if (k >= 3) problems.Add($"porta solta ({door.X},{door.Y})");
            }
            if (span < 0.8) problems.Add($"porta estreita demais ({door.X},{door.Y})");
        }
        return problems;
    }

    private static bool InAnyRoom(GeneratedMap map, double x, double y) => RealRooms(map).Any(r => InRoom(r, x, y));

    /// <summary>Os quadrados que as armadilhas fecham; a guilhotina fecha o corredor de parede a parede.</summary>
    private static HashSet<(int, int)> Blocked(GeneratedMap map, IEnumerable<SketchItem> items)
    {
        var blocked = new HashSet<(int, int)>();
        foreach (var i in items.Where(i => i.Type == Tile.Trap && Blocking.Contains(i.TrapKind!)))
        {
            int x = (int)Math.Floor(i.X), y = (int)Math.Floor(i.Y);
            blocked.Add((x, y));
            if (i.TrapKind != "Guilhotina" || InAnyRoom(map, i.X, i.Y)) continue;
            foreach (var (dx, dy) in new[] { (1, 0), (0, 1) })
            {
                var run = new List<(int, int)>();
                foreach (var side in new[] { 1, -1 })
                    for (var k = 1; k <= 3 && map.Sketch.IsFloor(x + dx * side * k + 0.5, y + dy * side * k + 0.5); k++)
                        run.Add((x + dx * side * k, y + dy * side * k));
                if (run.Count <= 2) blocked.UnionWith(run);
            }
        }
        return blocked;
    }

    private static bool IsGuardGrate(GeneratedMap map, SketchItem item) =>
        item.Type == Tile.Trap && item.Stroke is not null &&
        map.Layout.Doorways.Any(d => map.GuardedRooms.Contains(d.Room) &&
            Vec2.Distance(d.At + d.Out * 0.6, new Vec2(item.X, item.Y)) <= (d.Width - 1) / 2 + 0.01);

    // ---------- Regressões da revisão ----------

    [Theory]
    [InlineData(LayoutStyle.Dungeon)]
    [InlineData(LayoutStyle.Cave)]
    [InlineData(LayoutStyle.Crypt)]
    [InlineData(LayoutStyle.Temple)]
    [InlineData(LayoutStyle.Fortress)]
    [InlineData(LayoutStyle.Building)]
    [InlineData(LayoutStyle.Ruins)]
    public void GuilhotinasEFossosComEscadaNaoCortamOMapaNemTapamVaos(LayoutStyle style)
    {
        var seen = 0;
        for (var seed = 1; seed <= 25; seed++)
        {
            var options = new SketchGeneratorOptions
            {
                Width = 30 + seed % 3 * 10, Height = 30 + seed % 2 * 10, Style = style,
                TrapKinds = ["Guilhotina", "Fosso com escada", "Espinhos", "Fosso aberto (madeira)", "Barra com espinhos", "Teia de aranha"],
                TrapChance = 0.12, RoomTrapChance = 0.5,
            };
            var map = SketchGenerator.Generate(seed, options);

            var problems = Check(map, options);
            Assert.True(problems.Count == 0, $"{style} semente {seed}: {string.Join("; ", problems)}");
            // Nos corredores, longe dos vãos: um buraco ali inutiliza a passagem mesmo com outro caminho.
            foreach (var item in map.Sketch.Items.Where(
                         i => i.TrapKind is "Guilhotina" or "Fosso com escada" or "Espinhos" or "Fosso aberto (madeira)"))
            {
                seen++;
                if (InAnyRoom(map, item.X, item.Y)) continue;
                Assert.All(map.Layout.Doorways, d => Assert.True(Vec2.Distance(d.At, new Vec2(item.X, item.Y)) >= 2,
                    $"{style} semente {seed}: {item.TrapKind} em ({item.X}, {item.Y}) junto do vão em {d.At}"));
            }
        }
        Assert.True(seen >= 25, $"só {seen} guilhotinas e fossos em 25 mapas");
    }

    private static SketchGeneratorOptions Tavern(int w, int h) => new()
    {
        Width = w, Height = h, Style = LayoutStyle.Building, TreasureChance = 0, TrapChance = 0.1,
    };

    [Theory]
    [InlineData(30, 40)]
    [InlineData(60, 40)]
    [InlineData(40, 30)]
    [InlineData(30, 20)]
    public void NaTavernaAEscadaDeEntradaEncostaNaPontaDoSalao(int w, int h)
    {
        for (var seed = 1; seed <= 60; seed++)
        {
            var map = SketchGenerator.Generate(seed, Tavern(w, h));
            var hall = map.Layout.Rooms[map.EntranceRoom];
            if (hall.Shape != "corredor") continue;
            var stairs = map.Sketch.Items.Single(i => i.Type == Tile.Entrance);
            var b = hall.Bounds;
            var gap = b.W >= b.H ? Math.Min(stairs.X - b.X0, b.X1 - stairs.X) : Math.Min(stairs.Y - b.Y0, b.Y1 - stairs.Y);
            Assert.True(gap <= 1.0, $"semente {seed}: escada solta a {gap:0.0} da ponta do salão");
        }
    }

    [Theory]
    [InlineData(30, 40)]
    [InlineData(60, 40)]
    [InlineData(40, 30)]
    [InlineData(30, 20)]
    public void TavernaTemCozinhaENinguemPassaPorQuartoNemSaiPorUm(int w, int h)
    {
        for (var seed = 1; seed <= 60; seed++)
        {
            var map = SketchGenerator.Generate(seed, Tavern(w, h));
            var rooms = map.Layout.Rooms;

            var common = rooms.Single(r => r.Role == RoomRole.CommonRoom);
            var kitchen = rooms.SingleOrDefault(r => r.Role == RoomRole.Kitchen);
            Assert.True(kitchen is not null, $"semente {seed}: sem cozinha");
            Assert.Contains(map.Layout.Corridors,
                c => c.A == common.Id && c.B == kitchen.Id || c.A == kitchen.Id && c.B == common.Id);
            Assert.NotEqual(RoomRole.Bedroom, rooms[map.ExitRoom].Role);

            int Reached(int without)
            {
                var found = new HashSet<int> { map.EntranceRoom };
                var queue = new Queue<int>(found);
                while (queue.TryDequeue(out var id))
                    foreach (var c in map.Layout.Corridors)
                    {
                        var next = c.A == id ? c.B : c.B == id ? c.A : -1;
                        if (next >= 0 && next != without && found.Add(next)) queue.Enqueue(next);
                    }
                return found.Count;
            }
            var all = Reached(-1);
            foreach (var bedroom in rooms.Where(r => r.Role == RoomRole.Bedroom))
                Assert.True(Reached(bedroom.Id) == all - 1, $"semente {seed}: passa-se pelo quarto {bedroom.Id}");
        }
    }

    [Fact]
    public void NaoHaPocaEmLugarDeMorar()
    {
        string[] pools = ["Lava", "Espinhos", "Fosso aberto (madeira)"];
        for (var seed = 1; seed <= 40; seed++)
        {
            var map = SketchGenerator.Generate(seed,
                Tavern(30, 40) with { TrapKinds = [.. pools, "Besta"], RoomTrapChance = 0.8 });
            foreach (var room in map.Layout.Rooms.Where(r =>
                         r.Role is RoomRole.Bedroom or RoomRole.CommonRoom or RoomRole.Kitchen or RoomRole.Study))
                Assert.DoesNotContain(map.Sketch.Items, i => pools.Contains(i.TrapKind) && InRoom(room, i.X, i.Y));
        }
    }

    [Fact]
    public void AGradeDeGuardaFechaDeParedeAParede()
    {
        var guarded = 0;
        for (var seed = 1; seed <= 400; seed++)
        {
            var options = new SketchGeneratorOptions
            {
                Width = 30, Height = 40, Style = seed % 2 == 0 ? LayoutStyle.Crypt : LayoutStyle.Dungeon,
                TrapKinds = ["Barra com espinhos"], RoomTrapChance = 0.6, TreasureChance = 0.6,
            };
            var map = SketchGenerator.Generate(seed, options);
            if (map.GuardedRooms.Count == 0) continue;
            var raster = new Raster(map.Sketch);
            var entrance = map.Sketch.Items.First(i => i.Type == Tile.Entrance);
            var grates = map.Sketch.Items.Where(i => IsGuardGrate(map, i)).ToList();
            foreach (var id in map.GuardedRooms)
            {
                guarded++;
                var door = map.Layout.Doorways.First(d => d.Room == id &&
                    grates.Any(g => Vec2.Distance(d.At + d.Out * 0.6, new Vec2(g.X, g.Y)) <= 0.51));
                var middle = door.At + door.Out * 0.6;
                var side = new Vec2(-door.Out.Y, door.Out.X);
                foreach (var s in new[] { 1.0, -1.0 })
                {
                    var beyond = middle + side * (s * (door.Width / 2 + 0.3));
                    Assert.False(raster.Floor(beyond.X, beyond.Y), $"semente {seed}: dá para contornar a grade da sala {id}");
                }
                var closed = Blocked(map, grates);
                var reach = raster.Reach(entrance.X, entrance.Y, closed);
                Assert.False(raster.Touches(map.Layout.Rooms[id], reach, closed),
                    $"semente {seed}: a grade não fecha a sala {id}");
            }
            var problems = Check(map, options);
            Assert.True(problems.Count == 0, $"semente {seed}: {string.Join("; ", problems)}");
        }
        Assert.True(guarded >= 5, $"só {guarded} salas guardadas");
    }

    [Fact]
    public void NoTemploAsPortasSaoEspelhadas()
    {
        var doorsSeen = 0;
        foreach (var (w, h) in new[] { (30, 20), (30, 40), (40, 30), (60, 40) })
            for (var seed = 1; seed <= 30; seed++)
            {
                var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
                {
                    Width = w, Height = h, Style = LayoutStyle.Temple, TrapKinds = AllTraps,
                });
                if (map.Layout.Style != LayoutStyle.Temple) continue;
                var vertical = Math.Abs(map.Layout.Axis!.Value.Y) > 0;
                var doors = map.Sketch.Items.Where(i => i.Type == Tile.Door).ToList();
                doorsSeen += doors.Count;
                foreach (var door in doors)
                {
                    double x = vertical ? w - door.X : door.X, y = vertical ? door.Y : h - door.Y;
                    // Só o tesouro pode ter porta sem par (quando o lado espelhado não comporta uma).
                    var treasury = map.Layout.Doorways.Any(d => map.Layout.Rooms[d.Room].Role == RoomRole.Treasury &&
                                                                Vec2.Distance(d.At, new Vec2(door.X, door.Y)) < 0.1);
                    Assert.True(treasury || doors.Any(o => Math.Abs(o.X - x) < 0.3 && Math.Abs(o.Y - y) < 0.3),
                        $"{w}x{h} semente {seed}: porta em ({door.X}, {door.Y}) sem o par");
                }
            }
        Assert.True(doorsSeen > 100, $"só {doorsSeen} portas");
    }

    [Theory]
    [InlineData(30, 20)]
    [InlineData(30, 40)]
    [InlineData(40, 30)]
    [InlineData(60, 40)]
    public void NasCatacumbasNenhumCorredorCompridoTerminaEmNada(int w, int h)
    {
        for (var seed = 1; seed <= 60; seed++)
        {
            var map = SketchGenerator.Generate(seed,
                new SketchGeneratorOptions { Width = w, Height = h, Style = LayoutStyle.Crypt });
            if (map.Layout.Style != LayoutStyle.Crypt) continue;
            bool Floor(int x, int y) => map.Sketch.IsFloor(x + 0.5, y + 0.5);
            bool Room(int x, int y) => InAnyRoom(map, x + 0.5, y + 0.5);
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (!Floor(x, y) || Room(x, y)) continue;
                    var ways = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }
                        .Where(d => Floor(x + d.Item1, y + d.Item2)).ToList();
                    if (ways.Count != 1) continue;
                    // Da ponta para trás, em linha reta, enquanto não há saída para os lados.
                    var (dx, dy) = ways[0];
                    var bare = 1;
                    while (Floor(x + dx * bare, y + dy * bare) && !Room(x + dx * bare, y + dy * bare) &&
                           !Floor(x + dx * bare - dy, y + dy * bare + dx) && !Floor(x + dx * bare + dy, y + dy * bare - dx))
                        bare++;
                    Assert.True(bare < 3, $"{w}x{h} semente {seed}: corredor sem saída de {bare} quadrados em ({x}, {y})");
                }
        }
    }

    [Fact]
    public void ARunaDeSalaNaoPassaPorBaixoDasEscadas()
    {
        for (var seed = 1; seed <= 120; seed++)
        {
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
            {
                Width = 30, Height = 40, Style = Styles[seed % Styles.Length], TrapKinds = ["Runa mágica"],
                RoomTrapChance = 1, TrapChance = 0,
            });
            var stairs = map.Sketch.Items.Where(i => i.Type is Tile.Entrance or Tile.Exit).ToList();
            foreach (var rune in map.Sketch.Items.Where(i => i.TrapKind == "Runa mágica"))
                Assert.All(stairs, s => Assert.True(
                    Vec2.Distance(new Vec2(s.X, s.Y), new Vec2(rune.X, rune.Y)) >= 1.25,
                    $"semente {seed}: runa em ({rune.X}, {rune.Y}) debaixo da escada"));
        }
    }

    /// <summary>O chão do desenho pronto, 4 pontos por quadrado, como o Skia pinta.</summary>
    [Fact]
    public void OCirculoGrandeDeUmaSalaGeradaViraUmaMarcaSo()
    {
        var large = 0;
        for (var seed = 1; seed <= 60; seed++)
        {
            var map = SketchGenerator.Generate(seed, new SketchGeneratorOptions
            {
                Width = 40, Height = 40, Style = LayoutStyle.Temple, TrapKinds = ["Runa mágica"],
                AreaSize = 14, RoomTrapChance = 1,
            });
            var layout = PlacementEngine.Arrange(map.Sketch, new PlacementOptions { Seed = seed });
            var runes = layout.Pieces.OfType<MarkPiece>().ToList();
            large += runes.Count(r => r.Diameter >= 3.5);
            // Nunca uma fileira de círculos sobrepostos no lugar do círculo grande.
            foreach (var a in runes)
                foreach (var b in runes.Where(b => b != a))
                    Assert.True(
                        Vec2.Distance(a.Center, b.Center) >= (a.Diameter + b.Diameter) / 2 - 0.15,
                        $"Semente {seed}: círculos sobrepostos em {a.Center} e {b.Center}.");
        }
        Assert.True(large > 0, "Nenhuma sala ganhou o círculo grande.");
    }

    private sealed class Raster
    {
        private const int S = 4;
        private readonly int _cols, _rows;
        private readonly bool[] _floor;
        private readonly bool[] _eroded;

        public Raster(FreeSketch sketch)
        {
            _cols = sketch.Width * S;
            _rows = sketch.Height * S;
            using var bitmap = new SKBitmap(new SKImageInfo(_cols, _rows, SKColorType.Alpha8, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.Scale(S);
                using var paint = new SKPaint { IsAntialias = false, Color = SKColors.White };
                canvas.DrawPath(sketch.Geometry.Floor, paint);
            }
            var pixels = bitmap.GetPixelSpan();
            _floor = new bool[_cols * _rows];
            for (var j = 0; j < _rows; j++)
                for (var i = 0; i < _cols; i++)
                    _floor[j * _cols + i] = pixels[j * bitmap.RowBytes + i] > 127;
            _eroded = new bool[_floor.Length];
            for (var j = 1; j < _rows - 1; j++)
                for (var i = 1; i < _cols - 1; i++)
                {
                    var all = true;
                    for (var dy = -1; dy <= 1 && all; dy++)
                        for (var dx = -1; dx <= 1 && all; dx++)
                            all = _floor[(j + dy) * _cols + i + dx];
                    _eroded[j * _cols + i] = all;
                }
        }

        public int Sub(double x, double y) => (int)(y * S) * _cols + (int)(x * S);

        public bool Floor(double x, double y) =>
            x >= 0 && y >= 0 && x * S < _cols && y * S < _rows && _floor[Sub(x, y)];

        /// <summary>Onde dá para chegar com passagens de pelo menos 0,75 quadrado.</summary>
        public bool[] Reach(double x, double y, HashSet<(int, int)>? blocked)
        {
            var seen = new bool[_floor.Length];
            var queue = new Queue<int>();
            var start = Sub(x, y);
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.TryDequeue(out var p))
                foreach (var q in new[] { p - 1, p + 1, p - _cols, p + _cols })
                {
                    if (q < 0 || q >= seen.Length || seen[q] || !_eroded[q]) continue;
                    if (blocked is not null && blocked.Contains((q % _cols / S, q / _cols / S))) continue;
                    seen[q] = true;
                    queue.Enqueue(q);
                }
            return seen;
        }

        public bool Touches(GenRoom room, bool[] reach, HashSet<(int, int)>? blocked)
        {
            var b = room.Bounds;
            for (var j = Math.Max(0, b.Y0 * S - S); j < Math.Min(_rows, b.Y1 * S + S); j++)
                for (var i = Math.Max(0, b.X0 * S - S); i < Math.Min(_cols, b.X1 * S + S); i++)
                    if (reach[j * _cols + i] && (blocked is null || !blocked.Contains((i / S, j / S))) &&
                        InRoom(room, (i + 0.5) / S, (j + 0.5) / S))
                        return true;
            return false;
        }

        /// <summary>Quantas passagens separadas saem da sala (1 = sem saída).</summary>
        public int Openings(GenRoom room)
        {
            var b = room.Bounds;
            var edge = new HashSet<int>();
            for (var j = Math.Max(1, b.Y0 * S - S); j < Math.Min(_rows - 1, b.Y1 * S + S); j++)
                for (var i = Math.Max(1, b.X0 * S - S); i < Math.Min(_cols - 1, b.X1 * S + S); i++)
                {
                    var p = j * _cols + i;
                    if (!_floor[p] || !InRoom(room, (i + 0.5) / S, (j + 0.5) / S)) continue;
                    foreach (var q in new[] { p - 1, p + 1, p - _cols, p + _cols })
                        if (_floor[q] && !InRoom(room, (q % _cols + 0.5) / S, (q / _cols + 0.5) / S)) edge.Add(p);
                }
            var groups = 0;
            while (edge.Count > 0)
            {
                groups++;
                var stack = new Stack<int>([edge.First()]);
                edge.Remove(stack.Peek());
                while (stack.TryPop(out var p))
                    for (var dy = -S; dy <= S; dy++)
                        for (var dx = -S; dx <= S; dx++)
                            if (edge.Remove(p + dy * _cols + dx)) stack.Push(p + dy * _cols + dx);
            }
            return groups;
        }

        public int Components()
        {
            var seen = new bool[_floor.Length];
            var count = 0;
            for (var start = 0; start < _floor.Length; start++)
            {
                if (!_floor[start] || seen[start]) continue;
                var size = 0;
                var stack = new Stack<int>([start]);
                seen[start] = true;
                while (stack.TryPop(out var p))
                {
                    size++;
                    foreach (var q in new[] { p - 1, p + 1, p - _cols, p + _cols })
                        if (q >= 0 && q < seen.Length && !seen[q] && _floor[q])
                        {
                            seen[q] = true;
                            stack.Push(q);
                        }
                }
                if (size > 4) count++;
            }
            return count;
        }

        /// <summary>Rocha de até 0,5 quadrado entre dois chãos por 1 quadrado ou mais (pontas em V não contam).</summary>
        public int ThinWalls()
        {
            var found = 0;
            foreach (var vertical in new[] { false, true })
            {
                int lines = vertical ? _cols : _rows, length = vertical ? _rows : _cols;
                var open = new List<(int From, int To, int Chain)>();
                for (var line = 0; line < lines; line++)
                {
                    var next = new List<(int From, int To, int Chain)>();
                    var run = -1;
                    for (var k = 0; k < length; k++)
                    {
                        var floor = vertical ? _floor[k * _cols + line] : _floor[line * _cols + k];
                        if (floor)
                        {
                            if (run is > 0 and <= 2)
                            {
                                int from = k - run, to = k - 1;
                                var chain = open.Where(r => r.From <= to + 1 && r.To >= from - 1).Select(r => r.Chain)
                                    .DefaultIfEmpty(0).Max() + 1;
                                next.Add((from, to, chain));
                                if (chain == S + 1) found++;
                            }
                            run = 0;
                        }
                        else if (run >= 0) run++;
                    }
                    open = next;
                }
            }
            return found;
        }
    }
}
