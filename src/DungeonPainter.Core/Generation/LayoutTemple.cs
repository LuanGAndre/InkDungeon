namespace DungeonPainter.Core.Generation;

/// <summary>
/// Templo: tudo espelhado em volta de um eixo, no lado comprido do mapa. Da entrada ao fundo:
/// vestíbulo, corredor processional, nave com fileiras de colunas (e transepto), santuário redondo ou
/// octogonal e o tesouro atrás dele. Capelas em pares, um deambulatório e, em mapas largos, alas
/// geradas uma vez e espelhadas.
/// </summary>
internal static class TempleLayout
{
    /// <summary>Coordenadas do templo: u avança da entrada ao fundo; v é a distância do eixo.</summary>
    private sealed record Frame(bool Portrait, int Long, int Lateral, int Margin)
    {
        public Vec2 Map(double u, double v) => Portrait
            ? new Vec2(Lateral / 2.0 + v, Long - Margin - u)
            : new Vec2(Margin + u, Lateral / 2.0 + v);

        public Vec2 Dir(double du, double dv) => Portrait ? new Vec2(dv, -du) : new Vec2(du, dv);

        public Vec2[] Map(IEnumerable<Vec2> uv) => uv.Select(p => Map(p.X, p.Y)).ToArray();

        public Vec2[] Rect(double u0, double u1, double v0, double v1) =>
            Map(GenGeometry.Rect(u0, v0, u1, v1));

        public CellRect Cells(double u0, double u1, double v0, double v1)
        {
            Vec2 a = Map(u0, v0), b = Map(u1, v1);
            return new CellRect(
                (int)Math.Round(Math.Min(a.X, b.X)), (int)Math.Round(Math.Min(a.Y, b.Y)),
                (int)Math.Round(Math.Max(a.X, b.X)), (int)Math.Round(Math.Max(a.Y, b.Y)));
        }
    }

    private sealed class Builder(Layout layout, Frame f)
    {
        /// <summary>Retângulos (em u, v) já ocupados pelo templo, para as alas não encostarem.</summary>
        public readonly List<(double U0, double U1, double V0, double V1)> Used = [];

        public GenRoom Room(RoomRole role, double u0, double u1, double v0, double v1, Vec2[]? shape = null,
            string name = "retangular")
        {
            var room = layout.AddRoom(role, f.Cells(u0, u1, v0, v1), name);
            room.Parts.Add(shape ?? f.Rect(u0, u1, v0, v1));
            Used.Add((u0, u1, v0, v1));
            return room;
        }

        public void Passage(double u0, double u1, double v0, double v1)
        {
            var corridor = new GenCorridor { Width = Math.Min(u1 - u0, v1 - v0) };
            var alongU = u1 - u0 >= v1 - v0;
            corridor.Path.Add(alongU ? f.Map(u0, (v0 + v1) / 2) : f.Map((u0 + u1) / 2, v0));
            corridor.Path.Add(alongU ? f.Map(u1, (v0 + v1) / 2) : f.Map((u0 + u1) / 2, v1));
            corridor.Parts.Add(f.Rect(u0, u1, v0, v1));
            layout.Corridors.Add(corridor);
            Used.Add((u0, u1, v0, v1));
        }

        public void Door(double u, double v, double du, double dv, double width, int room, double chance, int link = -1) =>
            layout.Doorways.Add(new Doorway(f.Map(u, v), f.Dir(du, dv), width, room, chance, link));

        /// <summary>Círculo ou octógono de diâmetro inteiro, com o centro em (u, v).</summary>
        public Vec2[] Round(double u, double v, double diameter, bool circle)
        {
            var r = diameter / 2;
            if (circle) return f.Map(GenGeometry.Circle(u, v, r));
            var d = (int)Math.Round(diameter);
            return f.Map(GenGeometry.Chamfered(new CellRect(0, 0, d, d), Math.Max(1, (int)Math.Round(d / 3.4)))
                .Select(p => new Vec2(u - r + p.X, v - r + p.Y)));
        }

        public GenRoom RoundRoom(RoomRole role, double u0, double v, int diameter, bool circle)
        {
            var r = diameter / 2.0;
            return Room(role, u0, u0 + diameter, v - r, v + r, Round(u0 + r, v, diameter, circle),
                circle ? "redonda" : "octogonal");
        }

        /// <summary>Uma coluna de cada lado do eixo, ou nenhuma.</summary>
        public void PillarPair(GenRoom room, double u, double v) =>
            layout.AddPillars(room, f.Map(u, v), f.Map(u, -v));
    }

    private enum Plan { Cross, Basilica, Central }

    public static Layout? Build(SketchGeneratorOptions o, GenRng rng)
    {
        var portrait = o.Height >= o.Width;
        var longSide = portrait ? o.Height : o.Width;
        var lateral = portrait ? o.Width : o.Height;
        if (lateral < 14 || longSide < 18) return null;

        var margin = lateral >= 24 ? 2 : 1;
        var frame = new Frame(portrait, longSide, lateral, margin);
        var layout = new Layout { Width = o.Width, Height = o.Height, Style = LayoutStyle.Temple, DoorChance = 0.8 };
        var b = new Builder(layout, frame);
        var size = Math.Clamp(o.AreaSize, 6, 20);

        var lu = longSide - 2 * margin;
        var lv = lateral / 2.0 - margin;
        var half = lateral % 2 * 0.5; // meias larguras são k + meia, para tudo cair na grade
        double Half(double wanted, double minimum) => Math.Max(minimum + half, Math.Floor(wanted - half) + half);
        int Diameter(double wanted, int minimum)
        {
            var d = Math.Max(minimum, (int)Math.Round(wanted));
            return (d - lateral) % 2 == 0 ? d : d - 1 >= minimum ? d - 1 : d + 1;
        }

        // ---------- Sequência no eixo, com proporções sorteadas ----------
        var vestibule = Math.Clamp((int)Math.Round(lu * rng.Uniform(0.09, 0.15)), 3, 8);
        var sanctum = Diameter(Math.Min(Math.Min(1.45 * lv, lu * rng.Uniform(0.18, 0.26)), 19), 5);
        var treasury = lu >= 28 ? Math.Clamp((int)Math.Round(lu * rng.Uniform(0.07, 0.11)), 3, 7) : 0;
        var passage = treasury > 0 ? 2 : 0;
        var first = Math.Clamp((int)Math.Round(lu * rng.Uniform(0.05, 0.16)), 2, 12);
        var second = Math.Clamp((int)Math.Round(lu * 0.05), 2, 4);
        var nave = lu - vestibule - first - second - sanctum - passage - treasury;
        if (nave < 8)
        {
            first = second = 2;
            treasury = passage = 0;
            nave = lu - vestibule - first - second - sanctum;
        }
        if (nave < 5) return null;

        var vestibuleHalf = Half(Math.Clamp(lv * rng.Uniform(0.3, 0.48), 2, 8), 2);
        var processional = Half(lv >= 14 ? 2.2 : 1.2, 1);
        var naveHalf = Half(Math.Clamp(lv * rng.Uniform(0.38, 0.5), 3, 9.5), 3);
        naveHalf = Math.Min(naveHalf, Half(lv, 2));
        vestibuleHalf = Math.Min(vestibuleHalf, naveHalf);
        processional = Math.Min(processional, vestibuleHalf - 1);

        var centralDiameter = Diameter(Math.Min(Math.Min(nave, 2 * (lv - 4)), 21), 9);
        var plans = new List<(Plan, double)> { (Plan.Basilica, 25) };
        if (lv - naveHalf >= 4 && nave >= 12) plans.Add((Plan.Cross, 45));
        if (lv >= 9 && nave >= 11 && centralDiameter <= Math.Min(nave, 2 * (lv - 4))) plans.Add((Plan.Central, 30));
        var plan = rng.Weighted(plans);

        var uNave = vestibule + first;
        var uNaveEnd = uNave + nave;
        var uSanctum = uNaveEnd + second;
        var uSanctumEnd = uSanctum + sanctum;
        var radius = sanctum / 2.0;

        // ---------- Vestíbulo ----------
        var porchShape = vestibule >= 5 && rng.Chance(0.3)
            ? frame.Map(GenGeometry.Chamfered(new CellRect(0, 0, vestibule, (int)(2 * vestibuleHalf)), 2)
                .Select(p => new Vec2(p.X, p.Y - vestibuleHalf)))
            : null;
        var porch = b.Room(RoomRole.Vestibule, 0, vestibule, -vestibuleHalf, vestibuleHalf, porchShape);

        // ---------- Nave (retangular ou salão central) ----------
        GenRoom naveRoom;
        double naveFront = uNave, naveBack = uNaveEnd;
        if (plan == Plan.Central)
        {
            var r = centralDiameter / 2.0;
            var start = uNave + (nave - centralDiameter) / 2;
            naveFront = start;
            naveBack = start + centralDiameter;
            naveRoom = b.RoundRoom(RoomRole.Nave, start, 0, centralDiameter, rng.Chance(0.55));
            naveHalf = r;
        }
        else naveRoom = b.Room(RoomRole.Nave, uNave, uNaveEnd, -naveHalf, naveHalf);

        // ---------- Caminho do vestíbulo até a nave ----------
        var gallery = naveFront - vestibule;
        var galleryStyle = gallery >= 7 && lv >= processional + 3 && rng.Chance(0.45) ? "colunas"
            : gallery >= 5 && lv >= processional + 2 && rng.Chance(0.4) ? "nichos" : "simples";
        if (galleryStyle == "colunas")
        {
            var gh = Math.Min(naveHalf, processional + 2);
            var room = b.Room(RoomRole.Vestibule, vestibule + 1, naveFront - 1, -gh, gh);
            b.Passage(vestibule - 1, vestibule + 2, -processional, processional);
            b.Passage(naveFront - 2, naveFront + 1, -processional, processional);
            b.Door(vestibule + 1, 0, -1, 0, 2 * processional, room.Id, 0.5);
            for (var u = vestibule + 2.5; u <= naveFront - 2.5; u += 2)
                b.PillarPair(room, u, gh - 1.5);
        }
        else
        {
            b.Passage(vestibule - 1, naveFront + 1, -processional, processional);
            if (galleryStyle == "nichos")
                for (var u = vestibule + 1; u + 1 < naveFront; u += 2)
                    foreach (var s in new[] { -1, 1 })
                        b.Passage(u, u + 1, s > 0 ? processional - 0.5 : -(processional + 1), s > 0 ? processional + 1 : -(processional - 0.5));
        }
        // As duas pontas de cada passagem do eixo são uma ligação só (ver PlaceDoors).
        const int FirstWay = 100_001, SecondWay = 100_002;
        var way = galleryStyle == "colunas" ? -1 : FirstWay;
        b.Door(vestibule, 0, 1, 0, 2 * processional, porch.Id, 0.35, way);
        b.Door(naveFront, 0, -1, 0, 2 * processional, naveRoom.Id, 1, way);
        b.Door(naveBack, 0, 1, 0, 2 * processional, naveRoom.Id, 0.2, SecondWay);

        // ---------- Santuário ----------
        b.Passage(naveBack - 1, uSanctum + 1, -processional, processional);
        var sanctumKind = rng.Weighted<string>([("redonda", 55), ("octogonal", 30), ("quadrada", 15)]);
        var sanctumRoom = sanctumKind == "quadrada"
            ? b.Room(RoomRole.Sanctum, uSanctum, uSanctumEnd, -radius, radius,
                frame.Map(GenGeometry.Chamfered(new CellRect(0, 0, sanctum, sanctum), 1)
                    .Select(p => new Vec2(uSanctum + p.X, p.Y - radius))), "chanfrada")
            : b.RoundRoom(RoomRole.Sanctum, uSanctum, 0, sanctum, sanctumKind == "redonda");
        b.Door(uSanctum, 0, -1, 0, 2 * processional, sanctumRoom.Id, 1, SecondWay);

        // Santuários menores dos dois lados, ligados ao principal.
        if (lv - radius >= 6 && rng.Chance(0.4))
        {
            var small = Diameter(Math.Min(lv - radius - 2, 7), 4);
            if ((small - lateral) % 2 != 0) small++;
            var across = Math.Min(small, (int)(lv - radius - 2));
            if (across >= 4)
            {
                var mid = uSanctum + (sanctum - across) / 2;
                foreach (var s in new[] { -1, 1 })
                {
                    var v = s * (radius + 2 + across / 2.0);
                    var shrine = b.Room(RoomRole.Chapel, mid, mid + across, v - across / 2.0, v + across / 2.0,
                        b.Round(mid + across / 2.0, v, across, true), "redonda");
                    var row = mid + (across - 1) / 2;
                    b.Passage(row, row + 1, s > 0 ? radius - 1.5 : -(radius + 3), s > 0 ? radius + 3 : -(radius - 1.5));
                    b.Door(row + 0.5, s * radius, 0, s, 1, sanctumRoom.Id, 0.7);
                    _ = shrine;
                }
            }
        }

        GenRoom? vault = null;
        if (treasury > 0)
        {
            var neck = half > 0 ? 0.5 : 1.0;
            var vaultHalf = Half(Math.Clamp(lv * rng.Uniform(0.22, 0.36), 2, 6), 2);
            b.Passage(uSanctumEnd - 1, uSanctumEnd + passage + 1, -neck, neck);
            vault = b.Room(RoomRole.Treasury, uSanctumEnd + passage, lu, -vaultHalf, vaultHalf);
            b.Door(uSanctumEnd + passage, 0, -1, 0, 2 * neck, vault.Id, 1);
        }

        // ---------- Transepto ----------
        var transept = false;
        var transeptHalf = naveHalf;
        double transeptStart = naveBack;
        if (plan == Plan.Cross)
        {
            var depth = Math.Clamp((int)Math.Round(naveHalf * rng.Uniform(0.7, 1.0)), 4, 8);
            var back = rng.Chance(0.7) ? 1 : Math.Max(1, (nave - depth) / 3);
            transeptStart = uNaveEnd - back - depth;
            transeptHalf = Half(Math.Min(lv, naveHalf + Math.Clamp(Math.Round((lv - naveHalf) * rng.Uniform(0.35, 0.6)), 3, 7)), 3);
            transeptHalf = Math.Min(transeptHalf, Math.Floor(lv - half) + half);
            if (transeptHalf >= naveHalf + 2)
            {
                transept = true;
                naveRoom.Parts.Add(frame.Rect(transeptStart, transeptStart + depth, -transeptHalf, transeptHalf));
                b.Used.Add((transeptStart, transeptStart + depth, -transeptHalf, transeptHalf));
                var room = lv - transeptHalf;
                var ending = rng.Weighted<string>([("abside", 5), ("capela", room >= 6 ? 3 : 0), ("reta", 2)]);
                foreach (var s in new[] { -1, 1 })
                {
                    if (ending == "abside" && room >= 2)
                    {
                        var deepness = Math.Min(3, Math.Floor(room));
                        naveRoom.Parts.Add(GenGeometry.Apse(frame.Map(transeptStart + depth / 2.0, s * transeptHalf),
                            frame.Dir(0, s), depth / 2.0 - 0.5, deepness));
                        b.Used.Add((transeptStart, transeptStart + depth, s > 0 ? transeptHalf : -transeptHalf - deepness,
                            s > 0 ? transeptHalf + deepness : -transeptHalf));
                    }
                    else if (ending == "capela")
                    {
                        var end = (int)Math.Min(room - 2, 6);
                        var row = transeptStart + depth / 2;
                        var chapel = b.Room(RoomRole.Chapel, transeptStart, transeptStart + depth,
                            s > 0 ? transeptHalf + 2 : -(transeptHalf + 2 + end), s > 0 ? transeptHalf + 2 + end : -(transeptHalf + 2));
                        b.Passage(Math.Floor(row), Math.Floor(row) + 1, s > 0 ? transeptHalf - 1 : -(transeptHalf + 3),
                            s > 0 ? transeptHalf + 3 : -(transeptHalf - 1));
                        b.Door(Math.Floor(row) + 0.5, s * transeptHalf, 0, s, 1, naveRoom.Id, 1);
                        _ = chapel;
                    }
                }
                if (ending == "capela") transeptHalf = Math.Floor(Math.Min(lv, transeptHalf + 8) - half) + half;
            }
            else transeptStart = naveBack;
        }

        // ---------- Colunas ----------
        if (plan == Plan.Central)
        {
            if (naveHalf >= 5.5)
            {
                // Anel de colunas, em pares espelhados.
                var r = naveHalf - 2.5;
                var count = naveHalf >= 9 ? 6 : 4;
                var middle = (naveFront + naveBack) / 2.0;
                for (var k = 0; k < count; k++)
                {
                    var a = Math.PI * (k + 0.5) / count;
                    var u = Math.Floor(middle + r * Math.Cos(a)) + 0.5;
                    var v = Math.Floor(r * Math.Sin(a) - half) + half + 0.5;
                    b.PillarPair(naveRoom, u, v);
                }
            }
        }
        else if (naveHalf >= 3.5)
        {
            var offsets = new List<double> { naveHalf >= 8 ? naveHalf - 2.5 : naveHalf - 1.5 };
            if (naveHalf >= 9 && rng.Chance(0.5)) offsets.Add(naveHalf - 5.5);
            var spacing = rng.Chance(0.3) ? 4 : 3;
            var span = nave - 3;
            var count = span / spacing + 1;
            var start = Math.Floor(uNave + (nave - spacing * (count - 1)) / 2.0 - 0.5) + 0.5;
            for (var k = 0; k < count; k++)
            {
                var u = start + spacing * k;
                if (u < uNave + 1.5 || u > uNaveEnd - 1.5) continue;
                if (transept && u > transeptStart - 0.5 && u < uNaveEnd - 0.5) continue;
                foreach (var offset in offsets)
                    b.PillarPair(naveRoom, u, offset);
            }
        }

        // ---------- Braços laterais do salão central ----------
        var chapelOuter = naveHalf;
        if (plan == Plan.Central && lv - naveHalf >= 6)
        {
            var middle = (int)Math.Floor((naveFront + naveBack) / 2.0);
            var d = Diameter(Math.Min(lv - naveHalf - 2, rng.Uniform(5, 9)), 4);
            var across = Math.Min(d, (int)(lv - naveHalf - 2));
            if (across >= 4)
            {
                var armWidth = half > 0 ? 0.5 : 1.0;
                var circle = rng.Chance(0.5);
                foreach (var s in new[] { -1, 1 })
                {
                    var v = s * (naveHalf + 2 + across / 2.0);
                    var u0 = (naveFront + naveBack - across) / 2;
                    var shrine = b.Room(RoomRole.Chapel, u0, u0 + across, v - across / 2.0, v + across / 2.0,
                        b.Round(u0 + across / 2.0, v, across, circle), circle ? "redonda" : "octogonal");
                    b.Passage(middle - (half > 0 ? 0 : 1), middle + 1,
                        s > 0 ? naveHalf - 1.5 : -(naveHalf + 3), s > 0 ? naveHalf + 3 : -(naveHalf - 1.5));
                    b.Door(middle + (half > 0 ? 0.5 : 0), s * naveHalf, 0, s, 2 * armWidth, naveRoom.Id, 0.8);
                    _ = shrine;
                }
                chapelOuter = naveHalf + 2 + across;
            }
        }

        // ---------- Capelas laterais em pares ----------
        var chapelUs = new List<int>();
        var space = lv - naveHalf;
        var gap = space >= 5.5 ? 2 : 1;
        var deep = (int)Math.Min(space - gap, Math.Clamp((int)Math.Round(size * rng.Uniform(0.5, 0.7)), 3, 6));
        if (plan != Plan.Central && deep >= 3)
        {
            var wide = Math.Clamp((int)Math.Round(size * rng.Uniform(0.45, 0.65)), 3, 7) | 1; // ímpar: passagem no meio
            var from = uNave + 1;
            var to = (int)transeptStart - 1;
            var length = to - from;
            if (length < wide) wide = 3;
            var count = (length + 2) / (wide + 2);
            if (count > 0)
            {
                var total = count * wide + (count - 1) * 2;
                var offset = from + (length - total) / 2;
                var shapes = new List<(string, double)> { ("retangular", 5), ("com abside", 3), ("octogonal", 2) };
                if (wide >= 5 && deep >= wide) shapes.Add(("redonda", 2));
                var style = rng.Weighted(shapes);
                if (style == "redonda") deep = wide;
                var apse = style == "com abside" ? Math.Min(2, Math.Floor(lv - naveHalf - gap - deep)) : 0;
                var octagon = style == "octogonal" && wide >= 5 && deep >= 5;
                chapelOuter = naveHalf + gap + deep + Math.Max(0, apse);
                for (var k = 0; k < count; k++)
                {
                    var u0 = offset + k * (wide + 2);
                    var mid = u0 + wide / 2;
                    chapelUs.Add(mid);
                    foreach (var s in new[] { -1, 1 })
                    {
                        double v0 = s > 0 ? naveHalf + gap : -(naveHalf + gap + deep);
                        double v1 = v0 + deep;
                        Vec2[]? shape = octagon
                            ? frame.Map(GenGeometry.Chamfered(new CellRect(0, 0, wide, deep), 2)
                                .Select(p => new Vec2(u0 + p.X, v0 + p.Y)))
                            : style == "redonda" ? b.Round(u0 + wide / 2.0, v0 + deep / 2.0, wide, true) : null;
                        var chapel = b.Room(RoomRole.Chapel, u0, u0 + wide, v0, v1, shape,
                            octagon ? "octogonal" : style == "redonda" ? "redonda" : "retangular");
                        if (apse >= 2)
                        {
                            chapel.Parts.Add(GenGeometry.Apse(frame.Map(u0 + wide / 2.0, s > 0 ? v1 : v0),
                                frame.Dir(0, s), wide / 2.0 - 0.5, apse));
                            b.Used.Add((u0, u0 + wide, s > 0 ? v1 : v0 - apse, s > 0 ? v1 + apse : v0));
                        }
                        b.Passage(mid, mid + 1, s > 0 ? naveHalf - 1 : -(naveHalf + gap + 1),
                            s > 0 ? naveHalf + gap + 1 : -(naveHalf - 1));
                        b.Door(mid + 0.5, s * naveHalf, 0, s, 1, naveRoom.Id, 0.85);
                    }
                }
            }
        }

        // ---------- Salas ao lado do vestíbulo ----------
        if (lv - vestibuleHalf >= 6 && vestibule >= 4 && rng.Chance(0.7))
        {
            var across = (int)Math.Min(lv - vestibuleHalf - 2, Math.Clamp(size * 0.6, 3, 7));
            foreach (var s in new[] { -1, 1 })
            {
                double v0 = s > 0 ? vestibuleHalf + 2 : -(vestibuleHalf + 2 + across);
                b.Room(RoomRole.Storage, 0, vestibule - (vestibule > 4 ? 1 : 0), v0, v0 + across);
                var row = Math.Max(1, (vestibule - 1) / 2);
                b.Passage(row, row + 1, s > 0 ? vestibuleHalf - 1 : -(vestibuleHalf + 3),
                    s > 0 ? vestibuleHalf + 3 : -(vestibuleHalf - 1));
                b.Door(row + 0.5, s * vestibuleHalf, 0, s, 1, porch.Id, 0.8);
            }
        }

        // ---------- Alas ou deambulatório ----------
        double Reach() => b.Used.Max(r => Math.Max(Math.Abs(r.V0), Math.Abs(r.V1)));
        double WingStart() => Math.Ceiling(Reach() + 3 - half) + half;
        var wings = (int)Math.Floor(lv - WingStart()) >= 7;

        // Sem espaço para alas: galerias finas por fora das capelas, que fecham voltas.
        if (!wings && chapelUs.Count >= 2 && lv - chapelOuter >= 3 &&
            rng.Chance(Math.Min(1, 0.35 + o.ExtraCorridorChance * 3)))
        {
            var lane = chapelOuter + 1.5;
            var reachesTransept = transept && transeptHalf >= lane + 0.5;
            double from = chapelUs[0];
            double to = reachesTransept ? transeptStart + 1 : chapelUs[^1] + 1;
            foreach (var s in new[] { -1, 1 })
                b.Passage(from, to, s * lane - 0.5, s * lane + 0.5);
            for (var k = 0; k < chapelUs.Count; k++)
            {
                if (k != 0 && k != chapelUs.Count - 1 && !rng.Chance(o.ExtraCorridorChance * 3)) continue;
                foreach (var s in new[] { -1, 1 })
                    b.Passage(chapelUs[k], chapelUs[k] + 1,
                        s > 0 ? chapelOuter - 1 : -(lane + 0.5), s > 0 ? lane + 0.5 : -(chapelOuter - 1));
            }
        }

        // Alas: gera um lado e espelha.
        if (wings)
            AddWings(layout, b, frame, o, lu, WingStart(), (int)Math.Floor(lv - WingStart()), naveFront, naveBack,
                transeptStart, rng);

        layout.EntranceRoom = porch.Id;
        layout.ExitRoom = vault?.Id ?? sanctumRoom.Id;
        layout.Axis = frame.Dir(1, 0);
        return layout;
    }

    private static void AddWings(
        Layout layout, Builder b, Frame frame, SketchGeneratorOptions o, int lu, double start, int width,
        double uNave, double uNaveEnd, double transeptStart, GenRng rng)
    {
        var wing = new Layout { Width = lu, Height = width };
        var rooms = DungeonLayout.Fill(wing, new CellRect(0, 0, lu, width),
            new RegionOptions { AreaSize = o.AreaSize, ExtraCorridorChance = o.ExtraCorridorChance, JunctionChance = 0.05 },
            rng);
        if (rooms.Count == 0) return;

        // Ligações com o templo: um corredor reto da ala até o primeiro chão do templo.
        var links = new List<(int U, double Reach, GenRoom Room)>();
        // Primeiro os lugares mais bonitos; depois qualquer coluna, a partir do meio da nave.
        var naveMiddle = (int)((uNave + uNaveEnd) / 2);
        var targets = new[]
            {
                (int)((transeptStart + uNaveEnd) / 2), (int)(uNave + (uNaveEnd - uNave) / 4),
                (int)(uNave + (uNaveEnd - uNave) * 3 / 4), naveMiddle, 2,
            }
            .Concat(Enumerable.Range(1, lu - 2).OrderBy(u => Math.Abs(u - naveMiddle)).ThenBy(u => u))
            .Distinct();
        bool InTemple(double u, double v) => b.Used.Any(r => u > r.U0 && u < r.U1 && v > r.V0 && v < r.V1);
        foreach (var u in targets)
        {
            if (links.Count >= 1 + (int)Math.Round(o.ExtraCorridorChance * 6)) break;
            if (links.Any(l => Math.Abs(l.U - u) < 6)) continue;
            // Lado reto voltado para o templo: salas retangulares quase inteiras, as outras só no meio.
            var room = rooms.Where(r => !r.IsJunction && (r.Shape is "retangular" or "chanfrada"
                    ? u >= r.Bounds.X0 + 1 && u < r.Bounds.X1 - 1
                    : r.Shape is "octogonal" && Math.Abs(u + 0.5 - r.Bounds.Cx) <= 0.6))
                .OrderBy(r => r.Bounds.Y0).FirstOrDefault();
            if (room is null) continue;
            // Os corredores e as outras salas da própria ala não podem estar no caminho.
            var blocked = wing.Corridors.Any(c => c.Parts.Any(p =>
                    p.Min(q => q.Y) < room.Bounds.Y0 && p.Min(q => q.X) < u + 2 && p.Max(q => q.X) > u - 1)) ||
                rooms.Any(r => r != room && r.Bounds.Y0 < room.Bounds.Y0 && r.Bounds.X0 < u + 2 && r.Bounds.X1 > u - 1);
            if (blocked) continue;
            var reach = -1.0;
            for (var v = start + room.Bounds.Y0 - 0.5; v > 0; v -= 1)
            {
                if (InTemple(u + 0.5, v)) { reach = v; break; }
                if (InTemple(u - 0.5, v) || InTemple(u + 1.5, v)) break;
            }
            if (reach < 0) continue;
            links.Add((u, reach, room));
        }
        if (links.Count == 0) return;

        var firstId = layout.Rooms.Count;
        foreach (var s in new[] { 1, -1 })
        {
            var offset = layout.Rooms.Count;
            Vec2 Map(Vec2 p) => frame.Map(p.X, s * (start + p.Y));
            foreach (var room in wing.Rooms)
            {
                var copy = layout.AddRoom(room.Role, frame.Cells(
                    room.Bounds.X0, room.Bounds.X1, s * (start + room.Bounds.Y0), s * (start + room.Bounds.Y1)), room.Shape);
                foreach (var part in room.Parts) copy.Parts.Add(part.Select(Map).ToArray());
            }
            var firstCorridor = layout.Corridors.Count;
            foreach (var corridor in wing.Corridors)
            {
                var copy = new GenCorridor
                {
                    Width = corridor.Width, A = offset + corridor.A, B = offset + corridor.B, Stroked = corridor.Stroked,
                };
                copy.Path.AddRange(corridor.Path.Select(Map));
                copy.Parts.AddRange(corridor.Parts.Select(p => p.Select(Map).ToArray()));
                layout.Corridors.Add(copy);
            }
            foreach (var d in wing.Doorways)
                layout.Doorways.Add(d with
                {
                    At = Map(d.At), Out = frame.Dir(d.Out.X, s * d.Out.Y), Room = offset + d.Room, Chance = 0.5,
                    Link = d.Link < 0 ? -1 : firstCorridor + d.Link,
                });
            foreach (var (u, reach, room) in links)
            {
                var near = s * (reach - 1.5);
                var far = s * (start + room.Bounds.Y0 + 1);
                b.Passage(u, u + 1, Math.Min(near, far), Math.Max(near, far));
                b.Door(u + 0.5, s * (start + room.Bounds.Y0), 0, -s, 1, offset + room.Id, 1);
            }
        }
    }
}
