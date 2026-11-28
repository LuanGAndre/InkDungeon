namespace DungeonPainter.Core;

/// <summary>
/// As portas: as postas à mão, presas de parede a parede (ou num vão de cerca, na parede ou soltas), e
/// as automáticas dos vãos dos corredores riscados.
/// </summary>
internal static class DoorArranger
{
    // Duas portas postas à mão viram uma quando estão na mesma passagem a menos de 1 no sentido dela.
    private const double MergeAlong = 0.999;
    private const double MergeTurn = 30;

    private const double MaxAutoWidth = 1.55;   // corredor mais largo que isso fica aberto
    private const double SameSpotSpacing = 1.25; // vãos mais juntos que isto na mesma passagem são um só
    private const double ShortLink = 3;         // uma ligação reta mais curta que isto leva uma porta só
    private const double FixtureReach = 1.0;    // sem porta automática em cima da entrada ou da saída
    private const double SuppressRadius = 1.0;  // porta automática tirada pelo usuário

    // Quando uma porta posta à mão faz as vezes da automática.
    private const double ManualReach = 1.5;      // a menos disto na mesma passagem
    private const double HandDoorReach = 1.6;    // ou com o clique a isto do vão
    private const double PassageSlack = 0.45;    // quanto para o lado ainda é a mesma passagem

    /// <summary>Uma porta posta à mão (ou várias juntas) já encaixada.</summary>
    private sealed record HandDoor(DoorFit Fit, List<SketchItem> Sources);

    /// <summary>Um vão que quer porta sozinho, com a corda já no esquadro.</summary>
    private sealed record Candidate(Opening Opening, Chord Chord);

    public static void Arrange(PlacementContext context)
    {
        var map = context.Map;
        var snapper = new DoorSnapper(map);
        var fences = DoorFence.Of(context);
        var hand = new HandDoors(map);
        foreach (var item in context.Unclaimed(Tile.Door).ToList())
        {
            var click = new Vec2(item.X, item.Y);
            hand.Add(OffFixtures(context, snapper, fences.Apply(snapper.Fit(item), click), click), item);
        }
        foreach (var door in hand.All) Add(context, door.Fit, automatic: false, door.Sources);

        if (!context.Options.AutomaticDoors) return;
        var fixtures = Fixtures(context.Items)
            .Concat(context.Pieces.OfType<StairsPiece>().Select(s => s.Center))
            .ToList();
        foreach (var link in Automatic(snapper, context.Sketch, fixtures))
            if (!hand.Replaces(link))
                Add(context, new DoorFit(link[0].Chord, DoorSnapper.FormFor(link[0].Chord.Width), DoorPlace.Mouth),
                    automatic: true, []);
    }

    /// <summary>
    /// Os pontos que ganham porta sozinhos: um em cada vão estreito de corredor riscado, menos os que
    /// o usuário tirou e os em cima da entrada ou da saída.
    /// </summary>
    public static IEnumerable<DoorSpot> AutomaticSpots(FreeSketch sketch) =>
        Automatic(new DoorSnapper(sketch.Map), sketch, Fixtures(sketch.Items).ToList())
            .Select(link => link[0].Chord)
            .Select(c => new DoorSpot(c.Middle.X, c.Middle.Y, c.AngleDeg));

    /// <summary>
    /// A entrada e a saída mandam: uma porta de passagem que caiu em cima delas desliza um pouco por
    /// ela. Sem lugar livre perto, fica onde estava.
    /// </summary>
    private static DoorFit OffFixtures(PlacementContext context, DoorSnapper snapper, DoorFit fit, Vec2 click)
    {
        if (fit.Place is not (DoorPlace.Passage or DoorPlace.Mouth) || !Covers(context, fit.Chord)) return fit;
        foreach (var moved in snapper.SlidAlong(fit.Chord, click))
            if (!Covers(context, moved))
                return fit with { Chord = moved, Form = DoorSnapper.FormFor(moved.Width) };
        return fit;
    }

    // Encostar de lado numa peça não conta: só a barra passar por cima dela.
    private static bool Covers(PlacementContext context, Chord chord)
    {
        var bar = new OrientedBox(chord.Middle, chord.Width - 0.3, DoorFootprint.Thickness, chord.AngleDeg);
        return context.Solids.Any(solid => bar.Overlaps(solid));
    }

    private static IEnumerable<Vec2> Fixtures(IEnumerable<SketchItem> items) =>
        items.Where(i => i.Type is Tile.Entrance or Tile.Exit).Select(i => new Vec2(i.X, i.Y));

    private static void Add(PlacementContext context, DoorFit fit, bool automatic, IReadOnlyList<SketchItem> sources)
    {
        context.Add(new DoorPiece(fit.Chord, fit.Form, NameOf(fit, automatic), sources)
        {
            Place = fit.Place,
            Flat = DoorFootprint.Of(fit, automatic, context.WallHalf),
            // Uma porta feita de dois cliques some inteira: apagar um só não mudaria nada à vista.
            RemovesWhole = sources.Count > 1,
        });
        if (fit.Place != DoorPlace.Rock)
            context.Block(new OrientedBox(fit.Chord.Middle, fit.Chord.Width, DoorFootprint.Thickness, fit.Chord.AngleDeg));
    }

    private static string NameOf(DoorFit fit, bool automatic) => automatic
        ? "Porta automática"
        : fit.Place == DoorPlace.Fence
            ? "Portão na cerca"
        : fit.Place == DoorPlace.Rock
            ? "Porta na rocha (sem chão por perto)"
            : fit.Form switch
            {
                DoorForm.Single => "Porta",
                DoorForm.Double => "Porta dupla",
                DoorForm.Gate => "Portão",
                DoorForm.InWall => "Porta na parede",
                _ => "Porta solta (sem paredes dos lados)",
            };

    // ---------- Portas automáticas ----------

    /// <summary>
    /// Uma lista por porta automática: o primeiro vão dela e os outros da mesma passagem curta, que não
    /// ganham outra. A escolha só olha a posição, para um desenho longe não trocar a porta de ponta.
    /// </summary>
    private static List<List<Candidate>> Automatic(DoorSnapper snapper, FreeSketch sketch, List<Vec2> fixtures)
    {
        var map = sketch.Map;
        var candidates = map.Openings
            // Vãos de mapas em grade (e gerados) já vêm com portas próprias.
            .Where(o => o.HandDrawn && o.CorridorWidth <= MaxAutoWidth)
            .Select(o => new Candidate(o, snapper.MouthChord(o)))
            .Where(c => !fixtures.Any(f => c.Chord.DistanceTo(f) < FixtureReach))
            .OrderBy(c => c.Chord.Middle.X)
            .ThenBy(c => c.Chord.Middle.Y);

        var links = new List<List<Candidate>>();
        foreach (var candidate in candidates)
        {
            if (links.FirstOrDefault(l => l.Any(other => SameLink(map, other, candidate))) is { } link)
                link.Add(candidate);
            else links.Add([candidate]);
        }

        // A porta que o usuário tirou não volta, nem na outra ponta da mesma passagem.
        return links
            .Where(l => !l.Any(c => sketch.NoDoors.Any(n =>
                Vec2.Distance(n, c.Chord.Middle) < SuppressRadius ||
                Vec2.Distance(n, c.Opening.Chord.Middle) < SuppressRadius)))
            .ToList();
    }

    /// <summary>
    /// Dois vãos colados na mesma passagem, ou as duas pontas de uma ligação reta mais curta que 3, levam
    /// uma porta só. Duas entradas lado a lado, com rocha entre elas, não são a mesma passagem.
    /// </summary>
    private static bool SameLink(FloorMap map, Candidate a, Candidate b)
    {
        var from = b.Chord.Middle - a.Chord.Middle;
        var distance = from.Length;
        if (distance >= ShortLink) return false;
        if (Geo.SegmentsCross(a.Chord.A, a.Chord.B, b.Chord.A, b.Chord.B)) return true; // uma em cima da outra
        Vec2 towardA = a.Opening.TowardCorridor, towardB = b.Opening.TowardCorridor;
        if (distance < SameSpotSpacing &&
            map.Visible(a.Chord.Middle + towardA * 0.2, b.Chord.Middle + towardB * 0.2)) return true;

        // Uma ligação reta: os vãos se olham de frente, um em linha com o outro.
        return towardA.Dot(towardB) < -0.7 && from.Dot(towardA) > 0 &&
               Math.Abs(from.Dot(a.Chord.Direction)) < Math.Max(a.Chord.Width, b.Chord.Width) / 2 + 0.25 &&
               map.Visible(a.Chord.Middle + towardA * 0.05, b.Chord.Middle + towardB * 0.05);
    }

    // ---------- Portas postas à mão ----------

    /// <summary>As portas postas à mão, juntando as repetidas. Guardadas numa grade, para muitas não pesarem.</summary>
    private sealed class HandDoors(FloorMap map)
    {
        private const double CellSize = 5;
        private readonly List<HandDoor> _doors = [];
        private readonly Dictionary<(int, int), List<int>> _cells = [];

        public IReadOnlyList<HandDoor> All => _doors;

        public void Add(DoorFit fit, SketchItem item)
        {
            // A primeira pintada manda: a nova entra nela se for a mesma porta.
            var same = Near(fit.Chord.Middle, 5).Where(i => SameDoor(_doors[i].Fit, fit)).DefaultIfEmpty(-1).Min();
            if (same >= 0)
            {
                _doors[same].Sources.Add(item);
                return;
            }
            var key = Cell(fit.Chord.Middle);
            if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = [];
            list.Add(_doors.Count);
            _doors.Add(new HandDoor(fit, [item]));
        }

        private static (int, int) Cell(Vec2 p) => ((int)Math.Floor(p.X / CellSize), (int)Math.Floor(p.Y / CellSize));

        private IEnumerable<int> Near(Vec2 at, double reach)
        {
            var (left, top) = Cell(at - new Vec2(reach, reach));
            var (right, bottom) = Cell(at + new Vec2(reach, reach));
            for (var y = top; y <= bottom; y++)
                for (var x = left; x <= right; x++)
                    if (_cells.TryGetValue((x, y), out var list))
                        foreach (var i in list) yield return i;
        }

        /// <summary>
        /// Se os dois são a mesma porta: paralelas, a menos de 1 no sentido da passagem e uma por cima da
        /// outra na largura (dois cliques lado a lado num vão largo viram uma porta dupla), ou duas barras
        /// cruzadas.
        /// </summary>
        private bool SameDoor(DoorFit a, DoorFit b)
        {
            var from = b.Chord.Middle - a.Chord.Middle;
            if (a.Place == DoorPlace.Rock || b.Place == DoorPlace.Rock)
                return a.Place == b.Place && from.Length < MergeAlong;
            if (from.Length < MergeAlong && Geo.SegmentsCross(a.Chord.A, a.Chord.B, b.Chord.A, b.Chord.B))
                return true;
            var turn = Math.Abs(Math.IEEERemainder(a.Chord.AngleDeg - b.Chord.AngleDeg, 180));
            return turn <= MergeTurn &&
                   Math.Abs(from.Dot(a.Chord.Normal)) < MergeAlong &&
                   Math.Abs(from.Dot(a.Chord.Direction)) < (a.Chord.Width + b.Chord.Width) / 2 - 0.05 &&
                   map.Visible(Inside(a), Inside(b));
        }

        /// <summary>Um ponto da porta que fica no chão (na porta de parede, do lado de dentro).</summary>
        private static Vec2 Inside(DoorFit fit) =>
            fit.Place == DoorPlace.InWall ? fit.Chord.Middle + fit.Chord.Normal * 0.1 : fit.Chord.Middle;

        /// <summary>Se uma porta posta à mão já faz as vezes da porta automática daquela passagem.</summary>
        public bool Replaces(List<Candidate> link)
        {
            var chord = link[0].Chord;
            var at = chord.Middle;
            return Near(at, ShortLink + HandDoorReach + 2).Any(i => Replaces(_doors[i], link, at));
        }

        private bool Replaces(HandDoor door, List<Candidate> link, Vec2 at)
        {
            var fit = door.Fit;
            // Só uma porta que fecha uma passagem: solta, na parede ao lado (um armário, uma passagem
            // secreta) ou numa cerca, ela deixaria o vão aberto.
            if (fit.Place is not (DoorPlace.Passage or DoorPlace.Mouth)) return false;
            var chord = link[0].Chord;

            // Só vale na mesma passagem: a porta do corredor vizinho não tira a deste. (A linha de visão,
            // a conta mais cara, fica por último.)
            bool InLine(Vec2 p) => Math.Abs((p - at).Dot(chord.Direction)) <= chord.Width / 2 + PassageSlack;

            if (Vec2.Distance(fit.Chord.Middle, at) <= ManualReach + 1e-6 && InLine(fit.Chord.Middle) &&
                map.Visible(fit.Chord.Middle, at))
                return true;
            if (door.Sources.Any(s => new Vec2(s.X, s.Y) is var click && Vec2.Distance(click, at) < 4 &&
                                      InLine(click) && link[0].Opening.DistanceTo(click) < HandDoorReach &&
                                      map.Visible(click, at)))
                return true;

            // Numa ligação curta, a porta no meio dela já basta.
            return link.Skip(1).Any(other =>
                Geo.DistanceToSegment(fit.Chord.Middle, at, other.Chord.Middle) < link[0].Chord.Width / 2 &&
                Vec2.Distance(fit.Chord.Middle, other.Chord.Middle) < Vec2.Distance(at, other.Chord.Middle) &&
                map.Visible(fit.Chord.Middle, at));
        }
    }
}

public sealed partial class DoorPiece
{
    /// <summary>Como a porta se encaixou (a arte muda um pouco numa porta de parede ou na rocha).</summary>
    internal DoorPlace Place { get; init; }
}
