namespace DungeonPainter.Core;

// Os tipos de peça e os dados públicos deles. O desenho com a arte e o resto de cada peça ficam
// junto de quem a monta, em outras partes destas classes.

public enum DoorForm
{
    /// <summary>Uma folha, de parede a parede.</summary>
    Single,

    /// <summary>Duas folhas.</summary>
    Double,

    /// <summary>Portão largo ou grade levadiça.</summary>
    Gate,

    /// <summary>Na própria parede de uma sala (passagem secreta, armário, saída).</summary>
    InWall,

    /// <summary>Solta no meio do chão, com um poste de cada lado.</summary>
    Loose,
}

public sealed partial class DoorPiece : Piece
{
    internal DoorPiece(Chord chord, DoorForm form, string name, IReadOnlyList<SketchItem> sources)
        : base(PieceLayer.Door, name, sources)
    {
        Chord = chord;
        Form = form;
    }

    /// <summary>De um batente ao outro, com as pontas na linha das paredes. Em células.</summary>
    public Chord Chord { get; }

    public DoorForm Form { get; }

    /// <summary>Posta pelo programa: o botão direito a tira de vez (<see cref="FreeSketch.SuppressDoor"/>).</summary>
    public bool Automatic => Sources.Count == 0;
}

public enum FenceStyle
{
    /// <summary>Barra com espinhos.</summary>
    Spikes,

    /// <summary>Grade de ferro.</summary>
    Grate,

    /// <summary>Barricada de estacas.</summary>
    Stakes,
}

/// <summary>Um trecho contínuo de uma cerca: os nós (onde ficam os postes), na ordem.</summary>
/// <param name="Closed">O último nó se liga ao primeiro.</param>
public sealed record FenceRun(IReadOnlyList<Vec2> Points, bool Closed);

/// <summary>Cercas, grades e barricadas. Um bloco de várias fileiras é uma peça com vários trechos.</summary>
public sealed partial class FencePiece : Piece
{
    internal FencePiece(FenceStyle style, IReadOnlyList<FenceRun> runs, string name, IReadOnlyList<SketchItem> sources)
        : base(PieceLayer.Barrier, name, sources)
    {
        Style = style;
        Runs = runs;
    }

    public FenceStyle Style { get; }
    public IReadOnlyList<FenceRun> Runs { get; }

    /// <summary>Todos os trechos retos, para quem não pode atravessar a cerca.</summary>
    public IEnumerable<(Vec2 A, Vec2 B)> Segments =>
        from run in Runs
        from i in Enumerable.Range(0, run.Closed ? run.Points.Count : Math.Max(0, run.Points.Count - 1))
        select (run.Points[i], run.Points[(i + 1) % run.Points.Count]);
}

/// <summary>O que se alastra no chão: poças, fogo, gás, raio, estrepes, teias, fossos de espinhos.</summary>
public sealed partial class AreaPiece : Piece
{
    internal AreaPiece(TrapProfile profile, PieceLayer layer, string name, IReadOnlyList<SketchItem> sources)
        : base(layer, name, sources) => Profile = profile;

    public TrapProfile Profile { get; }
}

/// <summary>Uma marca redonda, de um item ou crescida de vários: runa, explosão, rede.</summary>
public sealed partial class MarkPiece : Piece
{
    internal MarkPiece(
        TrapProfile profile, Vec2 center, double diameter, double angleDeg, PieceLayer layer, string name,
        IReadOnlyList<SketchItem> sources)
        : base(layer, name, sources)
    {
        Profile = profile;
        Center = center;
        Diameter = diameter;
        AngleDeg = angleDeg;
    }

    public TrapProfile Profile { get; }
    public Vec2 Center { get; }
    public double Diameter { get; }
    public double AngleDeg { get; }
}

/// <summary>Uma peça solta e girada: besta, guilhotina, ratoeira, imagem própria, X.</summary>
public sealed partial class ObjectPiece : Piece
{
    internal ObjectPiece(
        TrapProfile? profile, Vec2 center, double width, double height, double angleDeg, string name,
        IReadOnlyList<SketchItem> sources, PieceLayer layer = PieceLayer.Object)
        : base(layer, name, sources)
    {
        Profile = profile;
        Center = center;
        Width = width;
        Height = height;
        AngleDeg = angleDeg;
    }

    /// <summary>Null numa armadilha sorteada sem nenhum tipo marcado.</summary>
    public TrapProfile? Profile { get; }

    public Vec2 Center { get; }

    /// <summary>A pegada visível, em células, antes de girar.</summary>
    public double Width { get; }

    public double Height { get; }

    /// <summary>Quanto a arte gira, em graus no sentido horário na tela.</summary>
    public double AngleDeg { get; }
}

/// <summary>
/// Um buraco de bordas retas: fossos abertos (vários viram um buraco só), fossos com escada (viram
/// um poço de escada) e alçapões (dois viram um alçapão duplo).
/// </summary>
public sealed partial class PitPiece : Piece
{
    internal PitPiece(
        TrapProfile profile, Vec2 center, double length, double width, double angleDeg, string name,
        IReadOnlyList<SketchItem> sources)
        : base(PieceLayer.Pit, name, sources)
    {
        Profile = profile;
        Center = center;
        Length = length;
        Width = width;
        AngleDeg = angleDeg;
    }

    public TrapProfile Profile { get; }
    public Vec2 Center { get; }

    /// <summary>Ao longo de <see cref="AngleDeg"/>. Num buraco irregular, o retângulo em volta.</summary>
    public double Length { get; }

    public double Width { get; }
    public double AngleDeg { get; }
}

/// <summary>A entrada ou a saída: uma escada (ou alçapão) alinhada com as paredes.</summary>
public sealed partial class StairsPiece : Piece
{
    internal StairsPiece(
        Tile type, Vec2 center, double width, double height, double angleDeg, string name,
        IReadOnlyList<SketchItem> sources)
        : base(PieceLayer.Stairs, name, sources)
    {
        Type = type;
        Center = center;
        Width = width;
        Height = height;
        AngleDeg = angleDeg;
    }

    /// <summary><see cref="Tile.Entrance"/> ou <see cref="Tile.Exit"/>.</summary>
    public Tile Type { get; }

    public Vec2 Center { get; }
    public double Width { get; }
    public double Height { get; }
    public double AngleDeg { get; }
}

public enum TreasureTier
{
    /// <summary>Um baú só.</summary>
    Chest,

    /// <summary>Dois baús viram um baú grande.</summary>
    BigChest,

    /// <summary>Três a cinco viram um tesouro.</summary>
    Trove,

    /// <summary>Seis ou mais viram um monte de tesouro.</summary>
    Hoard,
}

/// <summary>Um baú desenhado: o centro, o tamanho e a rotação (a frente é o lado de baixo da arte).</summary>
public sealed record ChestBox(Vec2 Center, double Width, double Depth, double AngleDeg);

/// <summary>Um grupo de baús: um baú, um baú maior ou um tesouro com ouro e joias.</summary>
public sealed partial class TreasurePiece : Piece
{
    internal TreasurePiece(
        TreasureTier tier, Vec2 center, double radius, IReadOnlyList<ChestBox> chests, string name,
        IReadOnlyList<SketchItem> sources, PieceLayer layer = PieceLayer.Chest)
        : base(layer, name, sources)
    {
        Tier = tier;
        Center = center;
        Radius = radius;
        Chests = chests;
    }

    public TreasureTier Tier { get; }
    public Vec2 Center { get; }

    /// <summary>Até onde o tesouro se espalha a partir do centro.</summary>
    public double Radius { get; }

    /// <summary>Os baús desenhados (não é o número de itens: ver <see cref="Piece.Sources"/>).</summary>
    public IReadOnlyList<ChestBox> Chests { get; }
}

/// <summary>Um móvel ou enfeite posto pelo gerador.</summary>
public sealed partial class DecorPiece : Piece
{
    internal DecorPiece(
        string role, Vec2 center, double width, double height, double angleDeg, PieceLayer layer, string name,
        IReadOnlyList<SketchItem> sources)
        : base(layer, name, sources)
    {
        Role = role;
        Center = center;
        Width = width;
        Height = height;
        AngleDeg = angleDeg;
    }

    /// <summary>O papel do móvel (por exemplo "barrel").</summary>
    public string Role { get; }

    public Vec2 Center { get; }
    public double Width { get; }
    public double Height { get; }
    public double AngleDeg { get; }
}
