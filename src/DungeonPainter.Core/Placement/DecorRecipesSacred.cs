using DungeonPainter.Core.Generation;

namespace DungeonPainter.Core;

/// <summary>Santuários, salões, sepulturas e rituais: salas com eixo, quase tudo aos pares.</summary>
internal sealed partial class DecorRoomPainter
{
    private const double PewPitch = 1.5;

    // Na nave, um banco rente a um pilar parece encaixado à força: em volta dele precisa sobrar chão.
    private const double NavePewClearance = 0.45;

    // ---------- Santuário e capela ----------

    /// <summary>O altar no fundo, com as estátuas e os braseiros aos pares. False se não couber nem o altar.</summary>
    public bool Sanctuary()
    {
        DensityCap = 0.2;
        var f = Frame;
        double halfWidth = f.Width / 2, halfLength = f.Length / 2;
        var altar = TryFirst(Enumerable.Range(0, 7).Select(k =>
            Spot("altar", f.At(0, halfLength - 1.9 - 0.4 * k), f.Across) with { Essential = true }));
        if (altar is null) return false;
        var deep = (altar.Center - f.Center).Dot(f.Forward);

        Pair("candles", 1.35, deep, 0);
        var statueAt = Math.Min(3.5, halfWidth - 1.2);
        var statues = statueAt >= 2.3 &&
                      (Pair("statue", statueAt, halfLength - 1.2, f.FacingDoor) ||
                       Pair("statue", statueAt, halfLength - 1.6, f.FacingDoor));
        var braziers = Math.Min(2.1, halfWidth - 1.0);
        if (braziers >= 1.2)
            _ = Pair("brazier-large", braziers, deep - 1.55, 0) || Pair("brazier", braziers, deep - 1.55, 0);
        Banners(statues ? 1.4 : 1.8);

        var aisleEnd = deep - 2.6;
        var wide = f.Width >= 9 && f.Length >= 9 && Rng.Chance(0.2);
        var fountain = wide && Try(Spot("fountain", f.At(0, -0.8), 0) with { Essential = true });
        if (!fountain)
        {
            var carpet = f.Length >= 8 ? Runner(aisleEnd, -halfLength + 2.2) : 0;
            if (f.Length >= 9 && f.Width >= 6)
            {
                // O corredor entre os bancos fica da largura do tapete, quando a sala deixa.
                var aisle = Math.Max(0.65, carpet + 0.08);
                if (Pews(aisleEnd - 0.4, -halfLength + 2.6, aisle) == 0 && aisle > 0.65)
                    Pews(aisleEnd - 0.4, -halfLength + 2.6);
            }
        }
        DoorBraziers();
        return true;
    }

    /// <summary>
    /// Um tapete (ou dois emendados) no corredor central, de <paramref name="from"/> até
    /// <paramref name="to"/>: junto do fundo, ou no meio do trecho. Devolve a meia largura do que pôs
    /// (0 sem tapete).
    /// </summary>
    private double Runner(double from, double to, bool middle = false)
    {
        var f = Frame;
        var length = from - to;
        if (length < 2.4) return 0;
        var large = R("rug-large").MaxSize.Height / 2;
        var center = (from + to) / 2;
        if (length >= 7.5 && f.Width >= 6)
        {
            // Dois tapetes grandes em sequência.
            var step = 4.1;
            var first = Try(Spot("rug-large", f.At(0, center + step / 2), f.Along));
            var second = Try(Spot("rug-large", f.At(0, center - step / 2), f.Along));
            return first || second ? large : 0;
        }
        if (length >= 4.2 && f.Width >= 8 &&
            Try(Spot("rug-large", f.At(0, middle ? center : from - 2.1), f.Along)))
            return large;
        return Try(Spot("rug", f.At(0, middle ? center : Math.Max(to + 1.6, from - 1.65)), f.Along))
            ? R("rug").MaxSize.Height / 2
            : 0;
    }

    /// <summary>
    /// Fileiras de bancos dos dois lados do corredor central, voltados para o fundo. Cada fileira
    /// entra aos pares, para a sala continuar simétrica.
    /// </summary>
    private int Pews(double from, double to, double aisle = 0.65, double? clearance = null)
    {
        var f = Frame;
        var width = R("pew").MaxSize.Width;
        var match = Numbers.NewMatch();
        var columns = new List<double> { aisle + width / 2 };
        DecorSpot[] Bench(double across, double deep) =>
            Mirrored("pew", across, deep, f.FacingBack, f.FacingBack, match, clearance);

        // Uma segunda coluna só se couber na maioria das fileiras: bancos soltos entre pilares parecem sobra.
        var outer = aisle + width * 1.5 + 0.35;
        if (f.Width / 2 - 0.5 >= aisle + 2 * width + 0.35)
        {
            var depths = Enumerable.Range(0, 7).Select(k => from - k * PewPitch).Where(d => d >= to).ToList();
            if (depths.Count(d => Bench(outer, d) is var pair && pair.All(s => _space.Fits(s, Room, pair))) >=
                0.7 * depths.Count)
                columns.Add(outer);
        }
        var rows = 0;
        for (var deep = from; deep >= to && rows < 7; deep -= PewPitch)
        {
            var any = false;
            foreach (var across in columns)
                any |= TryAll(Bench(across, deep));
            if (any) rows++;
        }
        return rows;
    }

    /// <summary>Dois estandartes na parede do fundo, dos dois lados do eixo.</summary>
    private bool Banners(double across)
    {
        var left = OnFarWall("banner", -across, 0.35);
        var right = OnFarWall("banner", across, 0.35);
        if (left is null || right is null) return false;
        var match = Numbers.NewMatch();
        return TryAll([left with { Match = match }, right with { Match = match }]);
    }

    public void Chapel()
    {
        DensityCap = 0.24;
        var f = Frame;
        double halfWidth = f.Width / 2, halfLength = f.Length / 2;
        var focus = TryFirst(Enumerable.Range(0, 5).Select(k =>
            Spot("altar", f.At(0, halfLength - 1.15 - 0.4 * k), f.Across) with { Essential = true }));
        focus ??= TryFirst(Enumerable.Range(0, 4).Select(k =>
            Spot("statue", f.At(0, halfLength - 1.15 - 0.4 * k), f.FacingDoor) with { Essential = true }));
        if (focus is null && OnFarWall("lectern", 0, 1.2) is { } stand && Try(stand with { Essential = true }))
            focus = stand;
        // Numa capela estreita ou de fundo redondo, uma chama sagrada no lugar do altar.
        focus ??= TryFirst(Enumerable.Range(0, 5).Select(k =>
            Spot("brazier-large", f.At(0, halfLength - 1.1 - 0.45 * k), 0) with { Essential = true }));
        var deep = focus is null ? halfLength - 1 : (focus.Center - f.Center).Dot(f.Forward);

        if (halfWidth >= 1.9) Pair("candles", Math.Min(focus?.Role.MaxSize.Width / 2 + 0.45 ?? 1.2, halfWidth - 0.6), deep, 0);
        Banners(Math.Min(1.7, halfWidth - 0.9));
        if (f.Width >= 7)
            Pair("brazier", halfWidth - 1.1, deep, 0);
        // Bancos só quando há para onde olhar.
        if (focus is not null && f.Length >= 6)
        {
            if (f.Width >= 4.6) Pews(deep - 2.15, -halfLength + 2.4, 0.55);
            else
                for (var d = deep - 2.15; d >= -halfLength + 2.4; d -= PewPitch)
                    Try(Spot("pew", f.At(0, d), f.FacingBack));
        }
        if (Area >= 20 && Rng.Chance(0.4)) Rug("rug-small", f.At(0, deep - 1.2), f.Along);
    }

    // ---------- Templo: entrada e nave ----------

    public void Vestibule()
    {
        DensityCap = 0.14;
        var f = Frame;
        double halfWidth = f.Width / 2, halfLength = f.Length / 2;
        // Dois braseiros ladeando o caminho para dentro do templo.
        var across = Math.Clamp(halfWidth - 1.3, 1.4, 2.6);
        if (!Pair("brazier", across, halfLength - 1.3, 0)) Pair("brazier", across, halfLength - 2.2, 0);
        Banners(Math.Min(2.2, halfWidth - 0.8));
        if (f.Width >= 9 && f.Length >= 5)
            SidePair("statue-lion", 0, 1.2, DecorFrame.Facing(f.Side), DecorFrame.Facing(-f.Side));
        if (Area >= 40) Runner(halfLength - 1.6, -halfLength + 2.0, middle: true);
    }

    public void Nave()
    {
        DensityCap = 0.15;
        var f = Frame;
        double halfWidth = f.Width / 2, halfLength = f.Length / 2;
        // Corredor central e bancos voltados para o santuário (ao fundo).
        var carpet = Runner(halfLength - 2.2, -halfLength + 2.6);
        var pews = f.Width >= 7 && f.Length >= 9
            ? Pews(halfLength - 3.4, -halfLength + 3.4, Math.Max(1.15, carpet + 0.08), NavePewClearance)
            : 0;
        if (pews == 0 && f.Width >= 7 && f.Length >= 9)
            pews = Pews(halfLength - 3.4, -halfLength + 3.4, 1.15, NavePewClearance);
        var match = Numbers.NewMatch();
        // Braseiros no começo e no fim do corredor.
        Pair("brazier-large", Math.Min(2.2, halfWidth - 1.2), halfLength - 1.5, 0, match);
        var atStart = Pair("brazier-large", Math.Min(2.2, halfWidth - 1.2), -halfLength + 1.8, 0, match);
        // Estátuas nas laterais, olhando para o corredor.
        if (halfWidth >= 4.5)
        {
            var statues = Numbers.NewMatch();
            foreach (var deep in new[] { halfLength - 3.4, -halfLength + 3.8 })
                Pair("statue", halfWidth - 1.25, deep, DecorFrame.Facing(f.Side), DecorFrame.Facing(-f.Side), statues);
        }
        if (pews == 0 && Area >= 60) Banners(2.2);
        // Numa nave em que nem tapete nem bancos cabem (redonda, cheia de pilares), o meio não fica nu.
        if (pews == 0 && carpet == 0 && Area >= 60) Centerpiece(big: false);
        // Os da entrada só se o começo do corredor ficou sem: dois pares juntos parecem amontoados.
        if (!atStart) DoorBraziers();
    }

    // ---------- Sepulturas ----------

    /// <summary>As posições de uma fileira centrada: folga de <paramref name="margin"/> até as pontas.</summary>
    private static List<double> Rows(double size, double margin, double pitch)
    {
        var usable = size - 2 * margin;
        if (usable < -0.3) return [];
        var count = (int)Math.Floor(Math.Max(0, usable) / pitch) + 1;
        return Enumerable.Range(0, count).Select(k => (k - (count - 1) / 2.0) * pitch).ToList();
    }

    /// <summary>Sarcófagos em fileiras, com o comprido ao longo da sala, aos pares espelhados.</summary>
    private int SarcophagusRows()
    {
        var f = Frame;
        var columns = Rows(f.Width, 1.55, 2.4).Where(a => a >= -0.01).ToList();
        var rows = Rows(f.Length, 1.75, 3.1);
        if (columns.Count == 0 || rows.Count == 0) return 0;
        var placed = 0;
        var lid = Numbers.NewMatch();
        foreach (var deep in rows.OrderByDescending(d => d))
        {
            foreach (var across in columns)
            {
                var roll = Rng.NextDouble();
                var role = roll < 0.7 ? "sarcophagus" : roll < 0.9 ? "sarcophagus-cracked" : "sarcophagus-open";
                var candles = Rng.Chance(0.45);
                if (Gone()) continue;
                // Se na posição certa esbarra numa porta, anda um pouco para o fundo.
                foreach (var shift in new[] { 0.0, 0.3, 0.6 })
                {
                    var d = deep + shift;
                    var group = Math.Abs(across) < 0.01
                        ? new[] { Spot(role, f.At(0, d), f.Upright) }
                        : new[] { Spot(role, f.At(-across, d), f.Upright), Spot(role, f.At(across, d), f.Upright) };
                    if (role == "sarcophagus")
                        group = group.Select(g => g with { Match = lid }).ToArray();
                    if (!TryAll(group)) continue;
                    placed += group.Length;
                    if (candles)
                        foreach (var g in group)
                            Try(Spot("candles", g.Center + f.Forward * 1.35, DecorFrame.Facing(f.Side)));
                    break;
                }
            }
        }
        return placed;
    }

    public void Crypt()
    {
        DensityCap = 0.24;
        var tombs = SarcophagusRows();
        // Sala torta ou pequena demais para fileiras: um sarcófago onde couber.
        if (tombs == 0 && Area >= 12)
            if (!MiddlePiece("sarcophagus", 1.2, Frame.Upright)) PlaceOnWall("coffin");
        var coffins = Rng.Between(0, Area >= 20 ? 2 : 1);
        for (var k = 0; k < coffins; k++)
            if (!Gone()) PlaceOnWall("coffin");
        var corners = ShuffledCorners().ToList();
        var bones = Rng.Between(0, 2);
        foreach (var corner in corners)
        {
            if (bones == 0) break;
            if (InCorner("bone-heap", corner, 0.05, Rng.Uniform(-180, 180))) bones--;
        }
        if (Rng.Chance(0.4)) Urns(Rng.Between(1, 3));
        if (Rng.Chance(0.35)) InAnyCorner("rubble", 0.05);
    }

    /// <summary>Uma fileirinha de urnas ao longo de uma parede.</summary>
    private void Urns(int count)
    {
        var first = PlaceOnWallLoose("urn");
        if (first is null) return;
        var along = Vec2.FromAngle(first.Angle);
        var cluster = Numbers.NewCluster();
        for (var k = 1; k < count; k++)
            Try(new DecorSpot(first.Role, first.Center + along * (0.52 * k), first.Angle)
                { Cluster = cluster, WallClearance = 0.02 });
    }

    /// <summary>Uma peça solta encostada numa parede.</summary>
    private DecorSpot? PlaceOnWallLoose(string id)
    {
        var role = R(id);
        var half = role.MaxSize.Height / 2;
        var candidates = WallSlots(role)
            .Select(c => (Spot: new DecorSpot(role, c.Wall.At(c.U) + c.Wall.Inward * (WallHalf + 0.04 + half),
                    DecorArranger.BackAngle(c.Wall.Inward)) { WallClearance = 0.02 },
                Score: WallScore(c.Spot, c.Wall, c.U)))
            .OrderByDescending(c => c.Score).ThenBy(c => c.Spot.Center.Y).ThenBy(c => c.Spot.Center.X)
            .Select(c => c.Spot);
        return TryFirst(candidates, 20);
    }

    /// <summary>O túmulo de um senhor num pedestal, com um braseiro em cada canto. False se não couber.</summary>
    public bool LordTomb()
    {
        DensityCap = 0.24;
        var f = Frame;
        var half = R("sarcophagus-lord").MaxSize.Width / 2 + 0.55;
        var match = Numbers.NewMatch();
        // De preferência um pouco ao fundo, com os quatro braseiros; senão, onde couber.
        var places = new[] { f.Length / 8, 0.0, f.Length / 4, -f.Length / 8 };
        DecorSpot? tomb = null;
        foreach (var d in places)
        {
            var group = new List<DecorSpot>
            {
                Spot("sarcophagus-lord", f.At(0, d), f.Upright) with { Essential = true },
            };
            group.AddRange(new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) }
                .Select(s => Spot("brazier", f.At(s.Item1 * half, d + s.Item2 * half), 0) with { Match = match }));
            if (!TryAll(group)) continue;
            tomb = group[0];
            break;
        }
        var four = tomb is not null;
        tomb ??= TryFirst(places.Select(d => Spot("sarcophagus-lord", f.At(0, d), f.Upright) with { Essential = true }));
        if (tomb is null) return false;
        var deep = (tomb.Center - f.Center).Dot(f.Forward);
        if (!four && !Pair("brazier", half, deep - half, 0, match)) Pair("brazier", half, deep + half, 0, match);
        Pair("candles", 0.55, deep - tomb.Role.MaxSize.Height / 2 - 0.45, 0);
        Banners(Math.Min(2.2, f.Width / 2 - 0.9));
        if (f.Width >= 10) Pair("statue", f.Width / 2 - 1.3, f.Length / 2 - 1.3, f.FacingDoor);
        var coffins = Rng.Between(0, 2);
        for (var k = 0; k < coffins; k++) PlaceOnWall("coffin");
        if (Rng.Chance(0.6)) InAnyCorner("bone-heap", 0.05, Rng.Uniform(-180, 180));
        return true;
    }

    /// <summary>A rotunda no centro das catacumbas: uma peça no meio e braseiros nas diagonais.</summary>
    public void Rotunda()
    {
        DensityCap = 0.2;
        Centerpiece(Area >= 60 && Rng.Chance(0.5));
    }

    /// <summary>
    /// Uma peça no meio (uma estátua, ou o túmulo de um senhor quando <paramref name="big"/>) com
    /// braseiros nas diagonais.
    /// </summary>
    private void Centerpiece(bool big)
    {
        var f = Frame;
        var center = TryFirst(new[] { f.Center, Room.Heart }.Select(c =>
            Spot(big ? "sarcophagus-lord" : "statue", c, big ? f.Upright : f.FacingDoor) with { Essential = true }));
        center ??= TryFirst([Spot("brazier-large", f.Center, 0) with { Essential = true }]);
        var middle = center?.Center ?? f.Center;
        var radius = Math.Clamp(Math.Min(f.Width, f.Length) / 2 - 1.1, 2.0, 3.4);
        var match = Numbers.NewMatch();
        foreach (var r in new[] { radius, radius - 0.4, radius + 0.4 })
        {
            var ring = Enumerable.Range(0, 4)
                .Select(k => Spot("brazier", middle + (f.Forward * 1 + f.Side * 1).Unit.Rotate(90 * k) * r, 0)
                    with { Match = match })
                .ToList();
            if (TryAll(ring)) break;
        }
        if (center is not null && big)
            Pair("candles", 0.6, (middle - f.Center).Dot(f.Forward) - center.Role.MaxSize.Height / 2 - 0.35, 0);
    }

    // ---------- Ritual ----------

    /// <summary>O centro é do círculo ritual (as armadilhas): braseiros nas diagonais e velas em volta.</summary>
    public void Ritual()
    {
        DensityCap = 0.16;
        var f = Frame;
        var traps = Room.Items.Where(i => i.Type == Tile.Trap).Select(i => new Vec2(i.X, i.Y)).ToList();
        var middle = traps.Count > 0
            ? new Vec2(traps.Average(t => t.X), traps.Average(t => t.Y))
            : f.Center;
        var diagonal = (f.Forward + f.Side).Unit;
        var blue = Rng.Chance(0.35);
        var match = Numbers.NewMatch();
        double? ringRadius = null;
        for (var r = 2.0; r <= 4.6 && ringRadius is null; r += 0.3)
        {
            var ring = Enumerable.Range(0, 4)
                .Select(k => Spot(blue ? "brazier-blue" : "brazier-large", middle + diagonal.Rotate(90 * k) * r, 0)
                    with { Match = match, Essential = true })
                .ToList();
            if (TryAll(ring)) ringRadius = r;
        }
        // Velas entre os braseiros.
        var candle = (ringRadius ?? 2.4) - 0.15;
        for (var k = 0; k < 4; k++)
        {
            var at = middle + f.Forward.Rotate(90 * k) * candle;
            Try(Spot("candles", at, Rng.Uniform(-180, 180)));
        }
        if (ringRadius is null && traps.Count == 0) Try(Spot("blood", middle, Rng.Uniform(-180, 180)));
        if (Rng.Chance(0.5))
            TryFirst(Enumerable.Range(0, 3).Select(k => Spot("statue", f.At(0, f.Length / 2 - 1.2 - 0.4 * k), f.FacingDoor)));
        var chains = Rng.Between(0, 2);
        foreach (var at in NearWallPoints(0.6, 1.2))
        {
            if (chains == 0) break;
            if (Try(Spot("chains", at, Rng.Uniform(-180, 180)))) chains--;
        }
    }

    // ---------- Salões ----------

    /// <summary>O trono no fundo, com os leões, o tapete e os braseiros. False se o trono não couber.</summary>
    public bool ThroneRoom()
    {
        DensityCap = 0.18;
        var f = Frame;
        double halfWidth = f.Width / 2, halfLength = f.Length / 2;
        DecorSpot? throne = null;
        if (OnFarWall("throne", 0, 0.8) is { } wall && Try(wall with { Essential = true })) throne = wall;
        throne ??= TryFirst(Enumerable.Range(0, 6).Select(k =>
            Spot("throne", f.At(0, halfLength - 1.0 - 0.4 * k), f.FacingDoor) with { Essential = true }));
        if (throne is null) return false;
        var deep = (throne.Center - f.Center).Dot(f.Forward);

        var lions = Math.Min(2.3, halfWidth - 1.1);
        if (lions >= 1.8) _ = Pair("statue-lion", lions, deep - 0.35, f.FacingDoor) || Pair("statue-lion", lions, deep - 1.0, f.FacingDoor);
        Banners(lions >= 1.8 ? lions + 0.05 : 1.9);
        Pair("brazier-large", halfWidth - 1.15, halfLength - 1.15, 0);
        Runner(deep - 1.2, Math.Max(-halfLength + 2.2, deep - 9));
        if (Area >= 70 && f.Width >= 10) FeastTables(halfWidth * 0.55, deep - 2.6, -halfLength + 2.6);
        else if (f.Width >= 9)
        {
            var match = Numbers.NewMatch();
            foreach (var d in new[] { deep - 3.2, deep - 6.4 })
                if (d > -halfLength + 2.4)
                    Pair("brazier", halfWidth - 1.2, d, 0, match);
        }
        DoorBraziers("brazier-large");
        return true;
    }

    /// <summary>Mesas compridas dos dois lados do eixo, com bancos.</summary>
    private bool FeastTables(double across, double from, double to)
    {
        var f = Frame;
        const double piece = 1.53;
        var count = Math.Min(4, (int)Math.Floor((from - to) / piece));
        if (count < 2) return false;
        var start = (from + to) / 2 + (count - 1) / 2.0 * piece;
        var cluster = Numbers.NewCluster();
        var match = Numbers.NewMatch();
        var tables = new List<DecorSpot>();
        foreach (var side in new[] { -1.0, 1.0 })
            for (var k = 0; k < count; k++)
                tables.Add(Spot("table", f.At(side * across, start - k * piece), f.Along)
                    with { Cluster = side < 0 ? cluster : cluster + 100000, Match = match, WallClearance = 0.9 });
        if (!TryAll(tables)) return false;
        // Bancos dos dois lados de cada mesa.
        foreach (var table in tables)
        {
            foreach (var s in new[] { -1.0, 1.0 })
            {
                var seat = table.Center + f.Side * (s * 0.62);
                if (Rng.Chance(0.75))
                    Try(Spot(Rng.Chance(0.5) ? "stool" : "chair", seat + f.Forward * Rng.Uniform(-0.25, 0.25),
                        DecorFrame.Facing(f.Side * -s) + Rng.Uniform(-12, 12))
                        with { Cluster = table.Cluster, WallClearance = 0.05 });
            }
        }
        return true;
    }

    public void GreatHall()
    {
        DensityCap = 0.2;
        var f = Frame;
        double halfWidth = f.Width / 2, halfLength = f.Length / 2;
        // Um salão pode ser de banquetes, de conselho ou de colunas e braseiros.
        var variant = Rng.Weighted<string>(
        [
            ("banquete", f.Length >= 8 && f.Width >= 6 ? 4 : 0), ("conselho", Area >= 56 ? 2.5 : 0), ("braseiros", 3.5),
        ]);
        var set = false;
        if (variant == "banquete")
        {
            set = f.Width >= 10
                ? FeastTables(halfWidth * 0.42, halfLength - 2.2, -halfLength + 2.2)
                : FeastTables(0, halfLength - 2.2, -halfLength + 2.2);
            if (set) Hearth(null);
        }
        else if (variant == "conselho") set = Council();
        if (!set)
        {
            Runner(halfLength - 2.0, -halfLength + 2.0, middle: true);
            // Braseiros aos pares ao longo do eixo e estátuas nas laterais.
            var match = Numbers.NewMatch();
            var aisle = Math.Min(2.4, halfWidth - 1.3);
            if (aisle >= 1.6)
                foreach (var d in Rows(f.Length, 2.0, 3.5))
                    Pair("brazier", aisle, d, 0, match);
            if (halfWidth >= 4.2)
            {
                var statues = Numbers.NewMatch();
                var lion = Rng.Chance(0.5) ? "statue-lion" : "statue";
                Pair(lion, halfWidth - 1.2, 0, DecorFrame.Facing(f.Side), DecorFrame.Facing(-f.Side), statues);
            }
        }
        Banners(Math.Min(2.0, halfWidth - 0.9));
        var corners = Numbers.NewMatch();
        Pair("brazier-large", halfWidth - 1.15, halfLength - 1.15, 0, corners);
        if (Wear == DecorWear.Ruined) FallenColumn();
        DoorBraziers("brazier");
    }

    /// <summary>
    /// A sala do conselho: a mesa de guerra no meio, com cadeiras em volta, sobre um tapete, e suportes
    /// de armas nas paredes.
    /// </summary>
    private bool Council()
    {
        var f = Frame;
        var table = false;
        foreach (var deep in new[] { 0.0, 0.8, -0.8, 1.6 })
        {
            if (!TableSet(f.At(0, deep), "table-war", 6, f.Along, "chair")) continue;
            if (!(f.Width >= 8 && f.Length >= 8 && Try(Spot("rug-large", f.At(0, deep), f.Along))))
                Try(Spot("rug", f.At(0, deep), f.Along));
            table = true;
            break;
        }
        if (!table) return false;
        var racks = Math.Clamp((int)(Room.Perimeter / 12), 2, 4);
        for (var k = 0; k < racks; k++) PlaceOnWall(RackKind());
        if (Area >= 90)
            foreach (var deep in new[] { f.Length / 4, -f.Length / 4 })
                SidePair("brazier", deep, 1.2, 0, 0);
        if (Rng.Chance(0.6)) PlaceOnWall(Rng.Chance(0.5) ? "bookcase" : "shelf");
        return true;
    }

    private void FallenColumn()
    {
        var candidates = Inner(1.2)
            .OrderBy(p => Rng.NextDouble()).ThenBy(p => p.Y)
            .Select(p => Spot("pillar-fallen", p, Frame.Along + Rng.Uniform(20, 60) * (Rng.Coin() ? 1 : -1)));
        if (TryFirst(candidates, 12) is { } fallen)
            Try(Spot("pebbles-small", fallen.Center + Vec2.FromAngle(fallen.Angle + 90) * 1.2, Rng.Uniform(-180, 180)));
    }

    /// <summary>
    /// Uma câmara de tesouro: dignidade, não entulho. Os leões olham do lado para o meio e braseiros
    /// guardam a porta; o monte de baús fica livre.
    /// </summary>
    public void TreasureVault()
    {
        DensityCap = 0.14;
        // Numa taverna ou num porão, o cofre é um depósito reforçado: nada de leões nem estandartes.
        if (_a.Hints?.Style == LayoutStyle.Building)
        {
            Strongroom();
            return;
        }
        var f = Frame;
        double halfWidth = f.Width / 2, halfLength = f.Length / 2;
        var guarded = false;
        if (f.Width >= 6)
            foreach (var d in new[] { 0.0, -1.0, 1.0, -2.0, 2.0 })
                if (SidePair("statue-lion", d, 1.05, DecorFrame.Facing(f.Side), DecorFrame.Facing(-f.Side)))
                {
                    guarded = true;
                    break;
                }
        if (!guarded && f.Width >= 4.5)
            guarded = SidePair("brazier", halfLength - 0.9, 0.85, 0, 0) ||
                      SidePair("brazier", halfLength * 0.4, 0.85, 0, 0);
        guarded |= DoorBraziers();
        if (Area >= 24) guarded |= Banners(Math.Min(1.8, halfWidth - 0.8));
        if (Area >= 80)
        {
            // Num cofre grande, mais dois braseiros ao fundo e uma coleção de urnas.
            var match = Numbers.NewMatch();
            foreach (var d in new[] { halfLength - 1.4, halfLength * 0.45, -halfLength * 0.45 })
                if (SideReach(d) - 1.1 >= 2 && Pair("brazier-large", SideReach(d) - 1.1, d, 0, match))
                    break;
            Urns(Rng.Between(2, 4));
        }
        // Uma câmara estreita: urnas e velas bastam para ela parecer um cofre.
        if (!guarded || Rng.Chance(0.5)) Urns(Rng.Between(2, 3));
        if (!guarded)
        {
            var lights = 2;
            foreach (var corner in ShuffledCorners())
                if (lights > 0 && Try(Spot("candles", CornerPoint(corner, 0.65, 0.65), Rng.Uniform(-180, 180))))
                    lights--;
        }
    }

    // ---------- Cruzamentos ----------

    /// <summary>Um cruzamento largo: às vezes uma estátua no meio, às vezes uma roda de braseiros.</summary>
    public void Crossroads()
    {
        DensityCap = 0.14;
        var f = Frame;
        var roll = Rng.NextDouble();
        if (roll < 0.4)
            TryFirst([Spot("statue", Room.Heart, f.FacingDoor) with { Essential = true }]);
        else if (roll < 0.75)
        {
            var radius = Math.Clamp(Room.ShortSide / 2 - 1.2, 1.3, 2.6);
            var diagonal = (f.Forward + f.Side).Unit;
            var match = Numbers.NewMatch();
            TryAll(Enumerable.Range(0, 4)
                .Select(k => Spot("brazier", Room.Heart + diagonal.Rotate(90 * k) * radius, 0) with { Match = match })
                .ToList());
        }
        else Scattered("pebbles", 1);
    }

    /// <summary>A sala forte de uma casa: um armário, um caixote e uns barris, longe do tesouro.</summary>
    private void Strongroom()
    {
        PlaceOnWall("wardrobe");
        if (Rng.Chance(0.7)) PlaceOnWall("crate-large");
        PlaceOnWall("shelf");
        var corners = ShuffledCorners();
        if (corners.Count > 0 && Rng.Chance(0.7)) BarrelNest(corners[0], 2);
    }

    /// <summary>Um ossuário: urnas em fileiras, montes de ossos e velas.</summary>
    public void Ossuary()
    {
        DensityCap = 0.16;
        var rows = Math.Clamp((int)(Room.Perimeter / 6), 2, 5);
        for (var k = 0; k < rows; k++) Urns(Rng.Between(2, 4));
        var heaps = Rng.Between(2, 3);
        foreach (var corner in ShuffledCorners())
        {
            if (heaps == 0) break;
            if (InCorner("bone-heap", corner, 0.0, Rng.Uniform(-180, 180))) heaps--;
        }
        if (Area >= 16) MiddlePiece(Rng.Chance(0.5) ? "sarcophagus-open" : "sarcophagus", 1.3, Frame.Upright);
        var lights = Rng.Between(1, 3);
        foreach (var at in NearWallPoints(0.55, 1.0))
        {
            if (lights == 0) break;
            if (Try(Spot("candles", at, Rng.Uniform(-180, 180)))) lights--;
        }
        foreach (var at in NearWallPoints(0.9, 1.4))
            if (Try(Spot("skeleton", at, Rng.Uniform(-180, 180))))
                break;
    }
}
