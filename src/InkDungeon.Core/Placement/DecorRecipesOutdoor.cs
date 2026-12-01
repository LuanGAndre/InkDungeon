namespace InkDungeon.Core;

/// <summary>Ao ar livre: jardins, praças e feiras.</summary>
internal sealed partial class DecorRoomPainter
{
    public void Garden()
    {
        DensityCap = 0.3;
        if (Area >= 150) Centre("fountain");
        // Os grandes primeiro, senão não sobra lugar para eles.
        Loose("tree", Math.Min(5, (int)(Area / 45)), 1.7, 3.6);
        AlongRock("fern", (int)(Area / 60), 1.6);
        AlongRock("bush", Math.Clamp((int)(Area / 14), 1, 10), 1.3);
        AlongRock("flowers", Math.Clamp((int)(Area / 10), 2, 14), 0.9);
        AlongRock("foliage", Math.Clamp((int)(Area / 18), 1, 8), 0.9);
        if (Area >= 30) PlaceOnWall("bench-park");
        Scattered("grass-tuft", Math.Clamp((int)(Area / 10), 1, 12));
    }

    public void Plaza()
    {
        DensityCap = 0.22;
        if (!Centre("fountain")) Centre("well");
        for (var i = 0; i < Math.Clamp((int)(Area / 60), 1, 4); i++) PlaceOnWall("bench-park");
        foreach (var corner in ShuffledCorners().Take(4)) InCorner("lamp-post", corner, gap: 0.35);
        for (var i = 0; i < Math.Clamp((int)(Area / 35), 2, 6); i++) PlaceOnWall("city-banner");
        if (Area >= 60) PlaceOnWall("notice-board");
        AlongRock("plant-pot", Math.Clamp((int)(Area / 40), 1, 6), 2.2);
        Loose("pennant", Math.Clamp((int)(Area / 50), 2, 5), 1.2);
        Loose("bunting", Math.Clamp((int)(Area / 45), 2, 6), 1.6, 3.2);
    }

    public void Market()
    {
        DensityCap = 0.28;
        if (Area >= 60) Loose("market-cart", Math.Clamp((int)(Area / 90), 1, 2), 1.8);
        Loose("market-stall", Math.Clamp((int)(Area / 20), 1, 8), 1.1);
        foreach (var corner in ShuffledCorners().Take(2)) BarrelNest(corner, Rng.Between(2, 3));
        foreach (var corner in ShuffledCorners().Take(2)) SackHeap(corner, Rng.Between(2, 3));
        Loose("crate", Math.Clamp((int)(Area / 40), 1, 4), 0.6);
        Loose("shop-sign", Math.Clamp((int)(Area / 50), 1, 3), 0.6);
        Loose("bunting", Math.Clamp((int)(Area / 40), 1, 4), 1.0);
    }

    /// <summary>Uma peça no coração da sala.</summary>
    private bool Centre(string id) => Try(Spot(id, Room.Heart, 0) with { Essential = true });

    /// <summary>Peças soltas pela sala, afastadas das paredes e umas das outras, no eixo dela.</summary>
    private void Loose(string id, int count, double clear, double apart = 2.4)
    {
        var spots = Inner(clear).ToList();
        Rng.Shuffle(spots);
        var placed = new List<Vec2>();
        foreach (var at in spots.Take(80))
        {
            if (placed.Count >= count) break;
            if (placed.Any(p => Vec2.Distance(p, at) < apart)) continue;
            if (Try(Spot(id, at, Room.AxisAngle + 90 * Rng.Between(0, 3)))) placed.Add(at);
        }
    }
}
