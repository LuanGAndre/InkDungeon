namespace InkDungeon.Core.Generation;

/// <summary>
/// Uma vila ou cidade ao ar livre: ruas, uma praça e casas viradas para a rua. O chão todo é de fora (piso de
/// corredor) e cada casa é uma sala cercada de paredes finas com uma porta. As ruas são só pintura: não são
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

    private enum Side { North, East, South, West }

    private sealed record Street(List<StrokePoint> Points, double Width);

    private sealed record House(CellRect Bounds, List<StrokePoint> Outline, Side Front, StrokePoint Door);

    public static GeneratedMap Build(SketchGeneratorOptions o, int seed)
    {
        var rng = GenRng.Stream(seed, "vila", 0);
        int width = o.Width, height = o.Height;

        // Uma rua deitada a cada ~24 quadrados de altura e uma em pé a cada ~28 de largura.
        var across = Lines(rng, height, Math.Max(1, (int)Math.Round(height / 26.0)));
        var small = Math.Min(width, height) < SmallSide;
        var down = small ? [] : Lines(rng, width, Math.Max(1, (int)Math.Round(width / 42.0)));
        var mainAcross = across.MinBy(y => Math.Abs(y - height / 2.0));
        var mainDown = small ? width / 2 : down.MinBy(x => Math.Abs(x - width / 2.0));
        var streets = new List<Street>();
        foreach (var y in across)
            streets.Add(new Street(Wander(rng, y, width, upright: false, mainDown), y == mainAcross ? MainStreet : SideStreet));
        foreach (var x in down)
            streets.Add(new Street(Wander(rng, x, height, upright: true, mainAcross), x == mainDown ? MainStreet : SideStreet));

        var plazaSide = small ? 0 : Math.Clamp(Math.Min(width, height) / 5, 7, 13);
        var plaza = new CellRect(
            mainDown - plazaSide / 2, mainAcross - plazaSide / 2,
            mainDown - plazaSide / 2 + plazaSide, mainAcross - plazaSide / 2 + plazaSide);

        var houses = new List<House>();
        var size = Math.Clamp(o.AreaSize, 6, 14);
        foreach (var (top, bottom, roadAbove, roadBelow) in Bands(across, height))
            foreach (var (left, right, _, _) in Bands(down, width))
                Fill(rng, houses, new CellRect(left, top, right, bottom), roadAbove, roadBelow, plaza, size);

        var sketch = new FreeSketch(width, height);
        sketch.Add(new SketchShape(
            ShapeKind.CorridorArea, [new(1, 1), new(width - 1, 1), new(width - 1, height - 1), new(1, height - 1)],
            Exact: true));
        foreach (var street in streets) sketch.Add(new SketchShape(ShapeKind.Street, street.Points, street.Width, Exact: true));
        // A praça é um pedaço de rua curto e muito largo: com ponta quadrada, sai um quadrado.
        if (!small)
            sketch.Add(new SketchShape(
            ShapeKind.Street, [new(plaza.Cx - 0.05, plaza.Cy), new(plaza.Cx + 0.05, plaza.Cy)], plazaSide, Exact: true));

        var layout = new Layout { Width = width, Height = height, Style = LayoutStyle.Village };
        var doors = new List<SketchItem>();
        foreach (var house in houses)
        {
            sketch.Add(new SketchShape(ShapeKind.Room, house.Outline, Exact: true));
            sketch.Add(new SketchShape(ShapeKind.Wall, Around(house), WallThickness, Exact: true));
            Divide(rng, sketch, house);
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
            Decorate(GenRng.Stream(seed, "vila-ar-livre", 0), sketch, houses, streets, plaza);
        }

        return new GeneratedMap
        {
            Sketch = sketch, Layout = layout, Attempt = 0, GuardedRooms = new HashSet<int>(),
            EntranceRoom = 0, ExitRoom = 0, PlannedItems = o.Doors ? doors : [],
        };
    }

    // ---------- Ruas ----------

    private static List<int> Lines(GenRng rng, int length, int count) =>
        Enumerable.Range(1, count)
            .Select(k => (int)Math.Round(k * length / (count + 1.0)) + rng.Between(-2, 2))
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
        GenRng rng, List<House> houses, CellRect block, bool roadAbove, bool roadBelow, CellRect plaza, int size)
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
                var w = Math.Min(rng.Between(Math.Max(Smallest, size - 4), size), block.X1 - x);
                var d = Math.Min(rng.Between(Math.Max(Smallest, size - 5), size - 2), room);
                // Encostada na rua: o quintal fica no fundo.
                var y = front == Side.South ? top + room - d : top;
                var bounds = new CellRect(x, y, x + w, y + d);
                if (plaza.Area > 0 && bounds.Intersects(plaza.Inflate(1)))
                {
                    x++;
                    continue;
                }
                houses.Add(Shape(rng, bounds, front));
                x += w + rng.Between(1, 2);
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

    /// <summary>Casa grande ganha uma parede por dentro, com passagem: dois cômodos.</summary>
    private static void Divide(GenRng rng, FreeSketch sketch, House house)
    {
        var b = house.Bounds;
        if (house.Outline.Count != 4 || b.W < 8 || b.H < 5 || !rng.Chance(0.6)) return;

        // Em pé, num dos lados da porta, para a parede não parar no meio dela.
        var x = house.Door.X < b.Cx ? b.X0 + b.W * 0.62 : b.X0 + b.W * 0.38;
        if (Math.Abs(x - house.Door.X) < 1.6) return;
        var gap = rng.Uniform(b.Y0 + 1, b.Y1 - 1 - InnerPassage);
        sketch.Add(new SketchShape(ShapeKind.Wall, [new(x, b.Y0), new(x, gap)], WallThickness, Exact: true));
        sketch.Add(new SketchShape(ShapeKind.Wall, [new(x, gap + InnerPassage), new(x, b.Y1)], WallThickness, Exact: true));
    }

    // ---------- Ao ar livre ----------

    private static void Decorate(
        GenRng rng, FreeSketch sketch, List<House> houses, List<Street> streets, CellRect plaza)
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
        foreach (var (dx, dy) in plaza.Area > 0 ? [(-1, -1), (1, -1), (1, 1), (-1, 1)] : Array.Empty<(int, int)>())
        {
            var corner = middle + new Vec2(dx * ring, dy * ring);
            Put(rng.Chance(0.75) ? "market-stall" : "market-cart", corner, 1.3, rng.Chance(0.5) ? 0 : 90);
        }
        if (plaza.Area > 0)
        {
            Put("fountain", middle, 1.8);
            Put("bench-park", middle + new Vec2(0, -ring), 0.8);
            Put("bench-park", middle + new Vec2(0, ring), 0.8, 180);
            Put("notice-board", middle + new Vec2(-ring, 0), 0.8, 90);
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
            var wanted = (int)(sketch.Width * sketch.Height / every);
            for (int tries = 0, placed = 0; tries < wanted * 25 && placed < wanted; tries++)
            {
                var at = new Vec2(rng.Uniform(2, sketch.Width - 2), rng.Uniform(2, sketch.Height - 2));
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
