namespace DungeonPainter.Core.Generation;

/// <summary>
/// Catacumbas: uma rotunda no meio, galerias largas em cruz com criptas nas pontas, galerias
/// estreitas saindo delas em pares simétricos, e nichos de sepultura em ritmo (um a cada 2 quadrados).
/// Tudo cresce numa grade de ocupação: cada coisa nova precisa de 1 quadrado de rocha em volta.
/// </summary>
internal static class CryptLayout
{
    public static Layout Build(SketchGeneratorOptions o, GenRng rng)
    {
        var layout = new Layout { Width = o.Width, Height = o.Height, Style = LayoutStyle.Crypt, DoorChance = 0.5 };
        new Builder(layout, o, rng).Run();
        return layout;
    }

    private sealed class Gallery
    {
        public int Feature;
        public int X, Y, Dx, Dy, Length;
        public bool EndsInRoom;
        public GenCorridor? Corridor;
        public (int X, int Y) Cell(int k) => (X + Dx * k, Y + Dy * k);
    }

    /// <summary>Um braço da cruz: Cell(k, a) com a = -1 e 0 são as duas fileiras dele.</summary>
    private sealed record Branch(
        int Dx, int Dy, int Radius, int End, Func<int, int, (int X, int Y)> Cell, GenCorridor Corridor, Doorway Door);

    private sealed class Builder
    {
        private const int Rock = -1;
        private const int NoParent = -2;

        private readonly Layout _layout;
        private readonly SketchGeneratorOptions _o;
        private readonly GenRng _rng;
        private readonly CellRect _area;
        private readonly int[] _owner;
        private readonly int _width;
        private readonly int _size;
        private readonly List<Gallery> _galleries = [];
        private readonly List<Branch> _openArms = []; // braços que não couberam uma cripta na ponta
        private readonly Queue<Gallery> _queue = new();
        private int _features;

        public Builder(Layout layout, SketchGeneratorOptions o, GenRng rng)
        {
            _layout = layout;
            _o = o;
            _rng = rng;
            var margin = Math.Min(o.Width, o.Height) >= 24 ? 2 : 1;
            _area = new CellRect(margin, margin, o.Width - margin, o.Height - margin);
            _width = o.Width;
            _owner = new int[o.Width * o.Height];
            Array.Fill(_owner, Rock);
            _size = Math.Clamp(o.AreaSize, 6, 24);
        }

        private int Owner(int x, int y) =>
            x < 0 || y < 0 || x >= _width || y >= _layout.Height ? Rock : _owner[y * _width + x];

        private void Mark(int x, int y, int feature) => _owner[y * _width + x] = feature;

        private bool Free(int x, int y, int self, int parent)
        {
            if (!_area.Contains(x, y) || Owner(x, y) != Rock) return false;
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var n = Owner(x + dx, y + dy);
                    if (n != Rock && n != self && n != parent) return false;
                }
            return true;
        }

        private bool FreeRect(CellRect r, int parent)
        {
            if (!_area.ContainsRect(r)) return false;
            for (var y = r.Y0 - 1; y <= r.Y1; y++)
                for (var x = r.X0 - 1; x <= r.X1; x++)
                {
                    var n = Owner(x, y);
                    if (r.Contains(x, y) ? n != Rock : n != Rock && n != parent) return false;
                }
            return true;
        }

        private GenRoom AddChamber(RoomRole role, CellRect r, string shape, int feature)
        {
            var room = _layout.AddRoom(role, r, shape);
            switch (shape)
            {
                case "octogonal":
                    room.Parts.Add(GenGeometry.Chamfered(r, Math.Max(1, (int)Math.Round(Math.Min(r.W, r.H) / 3.4))));
                    break;
                case "redonda":
                    room.Parts.Add(GenGeometry.Circle(r.Cx, r.Cy, Math.Min(r.W, r.H) / 2.0));
                    break;
                default:
                    room.Parts.Add(GenGeometry.Rect(r));
                    break;
            }
            for (var y = r.Y0; y < r.Y1; y++)
                for (var x = r.X0; x < r.X1; x++)
                    if (shape != "redonda" || Vec2.Distance(new Vec2(x + 0.5, y + 0.5), r.Center) <= r.W / 2.0)
                        Mark(x, y, feature);
            return room;
        }

        public void Run()
        {
            int cx = _layout.Width / 2, cy = _layout.Height / 2;
            var shortSide = Math.Min(_area.W, _area.H);
            var diameter = shortSide >= 16
                ? Math.Clamp((int)Math.Round(shortSide * 0.24 / 2) * 2, 6, 14)
                : Math.Clamp(shortSide / 6 * 2, 4, 6);
            var radius = diameter / 2;
            var center = new CellRect(cx - radius, cy - radius, cx + radius, cy + radius);
            var rotunda = _features++;
            AddChamber(RoomRole.Rotunda, center, shortSide >= 16 ? "redonda" : "octogonal", rotunda);

            // Braços em cruz, com 2 de largura; num mapa estreito, só no eixo comprido.
            var alongX = _layout.Width >= _layout.Height;
            var directions = new List<(int, int)>();
            if (alongX || shortSide >= 22) directions.AddRange([(1, 0), (-1, 0)]);
            if (!alongX || shortSide >= 22) directions.AddRange([(0, 1), (0, -1)]);
            var endSize = _rng.Chance(0.6) && shortSide >= 20 ? 6 : 4;
            foreach (var (dx, dy) in directions) Arm(rotunda, cx, cy, radius, dx, dy, endSize);

            if (_galleries.Count == 0)
            {
                // Mapa minúsculo: galerias estreitas direto da rotunda.
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var x = dx > 0 ? center.X1 : dx < 0 ? center.X0 - 1 : cx;
                    var y = dy > 0 ? center.Y1 : dy < 0 ? center.Y0 - 1 : cy;
                    Grow(x, y, dx, dy, 6, rotunda, chamber: true);
                }
            }

            var spacing = Math.Clamp((int)Math.Round(_size * 0.9), 5, 12);
            while (_queue.TryDequeue(out var g))
            {
                if (g.Length < 5) continue;
                for (var k = 2 + _rng.Next(2); k < g.Length - 1; k += spacing)
                {
                    if (!_rng.Chance(0.45)) continue;
                    var length = _rng.Between(3, _size + 4);
                    var first = _rng.Coin() ? 1 : -1;
                    var both = _rng.Chance(0.4);
                    foreach (var side in both ? new[] { 1, -1 } : new[] { first })
                    {
                        int px = -g.Dy * side, py = g.Dx * side;
                        var (x, y) = g.Cell(k);
                        Grow(x + px, y + py, px, py, length, g.Feature, _rng.Chance(0.85));
                    }
                }
            }

            // Preenche os vazios que sobraram, tentando a partir de pontos sorteados.
            for (var i = _area.Area / 90; i > 0 && _galleries.Count > 0; i--)
            {
                var g = _rng.Pick(_galleries);
                if (g.Length < 3) continue;
                var (x, y) = g.Cell(_rng.Between(1, g.Length - 2));
                var side = _rng.Coin() ? 1 : -1;
                int px = -g.Dy * side, py = g.Dx * side;
                if (Grow(x + px, y + py, px, py, _rng.Between(4, _size + 2), g.Feature, _rng.Chance(0.9)) is not null)
                    while (_queue.TryDequeue(out _)) { }
            }

            Loops();
            TrimDeadEnds();
            Niches();
        }

        private void Arm(int rotunda, int cx, int cy, int radius, int dx, int dy, int endSize)
        {
            var available = dx > 0 ? _area.X1 - cx : dx < 0 ? cx - _area.X0 : dy > 0 ? _area.Y1 - cy : cy - _area.Y0;
            var size = endSize;
            if (available - size - (radius - 1) < 3) size = 4;
            var span = available - size - (radius - 1);
            if (span < 3) return;
            var wanted = available - size - _rng.Next(Math.Max(1, span / 5));

            // Célula (k à frente, a de lado) a partir do centro: o braço ocupa as fileiras a = -1 e 0.
            (int X, int Y) Cell(int k, int a) => dx != 0
                ? (dx > 0 ? cx + k : cx - 1 - k, cy + a)
                : (cx + a, dy > 0 ? cy + k : cy - 1 - k);

            CellRect Chamber(int at, int across, int deep)
            {
                var cells = new[] { Cell(at, -across / 2), Cell(at + deep - 1, across / 2 - 1) };
                return new CellRect(
                    Math.Min(cells[0].X, cells[1].X), Math.Min(cells[0].Y, cells[1].Y),
                    Math.Max(cells[0].X, cells[1].X) + 1, Math.Max(cells[0].Y, cells[1].Y) + 1);
            }

            // A cripta da ponta: do tamanho pedido; sem lugar, menor ou um pouco mais perto da rotunda.
            var feature = _features++;
            var end = wanted;
            (CellRect Rect, int Size)? found = null;
            for (var at = wanted; at >= Math.Max(radius + 3, wanted - 4) && found is null; at--)
                foreach (var (across, deep) in new[] { (size, size), (4, 4), (4, 3) })
                {
                    var candidate = Chamber(at, across, deep);
                    if (!FreeRect(candidate, feature)) continue;
                    found = (candidate, Math.Min(across, deep));
                    end = at;
                    break;
                }

            for (var k = radius - 1; k < end; k++)
                for (var a = -1; a <= 0; a++)
                {
                    var (x, y) = Cell(k, a);
                    if (!_area.Contains(x, y)) return;
                    if (Owner(x, y) == Rock) Mark(x, y, feature);
                }

            GenRoom? chamber = null;
            if (found is var (rect, side0))
                chamber = AddChamber(RoomRole.Crypt, rect,
                    side0 >= 6 && _rng.Chance(0.6) ? "octogonal" : "retangular", _features++);

            var along = new Vec2(dx, dy);
            var mid = new Vec2(cx, cy);
            var corridor = new GenCorridor { Width = 2, B = chamber?.Id ?? -1, A = 0 };
            corridor.Path.Add(mid + along * (radius - 1.5));
            corridor.Path.Add(mid + along * (end + (chamber is null ? -1.0 : 0.5)));
            corridor.Parts.AddRange(GenGeometry.OrthogonalCorridor(corridor.Path, 2));
            corridor.Stroked = true;
            _layout.Corridors.Add(corridor);
            // As duas pontas do braço são uma ligação só.
            var mouth = new Doorway(mid + along * radius, along, 2, 0, 0.35, 100_000 + feature);
            _layout.Doorways.Add(mouth);
            if (chamber is null) _openArms.Add(new Branch(dx, dy, radius, end, Cell, corridor, mouth));
            if (chamber is not null)
                _layout.Doorways.Add(new Doorway(mid + along * end, along * -1, 2, chamber.Id, 0.8, 100_000 + feature));

            // Para as galerias laterais, o braço conta como uma galeria de 1 no lado de cada fileira.
            var firstK = radius + 1;
            var length = end - firstK;
            if (length >= 5)
            {
                var symmetric = new List<(int K, int Length, bool Chamber)>();
                var spacing = Math.Clamp((int)Math.Round(_size * 0.75), 4, 12);
                for (var k = firstK + 1; k < end - 2; k += spacing)
                    symmetric.Add((k, _rng.Between(_size / 2 + 1, 2 * _size), _rng.Chance(0.75)));
                foreach (var (k, ribLength, ribChamber) in symmetric)
                    foreach (var a in new[] { 1, -2 })
                    {
                        var (x, y) = Cell(k, a);
                        var side = a > 0 ? 1 : -1;
                        var (px, py) = dx != 0 ? (0, side) : (side, 0);
                        Grow(x, y, px, py, ribLength, feature, ribChamber);
                    }
            }
        }

        private Gallery? Grow(int x, int y, int dx, int dy, int target, int parent, bool chamber)
        {
            var feature = _features++;
            var length = 0;
            while (length < target)
            {
                int cx = x + dx * length, cy = y + dy * length;
                if (!Free(cx, cy, feature, length == 0 ? parent : NoParent)) break;
                Mark(cx, cy, feature);
                length++;
            }
            if (length < 3)
            {
                for (var k = 0; k < length; k++) Mark(x + dx * k, y + dy * k, Rock);
                return null;
            }

            var gallery = new Gallery { Feature = feature, X = x, Y = y, Dx = dx, Dy = dy, Length = length };
            GenRoom? room = null;
            if (chamber)
            {
                var sizes = new List<(int Across, int Deep)> { (5, 5), (5, 4), (3, 4), (3, 3), (5, 3), (3, 5) };
                if (_size >= 10) sizes.AddRange([(7, 5), (5, 7), (7, 7)]);
                _rng.Shuffle(sizes);
                room = EndChamber(gallery, sizes.Take(5));
            }

            var forward = new Vec2(dx, dy);
            var start = new Vec2(x + 0.5, y + 0.5) - forward;
            var finish = new Vec2(x + 0.5, y + 0.5) + forward * (length - 1 + (room is null ? 0 : 1));
            var corridor = new GenCorridor { Width = 1, B = room?.Id ?? -1 };
            corridor.Path.Add(start);
            corridor.Path.Add(finish);
            corridor.Parts.AddRange(GenGeometry.OrthogonalCorridor(corridor.Path, 1));
            corridor.Stroked = true;
            _layout.Corridors.Add(corridor);
            gallery.Corridor = corridor;
            if (room is not null)
            {
                gallery.EndsInRoom = true;
                AddChamberDoor(gallery, room);
            }
            _galleries.Add(gallery);
            _queue.Enqueue(gallery);
            return gallery;
        }

        /// <summary>A primeira destas criptas (largura, fundo) que couber na ponta da galeria.</summary>
        private GenRoom? EndChamber(Gallery g, IEnumerable<(int Across, int Deep)> sizes)
        {
            var (lx, ly) = g.Cell(g.Length - 1);
            int dx = g.Dx, dy = g.Dy;
            foreach (var (across, deep) in sizes)
            {
                var rect = dx > 0 ? new CellRect(lx + 1, ly - across / 2, lx + 1 + deep, ly - across / 2 + across)
                    : dx < 0 ? new CellRect(lx - deep, ly - across / 2, lx, ly - across / 2 + across)
                    : dy > 0 ? new CellRect(lx - across / 2, ly + 1, lx - across / 2 + across, ly + 1 + deep)
                    : new CellRect(lx - across / 2, ly - deep, lx - across / 2 + across, ly);
                if (!FreeRect(rect, g.Feature)) continue;
                var shape = across == deep && across >= 5 && _rng.Chance(0.4)
                    ? (_rng.Chance(0.35) ? "redonda" : "octogonal")
                    : "retangular";
                return AddChamber(RoomRole.Crypt, rect, shape, _features++);
            }
            return null;
        }

        private void AddChamberDoor(Gallery g, GenRoom room)
        {
            var forward = new Vec2(g.Dx, g.Dy);
            var (lx, ly) = g.Cell(g.Length - 1);
            _layout.Doorways.Add(new Doorway(new Vec2(lx + 0.5, ly + 0.5) + forward * 0.5, forward * -1, 1, room.Id));
        }

        /// <summary>Corredores extras: prolonga uma galeria sem saída, ou abre um atalho reto.</summary>
        private void Loops()
        {
            var chance = _o.ExtraCorridorChance;
            var candidates = _galleries.Where(g => !g.EndsInRoom).ToList();
            foreach (var g in candidates)
            {
                if (!_rng.Chance(Math.Min(1, chance * 2))) continue;
                var (lx, ly) = g.Cell(g.Length - 1);
                Connect(lx, ly, g.Dx, g.Dy, g.Feature, 2 * _size);
            }
            foreach (var g in _galleries.ToList())
            {
                if (g.Length < 4 || !_rng.Chance(chance * 0.7)) continue;
                var (x, y) = g.Cell(_rng.Between(1, g.Length - 2));
                var side = _rng.Coin() ? 1 : -1;
                Connect(x, y, -g.Dy * side, g.Dx * side, g.Feature, _size);
            }
        }

        private void Connect(int x, int y, int dx, int dy, int self, int reach)
        {
            var run = new List<(int, int)>();
            for (var k = 1; k <= reach; k++)
            {
                int cx = x + dx * k, cy = y + dy * k;
                if (!_area.Contains(cx, cy)) return;
                var here = Owner(cx, cy);
                if (here != Rock)
                {
                    if (here == self || run.Count < 1) return;
                    var feature = _features++;
                    foreach (var (rx, ry) in run) Mark(rx, ry, feature);
                    var forward = new Vec2(dx, dy);
                    var corridor = new GenCorridor { Width = 1 };
                    corridor.Path.Add(new Vec2(x + 0.5, y + 0.5));
                    corridor.Path.Add(new Vec2(cx + 0.5, cy + 0.5));
                    corridor.Parts.AddRange(GenGeometry.OrthogonalCorridor(corridor.Path, 1));
                    corridor.Stroked = true;
                    _layout.Corridors.Add(corridor);
                    _galleries.Add(new Gallery
                    {
                        Feature = feature, X = run[0].Item1, Y = run[0].Item2, Dx = dx, Dy = dy, Length = run.Count,
                        EndsInRoom = true,
                    });
                    return;
                }
                // Dos lados, rocha: o atalho não pode encostar de lado em outra coisa.
                if (Owner(cx - dy, cy + dx) != Rock || Owner(cx + dy, cy - dx) != Rock) return;
                run.Add((cx, cy));
            }
        }

        private void AddNiche(int x, int y, int nx, int ny)
        {
            Mark(nx, ny, _features++);
            var niche = new GenCorridor { Width = 1 };
            niche.Path.Add(new Vec2(x + 0.5, y + 0.5));
            niche.Path.Add(new Vec2(nx + 0.5, ny + 0.5));
            niche.Parts.AddRange(GenGeometry.OrthogonalCorridor(niche.Path, 1));
            niche.Stroked = true;
            _layout.Corridors.Add(niche);
        }

        /// <summary>
        /// Nenhum corredor comprido termina em nada: a ponta ganha uma cripta pequena ou um ossuário em
        /// cruz; sem lugar para isso, o trecho é aterrado até a última ramificação.
        /// </summary>
        private void TrimDeadEnds()
        {
            // Das galerias mais novas para as mais velhas: aterrar uma filha pode deixar a mãe sem saída.
            for (var changed = true; changed;)
            {
                changed = false;
                for (var i = _galleries.Count - 1; i >= 0; i--)
                {
                    var g = _galleries[i];
                    if (g.EndsInRoom || g.Corridor is null) continue;
                    var tail = 0;
                    while (tail < g.Length && Bare(g, g.Length - 1 - tail)) tail++;
                    if (tail < 3)
                    {
                        // Um toco curto é quase um nicho; com sorte, vira um ossuário.
                        if (tail > 0 && g.Length >= 4 && _rng.Chance(0.75) && Ossuary(g, 3)) g.EndsInRoom = true;
                        continue;
                    }
                    if (EndChamber(g, [(3, 4), (3, 3), (5, 3), (3, 2)]) is { } room)
                    {
                        g.EndsInRoom = true;
                        g.Corridor.B = room.Id;
                        g.Corridor.Path[1] = g.Corridor.Path[1] + new Vec2(g.Dx, g.Dy);
                        Redraw(g.Corridor);
                        AddChamberDoor(g, room);
                        continue;
                    }
                    if (Ossuary(g, 2))
                    {
                        g.EndsInRoom = true;
                        continue;
                    }
                    var keep = g.Length - tail;
                    for (var k = keep; k < g.Length; k++)
                    {
                        var (x, y) = g.Cell(k);
                        Mark(x, y, Rock);
                    }
                    g.Length = keep;
                    if (keep == 0)
                    {
                        _layout.Corridors.Remove(g.Corridor);
                        _galleries.RemoveAt(i);
                    }
                    else
                    {
                        var (x, y) = g.Cell(keep - 1);
                        g.Corridor.Path[1] = new Vec2(x + 0.5, y + 0.5);
                        Redraw(g.Corridor);
                    }
                    changed = true;
                }
            }
            foreach (var arm in _openArms) TrimArm(arm);
        }

        /// <summary>O quadrado k da galeria só liga ao de trás: dos lados e à frente do fim, rocha.</summary>
        private bool Bare(Gallery g, int k)
        {
            var (x, y) = g.Cell(k);
            if (Owner(x - g.Dy, y + g.Dx) != Rock || Owner(x + g.Dy, y - g.Dx) != Rock) return false;
            return k < g.Length - 1 || Owner(x + g.Dx, y + g.Dy) == Rock;
        }

        /// <summary>Um braço largo sem cripta vai só até a última galeria que sai dele.</summary>
        private void TrimArm(Branch arm)
        {
            bool Floor((int X, int Y) c) => Owner(c.X, c.Y) != Rock;
            var last = arm.Radius - 1;
            for (var k = arm.Radius + 1; k < arm.End; k++)
                if (Floor(arm.Cell(k, 1)) || Floor(arm.Cell(k, -2))) last = k;
            if (Floor(arm.Cell(arm.End, 0)) || Floor(arm.Cell(arm.End, -1)) || arm.End - 1 - last < 2) return;

            for (var k = Math.Max(last + 1, arm.Radius + 1); k < arm.End; k++)
                for (var a = -1; a <= 0; a++)
                {
                    var (x, y) = arm.Cell(k, a);
                    Mark(x, y, Rock);
                }
            if (last < arm.Radius)
            {
                // Sem nenhuma galeria: o braço inteiro não levava a lugar nenhum.
                _layout.Corridors.Remove(arm.Corridor);
                _layout.Doorways.Remove(arm.Door);
                return;
            }
            var mid = new Vec2(_layout.Width / 2, _layout.Height / 2);
            arm.Corridor.Path[1] = mid + new Vec2(arm.Dx, arm.Dy) * last;
            Redraw(arm.Corridor);
        }

        private static void Redraw(GenCorridor corridor)
        {
            corridor.Parts.Clear();
            corridor.Parts.AddRange(GenGeometry.OrthogonalCorridor(corridor.Path, corridor.Width));
        }

        /// <summary>Nichos em cruz no fim da galeria; precisa de pelo menos <paramref name="least"/>.</summary>
        private bool Ossuary(Gallery g, int least)
        {
            var (x, y) = g.Cell(g.Length - 1);
            var spots = new (int X, int Y, int Px, int Py, int Dx, int Dy)[]
            {
                (x - g.Dy, y + g.Dx, -g.Dy, g.Dx, g.Dx, g.Dy),
                (x + g.Dy, y - g.Dx, g.Dy, -g.Dx, g.Dx, g.Dy),
                (x + g.Dx, y + g.Dy, g.Dx, g.Dy, -g.Dy, g.Dx),
            };
            var fitting = spots.Where(s => NicheFits(s.X, s.Y, s.Px, s.Py, s.Dx, s.Dy)).ToList();
            // Com dois, só vale o par dos lados: um nicho de um lado só parece um cotovelo.
            if (fitting.Count < least || fitting.Count == 2 && (fitting[0] != spots[0] || fitting[1] != spots[1]))
                return false;
            foreach (var s in fitting) AddNiche(x, y, s.X, s.Y);
            return true;
        }

        private void Niches()
        {
            foreach (var g in _galleries)
            {
                if (g.Length < 5 || !_rng.Chance(0.5)) continue;
                var oneSide = _rng.Chance(0.25);
                var chosen = _rng.Coin() ? 1 : -1;
                for (var k = 1 + (g.Length % 2 == 0 ? _rng.Next(2) : 0); k < g.Length - 1; k += 2)
                {
                    var (x, y) = g.Cell(k);
                    var sides = new List<(int X, int Y, int Px, int Py)>();
                    foreach (var side in new[] { 1, -1 })
                    {
                        int px = -g.Dy * side, py = g.Dx * side;
                        int nx = x + px, ny = y + py;
                        if (NicheFits(nx, ny, px, py, g.Dx, g.Dy)) sides.Add((nx, ny, side, 0));
                    }
                    if (!oneSide && sides.Count < 2) continue; // nichos em par, para manter o ritmo
                    foreach (var (nx, ny, side, _) in sides)
                        if (!oneSide || side == chosen) AddNiche(x, y, nx, ny);
                }
            }
        }

        private bool NicheFits(int x, int y, int px, int py, int dx, int dy)
        {
            if (!_area.Contains(x, y) || Owner(x, y) != Rock) return false;
            // Atrás e dos lados do nicho só rocha.
            for (var a = -1; a <= 1; a++)
                if (Owner(x + px + dx * a, y + py + dy * a) != Rock) return false;
            return Owner(x + dx, y + dy) == Rock && Owner(x - dx, y - dy) == Rock;
        }
    }
}
