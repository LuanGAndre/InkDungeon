namespace DungeonPainter.Core;

public sealed record EncounterOptions
{
    /// <summary>Chance de cada sala comum ter um encontro. Com 0 não há nenhum, nem o chefe.</summary>
    public double Chance { get; init; } = 0.6;

    /// <summary>Máximo de criaturas num encontro comum.</summary>
    public int MaxCreatures { get; init; } = 4;
}

/// <summary>Uma criatura no mapa. X e Y são o canto superior esquerdo da área que ela ocupa.</summary>
public sealed record PlacedCreature(TokenInfo Token, int X, int Y);

/// <param name="RoomNumber">Posição da sala em <see cref="Dungeon.Rooms"/>, contando a partir de 1.</param>
public sealed record Encounter(int RoomNumber, Room Room, bool IsBoss, IReadOnlyList<PlacedCreature> Creatures);

/// <summary>
/// Povoa as salas com criaturas. A mesma masmorra com os mesmos tokens e opções
/// sempre recebe os mesmos encontros.
/// </summary>
public static class EncounterGenerator
{
    /// <param name="pool">Tokens que podem aparecer; ver <see cref="TokenPool"/>.</param>
    public static IReadOnlyList<Encounter> Generate(
        Dungeon dungeon, IReadOnlyList<TokenInfo> pool, EncounterOptions? options = null)
    {
        var o = options ?? new EncounterOptions();
        if (!(o.Chance >= 0 && o.Chance <= 1))
            throw new ArgumentException("Chance precisa estar entre 0 e 1.");
        if (o.MaxCreatures < 1)
            throw new ArgumentException("MaxCreatures precisa ser pelo menos 1.");

        var encounters = new List<Encounter>();
        if (o.Chance == 0 || pool.Count == 0) return encounters;

        // O sorteio não pode depender da ordem em que os tokens chegaram.
        var tokens = pool.OrderBy(t => t.RelativePath, StringComparer.Ordinal).ToList();

        // Sequência separada da usada no mapa: os encontros não mudam o mapa nem copiam os sorteios dele.
        var rng = new Random(unchecked((int)((uint)dungeon.Seed * 2654435761u ^ 0x9E3779B9u)));

        for (var i = 0; i < dungeon.Rooms.Count; i++)
        {
            var room = dungeon.Rooms[i];
            if (room.Contains(dungeon.Entrance)) continue; // o grupo começa em paz

            var isBoss = room.Contains(dungeon.Exit);
            if (!isBoss && rng.NextDouble() >= o.Chance) continue;

            var occupied = new HashSet<Point>();
            var creatures = isBoss
                ? PlaceBoss(dungeon, room, tokens, occupied, rng)
                : PlaceGroup(dungeon, room, tokens, o.MaxCreatures, occupied, rng);

            if (creatures.Count > 0) encounters.Add(new Encounter(i + 1, room, isBoss, creatures));
        }

        return encounters;
    }

    /// <summary>A maior criatura que couber na sala; entre as do mesmo tamanho, uma ao acaso.</summary>
    private static List<PlacedCreature> PlaceBoss(
        Dungeon dungeon, Room room, List<TokenInfo> tokens, HashSet<Point> occupied, Random rng)
    {
        var fitting = Fitting(dungeon, room, tokens, occupied);
        if (fitting.Count == 0) return [];

        var largest = fitting.Max(t => t.Footprint);
        var candidates = fitting.Where(t => t.Footprint == largest).ToList();
        return [Place(dungeon, room, candidates[rng.Next(candidates.Count)], occupied, rng)];
    }

    /// <summary>De 1 a <paramref name="maxCreatures"/> criaturas da mesma pasta.</summary>
    private static List<PlacedCreature> PlaceGroup(
        Dungeon dungeon, Room room, List<TokenInfo> tokens, int maxCreatures, HashSet<Point> occupied, Random rng)
    {
        var fitting = Fitting(dungeon, room, tokens, occupied);
        if (fitting.Count == 0) return [];

        // A primeira criatura sai da lista inteira e define a pasta. Assim as pastas pequenas
        // (há várias só de dragões) não aparecem mais do que as grandes.
        var first = fitting[rng.Next(fitting.Count)];
        var group = fitting.Where(t => t.GroupPath == first.GroupPath).ToList();
        var count = rng.Next(1, maxCreatures + 1);

        var creatures = new List<PlacedCreature> { Place(dungeon, room, first, occupied, rng) };
        while (creatures.Count < count)
        {
            var stillFitting = Fitting(dungeon, room, group, occupied);
            if (stillFitting.Count == 0) break; // sala cheia

            creatures.Add(Place(dungeon, room, stillFitting[rng.Next(stillFitting.Count)], occupied, rng));
        }
        return creatures;
    }

    private static List<TokenInfo> Fitting(
        Dungeon dungeon, Room room, List<TokenInfo> tokens, HashSet<Point> occupied)
    {
        var hasSpot = new Dictionary<int, bool>();
        return tokens.Where(t =>
        {
            if (!hasSpot.TryGetValue(t.Footprint, out var fits))
                hasSpot[t.Footprint] = fits = FreeSpots(dungeon, room, t.Footprint, occupied).Count > 0;
            return fits;
        }).ToList();
    }

    /// <summary>
    /// Cantos onde uma área quadrada cabe inteira dentro da sala, só sobre piso livre
    /// (fora entrada, saída, tesouro e outras criaturas).
    /// </summary>
    private static List<Point> FreeSpots(Dungeon dungeon, Room room, int footprint, HashSet<Point> occupied)
    {
        var spots = new List<Point>();
        for (var y = room.Y; y + footprint - 1 <= room.Bottom; y++)
        {
            for (var x = room.X; x + footprint - 1 <= room.Right; x++)
            {
                if (Cells(x, y, footprint).All(c => dungeon[c] == Tile.Floor && !occupied.Contains(c)))
                    spots.Add(new Point(x, y));
            }
        }
        return spots;
    }

    private static PlacedCreature Place(
        Dungeon dungeon, Room room, TokenInfo token, HashSet<Point> occupied, Random rng)
    {
        var spots = FreeSpots(dungeon, room, token.Footprint, occupied);
        var spot = spots[rng.Next(spots.Count)];
        occupied.UnionWith(Cells(spot.X, spot.Y, token.Footprint));
        return new PlacedCreature(token, spot.X, spot.Y);
    }

    private static IEnumerable<Point> Cells(int x, int y, int footprint)
    {
        for (var dy = 0; dy < footprint; dy++)
            for (var dx = 0; dx < footprint; dx++)
                yield return new Point(x + dx, y + dy);
    }
}
