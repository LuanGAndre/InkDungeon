namespace DungeonPainter.Core.Generation;

/// <summary>
/// Ruínas: a masmorra clássica com paredes desmoronadas. As brechas só acrescentam chão (nunca
/// cortam um caminho) e ficam a pelo menos 1 quadrado de qualquer outra coisa.
/// </summary>
internal static class RuinsLayout
{
    public static Layout Build(SketchGeneratorOptions o, GenRng rng)
    {
        var layout = new Layout { Width = o.Width, Height = o.Height, Style = LayoutStyle.Ruins, DoorChance = 0.3 };
        var margin = Math.Min(o.Width, o.Height) >= 24 ? 2 : 1;
        DungeonLayout.Fill(layout, new CellRect(margin, margin, o.Width - margin, o.Height - margin),
            new RegionOptions
            {
                AreaSize = o.AreaSize, ExtraCorridorChance = Math.Min(1, o.ExtraCorridorChance * 1.3 + 0.05),
                JunctionChance = 0.12, WideMainChance = 0.4,
            }, rng);

        // Quem é dono de cada ponto: salas e corredores.
        var owner = new int[o.Width * SubGrid.S * o.Height * SubGrid.S];
        Array.Fill(owner, -1);
        var grid = new SubGrid(o.Width, o.Height);
        foreach (var room in layout.Rooms)
            foreach (var part in room.Parts) grid.ForEachInside(part, p => owner[p] = room.Id);
        var corridorBase = layout.Rooms.Count;
        for (var c = 0; c < layout.Corridors.Count; c++)
            foreach (var part in layout.Corridors[c].Parts)
                grid.ForEachInside(part, p => { if (owner[p] < 0) owner[p] = corridorBase + c; });

        var noise = new ValueNoise(rng.NextU64());
        var collapses = 0;
        foreach (var room in layout.Rooms.ToList())
        {
            if (room.IsJunction || !rng.Chance(0.45)) continue;
            Collapse(room, rng.Chance(0.3) ? 2 : 1);
        }
        // Ruínas sem nenhum desabamento parecem uma masmorra inteira: insiste até um caber.
        foreach (var room in layout.Rooms.Where(r => !r.IsJunction).ToList())
        {
            if (collapses > 0) break;
            Collapse(room, 1);
        }
        return layout;

        void Collapse(GenRoom room, int wanted)
        {
            for (var attempt = 0; attempt < 8 && wanted > 0; attempt++)
            {
                var b = room.Bounds;
                var side = rng.Next(4);
                var along = side < 2 ? rng.Uniform(b.Y0 + 1, b.Y1 - 1) : rng.Uniform(b.X0 + 1, b.X1 - 1);
                var radius = rng.Uniform(0.9, 2.1);
                var outward = side switch { 0 => new Vec2(-1, 0), 1 => new Vec2(1, 0), 2 => new Vec2(0, -1), _ => new Vec2(0, 1) };
                var wall = side switch
                {
                    0 => new Vec2(b.X0, along), 1 => new Vec2(b.X1, along),
                    2 => new Vec2(along, b.Y0), _ => new Vec2(along, b.Y1),
                };
                // O desabamento precisa comer uma parede que existe (salas redondas e em L não vão até os cantos).
                if (!new[] { 0.5, 1.2 }.All(d => room.Parts.Any(p => GenGeometry.Contains(p, wall - outward * d)))) continue;
                var center = wall + outward * (radius * 0.2);
                if (layout.Doorways.Any(d => d.Room == room.Id && Vec2.Distance(d.At, center) < radius * 1.4 + 1.6))
                    continue;

                // Um desabamento: mancha alongada na parede, de contorno irregular mas sem pontas.
                var tangent = new Vec2(-outward.Y, outward.X);
                var raw = new List<Vec2>();
                for (var i = 0; i < 14; i++)
                {
                    var angle = i * 2 * Math.PI / 14;
                    var r = radius * (1 + 0.24 * noise.At(center.X + 1.3 * Math.Cos(angle), center.Y + 1.3 * Math.Sin(angle)));
                    raw.Add(center + tangent * (1.35 * r * Math.Cos(angle)) + outward * (0.9 * r * Math.Sin(angle)));
                }
                var blob = GenGeometry.Chaikin(raw, 2)
                    .Select(p => new Vec2(GenGeometry.Round3(p.X), GenGeometry.Round3(p.Y))).ToArray();

                var reach = radius * 1.7 + 1.0;
                if (blob.Any(p => p.X < 1.2 || p.Y < 1.2 || p.X > o.Width - 1.2 || p.Y > o.Height - 1.2)) continue;
                if (!Clear(grid, owner, center, reach, room.Id)) continue;

                room.Parts.Add(blob);
                grid.ForEachInside(blob, p => owner[p] = room.Id);
                wanted--;
                collapses++;
            }
        }
    }

    private static bool Clear(SubGrid grid, int[] owner, Vec2 center, double reach, int self)
    {
        var s = SubGrid.S;
        for (var j = Math.Max(0, (int)((center.Y - reach) * s)); j <= Math.Min(grid.Rows - 1, (int)((center.Y + reach) * s)); j++)
        {
            for (var i = Math.Max(0, (int)((center.X - reach) * s)); i <= Math.Min(grid.Cols - 1, (int)((center.X + reach) * s)); i++)
            {
                var p = new Vec2((i + 0.5) / s, (j + 0.5) / s);
                if (Vec2.Distance(p, center) > reach) continue;
                var o = owner[j * grid.Cols + i];
                if (o >= 0 && o != self) return false;
            }
        }
        return true;
    }
}
