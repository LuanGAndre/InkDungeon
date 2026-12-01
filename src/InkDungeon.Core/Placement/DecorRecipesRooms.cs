using InkDungeon.Core.Generation;

namespace InkDungeon.Core;

/// <summary>As salas de morar, guardar e trabalhar.</summary>
internal sealed partial class DecorRoomPainter
{
    private const double BedPitch = 2.1;

    // ---------- Depósito ----------

    public void Storeroom()
    {
        DensityCap = 0.25;
        var corners = ShuffledCorners();
        var used = new List<DecorCorner>();
        var nests = Math.Clamp((int)Math.Round(Area / 30), 1, 3);
        foreach (var corner in corners)
        {
            if (used.Count >= nests) break;
            if (used.Any(u => Vec2.Distance(u.Point, corner.Point) < 2.5) || Gone()) continue;
            if (BarrelNest(corner, Rng.Between(2, 4))) used.Add(corner);
        }

        var stacks = Math.Clamp((int)(Room.Perimeter / 7), 1, 4);
        for (var k = 0; k < stacks; k++)
            if (!Gone()) PlaceOnWall("storage");

        var crates = Rng.Between(0, 2);
        for (var k = 0; k < crates; k++) PlaceOnWall(Rng.Chance(0.35) ? "crate-large" : "crate");
        if (Area >= 14 && Rng.Chance(0.5)) PlaceOnWall("shelf");

        foreach (var corner in corners.Where(c => !used.Any(u => Vec2.Distance(u.Point, c.Point) < 1.5)))
            if (SackHeap(corner, Rng.Between(2, 4)))
                break;

        // A pilha do meio tem um desenho só: uma por mapa; nos outros depósitos, mais carga na parede.
        if (Area >= 40)
        {
            if (!Numbers.CentrePile && MiddlePiece("storage-pile", 1.4)) Numbers.CentrePile = true;
            else PlaceOnWall("storage");
        }
    }

    /// <summary>Uma peça solta no meio, longe das entradas.</summary>
    private bool MiddlePiece(string role, double clear, double? angle = null)
    {
        var candidates = Inner(clear)
            .Select(p => (At: p, Score: Math.Min(MouthDistance(p), 4) - Vec2.Distance(p, Room.Heart) * 0.4 + Rng.Uniform(0, 0.8)))
            .OrderByDescending(c => c.Score).ThenBy(c => c.At.Y).ThenBy(c => c.At.X)
            .Select(c => new DecorSpot(R(role), c.At, angle ?? DecorArranger.Normalize(Room.AxisAngle + 90 * Rng.Next(4))));
        return TryFirst(candidates, 20) is not null;
    }

    // ---------- Mesas ----------

    /// <summary>
    /// Uma mesa com assentos virados para ela. Se quem pede quer assentos, a mesa só fica onde couber
    /// pelo menos um (ou dois, se pedir mais de um): mesa pelada no meio parece esquecida.
    /// </summary>
    public bool TableSet(Vec2 at, string table, int seats, double angle, string seat = "chair")
    {
        var cluster = Numbers.NewCluster();
        var spot = new DecorSpot(R(table), at, DecorArranger.Normalize(angle)) { Cluster = cluster, WallClearance = 0.45 };
        if (!_space.Fits(spot, Room)) return false;

        var (width, height) = spot.Role.MaxSize;
        var chair = R(seat);
        var reach = chair.MaxSize.Height / 2 - 0.12;
        List<(Vec2 Edge, Vec2 Out)> places = [];
        if (spot.Role.Shape == DecorShape.Round)
        {
            var start = Rng.Next(4) * 45.0;
            for (var k = 0; k < 4; k++)
            {
                var direction = Vec2.FromAngle(start + k * 90 + (k % 2) * 180);
                places.Add((direction * (width / 2), direction));
            }
        }
        else
        {
            // Primeiro os lados compridos, em pares de frente um para o outro; depois as pontas.
            var side = Rng.Coin() ? 1 : -1;
            foreach (var x in new[] { -0.22 * side, 0.22 * side })
            {
                places.Add((new Vec2(x * width, -height / 2), new Vec2(0, -1)));
                places.Add((new Vec2(-x * width, height / 2), new Vec2(0, 1)));
            }
            places.Add((new Vec2(-width / 2, 0), new Vec2(-1, 0)));
            places.Add((new Vec2(width / 2, 0), new Vec2(1, 0)));
        }

        var chosen = new List<DecorSpot>();
        foreach (var (edge, outward) in places)
        {
            if (chosen.Count >= seats) break;
            var position = at + (edge + outward * reach).Rotate(angle);
            var front = (-outward).Rotate(angle);
            var around = new DecorSpot(chair, position, DecorArranger.Normalize(DecorFrame.Facing(front) + Rng.Uniform(-12, 12)))
                { Cluster = cluster, WallClearance = 0.02 };
            if (_space.Fits(around, Room, [spot, .. chosen])) chosen.Add(around);
        }
        if (chosen.Count < Math.Min(2, seats) || !Try(spot)) return false;
        foreach (var around in chosen) Try(around);
        return true;
    }

    /// <summary>De quanto a quanto as mesas de uma sala ficam umas das outras.</summary>
    private const double TableSpacing = 3.2;

    private readonly List<Vec2> _tables = [];

    /// <summary>Uma mesa onde sobrar lugar, longe das entradas e perto do meio.</summary>
    public bool TableSomewhere(string table, int seats, string seat = "chair", double? angle = null)
    {
        var turn = angle ?? (Frame.Width >= Frame.Length ? Frame.Across : Frame.Along);
        var candidates = Inner(1.2)
            .Where(p => _tables.All(t => Vec2.Distance(t, p) >= TableSpacing))
            .Select(p => (At: p, Score: Math.Min(MouthDistance(p), 4) - Vec2.Distance(p, Room.Heart) * 0.35 + Rng.Uniform(0, 0.7)))
            .OrderByDescending(c => c.Score).ThenBy(c => c.At.Y).ThenBy(c => c.At.X)
            .Take(24);
        foreach (var (at, _) in candidates)
        {
            if (!TableSet(at, table, seats, turn, seat)) continue;
            _tables.Add(at);
            return true;
        }
        return false;
    }

    // ---------- Alojamento e quartos ----------

    /// <summary>Camas em fileira, com a cabeceira na parede.</summary>
    private int BedRow(DecorWall wall, int max, bool soldiers)
    {
        var bed = R("bed");
        var width = bed.MaxSize.Width;
        if (wall.Length < width + 0.4 || max <= 0) return 0;
        var count = Math.Clamp((int)((wall.Length - 0.4 - width) / BedPitch) + 1, 1, max);
        var placed = 0;
        for (var k = 0; k < count; k++)
        {
            var u = wall.Length / 2 + (k - (count - 1) / 2.0) * BedPitch;
            if (Gone()) continue;
            var spot = OnWall(bed, wall, u);
            if (soldiers && Rng.Chance(0.2))
                spot = new DecorSpot(R("bedroll"), spot.Center, spot.Angle) { WallClearance = 0.1 };
            if (Try(spot)) placed++;
        }
        return placed;
    }

    public void Quarters()
    {
        DensityCap = 0.3;
        var wanted = Math.Clamp((int)Math.Round(Area / 9), 2, 8);
        var placed = 0;
        DecorWall? row = null;
        foreach (var wall in LongWalls(2.2).Take(4))
        {
            var got = BedRow(wall, wanted - placed, soldiers: true);
            if (got == 0) continue;
            placed += got;
            row = wall;
            break;
        }
        // Numa sala larga, outra fileira na parede da frente.
        if (row is { } first && placed < wanted && Room.ShortSide >= 7)
        {
            var opposite = Room.Walls.Where(w => w.Inward.Dot(first.Inward) < -0.9 && w.Length >= 2.2)
                .OrderByDescending(w => w.Length).ToList();
            if (opposite.Count > 0) placed += BedRow(opposite[0], wanted - placed, soldiers: true);
        }
        else if (placed < Math.Min(2, wanted))
            foreach (var wall in LongWalls(2.2).Where(w => w != row).Take(3))
            {
                placed += BedRow(wall, wanted - placed, soldiers: true);
                if (placed >= 2) break;
            }

        var tables = Area >= 50 ? 2 : 1;
        for (var k = 0; k < tables; k++)
            TableSomewhere(Rng.Chance(0.55) ? "table" : "table-round", Rng.Between(2, 4), Rng.Chance(0.5) ? "stool" : "chair");
        if (Area >= 28) PlaceOnWall(Rng.Chance(0.5) ? "weapon-rack" : "weapon-rack-small");
        var corners = ShuffledCorners();
        if (corners.Count > 0 && BarrelNest(corners[0], Rng.Between(1, 3)) && corners.Count > 1 && Rng.Chance(0.4))
            SackHeap(corners[1], 1);
    }

    /// <summary>
    /// O alojamento dos soldados: as camas vêm primeiro (pelo menos duas onde couberem, e uma a cada
    /// 8 quadrados), em fileira e depois em qualquer vaga de parede; onde nem assim, sacos de dormir.
    /// </summary>
    public void Barracks()
    {
        DensityCap = 0.4;
        var wanted = Math.Clamp((int)Math.Round(Area / 8), 2, 8);
        var placed = 0;
        DecorWall? row = null;
        foreach (var wall in LongWalls(2.2).Take(4))
        {
            var got = BedRow(wall, wanted, soldiers: false);
            if (got == 0) continue;
            placed += got;
            row = wall;
            break;
        }
        // Numa sala larga, outra fileira na parede da frente.
        if (row is { } first && placed < wanted && Room.ShortSide >= 5.5 &&
            Room.Walls.Where(w => w.Inward.Dot(first.Inward) < -0.9 && w.Length >= 2.2)
                .OrderByDescending(w => w.Length).Cast<DecorWall?>().FirstOrDefault() is { } opposite)
            placed += BedRow(opposite, wanted - placed, soldiers: false);

        // Numa ruína, parte das camas já sumiu: só se garante o par.
        var goal = Wear == DecorWear.Ruined ? 2 : wanted;
        var bed = R("bed");
        while (placed < goal)
        {
            var more = WallSlots(bed, 0.05, step: 0.25)
                .Select(c => (c.Spot, Score: WallScore(c.Spot, c.Wall, c.U)))
                .OrderByDescending(c => c.Score).ThenBy(c => c.Spot.Center.Y).ThenBy(c => c.Spot.Center.X)
                .Select(c => c.Spot with { Essential = placed < 2 });
            if (TryFirst(more, 80) is null) break;
            placed++;
        }
        if (placed < 2)
        {
            var turn = Room.AxisAngle;
            foreach (var at in NearWallPoints(0.45, 1.6, 0.25))
            {
                if (placed >= 2) break;
                if (Try(Spot("bedroll", at, turn)) || Try(Spot("bedroll", at, turn + 90))) placed++;
            }
        }

        if (Area >= 28)
            TableSomewhere(Rng.Chance(0.55) ? "table" : "table-round", Rng.Between(2, 3), "stool");
        PlaceOnWall(Rng.Chance(0.5) ? "weapon-rack-small" : "crate");
        if (Area >= 24) PlaceOnWall(RackKind());
        var corners = ShuffledCorners();
        if (corners.Count > 0) BarrelNest(corners[0], Rng.Between(1, 2));
    }

    /// <summary>
    /// Um quarto grande é um dormitório: camas numa fileira (duas, se for largo), e não três perdidas
    /// nos cantos. False quando nenhuma parede comporta uma fileira.
    /// </summary>
    private bool Dormitory()
    {
        var perRow = Math.Clamp((int)(Area / 14), 5, 10);
        var placed = 0;
        DecorWall? row = null;
        foreach (var wall in LongWalls(4.5).Take(3))
        {
            placed += BedRow(wall, perRow - placed, soldiers: false);
            if (placed < 2) continue;
            row = wall;
            break;
        }
        if (row is not { } first) return false;
        if (Room.ShortSide >= 7)
        {
            var opposite = Room.Walls.Where(w => w.Inward.Dot(first.Inward) < -0.9 && w.Length >= 4.5)
                .OrderByDescending(w => w.Length).ToList();
            if (opposite.Count > 0) BedRow(opposite[0], perRow - 2, soldiers: false);
        }
        PlaceOnWall("wardrobe");
        PlaceOnWall("wardrobe");
        for (var k = 0; k <= Math.Min((int)(Area / 45), 4); k++)
            TableSomewhere(Rng.Chance(0.5) ? "table" : "table-round", Rng.Between(2, 4), "stool");
        Along(["chest-drawers", "wardrobe"], (int)(Area / 40));
        if (Rng.Chance(0.6)) PlaceOnWall(Rng.Chance(0.5) ? "crate" : "crate-large");
        else InAnyCorner("barrel", 0.0);
        return true;
    }

    public void Bedroom()
    {
        DensityCap = 0.32;
        if (Area >= 48 && Dormitory()) return;
        var beds = Area >= 36 ? 3 : Area >= 22 ? 2 : 1;
        DecorSpot? first = null;
        for (var k = 0; k < beds; k++)
        {
            // Cabeceira na parede, de preferência encostada num canto.
            var bed = PlaceOnWall("bed", (spot, wall, u) =>
            {
                var flush = Math.Min(u, wall.Length - u) - spot.Role.MaxSize.Width / 2 < 0.45;
                return Math.Min(MouthDistance(spot.Center), 4) + (flush ? 2.5 : 0) + Rng.Uniform(0, 1);
            });
            first ??= bed;
        }
        if (Area >= 12) PlaceOnWall("wardrobe");
        if (first is not null && Rng.Chance(0.55))
        {
            // Um tapetinho ao pé ou ao lado da cama.
            var front = Vec2.FromAngle(first.Angle + 90);
            var (width, depth) = first.Role.MaxSize;
            Rug("rug-small", first.Center + front * (depth / 2 + 0.5), first.Angle);
            if (Rng.Chance(0.3))
                Try(Spot("candles", first.Center - front * (depth / 2 - 0.3) + front.Perp * (width / 2 + 0.35), 0));
        }
        if (Area >= 20) TableSomewhere("table-round", Rng.Between(1, 2), "stool");
        if (Rng.Chance(0.6)) PlaceOnWall(Rng.Chance(0.5) ? "crate" : "crate-large");
        else InAnyCorner("barrel", 0.0);
    }

    /// <summary>Um tapete, no lugar ou um pouco mais para o meio da sala: ele precisa caber inteiro.</summary>
    private void Rug(string role, Vec2 at, double angle)
    {
        var inward = (Room.Heart - at).Unit;
        TryFirst(new[] { 0.0, 0.3, 0.6, 0.9 }.Select(d => Spot(role, at + inward * d, angle)));
    }

    // ---------- Taverna e cozinha ----------

    public void Tavern()
    {
        DensityCap = 0.42;
        var bar = Bar() ?? FreeBar();
        Hearth(bar);
        // Cresce com o salão: um salão grande com meia dúzia de mesas parece fechado.
        var tables = Math.Clamp((int)(Area / 10), 1, 30);
        var grid = new List<Vec2>();
        var candidates = Inner(1.3).Select(p => (At: p, Key: Rng.NextDouble() - Math.Min(MouthDistance(p), 3) * 0.2))
            .OrderBy(c => c.Key).ThenBy(c => c.At.Y).ThenBy(c => c.At.X).Select(c => c.At);
        foreach (var at in candidates)
        {
            if (grid.Count >= tables) break;
            if (grid.Any(g => Vec2.Distance(g, at) < 2.7)) continue;
            var round = Rng.Chance(0.65);
            if (TableSet(at, round ? "table-round" : "table", Rng.Between(2, 4),
                    round ? Rng.Uniform(-180, 180) : Frame.Across + (Frame.Width < Frame.Length ? 90 : 0),
                    Rng.Chance(0.55) ? "stool" : "chair"))
                grid.Add(at);
        }
        Along(["shelf", "ac-adega-de-vinhos", "fancy-bench", "shelf-long"], 1 + (int)(Area / 30));
        var corners = ShuffledCorners();
        if (corners.Count > 0) BarrelNest(corners[0], 3);
        if (corners.Count > 1) BarrelNest(corners[1], 2);
        if (corners.Count > 2) SackHeap(corners[2], Rng.Between(1, 3));
    }

    /// <summary>
    /// O balcão sai de uma parede, paralelo à parede de trás, com um corredor para o taverneiro:
    /// barris atrás e banquinhos na frente.
    /// </summary>
    private DecorSpot? Bar()
    {
        const double lane = 1.15;
        var corners = Room.Corners.OrderByDescending(c => Math.Min(MouthDistance(c.Point), 5) + Rng.Uniform(0, 1)).ToList();
        foreach (var corner in corners)
        {
            var arms = CornerArms(corner);
            foreach (var (from, back, along) in new[] { (corner.First, corner.Second, arms.First), (corner.Second, corner.First, arms.Second) })
            {
                foreach (var id in new[] { "bar-counter-long", "bar-counter" })
                {
                    var role = R(id);
                    var (thickness, length) = role.MaxSize;
                    if (back.Length < length + 1.1 || from.Length < lane + thickness + 1.0) continue;
                    // O apoio de pé da arte tem de ficar do lado do salão, não do taverneiro.
                    var rail = -Vec2.FromAngle(DecorArranger.BackAngle(from.Inward));
                    if (rail.Dot(back.Inward) < 0.7) continue;
                    var offset = WallHalf + lane + thickness / 2;
                    var u = (corner.Point + along * offset - from.A).Dot(from.Along);
                    if (u < thickness / 2 || u > from.Length - thickness / 2) continue;
                    var spot = OnWall(role, from, u) with { Essential = true };
                    if (!Try(spot)) continue;
                    BehindBar(corner, from, back, spot, lane);
                    return spot;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Numa sala sem canto reto (feita no dedo, oval), o balcão fica de frente para uma parede comprida, com o
    /// corredor do taverneiro atrás: barris encostados e banquinhos do lado do salão.
    /// </summary>
    private DecorSpot? FreeBar()
    {
        const double lane = 1.15;
        foreach (var id in new[] { "bar-counter-long", "bar-counter" })
        {
            var role = R(id);
            var (thickness, length) = role.MaxSize;
            foreach (var wall in LongWalls(length + 0.4)
                         .OrderByDescending(w => Math.Min(MouthDistance(w.Middle), 5) + Rng.Uniform(0, 1)))
            {
                // O apoio de pé fica do lado do salão: vale um dos dois sentidos do comprimento.
                var along = wall.Along.Perp.Dot(wall.Inward) > 0 ? wall.Along : -wall.Along;
                var center = wall.At(wall.Length / 2) + wall.Inward * (WallHalf + lane + thickness / 2);
                if ((-Vec2.FromAngle(DecorArranger.BackAngle(along))).Dot(wall.Inward) < 0.7) along = -along;
                var spot = new DecorSpot(role, center, DecorArranger.BackAngle(along)) { Essential = true };
                if (!Try(spot)) continue;

                var cluster = Numbers.NewCluster();
                for (var k = -1; k <= 1; k++)
                    Try(new DecorSpot(R("barrel"), center - wall.Inward * (thickness / 2 + lane - 0.45) + along * (0.85 * k),
                        Rng.Uniform(-180, 180)) { Cluster = cluster, WallClearance = 0.05, BoxTurn = along.AngleDeg });
                var stools = Rng.Between(3, 4);
                for (var k = 0; k < stools; k++)
                    Try(new DecorSpot(R("stool"),
                        center + wall.Inward * (thickness / 2 + 0.3) + along * (0.78 * (k - (stools - 1) / 2.0)),
                        Rng.Uniform(-180, 180)) { WallClearance = 0.02, BoxTurn = along.AngleDeg });
                return spot;
            }
        }
        return null;
    }

    private void BehindBar(DecorCorner corner, DecorWall from, DecorWall back, DecorSpot bar, double lane)
    {
        var (thickness, length) = bar.Role.MaxSize;
        var out_ = from.Inward;                    // da parede de onde o balcão sai
        var away = back.Inward;                    // da parede de trás para o salão
        var start = corner.Point + out_ * (WallHalf + 0.41) + away * (WallHalf + 0.41);
        var cluster = Numbers.NewCluster();
        var kegs = Rng.Between(2, 3);
        for (var k = 0; k < kegs; k++)
            Try(new DecorSpot(R("barrel"), start + out_ * (0.8 * k), Rng.Uniform(-180, 180))
                { Cluster = cluster, WallClearance = 0.12, BoxTurn = out_.AngleDeg });

        // Banquinhos do lado do salão.
        var customer = away;
        var stools = Rng.Between(3, 4);
        var barStart = bar.Center - out_ * (length / 2 - 0.6);
        for (var k = 0; k < stools; k++)
            Try(new DecorSpot(R("stool"), barStart + out_ * (k * 0.78) + customer * (thickness / 2 + 0.3), Rng.Uniform(-180, 180))
                { WallClearance = 0.02, BoxTurn = out_.AngleDeg });
    }

    private bool Hearth(DecorSpot? bar)
    {
        var fire = PlaceOnWall("fireplace", (spot, wall, u) =>
        {
            var centered = Math.Abs(u - wall.Length / 2) < 0.3;
            var apart = bar is null ? 3 : Math.Min(Vec2.Distance(bar.Center, spot.Center), 6);
            return Math.Min(MouthDistance(spot.Center), 4) + apart * 0.5 + (centered ? 2 : 0) + Rng.Uniform(0, 0.5);
        });
        if (fire is null) return false;
        var front = Vec2.FromAngle(fire.Angle + 90);
        if (Rng.Chance(0.6))
            Rug("rug-small", fire.Center + front * (fire.Role.MaxSize.Height / 2 + 0.85), fire.Angle);
        return true;
    }

    public void Kitchen()
    {
        DensityCap = 0.4;
        Hearth(null);
        if (Area >= 18) PlaceOnWall("oven");
        if (Area >= 26) PlaceOnWall("grill");
        for (var k = 0; k <= Math.Min((int)(Area / 40), 5); k++) TableSomewhere("table", Rng.Between(1, 2), "stool");
        PlaceOnWall("shelf");
        if (Area >= 20) PlaceOnWall(Rng.Chance(0.4) ? "shelf-long" : "shelf");
        Along(["shelf", "filled-crate", "stocked-shelf", "shelf-long"], (int)(Area / 25));
        var corners = ShuffledCorners();
        if (corners.Count > 0) BarrelNest(corners[0], 3);
        if (corners.Count > 1) SackHeap(corners[1], Rng.Between(2, 3));
        if (corners.Count > 2) SackHeap(corners[2], Rng.Between(1, 3));
    }

    /// <summary>Até <paramref name="count"/> peças encostadas, revezando entre as dadas.</summary>
    private void Along(string[] ids, int count)
    {
        var first = Rng.Between(0, ids.Length - 1);
        for (var k = 0; k < Math.Min(count, 12); k++) PlaceOnWall(ids[(first + k) % ids.Length]);
    }

    // ---------- Arsenal e guarda ----------

    private bool FacesMouth(DecorWall wall) => Room.Mouths.Any(m =>
        m.Inward.Dot(wall.Inward) < -0.9 && Math.Abs((m.Center - wall.Middle).Dot(wall.Along)) < wall.Length / 2);

    private void Forge()
    {
        var forge = PlaceOnWall("forge", where: w => w.Length >= 3 && !FacesMouth(w));
        if (forge is null) return;
        var front = Vec2.FromAngle(forge.Angle + 90);
        var depth = forge.Role.MaxSize.Height;
        Try(Spot("anvil", forge.Center + front * (depth / 2 + 0.8), forge.Angle + 90));
        PlaceOnWall("trough", (spot, _, _) => 5 - Math.Abs(Vec2.Distance(spot.Center, forge.Center) - 2));
    }

    private string RackKind() => Rng.Weighted<string>([("weapon-rack", 5), ("weapon-rack-wide", 2), ("weapon-rack-small", 2)]);

    public void Armory()
    {
        DensityCap = 0.22;
        if (Rng.Chance(0.7)) Forge();
        var racks = Math.Clamp((int)(Room.Perimeter / 8), 2, 5);
        for (var k = 0; k < racks; k++)
            if (!Gone()) PlaceOnWall(RackKind());
        if (Area >= 56) TableSomewhere("table-war", Rng.Between(1, 3), "stool");
        if (Area >= 45) SpearStand();
        else if (Area >= 32 && Rng.Chance(0.5)) MiddlePiece("training-dummy", 1.3);
        var corners = ShuffledCorners();
        if (corners.Count > 0) BarrelNest(corners[0], Rng.Between(1, 2));
        if (Rng.Chance(0.5)) PlaceOnWall("crate-large");
    }

    /// <summary>Um cavalete de lanças solto, paralelo à parede mais comprida e afastado dela.</summary>
    private void SpearStand()
    {
        if (LongWalls(2.5).FirstOrDefault() is not { Length: > 0 } longest) return;
        var angle = DecorArranger.Normalize(longest.Along.AngleDeg - 90);
        var spots = Inner(1.5)
            .Select(p => (At: p, Score: -Math.Abs(Geo.DistanceToSegment(p, longest.A, longest.B) - 2.2) + Math.Min(MouthDistance(p), 3)))
            .OrderByDescending(c => c.Score).ThenBy(c => c.At.Y).ThenBy(c => c.At.X)
            .Select(c => Spot("spear-rack", c.At, angle));
        TryFirst(spots, 20);
    }

    public void GuardPost()
    {
        DensityCap = 0.24;
        PlaceOnWall(Rng.Chance(0.6) ? "weapon-rack" : "weapon-rack-small");
        if (Area >= 25) PlaceOnWall(RackKind());
        if (Area >= 14)
            TableSomewhere(Area >= 24 ? "table" : "table-round", Rng.Between(2, 3), "stool");
        var corners = ShuffledCorners();
        if (corners.Count > 0) BarrelNest(corners[0], Rng.Between(1, 2));
        if (Area >= 20 && Rng.Chance(0.4)) PlaceOnWall("bed");
        if (Area >= 30 && Rng.Chance(0.5)) MiddlePiece("brazier", 1.5);
    }

    // ---------- Biblioteca ----------

    /// <summary>Estantes emendadas de ponta a ponta numa parede, desviando de portas e entradas.</summary>
    private int BookWall(DecorWall wall)
    {
        var cluster = Numbers.NewCluster();
        var match = Numbers.NewMatch();
        var placed = 0;
        var u = 0.25;
        while (u < wall.Length - 0.25)
        {
            var id = Rng.Chance(0.45) ? "bookcase-long" : Rng.Chance(0.2) ? "bookcase-scrolls" : "bookcase";
            var width = R(id).MaxSize.Width;
            if (u + width > wall.Length - 0.2)
            {
                id = "bookcase";
                width = R(id).MaxSize.Width;
                if (u + width > wall.Length - 0.2) break;
            }
            var spot = OnWall(R(id), wall, u + width / 2) with
            {
                Cluster = cluster, Match = id == "bookcase" ? match : null,
            };
            if (!Gone() && Try(spot))
            {
                u += width + 0.03;
                placed++;
            }
            else u += 0.35;
        }
        return placed;
    }

    public void Library()
    {
        DensityCap = 0.3;
        var cased = Rng.Between(2, 3) + (Area >= 60 ? 1 : 0);
        var done = 0;
        foreach (var wall in LongWalls(2.0).ToList())
        {
            if (done >= cased) break;
            if (BookWall(wall) > 0) done++;
        }

        if (Area >= 40)
        {
            var match = Numbers.NewMatch();
            var f = Frame;
            var across = Math.Min(1.7, f.Width / 2 - 2.2);
            if (across >= 1.0)
                foreach (var deep in new[] { f.Length / 2 - 3.0, f.Length / 2 - 5.9 })
                    if (deep > -f.Length / 2 + 2.2)
                        Pair("bookshelf-double", across, deep, f.Along, match);
        }

        var desks = Math.Clamp((int)(Area / 40), 1, 2);
        for (var k = 0; k < desks; k++) Desk();
        if (Rng.Chance(0.6)) PlaceOnWall("lectern");
        var lights = Rng.Between(1, 2);
        var corners = ShuffledCorners();
        for (var k = 0; k < Math.Min(lights, corners.Count); k++)
            Try(Spot("candles", CornerPoint(corners[k], 0.75, 0.75), Rng.Uniform(-180, 180)));
    }

    private void Desk()
    {
        var turn = Frame.Across;
        var candidates = Inner(1.2)
            .Select(p => (At: p, Score: Math.Min(MouthDistance(p), 4) - Vec2.Distance(p, Room.Heart) * 0.3 + Rng.Uniform(0, 0.8)))
            .OrderByDescending(c => c.Score).ThenBy(c => c.At.Y).ThenBy(c => c.At.X).Take(20);
        foreach (var (at, _) in candidates)
        {
            if (!TableSet(at, "desk", 1, turn)) continue;
            if (Rng.Chance(0.5)) Try(Spot("rug-small", at, turn));
            return;
        }
    }

    // ---------- Calabouço ----------

    public void Prison()
    {
        DensityCap = 0.24;
        // Uma fileira de celas no chão ao longo da maior parede.
        if (LongWalls(3.4).Cast<DecorWall?>().FirstOrDefault() is { } cells)
        {
            var count = Math.Clamp((int)(cells.Length / 2.2), 2, 4);
            var match = Numbers.NewMatch();
            for (var k = 0; k < count; k++)
            {
                var u = cells.Length / 2 + (k - (count - 1) / 2.0) * 1.9;
                if (u < 0.75 || u > cells.Length - 0.75) continue;
                Try(Spot("oubliette", cells.At(u) + cells.Inward * 1.05, DecorArranger.BackAngle(cells.Inward))
                    with { Match = match, WallClearance = 0.2 });
            }
        }

        var cages = Area >= 48 ? 2 : 1;
        foreach (var corner in ShuffledCorners())
        {
            if (cages == 0) break;
            if (InCorner("cage", corner, 0.1, Room.AxisAngle)) cages--;
        }

        var beds = Rng.Between(1, 3);
        for (var k = 0; k < beds; k++) PlaceOnWall("straw-bed");

        if (Area >= 40 && Rng.Chance(0.55)) TortureCorner();
        if (Rng.Chance(0.35)) PlaceOnWall("torture-chair");

        var chains = Rng.Between(1, 3);
        foreach (var at in NearWallPoints(0.55, 1.2))
        {
            if (chains == 0) break;
            if (Try(Spot("chains", at, Rng.Uniform(-180, 180)))) chains--;
        }
        if (Rng.Chance(0.4))
            TryFirst(NearWallPoints(0.9, 1.3).Select(at => Spot("skeleton", at, Rng.Uniform(-180, 180))), 10);
    }

    /// <summary>O cavalete e a mesa de tortura lado a lado, com uma mancha de sangue.</summary>
    private void TortureCorner()
    {
        var f = Frame;
        foreach (var deep in new[] { 0.0, 0.8, -0.8, 1.6 })
        {
            var group = new[]
            {
                Spot("torture-rack", f.At(-0.95, deep), f.Upright),
                Spot("torture-table", f.At(0.95, deep), f.Upright),
            };
            if (!TryAll(group)) continue;
            if (Rng.Chance(0.6)) Try(Spot("blood", f.At(0.1, deep + 0.6), Rng.Uniform(-180, 180)));
            return;
        }
    }

    // ---------- Pátio ----------

    public void Courtyard()
    {
        DensityCap = 0.14;
        if (Room.Hint?.Shape == "pátio de treino")
        {
            var f = Frame;
            var match = Numbers.NewMatch();
            var across = Math.Min(2.2, f.Width / 2 - 2);
            foreach (var deep in new[] { -1.6, 1.6 })
                Pair("training-dummy", across, deep, 0, match);
            for (var k = 0; k < 2; k++) PlaceOnWall("hay-target");
            PlaceOnWall(RackKind());
            PlaceOnWall(RackKind());
        }
        else if (Area >= 30 && Room.Hint?.Shape != "pátio com capela")
        {
            var center = TryFirst(Inner(1.8).OrderBy(p => Vec2.Distance(p, Frame.Center)).ThenBy(p => p.Y)
                .Select(p => Spot("well", p, 0) with { Essential = true }), 12);
            _ = center;
        }

        var stacks = Math.Clamp((int)(Room.Perimeter / 16), 1, 4);
        for (var k = 0; k < stacks; k++) PlaceOnWall(Rng.Chance(0.6) ? "storage" : "crate-large");
        var corners = ShuffledCorners();
        if (corners.Count > 0) BarrelNest(corners[0], Rng.Between(2, 3));
        if (corners.Count > 1 && Rng.Chance(0.5)) SackHeap(corners[1], Rng.Between(2, 3));
        if (Area >= 50) DoorBraziers("brazier-large");
        CourtyardStations();
    }

    /// <summary>
    /// Num pátio grande, mais cantos de trabalho: uma fogueira com banquinhos e bonecos de treino
    /// longe das paredes, cargas e cochos junto delas. Um a cada 90 quadrados, até seis.
    /// </summary>
    private void CourtyardStations()
    {
        var stations = Math.Min(6, (int)(Area / 90));
        if (stations == 0) return;
        var open = Inner(2.6, 1.0).Where(p => MouthDistance(p) >= 3.5).ToList();
        Rng.Shuffle(open);
        var taken = new List<Vec2>();
        IEnumerable<Vec2> Apart() => open.Where(p => taken.All(t => Vec2.Distance(t, p) >= 6)).Take(16).ToList();
        var offset = Rng.Next(4);
        for (var k = 0; k < stations; k++)
            switch ((k + offset) % 4)
            {
                case 0:
                    foreach (var at in Apart())
                    {
                        if (!TableSet(at, "campfire", 3, Room.AxisAngle, "stool")) continue;
                        taken.Add(at);
                        break;
                    }
                    break;
                case 1:
                    var match = Numbers.NewMatch();
                    var along = Vec2.FromAngle(Room.AxisAngle) * 1.2;
                    foreach (var at in Apart())
                    {
                        if (!TryAll(
                            [
                                Spot("training-dummy", at - along, Room.AxisAngle) with { Match = match },
                                Spot("training-dummy", at + along, Room.AxisAngle) with { Match = match },
                            ]))
                            continue;
                        taken.Add(at);
                        break;
                    }
                    break;
                case 2:
                    PlaceOnWall("storage");
                    PlaceOnWall(Rng.Chance(0.5) ? "crate-large" : "crate");
                    break;
                default:
                    PlaceOnWall("trough");
                    PlaceOnWall("hay-target");
                    break;
            }
    }

    /// <summary>Um braseiro de cada lado da entrada principal, logo para dentro.</summary>
    public bool DoorBraziers(string role = "brazier")
    {
        if (MainMouth() is not { } mouth) return false;
        var across = mouth.Inward.Perp;
        var reach = mouth.Width / 2 + 0.9;
        var match = Numbers.NewMatch();
        foreach (var deep in new[] { 0.95, 1.4 })
        {
            var middle = mouth.Center + mouth.Inward * deep;
            if (TryAll(
                [
                    Spot(role, middle - across * reach, 0) with { Match = match },
                    Spot(role, middle + across * reach, 0) with { Match = match },
                ]))
                return true;
        }
        return false;
    }
}
