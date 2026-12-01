using System.Text.Json;
using System.Text.Json.Serialization;
using SkiaSharp;

namespace InkDungeon.Core;

public enum ShapeKind
{
    /// <summary>Sala: o interior do contorno.</summary>
    Room,

    /// <summary>Corredor: uma linha com largura.</summary>
    Corridor,

    /// <summary>Chão de corredor dado pelo contorno (vem de mapas em grade).</summary>
    CorridorArea,

    /// <summary>Borracha: uma linha com largura que volta a ser rocha.</summary>
    Erase,

    /// <summary>Um contorno que volta a ser rocha (pilares e ilhas dos mapas gerados).</summary>
    Rock,

    /// <summary>Sala pintada: uma linha com largura, como no Paint.</summary>
    RoomBrush,

    /// <summary>Parede riscada por dentro: uma linha fina que volta a ser rocha.</summary>
    Wall,

    /// <summary>Rua de vila: só pintura por cima do chão de fora. Não é chão à parte nem ganha parede.</summary>
    Street,
}

/// <summary>Uma forma desenhada, em células.</summary>
/// <param name="Exact">Geometria pronta (mapas gerados): a limpeza de contorno não mexe nela.</param>
/// <param name="Partition">Uma parede por dentro de uma sala (seções), que pode ser tirada depois.</param>
/// <param name="Brush">Um traço de pincel: ponta redonda, e um corredor assim ganha porta como o feito à mão.</param>
public sealed record SketchShape(
    ShapeKind Kind, IReadOnlyList<StrokePoint> Points, double Width = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Exact = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Partition = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Brush = false);

/// <summary>Um objeto sobre o chão, em qualquer ponto. X e Y são o centro dele, em células.</summary>
/// <param name="TrapKind">Só em armadilhas: o tipo pintado. Null = sorteado.</param>
/// <param name="Angle">Portas e móveis: rotação em graus. Null = o programa descobre.</param>
/// <param name="Stroke">
/// O arraste em que foi pintado: os de um mesmo arraste têm o mesmo número, e uma fileira deles vira
/// uma cerca contínua. Null em desenhos antigos.
/// </param>
/// <param name="Prop">Só em móveis (<see cref="Tile.Decor"/>): o papel do móvel.</param>
/// <param name="Size">Só em móveis: o tamanho em relação ao natural (1,5 = 50% maior). Null = 1.</param>
/// <param name="Tint">Só em móveis: a cor que tinge a arte, "#RRGGBB". Null = a da arte.</param>
/// <param name="Opacity">Só em móveis: de 0,1 a 1. Null = opaco.</param>
/// <param name="Variant">Só em móveis: qual das imagens do pincel usar. Null = sorteada pelo lugar.</param>
/// <param name="ByHand">Movido ou ajustado à mão: o programa não o encosta nem o tira da frente.</param>
/// <param name="Layer">A camada do objeto; null = a base, que não se esconde.</param>
/// <param name="Draw">
/// Só em armadilhas sorteadas: o número do sorteio, o mesmo no arraste todo. Null nas outras e em desenhos
/// antigos.
/// </param>
public sealed record SketchItem(
    Tile Type, double X, double Y, string? TrapKind = null, double? Angle = null, int? Stroke = null,
    string? Prop = null, int? Draw = null,
    double? Size = null, string? Tint = null, double? Opacity = null, int? Variant = null, bool? ByHand = null,
    string? Layer = null)
{
    public const double MinSize = 0.25;
    public const double MaxSize = 4;

    /// <summary>O tamanho a usar: um arquivo estragado não faz uma peça sumir nem cobrir o mapa.</summary>
    [JsonIgnore]
    public double Scaled => Size is { } size && double.IsFinite(size) ? Math.Clamp(size, MinSize, MaxSize) : 1;
}

/// <summary>
/// O chão resultante das formas, como contornos em células. Os defeitos de traços sobrepostos são
/// consertados: dentes e degraus saem do contorno, bolsões de corredor dentro de salas viram sala e o
/// piso muda exatamente nos vãos.
/// </summary>
public sealed class SketchGeometry
{
    private SKPath? _corridors;

    internal SketchGeometry(SKPath rooms, SKPath floor, FloorMap map)
    {
        Rooms = rooms;
        Floor = floor;
        Map = map;
    }

    public SKPath Rooms { get; }

    /// <summary>O chão de corredor, sem o que também é sala. Calculado só se alguém pedir.</summary>
    public SKPath Corridors => _corridors ??= Floor.Op(Rooms, SKPathOp.Difference) ?? new SKPath();

    /// <summary>Todo o chão; as paredes seguem o contorno dele.</summary>
    public SKPath Floor { get; }

    internal FloorMap Map { get; }

    /// <summary>As salas antes de o piso mudar embaixo dos vãos.</summary>
    internal SKPath PlainRooms { get; init; } = new();

    // Uma referência só: a tela e a prévia (em outra linha de execução) dividem esta geometria.
    private Painted? _painted;

    private sealed record Painted(string Key, SKPath Rooms, IReadOnlyList<IReadOnlyList<Vec2>>? Loops);

    /// <summary>
    /// As salas a pintar, dadas as portas que vão aparecer: o piso só muda de corredor para sala fora do
    /// contorno da sala onde há uma porta por cima. <see cref="Rooms"/> e <see cref="FloorMap.IsRoom"/>
    /// continuam indo até a corda de todos os vãos, que é o que a arrumação das peças usa.
    /// </summary>
    internal SKPath RoomsUnder(IEnumerable<DoorPiece> doors)
    {
        var used = GeometryBuilder.OpeningsWithDoor(Map.Openings, doors);
        if (used.Count == Map.Openings.Count) return Rooms;
        var key = string.Join(",", used);
        if (_painted is { } cached && cached.Key == key) return cached.Rooms;
        var rooms = GeometryBuilder.RoomsUnder(this, used.Select(i => Map.Openings[i]).ToList());
        _painted = new(key, rooms, null);
        return rooms;
    }

    /// <summary>Como <see cref="RoomsUnder"/>, em contornos (para a tela de desenho, que repinta muito).</summary>
    public IReadOnlyList<IReadOnlyList<Vec2>> RoomLoopsUnder(IEnumerable<DoorPiece> doors)
    {
        var rooms = RoomsUnder(doors);
        if (ReferenceEquals(rooms, Rooms)) return Map.RoomLoops;
        var cached = _painted;
        var same = cached is not null && ReferenceEquals(cached.Rooms, rooms);
        if (same && cached!.Loops is { } known) return known;
        var loops = GeometryBuilder.OrientedRoomLoops(rooms);
        if (same) _painted = cached! with { Loops = loops };
        return loops;
    }

    /// <summary>Por que a limpeza (ou os vãos) falhou e valeu o chão bruto; null no caso normal.</summary>
    internal Exception? CleanupError { get; init; }

    /// <summary>
    /// Os passos menores que o Skia não conseguiu fazer nem repetindo (o resto da limpeza valeu); vazio
    /// no caso normal.
    /// </summary>
    internal IReadOnlyList<string> SkippedSteps { get; init; } = [];
}

/// <summary>
/// Um mapa desenhado à mão livre. Salas têm o formato que forem desenhadas, corredores são riscos,
/// e as paredes aparecem sozinhas no contorno do chão. Nada se prende a uma grade.
/// </summary>
public sealed partial class FreeSketch
{
    public const int MinSide = 12;
    public const int MaxSide = 200;

    /// <summary>Faixa de rocha na borda, para a parede caber na imagem.</summary>
    private const int Border = 1;

    private const double ItemSpacing = 0.55; // dois objetos mais perto que isso são o mesmo lugar
    private const double ChestSpacing = 0.2; // entre baús só o mesmo ponto: lado a lado, viram um maior

    /// <summary>Quão longe do mapa um objeto de arquivo ainda é aceito; além disso o arquivo está estragado.</summary>
    private const double FileSlack = 5;

    private readonly List<SketchShape> _shapes = [];
    private readonly List<SketchItem> _items = [];
    private readonly List<StrokePoint> _noDoors = [];
    private SketchGeometry? _geometry;

    public FreeSketch(int width, int height)
    {
        if (width is < MinSide or > MaxSide || height is < MinSide or > MaxSide)
            throw new ArgumentException($"Largura e altura precisam ficar entre {MinSide} e {MaxSide}.");
        Width = width;
        Height = height;
    }

    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<SketchShape> Shapes => _shapes;
    public IReadOnlyList<SketchItem> Items => _items;

    /// <summary>Onde o usuário tirou uma porta automática: ali não nasce outra.</summary>
    public IReadOnlyList<StrokePoint> NoDoors => _noDoors;

    public bool IsEmpty => Geometry.Floor.IsEmpty;

    public SketchGeometry Geometry =>
        _geometry ??= GeometryBuilder.Build(_shapes, Width, Height, Border, _outline);

    /// <summary>
    /// Perguntas sobre o chão (paredes, vãos, linha de visão, passagens). Vale para o desenho atual:
    /// depois de uma forma nova, pegue de novo.
    /// </summary>
    public FloorMap Map => Geometry.Map;

    public bool IsFloor(double x, double y) => Geometry.Floor.Contains((float)x, (float)y);

    /// <summary>Onde as ruas aparecem: o desenho delas, só sobre o chão de fora. Quem recebe descarta.</summary>
    public SKPath Streets()
    {
        var streets = new SKPath();
        foreach (var shape in _shapes.Where(s => s.Kind == ShapeKind.Street))
        {
            using var outline = GeometryBuilder.Outline(shape);
            if (streets.Op(outline, SKPathOp.Union) is not { } joined) continue;
            streets.Dispose();
            streets = joined;
        }
        if (streets.IsEmpty) return streets;
        var outdoors = streets.Op(Geometry.Corridors, SKPathOp.Intersect) ?? new SKPath();
        streets.Dispose();
        return outdoors;
    }

    /// <summary>
    /// Num mapa com ruas (vila ao ar livre), a beirada do mapa não é parede: o chão só acaba ali.
    /// </summary>
    internal bool IsOpenEdge(IReadOnlyList<Vec2> loop) =>
        _shapes.Any(s => s.Kind == ShapeKind.Street) && loop.All(p =>
            Math.Abs(p.X - Border) < 0.05 || Math.Abs(p.X - (Width - Border)) < 0.05 ||
            Math.Abs(p.Y - Border) < 0.05 || Math.Abs(p.Y - (Height - Border)) < 0.05);
    public bool IsRoom(double x, double y) => Geometry.Rooms.Contains((float)x, (float)y);

    /// <summary>Os contornos de todo o chão, como listas de pontos fechadas (buracos incluídos).</summary>
    public IReadOnlyList<IReadOnlyList<StrokePoint>> FloorContours() => ContoursOf(Map.Loops);

    /// <summary>Como <see cref="FloorContours"/>, só com o chão que é sala.</summary>
    public IReadOnlyList<IReadOnlyList<StrokePoint>> RoomContours() => ContoursOf(Map.RoomLoops);

    private static IReadOnlyList<IReadOnlyList<StrokePoint>> ContoursOf(IReadOnlyList<IReadOnlyList<Vec2>> loops) =>
        loops.Select(l => (IReadOnlyList<StrokePoint>)l.Select(p => p.ToStrokePoint()).ToList()).ToList();

    // ---------- Desenho ----------

    /// <summary>Interpreta um traço à mão livre e o acrescenta como sala ou corredor.</summary>
    /// <param name="brush">O pincel usado; null deixa o programa adivinhar pelo formato do traço.</param>
    public StrokeKind Draw(IReadOnlyList<StrokePoint> stroke, double width = 1, StrokeKind? brush = null)
    {
        var recognized = Recognize(stroke, brush, width);
        if (recognized.Kind == StrokeKind.None) return StrokeKind.None;

        Add(recognized.Kind == StrokeKind.Room
            ? new SketchShape(ShapeKind.Room, recognized.Points)
            : new SketchShape(ShapeKind.Corridor, recognized.Points, width));
        return recognized.Kind;
    }

    /// <summary>Como o traço seria entendido, sem alterar o desenho.</summary>
    public RecognizedStroke Recognize(IReadOnlyList<StrokePoint> stroke, StrokeKind? brush = null, double width = 1)
    {
        var recognized = StrokeRecognizer.Recognize(
            stroke, p => IsFloor(p.X, p.Y), lineOnly: brush == StrokeKind.Corridor);
        if (brush != StrokeKind.Room || recognized.Kind != StrokeKind.Corridor) return recognized;

        // Pincel de sala num traço aberto: a sala é a faixa pintada, sem precisar fechar o contorno.
        using var band = GeometryBuilder.Outline(new SketchShape(ShapeKind.Corridor, recognized.Points, width));
        using var simple = band.Simplify();
        var outer = Contours.Tidied(simple ?? band).MaxBy(loop => Math.Abs(Geo.SignedArea(loop)));
        return outer is null
            ? new RecognizedStroke(StrokeKind.None, [])
            : new RecognizedStroke(StrokeKind.Room, outer.Select(v => v.ToStrokePoint()).ToList());
    }

    /// <summary>Apaga por onde a borracha passa. Um ponto só apaga um quadrado.</summary>
    public bool Erase(IReadOnlyList<StrokePoint> stroke, double size)
    {
        if (stroke.Count == 0) return false;

        // Com o chão pronto desatualizado, a união crua das formas basta para saber se há o que apagar:
        // montar o chão inteiro só para isso seria refazê-lo duas vezes.
        using var raw = _geometry is null ? GeometryBuilder.RawFloor(_shapes, Width, Height, Border) : null;
        var floor = raw ?? _geometry!.Floor;
        if (floor.IsEmpty) return false;

        using var area = GeometryBuilder.Outline(new SketchShape(ShapeKind.Erase, stroke, size));
        // Num mapa enorme o Skia pode não conseguir fazer a conta, e isso não quer dizer que não há o que
        // apagar: só uma sobra vazia recusa o traço. Sem resposta, a borracha entra mesmo assim.
        using var overlap = GeometryBuilder.OnWindow(floor, area, SKPathOp.Intersect);
        if (overlap is { IsEmpty: true }) return false;

        Add(new SketchShape(ShapeKind.Erase, stroke.ToList(), size));
        return true;
    }

    public void Add(SketchShape shape)
    {
        _shapes.Add(shape);
        _geometry = null;
        if (shape.Kind is not (ShapeKind.Erase or ShapeKind.Rock or ShapeKind.Wall)) return;

        // Quem está na área apagada some junto. Só ali (onde a união das formas deixou de ter
        // chão): o conserto do contorno nunca tira objetos de lugar nenhum.
        using var erased = GeometryBuilder.Outline(shape);
        _items.RemoveAll(i => erased.Contains((float)i.X, (float)i.Y));
        _terrains.RemoveAll(m => erased.Contains((float)m.X, (float)m.Y));
    }

    /// <summary>
    /// Põe um objeto sobre o chão, no lugar do que de outro tipo estiver ali. Um clique nunca tira um
    /// objeto do mesmo tipo: em cima de um igual não faz nada (baús só contam como o mesmo lugar bem em
    /// cima, e um baú posto num monte não tira nada do que está em volta). Só há uma entrada e uma saída.
    /// </summary>
    public bool Place(SketchItem item)
    {
        if (!IsObject(item.Type)) throw new ArgumentException($"{item.Type} não é um objeto.", nameof(item));
        // Uma porta fica no vão, que pode ser bem na linha entre o chão e a rocha.
        if (!IsFloor(item.X, item.Y)) return false;
        if (item.Type != Tile.Trap) item = item with { TrapKind = null };

        var here = _items.Where(i => Near(i, item.X, item.Y, ItemSpacing)).ToList();
        var same = here.Where(i => i.Type == item.Type && i.TrapKind == item.TrapKind).ToList();
        var spacing = item.Type == Tile.Treasure ? ChestSpacing : ItemSpacing;
        if (same.Any(i => Near(i, item.X, item.Y, spacing))) return false;
        // Entrada e saída não se cobrem por acidente ao arrastar outro pincel.
        if (here.Any(i => i.Type is Tile.Entrance or Tile.Exit) && item.Type is not (Tile.Entrance or Tile.Exit))
            return false;
        // Com um igual por perto, o clique está aumentando o grupo: nada em volta sai.
        if (same.Count > 0) here.Clear();

        item = Numbered(item);
        _items.RemoveAll(i => here.Contains(i) || (item.Type is Tile.Entrance or Tile.Exit && i.Type == item.Type));
        _items.Add(item);
        return true;
    }

    /// <summary>
    /// Uma sorteada pintada num arraste ganha o número do sorteio, o mesmo no arraste todo. O número fica
    /// com ela (e no arquivo): é o que decide o tipo, e por isso tirar outra não o muda.
    /// </summary>
    private SketchItem Numbered(SketchItem item)
    {
        if (item is not { Type: Tile.Trap, TrapKind: null, Draw: null, Stroke: { } stroke }) return item;
        var draw = _items.FirstOrDefault(i => i.Draw is not null && i.Stroke == stroke)?.Draw ??
                   (_items.Max(i => i.Draw) ?? 0) + 1;
        return item with { Draw = draw };
    }

    /// <summary>
    /// Acrescenta um objeto sem tirar o que está por perto: é o que o gerador usa para encostar
    /// baús, barras e móveis uns nos outros. Fora do chão, não entra.
    /// </summary>
    public bool AddItem(SketchItem item)
    {
        if (!IsObject(item.Type)) throw new ArgumentException($"{item.Type} não é um objeto.", nameof(item));
        if (!IsFloor(item.X, item.Y)) return false;
        _items.Add(item.Type == Tile.Trap ? item : item with { TrapKind = null });
        return true;
    }

    /// <summary>
    /// Troca um objeto por outra versão dele (movido, girado, tingido), no mesmo lugar da ordem. False se
    /// ele já não está no desenho ou se o novo lugar fica fora do mapa.
    /// </summary>
    public bool Replace(SketchItem old, SketchItem next)
    {
        var index = _items.FindIndex(i => ReferenceEquals(i, old));
        if (index < 0 || !IsObject(next.Type) || !(next.X >= 0 && next.Y >= 0 && next.X <= Width && next.Y <= Height))
            return false;
        _items[index] = next;
        return true;
    }

    /// <summary>Um número novo para os objetos do próximo arraste.</summary>
    public int NextStroke() => (_items.Max(i => i.Stroke) ?? 0) + 1;

    /// <summary>Tira a porta automática daquele ponto.</summary>
    public bool SuppressDoor(StrokePoint at)
    {
        if (_noDoors.Any(n => Vec2.Distance(n, at) < 0.5)) return false;
        _noDoors.Add(at);
        return true;
    }

    private static bool IsObject(Tile type) =>
        type is Tile.Door or Tile.Entrance or Tile.Exit or Tile.Treasure or Tile.Trap or Tile.Decor;

    public bool RemoveItems(double x, double y, double radius = 0.6) =>
        _items.RemoveAll(i => Near(i, x, y, radius)) > 0;

    /// <summary>Tira exatamente os objetos dados.</summary>
    public bool Remove(IReadOnlyCollection<SketchItem> items) => _items.RemoveAll(items.Contains) > 0;

    private static bool Near(SketchItem item, double x, double y, double radius) =>
        (item.X - x) * (item.X - x) + (item.Y - y) * (item.Y - y) < radius * radius;

    /// <summary>
    /// A semente das opções de peças (móveis, tesouro, armadilhas sorteadas), guardada com o desenho para
    /// ele abrir sempre igual. Null em desenhos antigos.
    /// </summary>
    public int? Seed { get; set; }

    public FreeSketch Clone() => Resized(Width, Height);

    /// <summary>
    /// Como <see cref="Clone"/>, reaproveitando o chão já calculado (os objetos não mudam o chão).
    /// Para a tela de desenho experimentar um objeto sem refazer o contorno, o que num desenho à mão
    /// leva dezenas de milissegundos. Use a cópia só na mesma thread do original: as consultas do
    /// chão guardam resultados e não são seguras entre threads.
    /// </summary>
    public FreeSketch CloneWithSharedFloor()
    {
        var copy = Clone();
        copy._geometry = Geometry;
        return copy;
    }

    /// <summary>Uma cópia com outro tamanho de mapa; o que ficar de fora não aparece.</summary>
    public FreeSketch Resized(int width, int height)
    {
        var copy = new FreeSketch(width, height) { Seed = Seed };
        copy._shapes.AddRange(_shapes); // as formas são imutáveis
        copy._items.AddRange(width == Width && height == Height
            ? _items
            : _items.Where(i => i.X < width - Border && i.Y < height - Border));
        copy._noDoors.AddRange(_noDoors.Where(n => n.X < width && n.Y < height));
        copy._terrains.AddRange(_terrains.Where(m => m.X < width && m.Y < height));
        CopyExtras(copy);
        return copy;
    }

    // ---------- Mapas em grade ----------

    /// <summary>Copia um mapa gerado, para continuar desenhando por cima.</summary>
    public static FreeSketch FromDungeon(Dungeon dungeon)
    {
        var sketch = new FreeSketch(dungeon.Width, dungeon.Height);

        // Células vizinhas na mesma linha viram um retângulo só.
        for (var y = 0; y < dungeon.Height; y++)
        {
            var x = 0;
            while (x < dungeon.Width)
            {
                if (!dungeon.IsWalkable(x, y))
                {
                    x++;
                    continue;
                }
                var room = dungeon.IsRoomGround(x, y);
                var start = x;
                while (x < dungeon.Width && dungeon.IsWalkable(x, y) && dungeon.IsRoomGround(x, y) == room) x++;
                sketch._shapes.Add(new SketchShape(
                    room ? ShapeKind.Room : ShapeKind.CorridorArea,
                    [new(start, y), new(x, y), new(x, y + 1), new(start, y + 1)]));
            }
        }

        for (var y = 0; y < dungeon.Height; y++)
        {
            for (var x = 0; x < dungeon.Width; x++)
            {
                var tile = dungeon[x, y];
                if (tile is Tile.Wall or Tile.Floor or Tile.Corridor) continue;
                double? angle = tile == Tile.Door ? (PngRenderer.IsDoorLyingFlat(dungeon, x, y) ? 0 : 90) : null;
                sketch._items.Add(new SketchItem(tile, x + 0.5, y + 0.5, Angle: angle));
            }
        }
        return sketch;
    }

    // ---------- Arquivo ----------

    private sealed record PaintedTrap(int X, int Y, string? Kind);

    private sealed record Document(
        int Version, int Width, int Height, List<SketchShape>? Shapes, List<SketchItem>? Items,
        // formato antigo, em grade
        PaintedTrap[]? TrapKinds = null,
        string[]? Ground = null, string[]? Objects = null,
        List<StrokePoint>? NoDoors = null,
        int? Seed = null,
        List<TerrainMark>? Terrains = null,
        List<MapLabel>? Labels = null,
        List<MapLight>? Lights = null,
        List<string>? HiddenLayers = null,
        MapLighting? Lighting = null,
        bool? HexGrid = null,
        List<string>? OtherFloors = null,
        int? Floor = null);

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(
        new Document(
            2, Width, Height, _shapes, _items, NoDoors: _noDoors.Count > 0 ? _noDoors : null, Seed: Seed,
            Terrains: _terrains.Count > 0 ? _terrains : null,
            Labels: _labels.Count > 0 ? _labels : null,
            Lights: _lights.Count > 0 ? _lights : null,
            HiddenLayers: _hiddenLayers.Count > 0 ? _hiddenLayers : null,
            Lighting: Lighting == MapLighting.Off ? null : Lighting,
            HexGrid: HexGrid ? true : null,
            OtherFloors: _otherFloors.Count > 0 ? _otherFloors : null,
            Floor: FloorIndex > 0 ? FloorIndex : null), Json);

    public static FreeSketch FromJson(string json) => FromJson(json, nested: false);

    private static FreeSketch FromJson(string json, bool nested)
    {
        const string Invalid = "O arquivo não é um desenho de masmorra válido.";
        Document document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(json, Json) ?? throw new InvalidDataException(Invalid);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(Invalid, ex);
        }

        if (document.Ground is not null)
        {
            var converted = FromGrid(document.Ground, document.Objects);
            foreach (var painted in document.TrapKinds ?? [])
            {
                if (painted is null) continue;
                var index = converted._items.FindIndex(
                    i => i.Type == Tile.Trap && i.X == painted.X + 0.5 && i.Y == painted.Y + 0.5);
                if (index >= 0) converted._items[index] = converted._items[index] with { TrapKind = painted.Kind };
            }
            return converted;
        }

        if (document.Shapes is null || document.Width is < MinSide or > MaxSide ||
            document.Height is < MinSide or > MaxSide ||
            document.Shapes.Any(s => s?.Points is not { Count: > 0 } || !Enum.IsDefined(s.Kind) ||
                                     s.Points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)) ||
                                     !double.IsFinite(s.Width) || s.Width > MaxSide))
            throw new InvalidDataException(Invalid);

        var sketch = new FreeSketch(document.Width, document.Height) { Seed = document.Seed };
        sketch._shapes.AddRange(document.Shapes);
        sketch.LoadExtras(document.Labels, document.Lights, document.HiddenLayers, document.Lighting);
        sketch.HexGrid = document.HexGrid == true;
        if (!nested) sketch.LoadFloors(document.OtherFloors, document.Floor ?? 0);
        // Um arquivo estragado pode trazer objetos a quilômetros do mapa: ficam de fora, para não derrubar
        // um passo inteiro das peças. (NaN também não passa nas comparações.)
        bool OnMap(double x, double y) =>
            x >= -FileSlack && y >= -FileSlack && x <= sketch.Width + FileSlack && y <= sketch.Height + FileSlack;
        foreach (var item in document.Items ?? [])
            if (item is not null && IsObject(item.Type) && OnMap(item.X, item.Y) &&
                (item.Angle is not { } angle || double.IsFinite(angle)))
                sketch._items.Add(item);
        sketch._noDoors.AddRange((document.NoDoors ?? []).Where(n => OnMap(n.X, n.Y)));
        sketch._terrains.AddRange((document.Terrains ?? [])
            .Where(m => m is { Terrain: not null } && OnMap(m.X, m.Y)));
        return sketch;
    }

    /// <summary>Abre um desenho salvo pela versão em grade: uma linha de texto por linha do mapa.</summary>
    private static FreeSketch FromGrid(string[] ground, string[]? objects)
    {
        const string Invalid = "O arquivo não é um desenho de masmorra válido.";
        if (ground.Length is < MinSide or > MaxSide || objects is null || objects.Length != ground.Length ||
            ground[0] is not { Length: >= MinSide and <= MaxSide } first ||
            ground.Concat(objects).Any(row => row is null || row.Length != first.Length))
            throw new InvalidDataException(Invalid);

        var dungeon = new Dungeon(first.Length, ground.Length, 0);
        for (var y = 1; y < dungeon.Height - 1; y++)
        {
            for (var x = 1; x < dungeon.Width - 1; x++)
            {
                if (ground[y][x] == ' ') continue;
                dungeon[x, y] = ground[y][x] == '.' ? Tile.Floor : Tile.Corridor;
                if (ground[y][x] == '.') dungeon.MarkRoomGround(x, y);
            }
        }

        // Naquela versão as portas automáticas não eram gravadas.
        DungeonGenerator.PlaceDoors(dungeon);

        for (var y = 1; y < dungeon.Height - 1; y++)
        {
            for (var x = 1; x < dungeon.Width - 1; x++)
            {
                if (!dungeon.IsWalkable(x, y)) continue;
                Tile? item = objects[y][x] switch
                {
                    '+' => Tile.Door,
                    '<' => Tile.Entrance,
                    '>' => Tile.Exit,
                    '$' => Tile.Treasure,
                    '^' => Tile.Trap,
                    _ => null,
                };
                if (item is { } tile) dungeon[x, y] = tile;
            }
        }
        return FromDungeon(dungeon);
    }
}
