using InkDungeon.Core;

namespace InkDungeon.App;

// As regras da tela de desenho, sem nada de janela: os testes compilam este arquivo direto.

internal enum SketchTool
{
    /// <summary>Pinta sala: o que for pintado é sala, fechando o contorno ou não.</summary>
    Room,

    /// <summary>Pinta corredor.</summary>
    Corridor,

    /// <summary>Escolhe um objeto para mover, girar, mudar o tamanho ou a aparência.</summary>
    Select,

    /// <summary>Escreve e move textos no mapa.</summary>
    Text,

    /// <summary>Põe e move fontes de luz.</summary>
    Light,

    /// <summary>Calça uma rua sobre o chão de fora.</summary>
    Street,

    /// <summary>Risca uma parede por dentro da sala.</summary>
    Wall,

    /// <summary>Sala quadrada, arrastada de um canto ao outro (com Shift, retângulo).</summary>
    Square,

    /// <summary>Sala redonda, arrastada de um canto ao outro (com Shift, oval).</summary>
    Circle,

    Erase,
    Door,
    Entrance,
    Exit,
    Treasure,
    Trap,

    /// <summary>Uma planta ou peça de cidade, escolhida pelo pincel.</summary>
    Prop,

    /// <summary>Arrastar só move a tela; não desenha nada.</summary>
    Pan,
}

/// <summary>O que o botão direito apagaria num ponto da tela.</summary>
/// <param name="Items">Os objetos que saem. Vazio numa porta automática, que sai marcando o lugar.</param>
internal sealed record RemovalTarget(Piece Piece, IReadOnlyList<SketchItem> Items)
{
    /// <summary>Porta posta pelo programa: sai com <see cref="FreeSketch.SuppressDoor"/>.</summary>
    public bool SuppressesDoor => Piece is DoorPiece { Automatic: true };

    /// <summary>A peça inteira some, e não só um dos objetos dela.</summary>
    public bool Whole => SuppressesDoor || Items.Count >= Piece.Sources.Count;
}

/// <summary>Como o desenho fica se o pincel de objeto clicar num ponto.</summary>
/// <param name="Item">O objeto que o clique poria.</param>
/// <param name="Pieces">As peças que usariam o objeto, já arrumadas.</param>
/// <param name="Superseded">Peças de agora que o clique refaria ou faria sumir.</param>
/// <param name="Replaced">Objetos que o clique tiraria do lugar.</param>
internal sealed record Ghost(
    SketchItem Item, IReadOnlyList<Piece> Pieces, IReadOnlyList<Piece> Superseded,
    IReadOnlyList<SketchItem> Replaced)
{
    /// <summary>A porta não achou vão nem parede: fica solta no meio do chão.</summary>
    public bool LooseDoor => Pieces.OfType<DoorPiece>().Any(
        d => d.Form == DoorForm.Loose && d.Sources.Any(s => ReferenceEquals(s, Item)));
}

internal static class CanvasRules
{
    /// <summary>Arrastando o botão direito menos que isto, em quadrados, continua sendo um clique.</summary>
    public const double DragThreshold = 0.3;

    /// <summary>O fantasma só é refeito quando o ponteiro anda isto, em quadrados.</summary>
    public const double GhostStep = 0.1;

    /// <summary>Um clique a esta distância do chão, em cima da metade de fora da parede, vale no chão.</summary>
    public const double WallClickSlack = 0.2;

    /// <summary>Como em <see cref="FreeSketch.Place"/>: mais perto que isto é o mesmo lugar.</summary>
    private const double SameSpot = 0.55;

    /// <summary>O tipo de objeto que o pincel põe; null nos pincéis de chão e no de mover.</summary>
    public static Tile? ObjectFor(SketchTool tool) => tool switch
    {
        SketchTool.Door => Tile.Door,
        SketchTool.Entrance => Tile.Entrance,
        SketchTool.Exit => Tile.Exit,
        SketchTool.Treasure => Tile.Treasure,
        SketchTool.Trap => Tile.Trap,
        SketchTool.Prop => Tile.Decor,
        _ => null,
    };

    /// <summary>Se o arrasto do botão direito num lugar vazio apaga o chão (e não só objetos).</summary>
    public static bool RightDragErasesFloor(SketchTool tool) => IsFloorBrush(tool) || tool == SketchTool.Erase;

    public static bool IsFloorBrush(SketchTool tool) => tool is SketchTool.Room or SketchTool.Corridor || IsFigure(tool);

    public static bool IsFigure(SketchTool tool) => tool is SketchTool.Square or SketchTool.Circle;

    public static StrokeKind BrushKind(SketchTool tool) =>
        tool == SketchTool.Room ? StrokeKind.Room : StrokeKind.Corridor;

    /// <summary>Camadas que o chão recorta: fora dele não aparecem, e o mouse não pega.</summary>
    public static bool ClippedToFloor(PieceLayer layer) => layer is
        PieceLayer.Decal or PieceLayer.Area or PieceLayer.Pit or PieceLayer.Gold or PieceLayer.Veil;

    /// <summary>
    /// Uma marca ou área com todos os objetos no fundo da rocha ("na rocha", só vem de arquivo): a tela não
    /// a recorta, para dar para ver e apagar.
    /// </summary>
    public static bool Stranded(Piece piece, FloorMap map) =>
        ClippedToFloor(piece.Layer) && piece.Sources.Count > 0 && piece.Sources.All(
            i => new Vec2(i.X, i.Y) is var at && !map.IsFloor(at) && map.DistanceToWall(at, 0.5) >= 0.5);

    /// <summary>A peça que aparece sob o ponto (a de cima); null se não houver.</summary>
    public static Piece? PieceUnder(MapLayout layout, FloorMap map, Vec2 at)
    {
        if (layout.PieceAt(at) is not { } piece) return null;
        var hidden = ClippedToFloor(piece.Layer) && !map.IsFloor(at) && map.DistanceToWall(at, 0.2) >= 0.2 &&
                     !Stranded(piece, map);
        return hidden ? null : piece;
    }

    /// <summary>
    /// O que o botão direito apaga ali: a porta automática (de vez) ou os objetos que a peça indicar
    /// (um poste da cerca, o baú mais perto do tesouro, a marca inteira que cresceu). Null se nada.
    /// </summary>
    public static RemovalTarget? RemovalAt(MapLayout layout, FloorMap map, Vec2 at)
    {
        if (PieceUnder(layout, map, at) is not { } piece) return null;
        if (piece is DoorPiece { Automatic: true }) return new RemovalTarget(piece, []);
        var items = piece.ItemsToRemoveAt(at);
        return items.Count == 0 ? null : new RemovalTarget(piece, items);
    }

    /// <summary>Apaga o alvo. False se nada mudou.</summary>
    public static bool Remove(FreeSketch sketch, RemovalTarget target) =>
        target.Piece is DoorPiece { Automatic: true } door
            ? sketch.SuppressDoor(door.Chord.Middle.ToStrokePoint())
            : sketch.Remove(target.Items.ToList());

    /// <summary>Até onde do meio da porta tirada a automática que volta ainda é a mesma passagem.</summary>
    private const double SameDoorway = 1.6;

    /// <summary>
    /// Tirada uma porta pintada que fazia as vezes da automática, a automática voltaria no mesmo lugar e
    /// o botão direito pareceria não fazer nada: ela sai junto. Só a que não existia antes; a porta de um
    /// corredor vizinho fica. Chamar depois de <see cref="Remove"/>. True se tirou alguma.
    /// </summary>
    /// <param name="before">As peças de antes da remoção.</param>
    public static bool SuppressReturningDoor(
        FreeSketch sketch, MapLayout before, DoorPiece removed, PlacementOptions options)
    {
        if (!options.AutomaticDoors) return false;
        var old = before.Pieces.OfType<DoorPiece>().Where(d => d.Automatic).Select(d => d.Chord.Middle).ToList();
        var returning = PlacementEngine.Arrange(sketch, options).Pieces.OfType<DoorPiece>()
            .Where(d => d.Automatic && Vec2.Distance(d.Chord.Middle, removed.Chord.Middle) <= SameDoorway &&
                        old.All(o => Vec2.Distance(o, d.Chord.Middle) >= 0.25))
            .ToList();
        var suppressed = false;
        foreach (var door in returning) suppressed |= sketch.SuppressDoor(door.Chord.Middle.ToStrokePoint());
        return suppressed;
    }

    /// <summary>O próprio ponto, se é chão; logo na rocha junto à parede, o chão ao lado; senão null.</summary>
    public static Vec2? OntoFloor(FreeSketch sketch, Vec2 at)
    {
        if (sketch.IsFloor(at.X, at.Y)) return at;
        return sketch.Map.NearestWall(at, WallClickSlack) is { } hit ? hit.Point + hit.Inward * 0.02 : null;
    }

    /// <summary>
    /// O objeto que o pincel poria ali, no arraste <paramref name="stroke"/>; null se o pincel não põe
    /// objetos ou se o ponto está na rocha.
    /// </summary>
    /// <param name="prop">Só no pincel de plantas e de cidade: o papel do móvel.</param>
    public static SketchItem? Candidate(
        FreeSketch sketch, SketchTool tool, string? trapKind, Vec2 at, int stroke, string? prop = null)
    {
        if (ObjectFor(tool) is not { } type || OntoFloor(sketch, at) is not { } spot) return null;
        // Sem número de arraste: cada planta de uma fileira sorteia a própria imagem.
        if (type == Tile.Decor) return prop is null ? null : new SketchItem(type, spot.X, spot.Y, Prop: prop);
        return new SketchItem(type, spot.X, spot.Y, type == Tile.Trap ? trapKind : null, Stroke: stroke);
    }

    /// <summary>
    /// Arrastando um pincel de armadilha, os carimbos não apagam portas, baús nem móveis por onde
    /// passam (uma cerca puxada por uma porta não a derruba). Um clique ali continua trocando.
    /// </summary>
    public static bool DragWouldCover(FreeSketch sketch, SketchItem stamp) =>
        stamp.Type is Tile.Trap or Tile.Decor && sketch.Items.Any(
            i => i.Type != stamp.Type && Vec2.Distance(new Vec2(i.X, i.Y), new Vec2(stamp.X, stamp.Y)) < SameSpot);

    /// <summary>
    /// Arruma uma cópia do desenho com o objeto, como o clique faria. Null se o clique não mudaria nada.
    /// </summary>
    /// <param name="current">As peças do desenho como está.</param>
    public static Ghost? GhostFor(FreeSketch sketch, MapLayout current, SketchItem candidate, PlacementOptions options)
    {
        var copy = sketch.CloneWithSharedFloor();
        if (!copy.Place(candidate)) return null;
        var placed = copy.Items[^1];
        var after = PlacementEngine.Arrange(copy, options);
        var pieces = after.PiecesOf(placed).ToList();
        if (pieces.Count == 0) return null;

        var kept = new HashSet<SketchItem>(copy.Items, ReferenceEqualityComparer.Instance);
        var replaced = sketch.Items.Where(i => !kept.Contains(i)).ToList();
        // Quem usa um objeto que o clique tira também muda (ou some): fica esmaecido.
        var involved = new HashSet<SketchItem>(pieces.SelectMany(p => p.Sources), ReferenceEqualityComparer.Instance);
        involved.UnionWith(replaced);
        var superseded = current.Pieces
            .Where(p => p.Sources.Count > 0
                ? p.Sources.Any(involved.Contains)
                : p is DoorPiece door && !after.Pieces.OfType<DoorPiece>().Any(
                    d => d.Automatic && Vec2.Distance(d.Chord.Middle, door.Chord.Middle) < 0.25))
            .ToList();
        // Móveis que sairiam da frente (andando ou sumindo) aparecem apagados antes do clique.
        var moved = after.Pieces.OfType<DecorPiece>()
            .ToDictionary(p => (object)p.Sources[0], ReferenceEqualityComparer.Instance);
        superseded.AddRange(current.Pieces.OfType<DecorPiece>().Where(
            old => !superseded.Contains(old) && moved.TryGetValue(old.Sources[0], out var now) &&
                   (((DecorPiece)now).Center != old.Center || now.Flat.Count != old.Flat.Count)));
        return new Ghost(placed, pieces, superseded, replaced);
    }

    /// <summary>Tudo o que muda as peças nas opções: se a chave muda, é preciso arrumar de novo.</summary>
    public static string KeyOf(PlacementOptions o) => string.Join(
        '|', o.Seed, o.AutomaticDoors, o.TreasureStyle, o.WallHalf.ToString(System.Globalization.CultureInfo.InvariantCulture),
        string.Join(';', o.RandomPool.Select(p => p.Name)));
}
