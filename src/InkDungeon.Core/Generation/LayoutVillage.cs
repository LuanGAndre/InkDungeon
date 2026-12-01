namespace InkDungeon.Core.Generation;

/// <summary>
/// Uma vila ou cidade ao ar livre: ruas, uma praça de feira, e casas viradas para a rua, encostadas umas nas outras
/// em blocos, com jardins entre eles. O chão todo é de fora (piso de corredor); cada casa é cercada de paredes
/// finas, tem o seu piso, uma porta para a rua e vários cômodos por dentro. As ruas são só pintura: não são
/// chão à parte nem ganham parede. O tamanho do mapa decide quantas ruas há.
/// </summary>
/// <remarks>Não passa pelo arremate das masmorras: não há entrada, saída, baús nem armadilhas.</remarks>
internal static class VillageLayout
{
    public const int MinSide = 24;
    private const int SmallSide = 34; // abaixo disto não cabem a praça e o cruzamento: é uma rua só

    private const double MainStreet = 3;
    private const double SideStreet = 2.4;
    private const double WallThickness = 0.3;
    // O traço da parede tem ponta quadrada, que entra 0,15 de cada lado no vão: sobra 1 quadrado de porta.
    private const double DoorGap = 1.3;
    private const double InnerPassage = 1.7;
    private const double SmallestRoom = 3;

    // Os pisos dos cômodos; null é o das casas do mapa.
    private static readonly string?[] RoomFloors =
        [null, null, "Assoalho escuro", "Espinha de peixe", "Ladrilhos quadrados", "Lajes cinzentas", "Pedrinhas"];

    private enum Side { North, East, South, West }

    private enum Plaza { None, Fountain, Market }

    /// <summary>
    /// O jeito de cada vila, sorteado da semente: umas são densas e em blocos, outras ralas e verdes; algumas têm
    /// praça com fonte, outras só feira, outras nenhuma. Sem isto todas saem do mesmo molde.
    /// </summary>
    private sealed class Mood
    {
        public Mood(GenRng rng, int width, int height)
        {
            Blocky = rng.Uniform(0.25, 0.95);
            Gardens = rng.Uniform(0.03, 0.4);
            Green = rng.Uniform(0.2, 1.8);
            Jitter = rng.Between(1, 5);
            MainWidth = rng.Uniform(2.4, 4.2);
            SideWidth = rng.Uniform(1.8, 3);
            var roll = rng.NextDouble();
            Kind = roll < 0.2 ? Plaza.None : roll < 0.75 ? Plaza.Fountain : Plaza.Market;
            PlazaScale = rng.Uniform(0.75, 1.3);
            for (var k = rng.Between(1, 4); k > 0; k--)
                Groves.Add((new Vec2(rng.Uniform(2, width - 2), rng.Uniform(2, height - 2)), rng.Uniform(4, 11)));
        }

        public double Blocky { get; }      // chance de a casa seguinte encostar nesta
        public double Gardens { get; }     // chance de um lote virar jardim
        public double Green { get; }       // quanto verde sobra
        public int Jitter { get; }         // o quanto as ruas fogem do espaçamento igual
        public double MainWidth { get; }
        public double SideWidth { get; }
        public Plaza Kind { get; }
        public double PlazaScale { get; }
        public List<(Vec2 At, double Radius)> Groves { get; } = [];

        /// <summary>De 0 a 1: perto de um bosque, as árvores se juntam; longe, ficam raras.</summary>
        public double Grove(Vec2 at) =>
            Groves.Max(g => Math.Exp(-Math.Pow(Vec2.Distance(at, g.At) / g.Radius, 2)));
    }

    private sealed record Street(List<StrokePoint> Points, double Width);

    private sealed record House(CellRect Bounds, List<StrokePoint> Outline, Side Front, StrokePoint Door);

    public static GeneratedMap Build(SketchGeneratorOptions o, int seed)
    {
        var rng = GenRng.Stream(seed, "vila", 0);
        int width = o.Width, height = o.Height;
        var mood = new Mood(rng, width, height);

        // Umas ruas deitadas e outras em pé: o número e o lugar variam de uma semente para outra.
        var small = Math.Min(width, height) < SmallSide;
        var across = Lines(rng, height, Math.Clamp((int)Math.Round(height / 26.0) + rng.Between(-1, 1), 1, 4), mood.Jitter);
        var down = small ? [] : Lines(rng, width, Math.Clamp((int)Math.Round(width / 42.0) + rng.Between(-1, 1), 1, 3), mood.Jitter);
        // A praça fica num cruzamento qualquer, e não sempre no meio do mapa.
        var mainAcross = small || rng.Chance(0.4)
            ? across.MinBy(y => Math.Abs(y - height / 2.0))
            : across[rng.Next(across.Count)];
        var mainDown = small ? width / 2 : rng.Chance(0.4)
            ? down.MinBy(x => Math.Abs(x - width / 2.0))
            : down[rng.Next(down.Count)];
        var streets = new List<Street>();
        foreach (var y in across)
            streets.Add(new Street(Wander(rng, y, width, upright: false, mainDown), y == mainAcross ? mood.MainWidth : mood.SideWidth));
        foreach (var x in down)
            streets.Add(new Street(Wander(rng, x, height, upright: true, mainAcross), x == mainDown ? mood.MainWidth : mood.SideWidth));

        var plazaSide = small || mood.Kind == Plaza.None
            ? 0
            : (int)Math.Clamp(Math.Min(width, height) / 4 * mood.PlazaScale, 8, 18);
        var plaza = new CellRect(
            mainDown - plazaSide / 2, mainAcross - plazaSide / 2,
            mainDown - plazaSide / 2 + plazaSide, mainAcross - plazaSide / 2 + plazaSide);

        var houses = new List<House>();
        var gardens = new List<CellRect>();
        var size = Math.Clamp(o.AreaSize, 6, 14);
        foreach (var (top, bottom, roadAbove, roadBelow) in Bands(across, height))
            foreach (var (left, right, _, _) in Bands(down, width))
                Fill(rng, houses, gardens, new CellRect(left, top, right, bottom), roadAbove, roadBelow, plaza, size, mood);

        var sketch = new FreeSketch(width, height);
        sketch.Add(new SketchShape(
            ShapeKind.CorridorArea, [new(1, 1), new(width - 1, 1), new(width - 1, height - 1), new(1, height - 1)],
            Exact: true));
        foreach (var street in streets) sketch.Add(new SketchShape(ShapeKind.Street, street.Points, street.Width, Exact: true));
        // A praça é um pedaço de rua curto e muito largo: com ponta quadrada, sai um quadrado.
        if (plazaSide > 0)
            sketch.Add(new SketchShape(
            ShapeKind.Street, [new(plaza.Cx - 0.05, plaza.Cy), new(plaza.Cx + 0.05, plaza.Cy)], plazaSide, Exact: true));

        var layout = new Layout { Width = width, Height = height, Style = LayoutStyle.Village };
        var doors = new List<SketchItem>();
        var floors = new List<(Vec2 At, string? Floor)>();
        foreach (var house in houses)
        {
            sketch.Add(new SketchShape(ShapeKind.Room, house.Outline, Exact: true));
            sketch.Add(new SketchShape(ShapeKind.Wall, Around(house), WallThickness, Exact: true));
            var rooms = Divide(rng, sketch, house);
            // Um piso por casa: os cômodos se ligam pelas passagens e são uma área só.
            floors.Add((rooms[0], RoomFloors[rng.Next(RoomFloors.Length)]));
            var room = layout.AddRoom(RoomRole.Normal, house.Bounds);
            room.Parts.Add(house.Outline.Select(p => new Vec2(p.X, p.Y)).ToArray());
            doors.Add(new SketchItem(Tile.Door, house.Door.X, house.Door.Y));
        }
        if (o.Doors)
            foreach (var door in doors)
                sketch.Place(door);

        if (o.Furnish && houses.Count > 0)
        {
            Furnisher.Furnish(sketch, seed, o.Furnishing ?? FurnishingModels.Named("Vila"));
            Decorate(GenRng.Stream(seed, "vila-ar-livre", 0), sketch, houses, gardens, streets, plaza, mood);
        }

        // Depois de mobiliar: o terreno só de piso não muda os móveis.
        foreach (var (at, floor) in floors)
            if (floor is not null)
                sketch.SetTerrain(at.X, at.Y, MapCatalog.FloorPrefix + floor);
        sketch.Lighting = new MapLighting(SunAngle: 45, ShadowLength: 1.2);

        return new GeneratedMap
        {
            Sketch = sketch, Layout = layout, Attempt = 0, GuardedRooms = new HashSet<int>(),
            EntranceRoom = 0, ExitRoom = 0, PlannedItems = o.Doors ? doors : [],
        };
    }

    // ---------- Ruas ----------

    private static List<int> Lines(GenRng rng, int length, int count, int jitter) =>
        Enumerable.Range(1, count)
            .Select(k => (int)Math.Round(k * length / (count + 1.0)) + rng.Between(-jitter, jitter))
            .ToList();

    // Uma rua quase reta, de ponta a ponta; passa certinha pelo cruzamento da praça.
    private static List<StrokePoint> Wander(GenRng rng, int line, int length, bool upright, int crossing)
    {
        var points = new List<StrokePoint>();
        for (var along = 0.0; ; along += 6)
        {
            var at = Math.Min(along, length);
            var sway = Math.Abs(at - crossing) < 8 ? 0 : rng.Uniform(-0.45, 0.45);
            points.Add(upright ? new StrokePoint(line + sway, at) : new StrokePoint(at, line + sway));
            if (at >= length) return points;
        }
    }

    /// <summary>As faixas de terreno entre as ruas, já com a folga da calçada.</summary>
    private static IEnumerable<(int From, int To, bool RoadBefore, bool RoadAfter)> Bands(List<int> lines, int length)
    {
        const int Margin = 2, Verge = 2;
        var from = Margin;
        var before = false;
        foreach (var line in lines.Order())
        {
            yield return (from, line - Verge, before, true);
            (from, before) = (line + Verge, true);
        }
        yield return (from, length - Margin, before, false);
    }

    // ---------- Casas ----------

    /// <summary>Enche um quarteirão com uma ou duas fileiras de casas, cada uma de frente para a sua rua.</summary>
    private static void Fill(
        GenRng rng, List<House> houses, List<CellRect> gardens, CellRect block, bool roadAbove, bool roadBelow,
        CellRect plaza, int size, Mood mood)
    {
        const int Smallest = 5;
        if (block.W < Smallest || block.H < Smallest) return;

        var rows = new List<(int Top, int Depth, Side Front)>();
        // Fundo para duas fileiras: de costas uma para a outra, cada porta para o seu lado.
        if (block.H >= Smallest * 2 + 2)
        {
            var upper = (block.H - 2) / 2;
            rows.Add((block.Y0, upper, Side.North));
            rows.Add((block.Y1 - (block.H - 2 - upper), block.H - 2 - upper, Side.South));
        }
        else rows.Add((block.Y0, block.H, roadAbove && !roadBelow ? Side.North : roadBelow ? Side.South : Side.North));

        foreach (var (top, room, front) in rows)
        {
            var x = block.X0;
            while (block.X1 - x >= Smallest)
            {
                var w = Math.Min(rng.Between(Math.Max(Smallest, size - 4), size - 1), block.X1 - x);
                var d = Math.Min(rng.Between(Math.Max(Smallest, size - 2), size + 1), room);
                // A sobra em que não caberia outra casa fica com esta.
                if (block.X1 - (x + w) < Smallest) w = Math.Max(w, Math.Min(block.X1 - x, size + 1));
                // Encostada na rua: o quintal fica no fundo.
                var y = front == Side.South ? top + room - d : top;
                var bounds = new CellRect(x, y, x + w, y + d);
                if (plaza.Area > 0 && bounds.Intersects(plaza.Inflate(1)))
                {
                    x++;
                    continue;
                }
                // Um lote de vez em quando fica sem casa: é um jardim. A primeira casa nunca vira jardim.
                if (houses.Count > 1 && w >= 5 && rng.Chance(mood.Gardens)) gardens.Add(bounds);
                else houses.Add(Shape(rng, bounds, front));
                // Quase sempre a próxima encosta nesta, formando um bloco; senão sobra um beco ou um pátio.
                x += w + (rng.Chance(mood.Blocky) ? 0 : rng.Between(2, 3));
            }
        }
    }

    // Retângulo ou, nas maiores, um "L" com o canto do fundo recortado.
    private static House Shape(GenRng rng, CellRect b, Side front)
    {
        double x0 = b.X0, x1 = b.X1, y0 = b.Y0, y1 = b.Y1;
        List<StrokePoint> outline = [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];
        var doorFrom = x0;
        var doorTo = x1;
        if (b.W >= 8 && b.H >= 7 && rng.Chance(0.35))
        {
            var cutW = rng.Between(3, b.W / 2);
            var cutD = rng.Between(2, b.H / 2);
            var back = front == Side.North ? y1 - cutD : y0 + cutD;
            var left = rng.Chance(0.5);
            var edge = left ? x0 + cutW : x1 - cutW;
            outline = (front, left) switch
            {
                (Side.North, true) => [new(x0, y0), new(x1, y0), new(x1, y1), new(edge, y1), new(edge, back), new(x0, back)],
                (Side.North, false) => [new(x0, y0), new(x1, y0), new(x1, back), new(edge, back), new(edge, y1), new(x0, y1)],
                (_, true) => [new(edge, y0), new(x1, y0), new(x1, y1), new(x0, y1), new(x0, back), new(edge, back)],
                _ => [new(x0, y0), new(edge, y0), new(edge, back), new(x1, back), new(x1, y1), new(x0, y1)],
            };
        }
        var at = rng.Uniform(doorFrom + 1.2, doorTo - 1.2);
        return new House(b, outline, front, new StrokePoint(Math.Round(at * 2) / 2, front == Side.North ? y0 : y1));
    }

    /// <summary>A parede: a volta da casa, de um lado do vão da porta até o outro.</summary>
    private static List<StrokePoint> Around(House house)
    {
        var door = house.Door;
        var outline = house.Outline;
        // O lado da frente é o que está na altura da porta e passa por ela.
        var front = Enumerable.Range(0, outline.Count).First(i =>
        {
            StrokePoint a = outline[i], b = outline[(i + 1) % outline.Count];
            return a.Y == door.Y && b.Y == door.Y && door.X > Math.Min(a.X, b.X) && door.X < Math.Max(a.X, b.X);
        });
        var next = outline[(front + 1) % outline.Count];
        var step = Math.Sign(next.X - outline[front].X) * DoorGap / 2;
        var points = new List<StrokePoint> { new(door.X + step, door.Y) };
        for (var k = 1; k <= outline.Count; k++) points.Add(outline[(front + k) % outline.Count]);
        points.Add(new StrokePoint(door.X - step, door.Y));
        return points;
    }

    /// <summary>
    /// Reparte a casa em cômodos: paredes por dentro, cada uma com uma passagem. Uma parede nunca começa na
    /// passagem de outra nem em cima da porta da rua.
    /// </summary>
    /// <returns>Um ponto no meio de cada cômodo.</returns>
    private static List<Vec2> Divide(GenRng rng, FreeSketch sketch, House house)
    {
        var b = house.Bounds;
        var middles = new List<Vec2>();
        var passages = new List<(bool Upright, double Line, double From)>();
        if (house.Outline.Count != 4)
        {
            // Casa em "L" fica inteira.
            middles.Add(house.Front == Side.North ? new Vec2(b.Cx, b.Y0 + 1) : new Vec2(b.Cx, b.Y1 - 1));
            return middles;
        }
        Split(b.X0, b.Y0, b.X1, b.Y1, 0);
        return middles;

        void Split(double x0, double y0, double x1, double y1, int depth)
        {
            double w = x1 - x0, h = y1 - y0;
            if (depth < 3 && w * h >= 30 && rng.Chance(depth == 0 ? 0.9 : 0.7))
            {
                for (var tries = 0; tries < 6; tries++)
                {
                    var upright = tries < 3 ? w >= h : w < h; // primeiro atravessando o lado mais comprido
                    var (low, high) = upright ? (x0, x1) : (y0, y1);
                    var (start, end) = upright ? (y0, y1) : (x0, x1);
                    if (high - low < SmallestRoom * 2 || end - start < InnerPassage + 1.4) continue;
                    var line = Math.Round(rng.Uniform(low + SmallestRoom, high - SmallestRoom) * 2) / 2;
                    if (!Clear(upright, line, start, end)) continue;

                    var gap = rng.Uniform(start + 0.6, end - 0.6 - InnerPassage);
                    Wall(upright, line, start, gap);
                    Wall(upright, line, gap + InnerPassage, end);
                    passages.Add((upright, line, gap));
                    if (upright)
                    {
                        Split(x0, y0, line, y1, depth + 1);
                        Split(line, y0, x1, y1, depth + 1);
                    }
                    else
                    {
                        Split(x0, y0, x1, line, depth + 1);
                        Split(x0, line, x1, y1, depth + 1);
                    }
                    return;
                }
            }
            middles.Add(new Vec2((x0 + x1) / 2, (y0 + y1) / 2));
        }

        bool Clear(bool upright, double line, double start, double end)
        {
            // As pontas da parede nova não caem numa passagem já aberta.
            if (passages.Any(p => p.Upright != upright && line > p.From - 0.4 && line < p.From + InnerPassage + 0.4 &&
                                  (Math.Abs(p.Line - start) < 0.01 || Math.Abs(p.Line - end) < 0.01)))
                return false;
            var door = house.Door;
            if (upright) return !(Math.Abs(line - door.X) < 1.6 && door.Y >= start - 0.01 && door.Y <= end + 0.01);
            return !(Math.Abs(line - door.Y) < 2 && door.X >= start && door.X <= end);
        }

        void Wall(bool upright, double line, double from, double to) => sketch.Add(new SketchShape(
            ShapeKind.Wall,
            upright ? [new(line, from), new(line, to)] : [new(from, line), new(to, line)],
            WallThickness, Exact: true));
    }

    // ---------- Ao ar livre ----------

    private static void Decorate(
        GenRng rng, FreeSketch sketch, List<House> houses, List<CellRect> gardens, List<Street> streets,
        CellRect plaza, Mood mood)
    {
        var taken = new List<(Vec2 At, double Reach)>();

        bool Free(Vec2 at, double reach, double offStreet)
        {
            if (at.X < 2 || at.Y < 2 || at.X > sketch.Width - 2 || at.Y > sketch.Height - 2) return false;
            if (houses.Any(h => at.X > h.Bounds.X0 - reach - 0.3 && at.X < h.Bounds.X1 + reach + 0.3 &&
                                at.Y > h.Bounds.Y0 - reach - 0.3 && at.Y < h.Bounds.Y1 + reach + 0.3))
                return false;
            // A frente de cada porta fica livre.
            if (houses.Any(h => Vec2.Distance(at, h.Door) < reach + 1.4)) return false;
            if (taken.Any(t => Vec2.Distance(at, t.At) < reach + t.Reach)) return false;
            return offStreet < 0 || streets.All(s => Distance(s, at) > s.Width / 2 + offStreet);
        }

        void Put(string prop, Vec2 at, double reach, double angle = 0)
        {
            if (sketch.AddItem(new SketchItem(Tile.Decor, at.X, at.Y, Angle: angle, Prop: prop)))
                taken.Add((at, reach));
        }

        // A praça: a fonte no meio, barracas e bancos em volta.
        var middle = plaza.Center;
        var ring = plaza.W / 2.0 - 1.2;
        // As barracas em fileira pelos quatro lados, deixando livre o meio de cada lado (é por onde a rua chega).
        for (var along = -ring; plaza.Area > 0 && along <= ring + 0.01; along += ring * 2 / Math.Max(2, (int)(ring * 2 / 2.4)))
        {
            if (Math.Abs(along) < 2) continue;
            foreach (var (at, angle) in new[]
                     {
                         (new Vec2(along, -ring), 0.0), (new Vec2(along, ring), 180.0),
                         (new Vec2(-ring, along), 270.0), (new Vec2(ring, along), 90.0),
                     })
            {
                if (taken.Any(t => Vec2.Distance(middle + at, t.At) < 2.1)) continue;
                Put(rng.Chance(0.85) ? "market-stall" : "market-cart", middle + at, 1.1, angle);
            }
        }
        if (plaza.Area > 0)
        {
            if (mood.Kind == Plaza.Fountain)
            {
                Put("fountain", middle, 1.8);
                Put("bench-park", middle + new Vec2(0, -ring), 0.8);
                Put("bench-park", middle + new Vec2(0, ring), 0.8, 180);
            }
            Put("notice-board", middle + new Vec2(-ring, 0), 0.8, 90);
        }

        // Os jardins: uma árvore, um banco e flores em volta.
        foreach (var garden in gardens)
        {
            var center = garden.Center;
            Put("tree", center, 1.4, rng.Uniform(-180, 180));
            for (var k = 0; k < garden.Area / 4; k++)
            {
                var at = new Vec2(
                    rng.Uniform(garden.X0 + 0.5, garden.X1 - 0.5), rng.Uniform(garden.Y0 + 0.5, garden.Y1 - 0.5));
                if (!Free(at, 0.45, -1)) continue;
                Put(k % 5 == 0 ? "bush" : k % 2 == 0 ? "flowers" : "grass-tuft", at, 0.45, rng.Uniform(-180, 180));
            }
        }

        // Postes na beira das ruas, alternando o lado.
        var turn = 0;
        foreach (var street in streets)
            for (var i = 1; i < street.Points.Count - 1; i += 2)
            {
                Vec2 a = street.Points[i], b = street.Points[i + 1];
                var side = turn++ % 2 == 0 ? 1 : -1;
                var at = a + (b - a).Unit.Perp * (side * (street.Width / 2 + 0.55));
                if (Free(at, 0.45, -1) && streets.All(s => Distance(s, at) > s.Width / 2 + 0.2) &&
                    !plaza.Contains((int)at.X, (int)at.Y))
                    Put("lamp-post", at, 0.45);
            }

        // O verde onde sobrou lugar: primeiro as árvores, depois o miúdo.
        foreach (var (prop, reach, every) in new[]
                 {
                     ("tree", 1.7, 80.0), ("bush", 0.7, 55.0), ("flowers", 0.5, 60.0), ("grass-tuft", 0.4, 40.0),
                 })
        {
            var wanted = (int)(sketch.Width * sketch.Height / every * mood.Green);
            var grouped = prop is "tree" or "bush"; // o miúdo se espalha; árvore e arbusto formam bosques
            for (int tries = 0, placed = 0; tries < wanted * 60 && placed < wanted; tries++)
            {
                var at = new Vec2(rng.Uniform(2, sketch.Width - 2), rng.Uniform(2, sketch.Height - 2));
                if (grouped && !rng.Chance(0.08 + 0.92 * mood.Grove(at))) continue;
                if (!Free(at, reach, reach * 0.6) || plaza.Inflate(1).Contains((int)at.X, (int)at.Y)) continue;
                Put(prop, at, reach, rng.Uniform(-180, 180));
                placed++;
            }
        }
    }

    private static double Distance(Street street, Vec2 at)
    {
        var best = double.MaxValue;
        for (var i = 1; i < street.Points.Count; i++)
        {
            Vec2 a = street.Points[i - 1], b = street.Points[i];
            var along = b - a;
            var t = along.Dot(along) == 0 ? 0 : Math.Clamp((at - a).Dot(along) / along.Dot(along), 0, 1);
            best = Math.Min(best, Vec2.Distance(at, a + along * t));
        }
        return best;
    }
}
