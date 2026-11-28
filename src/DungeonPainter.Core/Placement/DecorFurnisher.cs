using DungeonPainter.Core.Generation;

namespace DungeonPainter.Core;

/// <summary>Põe móveis nas salas, como itens <see cref="Tile.Decor"/> que dá para apagar.</summary>
public static class Furnisher
{
    /// <summary>
    /// Mobilia as salas sem tirar nem mover nada do que já existe, sempre do mesmo jeito para a
    /// mesma semente. Salas que já têm móveis ficam como estão. Devolve quantos móveis pôs.
    /// </summary>
    public static int Furnish(FreeSketch sketch, int seed) => Run(sketch, seed, null).Added;

    /// <summary>Como o outro, com o que o gerador sabe: o papel de cada sala e o eixo do mapa.</summary>
    internal static int Furnish(FreeSketch sketch, int seed, DecorHints hints) => Run(sketch, seed, hints).Added;

    internal static DecorReport Run(FreeSketch sketch, int seed, DecorHints? hints)
    {
        ArgumentNullException.ThrowIfNull(sketch);
        return sketch.IsEmpty ? new DecorReport(0, 0, [], []) : new DecorRun(sketch, seed, hints).Execute();
    }
}

/// <summary>O que o mobiliador fez.</summary>
/// <param name="RemovedForPath">Móveis que a conferência final tirou por fechar caminho (o normal é zero).</param>
/// <param name="Errors">Falhas contidas numa sala; no uso normal, vazio. Os testes exigem vazio.</param>
internal sealed record DecorReport(
    int Added, int RemovedForPath, IReadOnlyList<(DecorRoom Room, DecorTheme Theme, DecorWear Wear)> Rooms,
    IReadOnlyList<Exception> Errors);

/// <summary>Para que serve uma sala.</summary>
internal enum DecorTheme
{
    None, Storeroom, Quarters, Bedroom, Tavern, Kitchen, Armory, GuardPost, Library, Prison, Courtyard, Ossuary,
    Sanctuary, Chapel, Vestibule, Nave, ThroneRoom, GreatHall, TreasureVault, Crypt, LordTomb, Rotunda, Ritual,
    CaveLair, FungalGrotto, Crossroads, Barracks,
}

/// <summary>Uma passada do mobiliador sobre um desenho.</summary>
internal sealed class DecorRun
{
    private const double TorchSpacing = 4.0;
    private const double HallTorchSpacing = 7.5;

    private readonly FreeSketch _sketch;
    private readonly int _seed;
    private readonly DecorHints? _hints;
    private readonly DecorAnalysis _a;
    private readonly DecorSpace _space;
    private readonly DecorNumbers _numbers;
    private readonly DecorLights _lights;
    private readonly HashSet<int> _furnished = []; // salas que já tinham móveis
    private readonly bool _furnishedHalls;
    private readonly int _entranceRoom;
    private readonly List<Exception> _errors = [];
    private int[]? _depth;

    public DecorRun(FreeSketch sketch, int seed, DecorHints? hints)
    {
        _sketch = sketch;
        _seed = seed;
        _hints = hints;
        var layout = PlacementEngine.Arrange(sketch, new PlacementOptions { Seed = seed });
        _lights = new DecorLights(layout.Pieces.OfType<DoorPiece>().ToList());
        _a = DecorAnalysis.Build(sketch, hints);
        _space = new DecorSpace(_a, layout);
        _numbers = new DecorNumbers(sketch.NextStroke());
        var entrance = sketch.Items.FirstOrDefault(i => i.Type == Tile.Entrance);
        _entranceRoom = entrance is null ? -1 : _a.OwnerAt(new Vec2(entrance.X, entrance.Y));
        foreach (var item in sketch.Items.Where(i => i.Type == Tile.Decor))
        {
            var owner = _a.OwnerAt(new Vec2(item.X, item.Y));
            if (owner >= 0) _furnished.Add(owner);
            else _furnishedHalls = true;
        }
    }

    private LayoutStyle? Style => _hints?.Style;

    /// <summary>Um sorteio próprio de cada lugar: mexer numa sala não muda as outras.</summary>
    private GenRng Rng(string step, Vec2 at) =>
        GenRng.Stream(_seed, $"mobilia-{step}@{Math.Round(at.X * 2)},{Math.Round(at.Y * 2)}");

    public DecorReport Execute()
    {
        var rooms = _a.Rooms
            .Where(r => !_furnished.Contains(r.Id))
            .OrderBy(r => r.Depth).ThenBy(r => r.Id)
            .ToList();
        var themes = AssignThemes(rooms);
        var report = new List<(DecorRoom, DecorTheme, DecorWear)>();

        foreach (var room in rooms)
        {
            var theme = themes[room.Id];
            var painter = new DecorRoomPainter(_a, _space, room, Rng("sala", room.Heart), _numbers);
            painter.UseDepth(DepthAt);
            painter.Wear = RollWear(room, theme, Rng("desgaste", room.Heart));
            Guarded(() =>
            {
                if (room.Id == _entranceRoom && theme == DecorTheme.None) painter.EntranceRoom();
                else
                {
                    Furnish(painter, theme);
                    painter.ApplyWear(theme, Style);
                }
            });
            report.Add((room, theme, painter.Wear));
        }

        // Luzes depois dos móveis, para as tochas não caírem em cima de estantes.
        foreach (var (room, theme, wear) in report)
        {
            var painter = new DecorRoomPainter(_a, _space, room, Rng("luz", room.Heart), _numbers) { Wear = wear };
            painter.UseDepth(DepthAt);
            Guarded(() => Lights(painter, theme));
        }
        if (!_furnishedHalls) Guarded(Corridors);

        var removed = KeepPlayable();
        var added = Commit();
        return new DecorReport(added, removed, report, _errors);
    }

    /// <summary>Uma falha num pedaço não derruba o mapa: aquele pedaço só fica sem móveis.</summary>
    private void Guarded(Action step)
    {
        var mark = _space.Placed.Count;
        try
        {
            step();
        }
        catch (Exception ex)
        {
            while (_space.Placed.Count > mark) _space.Remove(_space.Placed[^1]);
            _errors.Add(ex);
        }
    }

    private double DepthAt(Vec2 at)
    {
        if (_depth is null)
        {
            var entrance = _sketch.Items.FirstOrDefault(i => i.Type == Tile.Entrance);
            var start = entrance is null ? -1 : _a.SampleAt(new Vec2(entrance.X, entrance.Y));
            if (start < 0 || _a.Owner[start] == DecorAnalysis.Rock)
                start = _a.Rooms.Count > 0 ? _a.SampleAt(_a.Rooms[0].Heart) : -1;
            _depth = start < 0 ? [] : _a.Grid.Distances(start, (bool[])_a.Grid.Set.Clone());
        }
        var p = _a.SampleAt(at);
        if (p < 0 || p >= _depth.Length) return int.MaxValue;
        if (_depth[p] >= 0) return _depth[p];
        return _a.Neighbors4(p).Select(q => _depth[q]).Where(d => d >= 0).DefaultIfEmpty(int.MaxValue).Min();
    }

    // ---------- Temas ----------

    private static bool Suits(DecorTheme theme, DecorRoom room)
    {
        double area = room.Area, side = room.ShortSide;
        return theme switch
        {
            DecorTheme.Storeroom or DecorTheme.Bedroom or DecorTheme.GuardPost => area >= 8,
            DecorTheme.Quarters => area >= 20 && side >= 3.8,
            DecorTheme.Tavern => area >= 20 && side >= 3.8,
            DecorTheme.Kitchen => area >= 12,
            DecorTheme.Armory => area >= 24 && side >= 4.5,
            DecorTheme.Library or DecorTheme.Prison => area >= 20 && side >= 3.8,
            DecorTheme.Ossuary => area >= 9,
            DecorTheme.Sanctuary => area >= 36 && side >= 6,
            DecorTheme.Chapel => area >= 9,
            DecorTheme.GreatHall => area >= 42 && side >= 6,
            DecorTheme.ThroneRoom => area >= 36 && side >= 5,
            DecorTheme.Crypt => area >= 12,
            DecorTheme.LordTomb => area >= 30 && side >= 5,
            DecorTheme.Ritual => area >= 16,
            _ => true,
        };
    }

    /// <summary>Os temas que não se repetem muito num mapa.</summary>
    private static int Limit(DecorTheme theme, LayoutStyle? style) => theme switch
    {
        DecorTheme.Armory or DecorTheme.Sanctuary or DecorTheme.ThroneRoom or DecorTheme.LordTomb => 1,
        DecorTheme.Chapel when style == LayoutStyle.Crypt => 1,
        DecorTheme.Library or DecorTheme.Prison or DecorTheme.Kitchen or DecorTheme.Tavern => 2,
        DecorTheme.GreatHall when style != LayoutStyle.Fortress => 2,
        _ => int.MaxValue,
    };

    private static (DecorTheme, double)[] Weights(LayoutStyle? style) => style switch
    {
        LayoutStyle.Temple =>
        [
            (DecorTheme.GreatHall, 18), (DecorTheme.Library, 18), (DecorTheme.Quarters, 15),
            (DecorTheme.Storeroom, 17), (DecorTheme.Crypt, 15), (DecorTheme.None, 12),
        ],
        LayoutStyle.Crypt =>
        [
            (DecorTheme.Crypt, 55), (DecorTheme.None, 14), (DecorTheme.Ossuary, 14), (DecorTheme.Chapel, 9),
            (DecorTheme.Prison, 5), (DecorTheme.Storeroom, 5),
        ],
        LayoutStyle.Fortress =>
        [
            (DecorTheme.Quarters, 30), (DecorTheme.Storeroom, 25), (DecorTheme.Armory, 15),
            (DecorTheme.Kitchen, 10), (DecorTheme.GuardPost, 10), (DecorTheme.Library, 6), (DecorTheme.Prison, 8),
        ],
        LayoutStyle.Building =>
        [
            (DecorTheme.Bedroom, 40), (DecorTheme.Storeroom, 32), (DecorTheme.Quarters, 14), (DecorTheme.Library, 10),
            (DecorTheme.Kitchen, 6),
        ],
        LayoutStyle.Cave => [(DecorTheme.CaveLair, 55), (DecorTheme.FungalGrotto, 35), (DecorTheme.None, 10)],
        _ =>
        [
            (DecorTheme.Storeroom, 20), (DecorTheme.Quarters, 20), (DecorTheme.Prison, 15), (DecorTheme.Armory, 10),
            (DecorTheme.Library, 8), (DecorTheme.GreatHall, 10), (DecorTheme.Crypt, 6), (DecorTheme.GuardPost, 5),
            (DecorTheme.None, 8),
        ],
    };

    private Dictionary<int, DecorTheme> AssignThemes(List<DecorRoom> rooms)
    {
        var themes = new Dictionary<int, DecorTheme>();
        var used = new Dictionary<DecorTheme, int>();
        var neighbours = Neighbours();
        var entranceRoom = _entranceRoom;

        void Set(DecorRoom room, DecorTheme theme)
        {
            themes[room.Id] = theme;
            used[theme] = used.GetValueOrDefault(theme) + 1;
        }

        // Primeiro as salas com papel certo.
        var throne = rooms.Where(r => r.Hint?.Role == RoomRole.Keep).OrderByDescending(r => r.Area).FirstOrDefault();
        var lord = Style == LayoutStyle.Crypt
            ? rooms.Where(r => r.Hint?.Role == RoomRole.Crypt && Suits(DecorTheme.LordTomb, r) && r.Id != entranceRoom &&
                               r.Items.Count(i => i.Type == Tile.Treasure) < 4)
                .OrderByDescending(r => r.Depth == int.MaxValue ? -1 : r.Depth).ThenByDescending(r => r.Area)
                .FirstOrDefault()
            : null;

        foreach (var room in rooms)
        {
            DecorTheme? fixedTheme = room.Hint?.Role switch
            {
                RoomRole.Sanctum => DecorTheme.Sanctuary,
                RoomRole.Nave => DecorTheme.Nave,
                RoomRole.Vestibule => DecorTheme.Vestibule,
                RoomRole.Chapel => DecorTheme.Chapel,
                RoomRole.Treasury => DecorTheme.TreasureVault,
                RoomRole.Rotunda => DecorTheme.Rotunda,
                // Um alojamento é sempre um alojamento, por menor ou mais estreito que seja.
                RoomRole.Barracks => DecorTheme.Barracks,
                RoomRole.Tower or RoomRole.Gatehouse => DecorTheme.GuardPost,
                RoomRole.Keep => room == throne ? DecorTheme.ThroneRoom : DecorTheme.GreatHall,
                RoomRole.CommonRoom => DecorTheme.Tavern,
                RoomRole.Kitchen => DecorTheme.Kitchen,
                RoomRole.Bedroom => DecorTheme.Bedroom,
                RoomRole.Study => DecorTheme.Library,
                RoomRole.Storage when Style != LayoutStyle.Fortress => DecorTheme.Storeroom,
                RoomRole.Courtyard => DecorTheme.Courtyard,
                RoomRole.Great => DecorTheme.GreatHall,
                RoomRole.Ritual => DecorTheme.Ritual,
                RoomRole.Junction => DecorTheme.Crossroads,
                _ => null,
            };
            if (room == lord) fixedTheme = DecorTheme.LordTomb;
            // Um monte de baús pede uma câmara de tesouro, não um depósito por cima dele.
            if (room.Items.Count(i => i.Type == Tile.Treasure) >= (room.Hint?.Role == RoomRole.Treasury ? 3 : 4) &&
                fixedTheme is not (DecorTheme.Sanctuary or DecorTheme.Nave or DecorTheme.ThroneRoom or
                    DecorTheme.Rotunda or DecorTheme.CaveLair or DecorTheme.Crossroads))
                fixedTheme = room.Natural ? null : DecorTheme.TreasureVault;
            // A sala da entrada fica leve, a não ser que o papel dela peça móveis (ou que o mapa seja
            // quase só ela).
            if (room.Id == entranceRoom && rooms.Count >= 3 &&
                fixedTheme is null or DecorTheme.GreatHall or DecorTheme.TreasureVault &&
                room.Hint?.Role is not (RoomRole.Vestibule or RoomRole.CommonRoom or RoomRole.Gatehouse))
                fixedTheme = DecorTheme.None;
            if (fixedTheme is { } theme) Set(room, theme);
        }

        foreach (var room in rooms.Where(r => !themes.ContainsKey(r.Id)))
        {
            var rng = Rng("tema", room.Heart);
            if (room.Natural || Style == LayoutStyle.Cave)
            {
                var around = neighbours.GetValueOrDefault(room.Id) ?? [];
                Set(room, rng.Weighted(Weights(LayoutStyle.Cave)
                    .Where(w => w.Item1 != DecorTheme.None || room.Area <= 30)
                    // Cogumelos em grutas ligadas cansam: um jardim ao lado de outro fica bem mais raro.
                    .Select(w => (w.Item1, w.Item2 * (w.Item1 == DecorTheme.FungalGrotto &&
                        around.Any(n => themes.TryGetValue(n, out var t) && t == w.Item1) ? 0.3 : 1)))
                    .ToList()));
                continue;
            }
            var near = neighbours.GetValueOrDefault(room.Id) ?? [];
            var options = Weights(Style)
                .Where(w => Suits(w.Item1, room) && used.GetValueOrDefault(w.Item1) < Limit(w.Item1, Style))
                // Uma sala grande sem função parece esquecida: só as pequenas ficam vazias.
                .Where(w => w.Item1 != DecorTheme.None || room.Area <= 30)
                // Não repete o tema de uma sala ligada, se houver outro, e evita repetir no mapa.
                .Select(w => (w.Item1, w.Item2 * (w.Item1 != DecorTheme.None &&
                    near.Any(n => themes.TryGetValue(n, out var t) && t == w.Item1) ? 0.15 : 1)))
                .Select(w => (w.Item1, w.Item2 / (1 + 0.6 * used.GetValueOrDefault(w.Item1))))
                .Select(w => (w.Item1, w.Item2 * (w.Item1 == DecorTheme.GreatHall && room.Area >= 80 ? 1.6 : 1)))
                .ToList();
            Set(room, options.Count > 0 ? rng.Weighted(options) : DecorTheme.Storeroom);
        }

        // Salas escolhidas que não comportam o tema ficam com um menor.
        foreach (var room in rooms)
        {
            var theme = themes[room.Id];
            if (Suits(theme, room)) continue;
            themes[room.Id] = theme switch
            {
                DecorTheme.Sanctuary or DecorTheme.ThroneRoom => DecorTheme.Chapel,
                DecorTheme.LordTomb => DecorTheme.Crypt,
                DecorTheme.GreatHall => room.Area >= 20 ? DecorTheme.Quarters : DecorTheme.Storeroom,
                DecorTheme.Tavern or DecorTheme.Kitchen or DecorTheme.Quarters => DecorTheme.Bedroom,
                DecorTheme.Library or DecorTheme.Armory or DecorTheme.Prison => DecorTheme.Storeroom,
                DecorTheme.Ritual => DecorTheme.None,
                _ => room.Area >= 8 ? DecorTheme.Storeroom : DecorTheme.None,
            };
        }
        return themes;
    }

    /// <summary>As salas ligadas por um corredor (ou direto).</summary>
    private Dictionary<int, HashSet<int>> Neighbours()
    {
        var result = _a.Rooms.ToDictionary(r => r.Id, _ => new HashSet<int>());
        var component = new int[_a.Owner.Length];
        Array.Fill(component, -1);
        var touching = new List<HashSet<int>>();
        var stack = new Stack<int>();
        foreach (var room in _a.Rooms)
            foreach (var mouth in room.Mouths)
                foreach (var p in mouth.Samples)
                    foreach (var q in _a.Neighbors4(p))
                    {
                        var owner = _a.Owner[q];
                        if (owner >= 0 && owner != room.Id) result[room.Id].Add(owner);
                        if (owner != DecorAnalysis.Hall) continue;
                        if (component[q] < 0)
                        {
                            var id = touching.Count;
                            touching.Add([]);
                            component[q] = id;
                            stack.Push(q);
                            while (stack.TryPop(out var c))
                                foreach (var n in _a.Neighbors4(c))
                                {
                                    if (_a.Owner[n] >= 0) touching[id].Add(_a.Owner[n]);
                                    else if (_a.Owner[n] == DecorAnalysis.Hall && component[n] < 0)
                                    {
                                        component[n] = id;
                                        stack.Push(n);
                                    }
                                }
                        }
                        touching[component[q]].Add(room.Id);
                    }
        foreach (var group in touching)
            foreach (var a in group)
                foreach (var b in group)
                    if (a != b) result[a].Add(b);
        return result;
    }

    // ---------- Salas ----------

    private static void Furnish(DecorRoomPainter painter, DecorTheme theme)
    {
        switch (theme)
        {
            case DecorTheme.Storeroom: painter.Storeroom(); break;
            case DecorTheme.Quarters: painter.Quarters(); break;
            case DecorTheme.Barracks: painter.Barracks(); break;
            case DecorTheme.Bedroom: painter.Bedroom(); break;
            case DecorTheme.Tavern: painter.Tavern(); break;
            case DecorTheme.Kitchen: painter.Kitchen(); break;
            case DecorTheme.Armory: painter.Armory(); break;
            case DecorTheme.GuardPost: painter.GuardPost(); break;
            case DecorTheme.Library: painter.Library(); break;
            case DecorTheme.Prison: painter.Prison(); break;
            case DecorTheme.Courtyard: painter.Courtyard(); break;
            case DecorTheme.Ossuary: painter.Ossuary(); break;
            case DecorTheme.Sanctuary:
                if (!painter.Sanctuary()) painter.Chapel();
                break;
            case DecorTheme.Chapel: painter.Chapel(); break;
            case DecorTheme.Vestibule: painter.Vestibule(); break;
            case DecorTheme.Nave: painter.Nave(); break;
            case DecorTheme.ThroneRoom:
                if (!painter.ThroneRoom()) painter.GreatHall();
                break;
            case DecorTheme.GreatHall: painter.GreatHall(); break;
            case DecorTheme.TreasureVault: painter.TreasureVault(); break;
            case DecorTheme.Crypt: painter.Crypt(); break;
            case DecorTheme.LordTomb:
                if (!painter.LordTomb()) painter.Crypt();
                break;
            case DecorTheme.Rotunda: painter.Rotunda(); break;
            case DecorTheme.Ritual: painter.Ritual(); break;
            case DecorTheme.CaveLair: painter.CaveLair(); break;
            case DecorTheme.FungalGrotto: painter.FungalGrotto(); break;
            case DecorTheme.Crossroads: painter.Crossroads(); break;
            case DecorTheme.None:
                painter.EmptyRoom(); break;
        }
    }

    private DecorWear RollWear(DecorRoom room, DecorTheme theme, GenRng rng)
    {
        if (room.Natural || Style == LayoutStyle.Cave) return DecorWear.Intact;
        var (intact, abandoned) = Style switch
        {
            LayoutStyle.Ruins => (0.0, 0.35),
            LayoutStyle.Crypt => (0.15, 0.6),
            LayoutStyle.Temple => (0.72, 0.22),
            LayoutStyle.Fortress => (0.82, 0.14),
            LayoutStyle.Building => (0.86, 0.14),
            _ => (0.55, 0.3),
        };
        var roll = rng.NextDouble();
        var wear = roll < intact ? DecorWear.Intact : roll < intact + abandoned ? DecorWear.Abandoned : DecorWear.Ruined;
        if (theme is DecorTheme.Crypt or DecorTheme.Prison or DecorTheme.Ossuary && wear == DecorWear.Intact &&
            Style != LayoutStyle.Temple)
            wear = DecorWear.Abandoned;
        // Santuários, tronos e tesouros continuam cuidados (menos nas ruínas).
        if (theme is DecorTheme.Sanctuary or DecorTheme.ThroneRoom or DecorTheme.TreasureVault or DecorTheme.Nave &&
            wear == DecorWear.Ruined && Style != LayoutStyle.Ruins)
            wear = DecorWear.Abandoned;
        return wear;
    }

    // ---------- Luzes ----------

    private void Lights(DecorRoomPainter painter, DecorTheme theme)
    {
        var room = painter.Room;
        if (room.Natural || Style == LayoutStyle.Cave || room.Hint?.Outdoor == true) return;
        var count = Math.Clamp((int)Math.Round(room.Perimeter / 13), 1, 4);
        if (theme is DecorTheme.Crypt or DecorTheme.Prison or DecorTheme.Ossuary or DecorTheme.None)
            count = Math.Max(1, count - 1);
        // A chegada é sempre bem iluminada.
        if (room.Id == _entranceRoom) count = Math.Max(2, count);
        if (painter.Wear == DecorWear.Ruined) count /= 2;
        if (count == 0) return;
        var kind = theme is DecorTheme.Sanctuary or DecorTheme.GreatHall or DecorTheme.ThroneRoom or DecorTheme.Chapel
                       or DecorTheme.Nave && painter.Rng.Chance(0.5)
            ? "sconce"
            : "wall-torch";
        var symmetric = theme is DecorTheme.Sanctuary or DecorTheme.Chapel or DecorTheme.Nave or DecorTheme.ThroneRoom or
            DecorTheme.GreatHall or DecorTheme.Vestibule or DecorTheme.LordTomb or DecorTheme.TreasureVault or
            DecorTheme.Crypt;
        painter.Torches(kind, count, symmetric, _lights, TorchSpacing);
    }

    // ---------- Corredores ----------

    /// <summary>Corredores não ganham móveis: só tochas espaçadas, teias nas curvas e miudezas no chão.</summary>
    private void Corridors()
    {
        var builtMap = Style != LayoutStyle.Cave;
        var walls = _a.HallWalls.OrderBy(w => w.Middle.Y).ThenBy(w => w.Middle.X).ToList();
        if (builtMap)
        {
            var torch = DecorCatalog.Get("wall-torch");
            foreach (var wall in walls)
            {
                // Só conta a luz que se vê dali: a tocha de uma sala, atrás da parede, não ilumina o corredor.
                if (wall.Length < 1.1 ||
                    _lights.NearestVisible(wall.Middle + wall.Inward * 0.4, HallTorchSpacing, _a.Map) < HallTorchSpacing)
                    continue;
                var spot = DecorRoomPainter.OnWall(torch, wall, wall.Length / 2);
                if (!_lights.ClearOfDoors(spot.Center, 1.2) || !_space.Fits(spot, null)) continue;
                _space.Commit(spot, null);
                _lights.Add(spot.Center);
            }
        }

        Niches();

        var webs = Style is null or LayoutStyle.Dungeon or LayoutStyle.Crypt or LayoutStyle.Ruins;
        if (webs)
            foreach (var corner in _a.HallCorners.OrderBy(c => c.Point.Y).ThenBy(c => c.Point.X))
            {
                var rng = Rng("teia", corner.Point);
                if (!rng.Chance(Style == LayoutStyle.Ruins ? 0.35 : 0.16)) continue;
                var spot = new DecorSpot(
                    DecorCatalog.Get("cobweb"), corner.Point + corner.Into * 0.45,
                    DecorArranger.Normalize((-corner.Into).AngleDeg));
                if (_space.Fits(spot, null)) _space.Commit(spot, null);
            }

        // Pedriscos: um a cada tantos quadrados de corredor, em lugares próprios de cada pedaço.
        if (Style is LayoutStyle.Temple or LayoutStyle.Building or LayoutStyle.Fortress) return;
        const int Block = 4;
        var chance = Style == LayoutStyle.Ruins ? 0.3 : 0.16;
        for (var by = 0; by < _a.Height; by += Block)
            for (var bx = 0; bx < _a.Width; bx += Block)
            {
                var rng = Rng("pedriscos", new Vec2(bx, by));
                if (!rng.Chance(chance)) continue;
                for (var attempt = 0; attempt < 6; attempt++)
                {
                    var at = new Vec2(bx + rng.Uniform(0.2, Block - 0.2), by + rng.Uniform(0.2, Block - 0.2));
                    if (_a.OwnerAt(at) != DecorAnalysis.Hall || _a.Map.DistanceToWall(at, 0.5) < 0.45) continue;
                    var role = DecorCatalog.Get(Style == LayoutStyle.Ruins && rng.Chance(0.3) ? "pebbles" : "pebbles-small");
                    var spot = new DecorSpot(role, at, rng.Uniform(-180, 180));
                    if (!_space.Fits(spot, null)) continue;
                    _space.Commit(spot, null);
                    break;
                }
            }
    }

    /// <summary>
    /// Os nichos (quadrados de corredor fechados por três lados): nas catacumbas, crânios, urnas, velas
    /// e ossos; nas outras masmorras, de vez em quando.
    /// </summary>
    private void Niches()
    {
        var chance = Style switch
        {
            LayoutStyle.Crypt => 0.6,
            LayoutStyle.Ruins or LayoutStyle.Dungeon or null => 0.2,
            _ => 0.0,
        };
        if (chance <= 0) return;
        foreach (var (center, back) in FindNiches())
        {
            var rng = Rng("nicho", center);
            if (!rng.Chance(chance)) continue;
            var facing = DecorFrame.Facing(-back);
            var kind = rng.Weighted<string>([("skulls", 5), ("urn", 3), ("candles", 2), ("bone-pile", 1.5)]);
            var role = DecorCatalog.Get(kind);
            // Duas urnas lado a lado ficam melhor que uma perdida no meio.
            var pair = kind == "urn" && rng.Chance(0.65);
            var cluster = pair ? _numbers.NewCluster() : 0;
            var offsets = pair ? new[] { -0.2, 0.2 } : [0.0];
            foreach (var side in offsets)
            {
                var spot = new DecorSpot(role, center + back * (kind == "urn" ? 0.18 : 0.02) + back.Perp * side, facing)
                    { WallClearance = 0.04, Cluster = cluster };
                if (_space.Fits(spot, null)) _space.Commit(spot, null);
            }
        }
    }

    /// <summary>O centro de cada nicho e a direção para o fundo dele.</summary>
    private IEnumerable<(Vec2 Center, Vec2 Back)> FindNiches()
    {
        const int S = DecorAnalysis.S;
        var full = new int[_a.Width * _a.Height];
        for (var p = 0; p < _a.Owner.Length; p++)
        {
            if (_a.Owner[p] == DecorAnalysis.Rock) continue;
            int x = p % _a.Cols / S, y = p / _a.Cols / S;
            full[y * _a.Width + x]++;
        }
        bool Rock(int x, int y) => x < 0 || y < 0 || x >= _a.Width || y >= _a.Height || full[y * _a.Width + x] < S * S / 2;
        Vec2[] sides = [new(0, -1), new(1, 0), new(0, 1), new(-1, 0)];
        for (var y = 0; y < _a.Height; y++)
            for (var x = 0; x < _a.Width; x++)
            {
                var center = new Vec2(x + 0.5, y + 0.5);
                if (full[y * _a.Width + x] < S * S || _a.OwnerAt(center) != DecorAnalysis.Hall) continue;
                var closed = sides.Where(d => Rock(x + (int)d.X, y + (int)d.Y)).ToList();
                if (closed.Count != 3) continue;
                var open = sides.First(d => !Rock(x + (int)d.X, y + (int)d.Y));
                yield return (center, -open);
            }
    }

    // ---------- Conferência e gravação ----------

    /// <summary>
    /// Conferência do mapa inteiro: tudo o que se alcançava da entrada sem os móveis continua
    /// alcançável com eles. As salas já garantem isso uma a uma; se algo escapar, saem os móveis sólidos
    /// perto do que se perdeu.
    /// </summary>
    private int KeepPlayable()
    {
        var targets = new List<(Vec2 At, double Reach)>();
        foreach (var item in _sketch.Items.Where(i => i.Type is Tile.Treasure or Tile.Exit or Tile.Entrance or Tile.Trap))
            targets.Add((new Vec2(item.X, item.Y), 1.2));
        // Só as entradas com largura de passagem de verdade (um encontro em diagonal não é uma).
        foreach (var room in _a.Rooms)
            foreach (var mouth in room.Mouths.Where(m => m.Width >= 0.75))
                targets.Add((mouth.Center, mouth.Width / 2 + 0.6));
        if (targets.Count == 0) return 0;

        var entrance = _sketch.Items.FirstOrDefault(i => i.Type == Tile.Entrance);
        var origin = entrance is null ? targets[0].At : new Vec2(entrance.X, entrance.Y);

        var removed = 0;
        for (var round = 0; round < 4; round++)
        {
            var before = Reach(origin, p => _space.Walk[p]);
            var after = Reach(origin, _space.Open);
            var lost = targets.Where(t => Touches(before, t.At, t.Reach) && !Touches(after, t.At, t.Reach)).ToList();
            if (lost.Count == 0) break;
            var guilty = _space.Placed
                .Where(p => p.Kind == DecorKind.Solid &&
                            lost.Any(l => Vec2.Distance(l.At, p.Box.Center) < 3.5 + round * 3))
                .ToList();
            foreach (var placed in guilty) _space.Remove(placed);
            removed += guilty.Count;
        }
        return removed;
    }

    private bool[] Reach(Vec2 from, Func<int, bool> open)
    {
        var seen = new bool[_a.Owner.Length];
        var start = _a.SampleAt(from);
        if (start < 0) return seen;
        var queue = new Queue<int>();
        // A escada pode estar rente à parede: parte dos pontos andáveis mais próximos dela.
        for (var dy = -4; dy <= 4; dy++)
            for (var dx = -4; dx <= 4; dx++)
            {
                var p = _a.SampleAt(from + new Vec2(dx, dy) * 0.25);
                if (p < 0 || seen[p] || !open(p) || !_a.Map.Visible(from, _a.PointOf(p))) continue;
                seen[p] = true;
                queue.Enqueue(p);
            }
        while (queue.TryDequeue(out var p))
            foreach (var q in _a.Neighbors4(p))
            {
                if (seen[q] || !open(q)) continue;
                seen[q] = true;
                queue.Enqueue(q);
            }
        return seen;
    }

    /// <summary>Se algum ponto alcançado está a até <paramref name="radius"/> (medido do centro do ponto).</summary>
    private bool Touches(bool[] reach, Vec2 at, double radius)
    {
        const int S = DecorAnalysis.S;
        int i0 = Math.Max(0, (int)Math.Floor((at.X - radius) * S)), i1 = Math.Min(_a.Cols - 1, (int)Math.Ceiling((at.X + radius) * S));
        int j0 = Math.Max(0, (int)Math.Floor((at.Y - radius) * S)), j1 = Math.Min(_a.Rows - 1, (int)Math.Ceiling((at.Y + radius) * S));
        for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                var p = j * _a.Cols + i;
                if (reach[p] && Vec2.Distance(_a.PointOf(p), at) <= radius) return true;
            }
        return false;
    }

    /// <summary>Grava os móveis no desenho; assentos antes das mesas, para ficarem meio embaixo delas.</summary>
    private int Commit()
    {
        var ordered = _space.Placed
            .Select((placed, i) => (placed, i))
            .OrderBy(t => t.placed.Spot.Role.Id is "chair" or "stool" ? 0 : 1)
            .ThenBy(t => t.i)
            .Select(t => t.placed.Spot)
            .ToList();
        var added = 0;
        foreach (var spot in ordered)
        {
            var item = new SketchItem(
                Tile.Decor, Math.Round(spot.Center.X, 3), Math.Round(spot.Center.Y, 3),
                Angle: Math.Round(spot.Angle, 2), Stroke: spot.Match, Prop: spot.Role.Id);
            if (_sketch.AddItem(item)) added++;
        }
        return added;
    }
}
