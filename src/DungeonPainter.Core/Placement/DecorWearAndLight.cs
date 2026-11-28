using DungeonPainter.Core.Generation;

namespace DungeonPainter.Core;

/// <summary>O abandono (teias, entulho, cascalho), as salas vazias e as tochas.</summary>
internal sealed partial class DecorRoomPainter
{
    /// <summary>Uma sala sem função: um canto com um resto qualquer, às vezes.</summary>
    public void EmptyRoom()
    {
        if (Room.Natural) return;
        if (Rng.Chance(0.4)) InAnyCorner("rubble", 0.02, Rng.Uniform(-180, 180));
        if (Rng.Chance(0.3)) Scattered("pebbles-small", 1);
    }

    /// <summary>A sala da entrada, leve: um par de braseiros ou uns barris, longe da escada.</summary>
    public void EntranceRoom()
    {
        if (Room.Natural)
        {
            if (Rng.Chance(0.5)) Scattered("pebbles", 1);
            return;
        }
        if (Area >= 40) LargeEntrance();
        else if (!(Rng.Chance(0.55) && DoorBraziers()))
            foreach (var corner in ShuffledCorners())
                if (BarrelNest(corner, Rng.Between(1, 2)))
                    break;
        if (Rng.Chance(0.35)) Scattered("pebbles-small", 1);
    }

    /// <summary>
    /// Uma chegada grande só com a escada parece esquecida: um par de braseiros na entrada, um canto
    /// de barris e uma ou duas peças junto das paredes, sem pesar a sala.
    /// </summary>
    private void LargeEntrance()
    {
        DensityCap = 0.12;
        var braziers = DoorBraziers();
        foreach (var corner in ShuffledCorners())
            if (BarrelNest(corner, Rng.Between(2, 3)))
                break;
        var extras = (Area >= 64 ? 2 : 1) + (braziers ? 0 : 1);
        for (var k = 0; k < extras; k++)
            PlaceOnWall(Rng.Weighted<string>([("weapon-rack", 3), ("crate-large", 3), ("storage", 2)]));
    }

    /// <summary>Teias nos cantos de verdade da sala.</summary>
    /// <summary>Teias em até <paramref name="count"/> cantos; devolve quantas entraram.</summary>
    public int Webs(int count)
    {
        var corners = Room.Corners.ToList();
        Rng.Shuffle(corners);
        var placed = 0;
        foreach (var corner in corners)
        {
            if (placed >= count) break;
            var large = Area >= 30 && corner.First.Length >= 2.4 && corner.Second.Length >= 2.4 && Rng.Chance(0.3);
            var spot = new DecorSpot(
                R(large ? "cobweb-large" : "cobweb"), corner.Point + corner.Into * (large ? 0.8 : 0.45),
                DecorArranger.Normalize((-corner.Into).AngleDeg));
            if (Try(spot)) placed++;
        }
        return placed;
    }

    public void ApplyWear(DecorTheme theme, LayoutStyle? style)
    {
        if (Wear == DecorWear.Intact || Room.Natural || Room.Hint?.Outdoor == true) return;
        var ruined = Wear == DecorWear.Ruined;
        Webs(ruined ? Rng.Between(2, 4) : Rng.Between(1, 2));
        Scattered("pebbles", Math.Min(2, (int)(Area / 40) + (ruined ? 1 : 0)));
        if (!ruined) return;

        var piles = Math.Clamp((int)(Area / 25), 1, 3);
        foreach (var corner in ShuffledCorners())
        {
            if (piles == 0) break;
            if (InCorner("rubble", corner, 0.0, Rng.Uniform(-180, 180))) piles--;
        }
        var spills = Rng.Between(1, 2);
        for (var k = 0; k < spills; k++) PlaceOnWall("rubble-spill");
        if (style == LayoutStyle.Ruins && Area >= 24 && Rng.Chance(0.35) &&
            theme is DecorTheme.GreatHall or DecorTheme.None or DecorTheme.Ritual)
            FallenColumn();
    }

    /// <summary>
    /// As tochas: em salas com eixo, aos pares nas paredes laterais; nas outras, espalhadas, no meio
    /// das paredes, longe de cantos, portas e umas das outras.
    /// </summary>
    public void Torches(
        string kind, int count, bool symmetric, DecorLights lights, double spacing)
    {
        var role = R(kind);
        if (symmetric)
        {
            var f = Frame;
            var pairs = count >= 3 ? new[] { -f.Length / 5, f.Length / 5 } : new[] { f.Length / 8 };
            var done = 0;
            foreach (var deep in pairs)
            {
                if (done >= count) break;
                var match = Numbers.NewMatch();
                foreach (var shift in new[] { 0.0, 0.5, -0.5, 1.0, -1.0 })
                {
                    var left = OnEndWall(kind, -f.Side, f.At(-f.Width / 2, deep + shift), 0.3);
                    var right = OnEndWall(kind, f.Side, f.At(f.Width / 2, deep + shift), 0.3);
                    if (left is null || right is null) continue;
                    if (!GoodTorch(left.Center, lights, 2.5) || !GoodTorch(right.Center, lights, 2.5)) continue;
                    if (!TryAll([left with { Match = match }, right with { Match = match }])) continue;
                    lights.Add(left.Center);
                    lights.Add(right.Center);
                    done += 2;
                    break;
                }
            }
            if (done > 0) return;
        }

        var slots = WallSlots(role, 0.75).ToList();
        for (var k = 0; k < count; k++)
        {
            var options = slots
                .Where(c => GoodTorch(c.Spot.Center, lights, spacing))
                .Select(c => (c.Spot, Score:
                    lights.Nearest(c.Spot.Center, 8) +
                    (Math.Abs(c.U - c.Wall.Length / 2) < 0.2 ? 1.5 : 0) + Math.Min(MouthDistance(c.Spot.Center), 3) * 0.3 +
                    Rng.Uniform(0, 0.8)))
                .OrderByDescending(c => c.Score).ThenBy(c => c.Spot.Center.Y).ThenBy(c => c.Spot.Center.X)
                .Select(c => c.Spot);
            if (TryFirst(options, 12) is not { } torch) return;
            lights.Add(torch.Center);
        }
    }

    private bool GoodTorch(Vec2 at, DecorLights lights, double spacing) =>
        lights.Nearest(at, spacing) >= spacing &&
        lights.ClearOfDoors(at, 1.0) &&
        Room.Mouths.All(m => Vec2.Distance(m.Center, at) >= m.Width / 2 + 0.55);
}

/// <summary>As luzes já postas e as portas, numa grade para achar as vizinhas sem olhar o mapa todo.</summary>
internal sealed class DecorLights(IReadOnlyList<DoorPiece> doors)
{
    private const double Cell = 8;
    private readonly Dictionary<(int, int), List<Vec2>> _lights = [];
    private Dictionary<(int, int), List<DoorPiece>>? _doors;

    private static (int, int) Key(Vec2 at) => ((int)Math.Floor(at.X / Cell), (int)Math.Floor(at.Y / Cell));

    public void Add(Vec2 at)
    {
        var key = Key(at);
        if (!_lights.TryGetValue(key, out var list)) _lights[key] = list = [];
        list.Add(at);
    }

    /// <summary>A distância até a luz mais próxima, até <paramref name="reach"/> (no máximo 8).</summary>
    public double Nearest(Vec2 at, double reach)
    {
        var (x, y) = Key(at);
        var best = reach;
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (_lights.TryGetValue((x + dx, y + dy), out var list))
                    foreach (var light in list)
                        best = Math.Min(best, Vec2.Distance(light, at));
        return best;
    }

    /// <summary>Como <see cref="Nearest"/>, só com as luzes que não têm parede no meio.</summary>
    public double NearestVisible(Vec2 at, double reach, FloorMap map)
    {
        var (x, y) = Key(at);
        var best = reach;
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (_lights.TryGetValue((x + dx, y + dy), out var list))
                    foreach (var light in list)
                    {
                        var distance = Vec2.Distance(light, at);
                        // A tocha fica rente à parede: olha-se até um palmo antes dela.
                        if (distance < best &&
                            map.Visible(at, Vec2.Lerp(light, at, Math.Min(1, 0.2 / Math.Max(distance, 0.2)))))
                            best = distance;
                    }
        return best;
    }

    public bool ClearOfDoors(Vec2 at, double reach)
    {
        if (_doors is null)
        {
            _doors = [];
            foreach (var door in doors)
            {
                var key = Key(door.Chord.Middle);
                if (!_doors.TryGetValue(key, out var list)) _doors[key] = list = [];
                list.Add(door);
            }
        }
        var (x, y) = Key(at);
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (_doors.TryGetValue((x + dx, y + dy), out var list) &&
                    list.Any(d => d.Chord.DistanceTo(at) < reach))
                    return false;
        return true;
    }
}
