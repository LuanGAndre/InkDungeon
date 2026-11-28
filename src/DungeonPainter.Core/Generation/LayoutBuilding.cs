namespace DungeonPainter.Core.Generation;

/// <summary>Salas retangulares separadas por paredes de 1 quadrado, ligadas por vãos nessas paredes.</summary>
internal static class WallPlan
{
    private sealed record Wall(GenRoom A, GenRoom B, bool Vertical, int Line, int Lo, int Hi);

    /// <summary>Se as duas salas dividem uma parede em que cabe um vão.</summary>
    public static bool Adjacent(GenRoom a, GenRoom b) => Between(a, b) is not null || Between(b, a) is not null;

    private static Wall? Between(GenRoom a, GenRoom b)
    {
        CellRect r = a.Bounds, s = b.Bounds;
        if (r.X1 + 1 == s.X0 && Math.Min(r.Y1, s.Y1) > Math.Max(r.Y0, s.Y0))
            return new Wall(a, b, true, r.X1, Math.Max(r.Y0, s.Y0), Math.Min(r.Y1, s.Y1));
        if (r.Y1 + 1 == s.Y0 && Math.Min(r.X1, s.X1) > Math.Max(r.X0, s.X0))
            return new Wall(a, b, false, r.Y1, Math.Max(r.X0, s.X0), Math.Min(r.X1, s.X1));
        return null;
    }

    /// <summary>Abre um vão de <paramref name="width"/> na parede entre duas salas vizinhas.</summary>
    public static bool Open(Layout layout, GenRoom a, GenRoom b, GenRng rng, int width = 1, double chance = -1)
    {
        var wall = Between(a, b) ?? Between(b, a);
        if (wall is null) return false;
        var length = wall.Hi - wall.Lo;
        width = Math.Min(width, Math.Max(1, length - 2));
        // Longe dos cantos, perto do meio.
        var first = length - width >= 2 ? wall.Lo + 1 : wall.Lo;
        var last = length - width >= 2 ? wall.Hi - 1 - width : wall.Hi - width;
        var at = Math.Clamp(wall.Lo + (length - width) / 2 + rng.Between(-1, 1), first, Math.Max(first, last));
        if (width > 1) at = wall.Lo + (length - width) / 2;

        var rect = wall.Vertical
            ? GenGeometry.Rect(wall.Line - 0.5, at, wall.Line + 1.5, at + width)
            : GenGeometry.Rect(at, wall.Line - 0.5, at + width, wall.Line + 1.5);
        var corridor = new GenCorridor { A = wall.A.Id, B = wall.B.Id, Width = width };
        var center = wall.Vertical
            ? new Vec2(wall.Line + 0.5, at + width / 2.0)
            : new Vec2(at + width / 2.0, wall.Line + 0.5);
        var normal = wall.Vertical ? new Vec2(1, 0) : new Vec2(0, 1);
        corridor.Path.Add(center - normal);
        corridor.Path.Add(center + normal);
        corridor.Parts.Add(rect);
        layout.Corridors.Add(corridor);
        layout.Doorways.Add(new Doorway(center, normal, width, wall.A.Id, chance));
        return true;
    }

    /// <summary>
    /// Liga o que ainda estiver solto: árvore geradora pelas paredes mais "baratas", mais alguns vãos
    /// extras. Devolve false se sobrar alguma sala sem como ligar.
    /// </summary>
    public static bool Connect(
        Layout layout, IReadOnlyList<GenRoom> rooms, Func<GenRoom, GenRoom, double> cost,
        IEnumerable<(int, int)> joined, double extra, GenRng rng)
    {
        var parent = new Dictionary<int, int>();
        foreach (var r in rooms) parent[r.Id] = r.Id;
        int Root(int x)
        {
            while (parent[x] != x) x = parent[x] = parent[parent[x]];
            return x;
        }
        var linked = new HashSet<(int, int)>();
        foreach (var (a, b) in joined)
        {
            if (!parent.ContainsKey(a) || !parent.ContainsKey(b)) continue;
            parent[Root(a)] = Root(b);
            linked.Add((Math.Min(a, b), Math.Max(a, b)));
        }

        var walls = new List<(GenRoom A, GenRoom B, double Cost)>();
        for (var i = 0; i < rooms.Count; i++)
            for (var j = i + 1; j < rooms.Count; j++)
            {
                if (Between(rooms[i], rooms[j]) is null && Between(rooms[j], rooms[i]) is null) continue;
                var c = cost(rooms[i], rooms[j]);
                if (!double.IsPositiveInfinity(c)) walls.Add((rooms[i], rooms[j], c * rng.Uniform(0.8, 1.25)));
            }

        var rest = new List<(GenRoom, GenRoom, double)>();
        foreach (var (a, b, c) in walls.OrderBy(w => w.Cost))
        {
            if (Root(a.Id) == Root(b.Id))
            {
                if (!linked.Contains((Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id)))) rest.Add((a, b, c));
                continue;
            }
            parent[Root(a.Id)] = Root(b.Id);
            Open(layout, a, b, rng);
        }
        foreach (var (a, b, c) in rest)
            if (rng.Chance(extra / Math.Max(1, c))) Open(layout, a, b, rng);

        return rooms.Select(r => Root(r.Id)).Distinct().Count() == 1;
    }
}

/// <summary>
/// Planta de construção (taverna, porão): um salão corredor, alas de salas coladas parede com parede,
/// e em mapas grandes vários prédios separados por ruas.
/// </summary>
internal static class BuildingLayout
{
    public static Layout? Build(SketchGeneratorOptions o, GenRng rng)
    {
        var layout = new Layout { Width = o.Width, Height = o.Height, Style = LayoutStyle.Building, DoorChance = 0.95 };
        var margin = Math.Min(o.Width, o.Height) >= 20 ? 2 : 1;
        var footprint = new CellRect(margin, margin, o.Width - margin, o.Height - margin);
        var size = Math.Clamp(o.AreaSize, 6, 20);

        var streets = new List<GenRoom>();
        var blocks = new List<CellRect>();
        SplitStreets(layout, footprint, size, rng, streets, blocks, false, false, false, false);

        var rooms = new List<GenRoom>(streets);
        var halls = new HashSet<int>();
        var single = streets.Count == 0;
        foreach (var block in blocks)
        {
            if (single && Math.Min(block.W, block.H) >= 18 && rng.Chance(0.4)) NotchedBlock(layout, block, size, rng, rooms, halls);
            else Block(layout, block, size, rng, rooms, halls, true);
        }
        if (rooms.Count(r => !r.Outdoor) == 0) return null;

        var joined = Touching(streets);
        // Sem salão-corredor, a maior sala faz esse papel: as outras tendem a abrir para ela.
        var hub = halls.Count > 0 ? null : rooms.Where(r => !r.Outdoor).MaxBy(r => r.Bounds.Area);

        double Cost(GenRoom a, GenRoom b)
        {
            bool streetA = streets.Contains(a), streetB = streets.Contains(b);
            if (streetA && streetB) return double.PositiveInfinity;
            if (halls.Contains(a.Id) || halls.Contains(b.Id)) return streetA || streetB ? 0.6 : 0.35;
            if (a == hub || b == hub) return 0.6;
            return streetA || streetB ? 2.2 : 1.0;
        }
        if (!WallPlan.Connect(layout, rooms, Cost, joined, o.ExtraCorridorChance * 1.5, rng)) return null;

        AssignRoles(layout, rooms, halls, joined, rng);
        // Com salão-corredor, a escada de entrada fica numa ponta dele e a saída tende à outra.
        if (halls.Count > 0 && layout.Rooms[halls.Order().First()].Bounds is var hall)
            layout.Axis = (hall.W >= hall.H ? new Vec2(1, 0) : new Vec2(0, 1)) * (rng.Coin() ? 1 : -1);
        return layout;
    }

    /// <summary>
    /// As ruas que já se encontram no chão. Ruas paralelas (de um mapa comprido) não se tocam: são
    /// ligadas por portas através dos prédios.
    /// </summary>
    internal static List<(int, int)> Touching(IReadOnlyList<GenRoom> streets)
    {
        var joined = new List<(int, int)>();
        for (var i = 0; i < streets.Count; i++)
            for (var j = i + 1; j < streets.Count; j++)
            {
                CellRect a = streets[i].Bounds, b = streets[j].Bounds;
                var overlapX = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                var overlapY = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
                if (overlapX >= 0 && overlapY >= 0 && overlapX + overlapY >= 2) joined.Add((streets[i].Id, streets[j].Id));
            }
        return joined;
    }

    internal static void SplitStreets(
        Layout layout, CellRect r, int size, GenRng rng, List<GenRoom> streets, List<CellRect> blocks,
        bool wallLeft, bool wallTop, bool wallRight, bool wallBottom)
    {
        var limit = 3 * size + 16;
        var vertical = r.W >= r.H;
        var length = vertical ? r.W : r.H;
        if (Math.Max(r.W, r.H) <= limit || length < 2 * (size + 6) + 5)
        {
            blocks.Add(new CellRect(
                r.X0 + (wallLeft ? 1 : 0), r.Y0 + (wallTop ? 1 : 0),
                r.X1 - (wallRight ? 1 : 0), r.Y1 - (wallBottom ? 1 : 0)));
            return;
        }
        var cut = (int)(length * rng.Uniform(0.4, 0.6)) - 1;
        var street = vertical
            ? new CellRect(r.X0 + cut, r.Y0, r.X0 + cut + 3, r.Y1)
            : new CellRect(r.X0, r.Y0 + cut, r.X1, r.Y0 + cut + 3);
        var room = layout.AddRoom(RoomRole.Courtyard, street, "rua");
        room.Parts.Add(GenGeometry.Rect(street));
        room.Outdoor = true;
        streets.Add(room);
        if (vertical)
        {
            SplitStreets(layout, r with { X1 = street.X0 }, size, rng, streets, blocks, wallLeft, wallTop, true, wallBottom);
            SplitStreets(layout, r with { X0 = street.X1 }, size, rng, streets, blocks, true, wallTop, wallRight, wallBottom);
        }
        else
        {
            SplitStreets(layout, r with { Y1 = street.Y0 }, size, rng, streets, blocks, wallLeft, wallTop, wallRight, true);
            SplitStreets(layout, r with { Y0 = street.Y1 }, size, rng, streets, blocks, wallLeft, true, wallRight, wallBottom);
        }
    }

    /// <summary>Planta em "L": um canto fica de fora, e o prédio ganha silhueta.</summary>
    private static void NotchedBlock(
        Layout layout, CellRect block, int size, GenRng rng, List<GenRoom> rooms, HashSet<int> halls)
    {
        var nw = (int)(block.W * rng.Uniform(0.3, 0.45));
        var nh = (int)(block.H * rng.Uniform(0.3, 0.45));
        bool right = rng.Coin(), top = rng.Coin();
        var body = top ? block with { Y0 = block.Y0 + nh + 1 } : block with { Y1 = block.Y1 - nh - 1 };
        var wing = new CellRect(
            right ? block.X0 : block.X0 + nw, top ? block.Y0 : block.Y1 - nh,
            right ? block.X1 - nw : block.X1, top ? block.Y0 + nh : block.Y1);
        Block(layout, body, size, rng, rooms, halls, true);
        Block(layout, wing, size, rng, rooms, halls, false);
    }

    private static void Block(
        Layout layout, CellRect block, int size, GenRng rng, List<GenRoom> rooms, HashSet<int> halls, bool wantsHall)
    {
        var horizontal = block.W >= block.H;
        var across = horizontal ? block.H : block.W;
        var wings = new List<CellRect>();
        if (wantsHall && across >= 13)
        {
            var at = (int)(across * rng.Uniform(0.38, 0.55));
            var hall = horizontal
                ? new CellRect(block.X0, block.Y0 + at, block.X1, block.Y0 + at + 2)
                : new CellRect(block.X0 + at, block.Y0, block.X0 + at + 2, block.Y1);
            var room = layout.AddRoom(RoomRole.Junction, hall, "corredor");
            room.Parts.Add(GenGeometry.Rect(hall));
            room.Outdoor = true; // usa o piso de corredor
            rooms.Add(room);
            halls.Add(room.Id);
            if (horizontal)
            {
                wings.Add(block with { Y1 = hall.Y0 - 1 });
                wings.Add(block with { Y0 = hall.Y1 + 1 });
            }
            else
            {
                wings.Add(block with { X1 = hall.X0 - 1 });
                wings.Add(block with { X0 = hall.X1 + 1 });
            }
        }
        else wings.Add(block);

        if (wings.Count == 1)
        {
            Rooms(layout, wings[0], size, rng, rooms, horizontal, 0);
            return;
        }
        // A primeira ala fica antes do salão (encosta nele pelo lado de lá), a segunda depois.
        for (var i = 0; i < wings.Count; i++) HallWing(layout, wings[i], size, rng, rooms, horizontal, hallAfter: i == 0);
    }

    /// <summary>
    /// A ala de um salão: salas lado a lado, todas com uma parede no salão, para ninguém precisar passar
    /// por dentro do quarto de outro. Só uma ala funda demais ganha uma segunda fileira, atrás.
    /// </summary>
    private static void HallWing(
        Layout layout, CellRect wing, int size, GenRng rng, List<GenRoom> rooms, bool alongX, bool hallAfter)
    {
        var depth = alongX ? wing.H : wing.W;
        if (depth <= size + 3)
        {
            Row(layout, wing, size, rng, rooms, alongX);
            return;
        }
        var near = depth * 3 / 5;
        var far = depth - 1 - near;
        int from = alongX ? wing.Y0 : wing.X0, cut = from + (hallAfter ? far : near);
        var first = alongX ? wing with { Y1 = cut } : wing with { X1 = cut };
        var second = alongX ? wing with { Y0 = cut + 1 } : wing with { X0 = cut + 1 };
        Row(layout, first, size, rng, rooms, alongX);
        Row(layout, second, size, rng, rooms, alongX);
    }

    private static void Row(Layout layout, CellRect r, int size, GenRng rng, List<GenRoom> rooms, bool alongX)
    {
        const int Min = 4;
        var length = alongX ? r.W : r.H;
        var longest = Math.Clamp(size - 2, 2 * Min, 2 * Min + 1);
        if (length < 2 * Min + 1 || length <= longest && !rng.Chance(0.4))
        {
            var room = layout.AddRoom(RoomRole.Normal, r);
            room.Parts.Add(GenGeometry.Rect(r));
            rooms.Add(room);
            return;
        }
        var slack = length - (2 * Min + 1);
        var cut = Min + (rng.Between(0, slack) + rng.Between(0, slack)) / 2;
        Row(layout, alongX ? r with { X1 = r.X0 + cut } : r with { Y1 = r.Y0 + cut }, size, rng, rooms, alongX);
        Row(layout, alongX ? r with { X0 = r.X0 + cut + 1 } : r with { Y0 = r.Y0 + cut + 1 }, size, rng, rooms, alongX);
    }

    internal static void Rooms(
        Layout layout, CellRect r, int size, GenRng rng, List<GenRoom> rooms, bool alongX, int depth)
    {
        const int Min = 4;
        var canX = r.W >= 2 * Min + 1;
        var canY = r.H >= 2 * Min + 1;
        var must = r.W > size + 3 || r.H > size + 3;
        var stop = !must && (rng.Chance(0.3) || r.Area <= size * size * 0.55);
        if ((!canX && !canY) || stop)
        {
            var room = layout.AddRoom(RoomRole.Normal, r);
            room.Parts.Add(GenGeometry.Rect(r));
            rooms.Add(room);
            return;
        }
        // No primeiro corte, as salas ficam lado a lado ao longo do salão: todas encostam nele.
        var vertical = depth == 0 && (alongX ? canX : canY)
            ? alongX
            : canX && (!canY || r.W > r.H * 1.15 || (!(r.H > r.W * 1.15) && rng.Coin()));
        var length = vertical ? r.W : r.H;
        var slack = length - (2 * Min + 1);
        var cut = Min + (rng.Between(0, slack) + rng.Between(0, slack)) / 2;
        if (vertical)
        {
            Rooms(layout, r with { X1 = r.X0 + cut }, size, rng, rooms, alongX, depth + 1);
            Rooms(layout, r with { X0 = r.X0 + cut + 1 }, size, rng, rooms, alongX, depth + 1);
        }
        else
        {
            Rooms(layout, r with { Y1 = r.Y0 + cut }, size, rng, rooms, alongX, depth + 1);
            Rooms(layout, r with { Y0 = r.Y0 + cut + 1 }, size, rng, rooms, alongX, depth + 1);
        }
    }

    /// <summary>
    /// O salão da taverna, a cozinha com porta para ele, e o resto. Quem é passagem para outra sala nunca
    /// é quarto: vira depósito ou sala de estudo.
    /// </summary>
    private static void AssignRoles(
        Layout layout, List<GenRoom> rooms, HashSet<int> halls, List<(int, int)> joined, GenRng rng)
    {
        var inner = rooms.Where(r => !r.Outdoor && !halls.Contains(r.Id) && r.Role == RoomRole.Normal)
            .OrderByDescending(r => r.Bounds.Area).ThenBy(r => r.Id).ToList();
        if (inner.Count == 0) return;
        bool Neighbour(GenRoom a, GenRoom b) => a != b && b.Bounds.Area >= 12 && WallPlan.Adjacent(a, b);
        bool Linked(GenRoom a, GenRoom b) =>
            layout.Corridors.Any(c => c.A == a.Id && c.B == b.Id || c.A == b.Id && c.B == a.Id);

        // O salão da taverna é a maior sala que tem onde pôr a cozinha ao lado, de preferência aberta
        // direto para o salão-corredor: o freguês não passa pela cozinha nem pelo quarto de ninguém.
        var common = inner.OrderByDescending(r => inner.Any(other => Neighbour(r, other)))
            .ThenByDescending(r => layout.Corridors.Any(c => c.A == r.Id && halls.Contains(c.B) || c.B == r.Id && halls.Contains(c.A)))
            .First();
        common.Role = RoomRole.CommonRoom;
        var kitchen = inner.Where(r => Neighbour(common, r))
            .OrderByDescending(r => Linked(common, r)).ThenByDescending(r => r.Bounds.Area).ThenBy(r => r.Id)
            .FirstOrDefault();
        if (kitchen is not null && (Linked(common, kitchen) || WallPlan.Open(layout, common, kitchen, rng)))
            kitchen.Role = RoomRole.Kitchen;

        // Passagem é a sala sem a qual alguma outra fica sem caminho até o salão.
        var root = halls.Count > 0 ? halls.Order().First() : common.Id;
        var links = layout.Corridors.Select(c => (c.A, c.B)).Concat(joined).ToList();
        int Reached(int without)
        {
            var seen = new HashSet<int> { root };
            var stack = new Stack<int>([root]);
            while (stack.TryPop(out var id))
                foreach (var (a, b) in links)
                {
                    var next = a == id ? b : b == id ? a : -1;
                    if (next >= 0 && next != without && seen.Add(next)) stack.Push(next);
                }
            return seen.Count;
        }
        var all = Reached(-1);

        var studies = 0;
        var pantry = false;
        foreach (var room in inner.Where(r => r.Role == RoomRole.Normal).OrderBy(r => r.Id))
        {
            var passage = room.Id != root && Reached(room.Id) < all - 1;
            var roomy = room.Bounds.Area >= 20 && Math.Min(room.Bounds.W, room.Bounds.H) >= 4;
            var options = new List<(RoomRole, double)>
            {
                (RoomRole.Storage, room.Bounds.Area <= 20 ? 3 : 1.2),
                (RoomRole.Study, roomy && studies < 1 ? 1 : 0),
                // Quartos são o normal de uma taverna, mas nunca um por onde os outros passam.
                (RoomRole.Bedroom, passage || room.Bounds.Area <= 12 ? 0 : room.Bounds.Area <= 60 ? 7 : 3),
            };
            // A primeira sala pequena junto da cozinha é a despensa.
            if (!pantry && kitchen is not null && Linked(kitchen, room) && room.Bounds.Area <= 36)
            {
                room.Role = RoomRole.Storage;
                pantry = true;
            }
            else room.Role = rng.Weighted(options.Where(x => x.Item2 > 0).ToList());
            if (room.Role == RoomRole.Study) studies++;
        }

        // A entrada fica no salão-corredor (ou no salão grande); a saída é um alçapão nos fundos.
        layout.EntranceRoom = root;
    }
}

/// <summary>
/// Fortaleza: muralha com ronda de 2 quadrados e torres redondas nos cantos (e no meio dos lados),
/// portaria embaixo, pátio central, quartéis em fileiras iguais dos dois lados e a torre de menagem
/// ao fundo. Em mapas grandes, o miolo vira uma vila de blocos e ruas.
/// </summary>
internal static class FortressLayout
{
    public static Layout? Build(SketchGeneratorOptions o, GenRng rng)
    {
        int w = o.Width, h = o.Height;
        if (Math.Min(w, h) < 28) return null;
        var layout = new Layout { Width = w, Height = h, Style = LayoutStyle.Fortress, DoorChance = 0.9 };
        var size = Math.Clamp(o.AreaSize, 6, 20);
        const int Margin = 2;
        var tower = Math.Clamp((int)Math.Round(Math.Min(w, h) * 0.075), 3, 6);
        var push = (int)Math.Ceiling((tower + 0.5) / Math.Sqrt(2) - 1);
        int x0 = Margin + tower + push - 1, x1 = w - x0, y0 = x0, y1 = h - y0;

        var rooms = new List<GenRoom>();
        var joined = new List<(int, int)>();
        GenRoom Space(RoomRole role, CellRect r, string shape, Vec2[]? part = null, bool outdoor = false)
        {
            var room = layout.AddRoom(role, r, shape);
            room.Parts.Add(part ?? GenGeometry.Rect(r));
            room.Outdoor = outdoor;
            rooms.Add(room);
            return room;
        }

        // Ronda (4 trechos) e torres.
        var north = Space(RoomRole.Junction, new CellRect(x0 - 1, y0 - 1, x1 + 1, y0 + 1), "ronda", outdoor: true);
        var south = Space(RoomRole.Junction, new CellRect(x0 - 1, y1 - 1, x1 + 1, y1 + 1), "ronda", outdoor: true);
        var west = Space(RoomRole.Junction, new CellRect(x0 - 1, y0 + 1, x0 + 1, y1 - 1), "ronda", outdoor: true);
        var east = Space(RoomRole.Junction, new CellRect(x1 - 1, y0 + 1, x1 + 1, y1 - 1), "ronda", outdoor: true);
        var ring = new[] { north, south, west, east };
        foreach (var side in ring.Skip(1)) joined.Add((north.Id, side.Id));

        // Um só feitio de torre por fortaleza: redonda, octogonal ou quadrada.
        var towerStyle = rng.Weighted<string>([("redonda", 5), ("octogonal", 3), ("quadrada", 2)]);
        var cut = towerStyle == "quadrada" ? 1 : Math.Max(2, (int)Math.Round(tower * 0.6));
        Vec2[] TowerShape(CellRect b) => towerStyle == "redonda"
            ? GenGeometry.Circle(b.Cx, b.Cy, b.W / 2.0)
            : GenGeometry.Chamfered(b, Math.Min(cut, b.W / 2 - 1));

        foreach (var (cx, cy, anchor) in new[]
                 {
                     (x0 - push + 1, y0 - push + 1, north), (x1 + push - 1, y0 - push + 1, north),
                     (x0 - push + 1, y1 + push - 1, south), (x1 + push - 1, y1 + push - 1, south),
                 })
        {
            var bounds = new CellRect(cx - tower, cy - tower, cx + tower, cy + tower);
            var t = Space(RoomRole.Tower, bounds, "torre", TowerShape(bounds));
            joined.Add((anchor.Id, t.Id));
        }

        // Torres no meio dos lados longos (saliências para fora), em posições espelhadas.
        var bulge = Math.Min(tower, y0 - 1 - Margin);
        void MidTowers(int from, int to, Func<double, (Vec2 C, Vec2 Out)> side, GenRoom anchor)
        {
            var count = (to - from) / (4 * tower + 14);
            for (var k = 1; k <= count; k++)
            {
                var at = Math.Round(from + (to - from) * k / (count + 1.0));
                var (center, outward) = side(at);
                var along = new Vec2(-outward.Y, outward.X);
                var k2 = Math.Min(cut, bulge - 1);
                Vec2[] apse = towerStyle == "redonda"
                    ? GenGeometry.Apse(center, outward, tower, bulge)
                    :
                    [
                        center - along * tower - outward * 0.5,
                        center - along * tower + outward * (bulge - k2),
                        center - along * (tower - k2) + outward * bulge,
                        center + along * (tower - k2) + outward * bulge,
                        center + along * tower + outward * (bulge - k2),
                        center + along * tower - outward * 0.5,
                    ];
                var cells = new CellRect(
                    (int)apse.Min(p => p.X), (int)apse.Min(p => p.Y),
                    (int)Math.Ceiling(apse.Max(p => p.X)), (int)Math.Ceiling(apse.Max(p => p.Y)));
                var t = Space(RoomRole.Tower, cells, "torre", apse);
                joined.Add((anchor.Id, t.Id));
            }
        }
        if (bulge >= 2)
        {
            MidTowers(x0, x1, x => (new Vec2(x, y0 - 1), new Vec2(0, -1)), north);
            MidTowers(y0, y1, y => (new Vec2(x0 - 1, y), new Vec2(-1, 0)), west);
            MidTowers(y0, y1, y => (new Vec2(x1 + 1, y), new Vec2(1, 0)), east);
        }

        // Portaria embaixo, para fora da muralha.
        var parity = w % 2;
        var gateWidth = 6 + parity;
        var left = (w - gateWidth) / 2;
        var gatehouse = Space(RoomRole.Gatehouse, new CellRect(left, y1 - 1, left + gateWidth, h - Margin), "portaria");
        joined.Add((south.Id, gatehouse.Id));

        // Às vezes, duas torres menores guardam o portão.
        var flank = Math.Min(3, (h - Margin - y1 + 1) / 2);
        if (flank >= 2 && left - 2 * flank + 1 > Margin + 2 * tower + 2 && rng.Chance(0.4))
            foreach (var cx in new[] { left - flank + 1, left + gateWidth + flank - 1 })
            {
                var bounds = new CellRect(cx - flank, y1 - 1, cx + flank, y1 - 1 + 2 * flank);
                var t = Space(RoomRole.Tower, bounds, "torre", TowerShape(bounds));
                joined.Add((gatehouse.Id, t.Id));
            }

        var ward = new CellRect(x0 + 2, y0 + 2, x1 - 2, y1 - 2);
        if (ward.W < 14 || ward.H < 12) return null;

        var gate = 3 + (parity == 0 ? 1 : 0);
        if (ward.W > 4 * size + 22 || ward.H > 4 * size + 22) Town(layout, ward, size, rng, rooms, joined, Space);
        else Castle(layout, ward, size, rng, rooms, joined, Space, o.ExtraCorridorChance);

        // O portão: da ronda para o pátio (ou para a sala que estiver embaixo, no meio).
        var inner = rooms.Where(r => !ring.Contains(r) && r.Role is not (RoomRole.Tower or RoomRole.Gatehouse) &&
                                     r.Bounds.Y1 == ward.Y1 && r.Bounds.X0 <= w / 2 - 1 && r.Bounds.X1 >= w / 2 + 1)
            .OrderByDescending(r => r.Outdoor).FirstOrDefault();
        if (inner is not null && WallPlan.Open(layout, inner, south, rng, gate, 1)) joined.Add((inner.Id, south.Id));

        double Cost(GenRoom a, GenRoom b)
        {
            var wallWalk = ring.Contains(a) || ring.Contains(b);
            if (a.Role == RoomRole.Tower || b.Role == RoomRole.Tower) return double.PositiveInfinity;
            if (wallWalk) return 2.6;
            return a.Outdoor || b.Outdoor ? 0.5 : 1.0;
        }
        if (!WallPlan.Connect(layout, rooms, Cost, joined, o.ExtraCorridorChance, rng)) return null;

        layout.EntranceRoom = gatehouse.Id;
        layout.Axis = new Vec2(0, -1);
        return layout;
    }

    private static void Castle(
        Layout layout, CellRect ward, int size, GenRng rng, List<GenRoom> rooms, List<(int, int)> joined,
        Func<RoomRole, CellRect, string, Vec2[]?, bool, GenRoom> space, double extra)
    {
        var mirror = ward.X0 + ward.X1; // x -> mirror - x
        var courtWidth = Math.Clamp((int)Math.Round(ward.W * rng.Uniform(0.36, 0.52)), 5, ward.W - 8);
        if ((ward.W - courtWidth) % 2 != 0) courtWidth++;
        var courtHeight = Math.Clamp((int)Math.Round(ward.H * rng.Uniform(0.45, 0.62)), 5, ward.H - 6);
        var cx0 = ward.X0 + (ward.W - courtWidth) / 2;
        var court = space(RoomRole.Courtyard, new CellRect(cx0, ward.Y1 - courtHeight, cx0 + courtWidth, ward.Y1),
            "pátio", null, true);

        // O que há no pátio: uma capela isolada, um campo de treino ou um poço.
        var feature = rng.Weighted<string>([("pátio", 4), ("capela", courtWidth >= 11 && courtHeight >= 11 ? 4 : 0),
            ("pátio de treino", courtWidth >= 9 ? 2 : 0)]);
        if (feature == "capela") Chapel(layout, court, rng, space, joined);
        else court.Shape = feature;

        // Torre de menagem: o grande salão encosta no pátio; atrás dele, trono e tesouro.
        var keepTop = ward.Y0;
        var keepBottom = court.Bounds.Y0 - 1;
        var keepWidth = Math.Min(ward.W, courtWidth + 2 * rng.Between(1, 3));
        var kx0 = ward.X0 + (ward.W - keepWidth) / 2;
        var keepHeight = keepBottom - keepTop;
        var hallHeight = keepHeight >= 10 ? Math.Max(5, (int)Math.Round(keepHeight * 0.58)) : keepHeight;
        var hall = space(RoomRole.Keep, new CellRect(kx0, keepBottom - hallHeight, kx0 + keepWidth, keepBottom),
            "salão", null, false);
        if (WallPlan.Open(layout, hall, court, rng, 3, 1)) joined.Add((hall.Id, court.Id));
        if (hall.Bounds.W >= 8 && hall.Bounds.H >= 8) layout.Colonnade(hall);
        var back = keepHeight - hallHeight - 1;
        if (back >= 3)
        {
            var top = new CellRect(kx0, keepTop, kx0 + keepWidth, keepTop + back);
            var columns = keepWidth >= 15 ? 3 : keepWidth >= 9 ? 2 : 1;
            var each = (keepWidth - (columns - 1)) / columns;
            for (var c = 0; c < columns; c++)
            {
                var x = top.X0 + c * (each + 1);
                var right = c == columns - 1 ? top.X1 : x + each;
                var role = columns == 1 || c == columns / 2 ? RoomRole.Treasury : RoomRole.Storage;
                var room = space(role, new CellRect(x, top.Y0, right, top.Y1), "retangular", null, false);
                if (WallPlan.Open(layout, room, hall, rng)) joined.Add((room.Id, hall.Id));
            }
        }

        // Quartéis ao lado do pátio, em salas iguais; o lado direito é o espelho do esquerdo.
        var stripWidth = cx0 - 1 - ward.X0;
        var count = Math.Max(1, (courtHeight + 1) / 6);
        var bunk = (courtHeight - (count - 1)) / count;
        if (stripWidth >= 3)
        {
            var columns = stripWidth >= 11 ? 2 : 1;
            var columnWidth = (stripWidth - (columns - 1)) / columns;
            for (var k = 0; k < count; k++)
            {
                var y = court.Bounds.Y0 + k * (bunk + 1);
                var bottom = k == count - 1 ? ward.Y1 : y + bunk;
                foreach (var mirrored in new[] { false, true })
                {
                    GenRoom? previous = court;
                    for (var c = 0; c < columns; c++)
                    {
                        var right = cx0 - 1 - c * (columnWidth + 1);
                        var rect = new CellRect(c == columns - 1 ? ward.X0 : right - columnWidth, y, right, bottom);
                        if (mirrored) rect = new CellRect(mirror - rect.X1, rect.Y0, mirror - rect.X0, rect.Y1);
                        var room = space(RoomRole.Barracks, rect, "quartel", null, false);
                        if (previous is not null && WallPlan.Open(layout, room, previous, rng))
                            joined.Add((room.Id, previous.Id));
                        previous = room;
                    }
                }
            }
        }

        // Cantos ao lado da torre: mais salas (arsenal, depósito), espelhadas.
        var sideWidth = kx0 - 1 - ward.X0;
        if (sideWidth >= 4 && keepHeight >= 4)
        {
            var left = new CellRect(ward.X0, keepTop, kx0 - 1, keepBottom);
            var before = rooms.Count;
            BuildingLayout.Rooms(layout, left, size, rng, rooms, false, 1);
            var made = rooms.Skip(before).ToList();
            foreach (var room in made)
            {
                room.Role = RoomRole.Storage;
                var r = room.Bounds;
                var twin = space(RoomRole.Storage, new CellRect(mirror - r.X1, r.Y0, mirror - r.X0, r.Y1),
                    "retangular", null, false);
                _ = twin;
            }
        }
    }

    /// <summary>Uma capela solta no meio do pátio: o pátio vira um anel em volta da parede dela.</summary>
    private static void Chapel(
        Layout layout, GenRoom court, GenRng rng, Func<RoomRole, CellRect, string, Vec2[]?, bool, GenRoom> space,
        List<(int, int)> joined)
    {
        var c = court.Bounds;
        var width = Math.Clamp(c.W - 6, 5, 9);
        if ((c.W - width) % 2 != 0) width--;
        var height = Math.Clamp(c.H - 6, 5, 9);
        var x = c.X0 + (c.W - width) / 2;
        var y = c.Y0 + (c.H - height) / 2;
        var r = new CellRect(x, y, x + width, y + height);
        var hole = r.Inflate(1);
        court.Parts.Clear();
        court.Parts.Add(GenGeometry.Rect(c with { Y1 = hole.Y0 }));
        court.Parts.Add(GenGeometry.Rect(c with { Y0 = hole.Y1 }));
        court.Parts.Add(GenGeometry.Rect(new CellRect(c.X0, hole.Y0 - 1, hole.X0, hole.Y1 + 1)));
        court.Parts.Add(GenGeometry.Rect(new CellRect(hole.X1, hole.Y0 - 1, c.X1, hole.Y1 + 1)));
        court.Shape = "pátio com capela";

        var octagon = Math.Abs(width - height) <= 2 && rng.Chance(0.5);
        var chapel = space(RoomRole.Chapel, r, octagon ? "octogonal" : "retangular",
            octagon ? GenGeometry.Chamfered(r, 2) : null, false);
        var door = width % 2 == 0 ? 2 : 1;
        var left = r.X0 + (width - door) / 2;
        var passage = new GenCorridor { Width = door, A = chapel.Id, B = court.Id };
        passage.Path.Add(new Vec2(left + door / 2.0, r.Y1 - 1));
        passage.Path.Add(new Vec2(left + door / 2.0, r.Y1 + 2));
        passage.Parts.Add(GenGeometry.Rect(left, r.Y1 - 1, left + door, r.Y1 + 1.5));
        layout.Corridors.Add(passage);
        layout.Doorways.Add(new Doorway(new Vec2(left + door / 2.0, r.Y1 + 0.5), new Vec2(0, 1), door, chapel.Id, 0.9));
        joined.Add((chapel.Id, court.Id));
    }

    private static void Town(
        Layout layout, CellRect ward, int size, GenRng rng, List<GenRoom> rooms, List<(int, int)> joined,
        Func<RoomRole, CellRect, string, Vec2[]?, bool, GenRoom> space)
    {
        var streets = new List<GenRoom>();
        var blocks = new List<CellRect>();
        BuildingLayout.SplitStreets(layout, ward, size, rng, streets, blocks, false, false, false, false);
        rooms.AddRange(streets);
        joined.AddRange(BuildingLayout.Touching(streets));

        // O bloco no alto, mais perto do meio, é a torre de menagem com o grande salão.
        var keep = blocks.OrderBy(b => b.Y0).ThenBy(b => Math.Abs(b.Cx - ward.Cx)).First();
        foreach (var block in blocks)
        {
            if (block == keep)
            {
                var hallHeight = Math.Min(block.H, Math.Max(7, block.H / 2));
                var great = space(RoomRole.Keep, block with { Y0 = block.Y1 - hallHeight }, "salão", null, false);
                if (great.Bounds.W >= 8 && great.Bounds.H >= 8) layout.Colonnade(great);
                if (block.H - hallHeight - 1 >= 4)
                    BuildingLayout.Rooms(layout, block with { Y1 = block.Y1 - hallHeight - 1 }, size, rng, rooms, true, 1);
                continue;
            }
            // Praça: de vez em quando um bloco fica aberto, com piso de rua.
            if (rng.Chance(0.12))
            {
                space(RoomRole.Courtyard, block, "praça", null, true);
                continue;
            }
            var before = rooms.Count;
            BuildingLayout.Rooms(layout, block, size, rng, rooms, block.W >= block.H, 0);
            foreach (var room in rooms.Skip(before))
                room.Role = rng.Chance(0.5) ? RoomRole.Barracks : RoomRole.Storage;
        }
    }
}
