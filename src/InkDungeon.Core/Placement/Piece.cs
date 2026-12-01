namespace InkDungeon.Core;

/// <summary>
/// A ordem de pintura das peças, de baixo para cima. O que vem antes de <see cref="Barrier"/> fica
/// por baixo das paredes, que cobrem a borda.
/// </summary>
public enum PieceLayer
{
    /// <summary>Marcas rentes ao chão: runas, explosões, tapetes, manchas.</summary>
    Decal,

    /// <summary>O que se alastra: lava, ácido, fogo, raio, estrepes, redes.</summary>
    Area,

    /// <summary>O que fica no nível do chão: fossos, espinhos, alçapões.</summary>
    Pit,

    /// <summary>O ouro de um tesouro.</summary>
    Gold,

    // ---------- as paredes são pintadas aqui ----------

    Barrier,
    Door,

    /// <summary>Móveis baixos e entulho.</summary>
    Clutter,

    /// <summary>Peças soltas de pé: armadilhas, bestas, guilhotinas, móveis.</summary>
    Object,
    Chest,

    /// <summary>Joias e taças sobre o ouro.</summary>
    Ornament,
    Stairs,

    /// <summary>Um baú que não coube em lugar nenhum: por cima do que o taparia.</summary>
    Perched,

    /// <summary>Teia e gás, translúcidos, por cima do que é sólido.</summary>
    Veil,
    Marker,
}

/// <summary>Que cor chapada uma parte tem. A cor em si também depende do tipo (ver <see cref="FlatPalette"/>).</summary>
public enum FlatRole
{
    /// <summary>A cor do tipo da armadilha.</summary>
    Trap,

    /// <summary>A mesma, mais escura: postes, a frente de uma peça, a borda.</summary>
    TrapShade,
    Door,
    DoorShade,

    /// <summary>Porta que o programa pôs sozinho.</summary>
    AutomaticDoor,
    Chest,
    ChestShade,
    Gold,
    Entrance,
    Exit,
    Decor,
    DecorShade,
    Plant,
    PlantShade,

    /// <summary>O escuro de um buraco.</summary>
    Hole,
}

/// <summary>
/// Um pedaço da pegada de uma peça, em células. Cada contorno é um polígono fechado preenchido por
/// si: contornos que se cruzam somam, nunca abrem buraco.
/// </summary>
/// <param name="Kind">O nome do tipo de armadilha, para a cor; null nas outras peças.</param>
public sealed record FlatPart(FlatRole Role, IReadOnlyList<IReadOnlyList<Vec2>> Contours, string? Kind = null)
{
    public FlatPart(FlatRole role, IReadOnlyList<Vec2> contour, string? kind = null)
        : this(role, [contour], kind)
    {
    }

    /// <summary>A camada desta parte; null = a da peça.</summary>
    public PieceLayer? Layer { get; init; }

    /// <summary>Se ganha a linha escura em volta.</summary>
    public bool Outlined { get; init; } = true;
}

/// <summary>
/// Uma peça do mapa como ela vai aparecer: a mesma na tela de desenho e na prévia. Quem as monta é o
/// <see cref="PlacementEngine"/>, a partir dos objetos do desenho e do chão em volta deles.
/// </summary>
public abstract class Piece
{
    private IReadOnlyList<PieceLayer>? _paintLayers;
    private IReadOnlyList<FlatPart> _flat = [];

    private protected Piece(PieceLayer layer, string name, IReadOnlyList<SketchItem> sources)
    {
        Layer = layer;
        Name = name;
        Sources = sources;
    }

    /// <summary>A camada principal; decide quem está por cima para o mouse.</summary>
    public PieceLayer Layer { get; }

    /// <summary>O nome mostrado quando o mouse passa por cima, em português.</summary>
    public string Name { get; }

    /// <summary>Os objetos do desenho que formam a peça. Vazio nas automáticas.</summary>
    public IReadOnlyList<SketchItem> Sources { get; }

    /// <summary>
    /// A pegada em cores chapadas, de baixo para cima: é o que a tela de desenho mostra, o que o
    /// modo sem arte pinta e onde o mouse acerta.
    /// </summary>
    public IReadOnlyList<FlatPart> Flat
    {
        get => _flat;
        internal init => _flat = value;
    }

    /// <summary>O botão direito apaga a peça inteira (uma marca que cresceu), e não um objeto dela.</summary>
    public bool RemovesWhole { get; internal init; }

    /// <summary>As camadas em que a peça pinta, em ordem.</summary>
    public virtual IReadOnlyList<PieceLayer> PaintLayers =>
        _paintLayers ??= Flat.Select(p => p.Layer ?? Layer).Append(Layer).Distinct().Order().ToList();

    /// <summary>Se o ponto está na peça, ou a no máximo <paramref name="tolerance"/> da pegada.</summary>
    public virtual bool Contains(Vec2 point, double tolerance = 0.12)
    {
        foreach (var part in Flat)
            foreach (var contour in part.Contours)
                if (Touches(contour, point, tolerance)) return true;
        return false;
    }

    /// <summary>
    /// A camada mais alta em que a peça pinta sobre o ponto (ou a até <paramref name="tolerance"/> dele);
    /// null se ela não passa por ali. O ouro de um tesouro fica bem abaixo dos baús dele.
    /// </summary>
    internal PieceLayer? TopLayerAt(Vec2 point, double tolerance)
    {
        PieceLayer? top = null;
        foreach (var part in Flat)
        {
            var layer = part.Layer ?? Layer;
            if (layer <= top) continue;
            foreach (var contour in part.Contours)
            {
                if (!Touches(contour, point, tolerance)) continue;
                top = layer;
                break;
            }
        }
        return top;
    }

    private static bool Touches(IReadOnlyList<Vec2> contour, Vec2 point, double tolerance)
    {
        if (contour.Count < 3) return false;
        if (Geo.PointInPolygon(contour, point)) return true;
        if (tolerance <= 0) return false;
        for (var i = 0; i < contour.Count; i++)
            if (Geo.DistanceToSegment(point, contour[i], contour[(i + 1) % contour.Count]) <= tolerance)
                return true;
        return false;
    }

    /// <summary>O que o botão direito neste ponto apaga. Vazio numa peça automática.</summary>
    public virtual IReadOnlyList<SketchItem> ItemsToRemoveAt(Vec2 point)
    {
        if (Sources.Count == 0) return [];
        if (RemovesWhole) return Sources;
        return [Sources.MinBy(i => Vec2.DistanceSquared(new Vec2(i.X, i.Y), point))!];
    }

    /// <summary>Pinta uma camada da peça com a arte. Quem não tem arte própria usa as cores chapadas.</summary>
    internal virtual void Paint(PaintContext context, PieceLayer layer) => context.PaintFlat(this, layer);

    public override string ToString() => $"{GetType().Name}: {Name} ({Sources.Count})";
}
