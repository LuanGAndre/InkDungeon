namespace InkDungeon.Core.Generation;

/// <summary>O formato do mapa. Auto é resolvido pelo aplicativo a partir do terreno.</summary>
public enum LayoutStyle { Auto, Dungeon, Cave, Crypt, Temple, Fortress, Building, Ruins, Village }

public sealed record SketchGeneratorOptions
{
    public int Width { get; init; } = 60;
    public int Height { get; init; } = 40;
    public LayoutStyle Style { get; init; } = LayoutStyle.Dungeon;
    /// <summary>"Tamanho das áreas": menor = mais salas, menores.</summary>
    public int AreaSize { get; init; } = 10;
    public double ExtraCorridorChance { get; init; } = 0.15;
    /// <summary>Armadilhas por quadrado de corredor.</summary>
    public double TrapChance { get; init; } = 0.03;
    /// <summary>Fração das salas (fora a da entrada) com armadilhas.</summary>
    public double RoomTrapChance { get; init; } = 0.25;
    /// <summary>Fração das salas (fora a da entrada) com baú.</summary>
    public double TreasureChance { get; init; } = 0.35;
    public bool Doors { get; init; } = true;
    /// <summary>Se as salas ganham móveis.</summary>
    public bool Furnish { get; init; }
    /// <summary>O ambiente dos móveis; null = o que o formato do mapa pede.</summary>
    public FurnishingModel? Furnishing { get; init; }
    /// <summary>Os tipos marcados na lista de armadilhas. Vazio = mapa sem armadilhas.</summary>
    public IReadOnlyList<string> TrapKinds { get; init; } = [];
}

/// <summary>Retângulo de células [X0, X1) x [Y0, Y1).</summary>
public readonly record struct CellRect(int X0, int Y0, int X1, int Y1)
{
    public int W => X1 - X0;
    public int H => Y1 - Y0;
    public int Area => W * H;
    public double Cx => (X0 + X1) / 2.0;
    public double Cy => (Y0 + Y1) / 2.0;
    public Vec2 Center => new(Cx, Cy);
    public CellRect Inflate(int d) => new(X0 - d, Y0 - d, X1 + d, Y1 + d);
    public bool Contains(int x, int y) => x >= X0 && x < X1 && y >= Y0 && y < Y1;
    public bool ContainsRect(CellRect r) => r.X0 >= X0 && r.Y0 >= Y0 && r.X1 <= X1 && r.Y1 <= Y1;
    public bool Intersects(CellRect r) => r.X0 < X1 && X0 < r.X1 && r.Y0 < Y1 && Y0 < r.Y1;
}

public enum RoomRole
{
    Normal, Great, Junction, Ritual, Sanctum, Chapel, Vestibule, Nave, Treasury, Crypt, Rotunda,
    Barracks, Keep, Tower, Courtyard, Gatehouse, CommonRoom, Kitchen, Bedroom, Storage, Cave, Study,
}

/// <summary>Uma sala do plano: a união das partes (polígonos em células).</summary>
public sealed class GenRoom
{
    public int Id { get; set; }
    public RoomRole Role { get; set; }
    public string Shape { get; set; } = "retangular";
    public List<Vec2[]> Parts { get; } = [];
    public CellRect Bounds { get; set; }
    /// <summary>Chão ao ar livre (pátio): usa o piso de corredor.</summary>
    public bool Outdoor { get; set; }
    public bool IsJunction => Role == RoomRole.Junction;
}

public sealed class GenCorridor
{
    public int A { get; set; } = -1;
    public int B { get; set; } = -1;
    public List<Vec2> Path { get; } = [];
    public double Width { get; set; } = 1;
    public List<Vec2[]> Parts { get; } = [];
    /// <summary>As peças são exatamente o traço de Path com Width: vira um corredor de linha no desenho.</summary>
    public bool Stroked { get; set; }
}

/// <summary>Um vão onde pode haver porta. Out aponta da sala para o corredor.</summary>
/// <param name="Link">Os dois vãos de um mesmo corredor têm o mesmo número (-1 = vão avulso).</param>
public sealed record Doorway(Vec2 At, Vec2 Out, double Width, int Room, double Chance = -1, int Link = -1);


/// <summary>O plano de um formato, antes dos objetos.</summary>
public sealed class Layout
{
    public int Width { get; init; }
    public int Height { get; init; }
    public LayoutStyle Style { get; set; }
    public List<GenRoom> Rooms { get; } = [];
    public List<GenCorridor> Corridors { get; } = [];
    public List<Doorway> Doorways { get; } = [];
    /// <summary>Polígonos que voltam a ser rocha, aplicados depois de tudo.</summary>
    public List<Vec2[]> Rocks { get; } = [];
    /// <summary>Quando um formato monta as próprias formas (cavernas), elas substituem as das salas.</summary>
    public List<SketchShape>? CustomShapes { get; set; }
    public int? EntranceRoom { get; set; }
    public int? ExitRoom { get; set; }
    /// <summary>Direção "para o fundo" (templo, fortaleza): da entrada para o santuário.</summary>
    public Vec2? Axis { get; set; }
    public double DoorChance { get; set; } = 0.75;

    /// <summary>Quanto esta masmorra gosta de cada forma de sala (1 = o padrão). Vazio, tudo igual.</summary>
    public Dictionary<string, double> ShapeTaste { get; } = [];

    /// <summary>Lado de uma coluna, em quadrados.</summary>
    public const double PillarSide = 1.0;

    public GenRoom AddRoom(RoomRole role, CellRect bounds, string shape = "retangular")
    {
        var room = new GenRoom { Id = Rooms.Count, Role = role, Bounds = bounds, Shape = shape };
        Rooms.Add(room);
        return room;
    }

    /// <summary>
    /// Colunas de rocha de verdade (o grupo entra inteiro ou não entra, para a simetria não quebrar).
    /// Cada uma precisa de quase 1 quadrado de chão em volta, dentro das peças da sala.
    /// </summary>
    public bool AddPillars(GenRoom room, params Vec2[] centers)
    {
        const double reach = PillarSide / 2 + 0.9;
        var spots = centers.Distinct().ToList();
        foreach (var c in spots)
            foreach (var (dx, dy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            {
                var corner = c + new Vec2(dx * reach, dy * reach);
                if (!room.Parts.Any(p => GenGeometry.Contains(p, corner))) return false;
            }
        const double half = PillarSide / 2;
        foreach (var c in spots) Rocks.Add(GenGeometry.Rect(c.X - half, c.Y - half, c.X + half, c.Y + half));
        return true;
    }

    /// <summary>
    /// Um anel de colunas a 2 quadrados das paredes, de 3 em 3. Cada coluna entra junto com as suas
    /// três imagens espelhadas, então a sala fica sempre simétrica.
    /// </summary>
    public void Colonnade(GenRoom room)
    {
        var b = room.Bounds;
        var xs = Ranks(b.X0, b.W);
        var ys = Ranks(b.Y0, b.H);
        foreach (var x in xs.Where(x => x <= b.Cx))
            foreach (var y in ys.Where(y => y <= b.Cy))
            {
                if (x != xs[0] && y != ys[0]) continue; // só a fileira de fora
                double dx = x - b.Cx, dy = y - b.Cy;
                AddPillars(room, new Vec2(b.Cx + dx, b.Cy + dy), new Vec2(b.Cx - dx, b.Cy + dy),
                    new Vec2(b.Cx + dx, b.Cy - dy), new Vec2(b.Cx - dx, b.Cy - dy));
            }

        // Posições em pares espelhados; uma no meio só se o meio cair no centro de um quadrado.
        static List<double> Ranks(int start, int length)
        {
            var count = Math.Max(2, (length - 5) / 3 + 1);
            var step = (length - 5) / (double)(count - 1);
            var middle = start + length / 2.0;
            var ranks = new List<double>();
            for (var i = 0; i < count / 2; i++)
            {
                var p = Math.Floor(start + 2 + step * i) + 0.5;
                ranks.Add(p);
                ranks.Add(2 * middle - p);
            }
            if (count % 2 == 1 && Math.Abs(middle - Math.Floor(middle) - 0.5) < 0.01) ranks.Add(middle);
            return ranks.Distinct().Order().ToList();
        }
    }
}

/// <summary>O resultado do gerador, com o plano para testes e depuração.</summary>
public sealed class GeneratedMap
{
    public required FreeSketch Sketch { get; init; }
    public required Layout Layout { get; init; }
    public required int Attempt { get; init; }
    /// <summary>Salas fechadas de propósito por uma grade (tesouro guardado).</summary>
    public required IReadOnlySet<int> GuardedRooms { get; init; }
    public required int EntranceRoom { get; init; }
    public required int ExitRoom { get; init; }
    public required IReadOnlyList<SketchItem> PlannedItems { get; init; }
    public List<string> Notes { get; } = [];
}
