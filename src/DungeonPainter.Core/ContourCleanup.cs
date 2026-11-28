using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// Tira do contorno do chão os defeitos que sobram de traços sobrepostos e da borracha: arestas
/// minúsculas, dentes, entalhes e degraus. Um conserto nunca inventa uma direção de parede: as paredes
/// que ficam continuam na própria reta, só esticadas ou encurtadas até se encontrarem. A única exceção é
/// juntar numa reta média dois riscos de corredor quase alinhados. Paredes de sala e de mapas em grade
/// nunca saem do lugar, cortes compridos da borracha são de propósito e curvas suaves ficam como foram
/// feitas. Nenhuma mudança cruza outro contorno, passa por cima de um pedaço de rocha, estreita uma
/// passagem fina, cria uma ponta ou vira um contorno do avesso: o que está dentro de quê continua igual.
/// </summary>
internal static class ContourCleanup
{
    /// <summary>De que forma veio um trecho do contorno; quanto mais alto, menos ele pode mudar.</summary>
    public enum EdgeKind : byte
    {
        /// <summary>Risco de corredor: o que mais se conserta.</summary>
        Stroke,

        /// <summary>Corte da borracha: só os pedacinhos saem.</summary>
        Cut,

        /// <summary>Contorno de sala ou de mapa em grade: só as arestas minúsculas saem.</summary>
        Fixed,
    }

    /// <param name="Changes">Quantos consertos foram feitos.</param>
    /// <param name="SweptArea">A área varrida por eles: um teto para o quanto o chão mudou.</param>
    /// <param name="Touched">Um retângulo em volta de cada conserto.</param>
    public sealed record Result(List<List<Vec2>> Loops, int Changes, double SweptArea, List<SKRect> Touched);

    /// <summary>O que a limpeza precisa saber do desenho.</summary>
    /// <param name="KindOf">De que forma veio o trecho de contorno entre dois pontos.</param>
    /// <param name="WasFloor">Se um ponto era chão antes da limpeza.</param>
    /// <param name="Erased">Se a borracha passou num ponto; null quando nada foi apagado.</param>
    public sealed record Context(Func<Vec2, Vec2, EdgeKind> KindOf, Func<Vec2, bool> WasFloor, Func<Vec2, bool>? Erased);

    private const double ShortEdge = 0.35;     // aresta menor que isto sempre pode sumir
    private const double SmallFeature = 0.9;   // corte da borracha menor que isto também
    private const double LongStroke = 3;       // pedaço de risco até este comprimento também
    private const int MaxChain = 6;            // quantos trechos um conserto engole
    private const double MinWall = 0.1;        // as paredes que ficam precisam disto para dar a direção
    private const double StepDeviation = 0.45; // quanto um vértice que sai pode ficar do contorno novo
    private const double CornerReach = 0.6;    // quão longe o contorno novo pode passar do antigo
    private const double GentleTurn = 30;      // graus: virando menos que isto, para o mesmo lado, é curva
    private const double DentTurn = 25;        // dente ou degrau: vira para os dois lados mais que isto
    private const double MinCrossSin = 0.105;  // paredes a menos de 6 graus quase não se cruzam
    private const double MaxTurn = 150;        // um conserto nunca cria uma ponta mais aguda que isto
    private const double MergeDegrees = 6;     // riscos juntados numa reta média diferem no máximo isto
    private const double Collinear = 0.03;     // paredes a menos disto estão na mesma reta
    private const double SnapOffset = 0.08;    // um risco tão colado numa parede de sala vai para a reta dela
    private const double MaxShift = 0.3;       // quanto a reta média pode afastar a ponta de um risco
    private const double LongerShare = 2.5;    // risco tantas vezes mais comprido não sai do lugar
    private const double LastResort = 1000;    // custo a mais de um conserto que só vale se nenhum outro couber
    private const double MaxRestored = 0.5;    // área apagada pela borracha que um conserto pode devolver
    private const double MaxAreaChange = 1.6;  // chão que um conserto pode tirar, ou rocha (nunca apagada) que abre
    private const double AveragedArea = 0.2;   // numa reta média, até isto por célula das duas paredes juntas
    private const double Clearance = 0.2;      // um conserto não pode apertar o que está a menos disto
    private const double MaxDrift = 0.55;      // quanto a parede limpa pode ficar da original, somando tudo
    private const double SampleStep = 0.07;    // grade para medir as áreas que um conserto muda

    // Primeiro os consertos pequenos: assim um pedaço curto vai para a reta da parede comprida, e não o contrário.
    private static readonly double[] Stages = [0.05, 0.12, 0.3, 0.7, double.PositiveInfinity];

    private static readonly double MergeCos = Math.Cos(MergeDegrees * Math.PI / 180);

    /// <summary>Limpa os contornos (fechados, sem se cruzar). A ordem deles é mantida.</summary>
    public static Result Clean(IReadOnlyList<List<Vec2>> loops, Context context) => new State(loops, context).Run();

    /// <summary>Um vértice de um contorno; o trecho dele vai até o próximo.</summary>
    private sealed class Node(Vec2 point, int loop)
    {
        public Vec2 P = point;
        public readonly int Loop = loop;
        public Node Prev = null!;
        public Node Next = null!;
        public EdgeKind? Kind;
        public bool Alive = true;
        public bool Queued;
        public bool Pending; // teve um conserto que ainda não coube: olhar de novo na próxima fase
        public int Mark;
        public List<int>? Cells;
    }

    /// <summary>Troca os vértices entre <paramref name="From"/> e <paramref name="To"/> (que ficam) pelos novos.</summary>
    /// <param name="Interior">Quantos vértices saem.</param>
    /// <param name="Kinds">O tipo de cada trecho novo, de From até To (um a mais que os pontos).</param>
    /// <param name="Chain">O primeiro dos vértices engolidos: os trechos da corrente começam nele.</param>
    /// <param name="ChainEdges">Quantos trechos ficam entre as duas paredes que se mantêm.</param>
    /// <param name="AreaCap">Quanto chão o conserto pode tirar ou abrir (o que a borracha tirou tem limite próprio).</param>
    private readonly record struct Repair(
        Node From, int Interior, Node To, Vec2[] Points, EdgeKind[] Kinds, Node Chain, int ChainEdges, double Cost,
        double AreaCap = MaxAreaChange);

    private sealed class State
    {
        private readonly Context _context;
        private readonly Node[] _heads;
        private readonly int[] _counts;
        private readonly double[] _areas;
        private readonly EdgeGrid _grid;
        private readonly SegmentGrid _original;
        private readonly int[] _originalLoop;
        private readonly Vec2[] _originalStart;
        private readonly Vec2[] _originalEnd;
        private readonly List<SKRect> _touched = [];
        private readonly Queue<Node> _queue = new();
        private readonly List<Node> _near = [];
        private readonly List<int> _nearOriginal = [];
        private readonly List<Repair> _candidates = [];
        private int _changes;
        private double _swept;
        private int _mark;
        private bool _tooCostly;

        public State(IReadOnlyList<List<Vec2>> loops, Context context)
        {
            _context = context;
            _heads = new Node[loops.Count];
            _counts = new int[loops.Count];
            _areas = new double[loops.Count];

            var starts = new List<Vec2>();
            var ends = new List<Vec2>();
            var owners = new List<int>();
            double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
            for (var loop = 0; loop < loops.Count; loop++)
            {
                var points = loops[loop];
                for (var i = 0; i < points.Count; i++)
                {
                    starts.Add(points[i]);
                    ends.Add(points[(i + 1) % points.Count]);
                    owners.Add(loop);
                    left = Math.Min(left, points[i].X);
                    top = Math.Min(top, points[i].Y);
                    right = Math.Max(right, points[i].X);
                    bottom = Math.Max(bottom, points[i].Y);
                }
            }
            _originalStart = [.. starts];
            _originalEnd = [.. ends];
            _originalLoop = [.. owners];
            _original = new SegmentGrid(_originalStart, _originalEnd);
            _grid = new EdgeGrid(left - 3, top - 3, right + 3, bottom + 3);

            for (var loop = 0; loop < loops.Count; loop++)
            {
                var nodes = loops[loop].Select(p => new Node(p, loop)).ToArray();
                for (var i = 0; i < nodes.Length; i++)
                {
                    nodes[i].Next = nodes[(i + 1) % nodes.Length];
                    nodes[i].Prev = nodes[(i + nodes.Length - 1) % nodes.Length];
                }
                foreach (var node in nodes) _grid.Add(node);
                _heads[loop] = nodes[0];
                _counts[loop] = nodes.Length;
                _areas[loop] = Geo.SignedArea(loops[loop]);
            }
        }

        public Result Run()
        {
            // Cada conserto tira pelo menos um vértice, então isto sempre termina. A primeira fase olha tudo;
            // as seguintes, só o que ficou pendente (quem um conserto toca volta para a fila na hora).
            var waiting = new List<Node>();
            for (var stage = 0; stage < Stages.Length; stage++)
            {
                // Em ordem de posição, e não de contorno: onde um contorno começa (o que um desenho
                // longe muda ao se ligar a ele) não decide qual conserto vem primeiro.
                waiting.Clear();
                for (var loop = 0; loop < _heads.Length; loop++) Waiting(loop, everything: stage == 0, waiting);
                waiting.Sort((a, b) => Contours.Compare(a.P, b.P));
                foreach (var node in waiting) Enqueue(node);
                while (_queue.TryDequeue(out var node))
                {
                    node.Queued = false;
                    if (node.Alive) TryRepair(node, Stages[stage]);
                }
            }

            var result = new List<List<Vec2>>(_heads.Length);
            for (var loop = 0; loop < _heads.Length; loop++) result.Add(PointsOf(loop));
            return new Result(result, _changes, _swept, _touched);
        }

        private List<Vec2> PointsOf(int loop)
        {
            var points = new List<Vec2>(_counts[loop]);
            var node = _heads[loop];
            for (var i = 0; i < _counts[loop]; i++, node = node.Next) points.Add(node.P);
            return points;
        }

        private void Waiting(int loop, bool everything, List<Node> into)
        {
            var node = _heads[loop];
            for (var i = 0; i < _counts[loop]; i++, node = node.Next)
                if (everything || node.Pending) into.Add(node);
        }

        private void Enqueue(Node node)
        {
            if (node.Queued) return;
            node.Queued = true;
            _queue.Enqueue(node);
        }

        private EdgeKind KindOf(Node node) => node.Kind ??= _context.KindOf(node.P, node.Next.P);

        private static double Length(Node node) => Vec2.Distance(node.P, node.Next.P);

        // ---------- Candidatos ----------

        private void TryRepair(Node start, double limit)
        {
            _tooCostly = false;
            _candidates.Clear();
            Candidates(start, limit);
            start.Pending = _tooCostly;
            if (_candidates.Count == 0) return;
            _candidates.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            foreach (var repair in _candidates)
            {
                if (!Removable(repair) || !Check(repair, out var swept)) continue;
                Apply(repair, swept);
                return;
            }
            start.Pending = true; // pode caber depois que a vizinhança mudar
        }

        /// <summary>
        /// Os consertos que começam na parede que sai deste vértice: ela e a parede depois de uma corrente
        /// de até <see cref="MaxChain"/> trechos se encontram, ou dois riscos alinhados viram um só.
        /// </summary>
        private void Candidates(Node a, double limit)
        {
            var count = _counts[a.Loop];
            if (Length(a) < MinWall) return;
            var c0 = a.Next;
            var uP = (c0.P - a.P).Unit;

            var ck = c0;
            bool micro = false, right = false, left = false, positive = false, negative = false;
            var sharpest = 0.0;
            AddTurn(c0);
            for (var k = 1; k <= MaxChain && count >= k + 3; k++)
            {
                micro |= Length(ck) < ShortEdge;
                ck = ck.Next;
                AddTurn(ck);

                var w = ck.Next;
                if (Length(ck) < MinWall) continue;
                // Curva de verdade: vira pouco e sempre para o mesmo lado.
                if (sharpest < GentleTurn && !(positive && negative)) continue;
                if (!micro && !(left && right)) continue;

                var uA = (w.P - ck.P).Unit;
                var cross = uP.Cross(uA);
                if (Math.Abs(cross) >= MinCrossSin) Corner(a, k, ck, w, uP, uA, limit);
                else if (uP.Dot(uA) >= MergeCos) Merge(a, k, ck, w, uP, uA, limit);
            }

            void AddTurn(Node v)
            {
                var turn = Geo.Turn(v.Prev.P, v.P, v.Next.P);
                right |= turn > DentTurn;
                left |= turn < -DentTurn;
                positive |= turn > 0.5;
                negative |= turn < -0.5;
                sharpest = Math.Max(sharpest, Math.Abs(turn));
            }
        }

        /// <summary>As duas paredes são esticadas ou encurtadas até se encontrarem.</summary>
        private void Corner(Node a, int k, Node ck, Node w, Vec2 uP, Vec2 uA, double limit)
        {
            if (Geo.LineIntersection(a.P, uP, ck.P, uA) is not { } corner) return;
            if ((corner - a.P).Dot(uP) <= 0.02 || (w.P - corner).Dot(uA) <= 0.02) return;
            Vec2[] points = [corner];
            if (Fits(a, k + 1, w, points, limit, out var cost))
                Add(a, k + 1, w, points, [KindOf(a), KindOf(ck)], a.Next, k, cost);
        }

        /// <summary>Paredes quase paralelas, separadas por um degrau: viram uma reta só.</summary>
        private void Merge(Node a, int k, Node ck, Node w, Vec2 uP, Vec2 uA, double limit)
        {
            var offset = Math.Max(Math.Abs(uP.Cross(ck.P - a.P)), Math.Abs(uA.Cross(a.Next.P - ck.P)));
            if (offset > StepDeviation) return;
            if (offset <= Collinear)
            {
                if ((w.P - a.P).Dot(uP) > 0.02 && Fits(a, k + 1, w, [], limit, out var straight))
                    Add(a, k + 1, w, [], [Length(a) >= Length(ck) ? KindOf(a) : KindOf(ck)], a.Next, k, straight);
                return;
            }

            EdgeKind first = KindOf(a), last = KindOf(ck);
            if (first == EdgeKind.Stroke && last == EdgeKind.Stroke)
            {
                // Um risco bem mais comprido fica onde está; os parecidos viram a reta média.
                if (Length(a) >= LongerShare * Length(ck)) MoveSecond(a, k, ck, w, uP, limit);
                else if (Length(ck) >= LongerShare * Length(a)) MoveFirst(a, k, ck, w, uA, limit);
                else
                {
                    Average(a, k, ck, w, uP, uA, limit);
                    // Último recurso, quando a média não couber: a mais curta vai para a reta da outra. Sem
                    // isto, um corte longe (que só encurta a parede comprida) trocava a regra aqui, a média
                    // era recusada e o degrau voltava, mexendo no vão ao lado.
                    if (Length(a) < Length(ck)) MoveFirst(a, k, ck, w, uA, limit, LastResort);
                    else MoveSecond(a, k, ck, w, uP, limit, LastResort);
                }
                return;
            }
            if (offset > SnapOffset) return;

            // Um risco quase colado numa parede que não muda vai para a reta dela.
            if (first == EdgeKind.Stroke) MoveFirst(a, k, ck, w, uA, limit);
            else if (last == EdgeKind.Stroke) MoveSecond(a, k, ck, w, uP, limit);
        }

        /// <summary>A primeira parede passa para a reta da segunda: esta é esticada até o trecho anterior.</summary>
        private void MoveFirst(Node a, int k, Node ck, Node w, Vec2 uA, double limit, double penalty = 0)
        {
            var previous = a.Prev;
            if (_counts[a.Loop] < k + 4 || Meet(previous.P, a.P, ck.P, uA) is not { } corner) return;
            if ((w.P - corner).Dot(uA) <= 0.02 || Vec2.Distance(corner, a.P) > CornerReach) return;
            Vec2[] points = [corner];
            if (Fits(previous, k + 2, w, points, limit, out var cost))
                Add(previous, k + 2, w, points, [KindOf(previous), KindOf(ck)], a.Next, k, cost + penalty);
        }

        /// <summary>A segunda parede passa para a reta da primeira: esta é esticada até o trecho seguinte.</summary>
        private void MoveSecond(Node a, int k, Node ck, Node w, Vec2 uP, double limit, double penalty = 0)
        {
            var next = w.Next;
            if (_counts[a.Loop] < k + 4 || MeetAfter(a.P, uP, w.P, next.P) is not { } corner) return;
            if ((corner - a.P).Dot(uP) <= 0.02 || Vec2.Distance(corner, w.P) > CornerReach) return;
            Vec2[] points = [corner];
            if (Fits(a, k + 2, next, points, limit, out var cost))
                Add(a, k + 2, next, points, [KindOf(a), KindOf(w)], a.Next, k, cost + penalty);
        }

        /// <summary>Dois riscos viram um na reta média, pesada pelo comprimento de cada um.</summary>
        private void Average(Node a, int k, Node ck, Node w, Vec2 uP, Vec2 uA, double limit)
        {
            if (_counts[a.Loop] < k + 5) return;
            Node previous = a.Prev, next = w.Next;
            double lengthP = Length(a), lengthA = Length(ck);
            var direction = (uP * lengthP + uA * lengthA).Unit;
            var through = (Vec2.Lerp(a.P, a.Next.P, 0.5) * lengthP + Vec2.Lerp(ck.P, w.P, 0.5) * lengthA) /
                          (lengthP + lengthA);
            if (Meet(previous.P, a.P, through, direction) is not { } from ||
                MeetAfter(through, direction, w.P, next.P) is not { } to) return;
            if ((to - from).Dot(direction) <= 0.02 || Vec2.Distance(from, a.P) > CornerReach ||
                Vec2.Distance(to, w.P) > CornerReach || Math.Abs(uP.Cross(from - a.P)) > MaxShift ||
                Math.Abs(uA.Cross(to - w.P)) > MaxShift) return;
            Vec2[] points = [from, to];
            if (!Fits(previous, k + 3, next, points, limit, out var cost)) return;
            // Duas paredes compridas andando um pouco mexem numa área proporcional ao comprimento delas.
            var cap = Math.Max(MaxAreaChange, AveragedArea * (lengthP + lengthA));
            Add(previous, k + 3, next, points, [KindOf(previous), EdgeKind.Stroke, KindOf(w)], a.Next, k, cost, cap);
        }

        /// <summary>Onde o trecho que chega em <paramref name="end"/> encontra a reta, sem andar para trás.</summary>
        private static Vec2? Meet(Vec2 start, Vec2 end, Vec2 through, Vec2 direction)
        {
            var incoming = (end - start).Unit;
            if (Math.Abs(incoming.Cross(direction)) < MinCrossSin ||
                Geo.LineIntersection(start, incoming, through, direction) is not { } point ||
                (point - start).Dot(incoming) <= 0.02) return null;
            return point;
        }

        /// <summary>Onde a reta encontra o trecho que sai de <paramref name="start"/>, sem andar para trás.</summary>
        private static Vec2? MeetAfter(Vec2 through, Vec2 direction, Vec2 start, Vec2 end)
        {
            var outgoing = (end - start).Unit;
            if (Math.Abs(outgoing.Cross(direction)) < MinCrossSin ||
                Geo.LineIntersection(through, direction, start, outgoing) is not { } point ||
                (end - point).Dot(outgoing) <= 0.02) return null;
            return point;
        }

        /// <summary>Se o que sai fica perto do contorno novo, e o contorno novo perto do antigo.</summary>
        /// <param name="cost">Quanto o conserto muda: a distância de quem sai, pesada pelo comprimento.</param>
        private bool Fits(Node from, int interior, Node to, Vec2[] points, double limit, out double cost)
        {
            var path = Path(from, points, to);
            cost = 0;
            var node = from.Next;
            for (var i = 0; i < interior; i++, node = node.Next)
            {
                var distance = Distance(path, node.P);
                // Nunca sai um vértice do meio de uma curva suave, nem com uma quina de verdade na janela.
                if (distance > StepDeviation || OnCurve(node)) return false;
                cost += distance * (Vec2.Distance(node.Prev.P, node.P) + Vec2.Distance(node.P, node.Next.P)) / 2;
            }
            if (cost > limit)
            {
                _tooCostly = true; // fica para uma fase de consertos maiores
                return false;
            }

            var old = OldPath(from, interior);
            foreach (var point in points)
                if (Distance(old, point) > CornerReach) return false;
            for (var e = 1; e < path.Length; e++)
            {
                var samples = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(path[e - 1], path[e]) / 0.25));
                for (var s = 1; s < samples; s++)
                    if (Distance(old, Vec2.Lerp(path[e - 1], path[e], (double)s / samples)) > CornerReach)
                        return false;
            }
            return true;
        }

        /// <summary>Se o vértice é do meio de uma curva: ele e os vizinhos viram pouco, para o mesmo lado.</summary>
        private static bool OnCurve(Node node)
        {
            double before = TurnAt(node.Prev), here = TurnAt(node), after = TurnAt(node.Next);
            return Math.Abs(before) < GentleTurn && Math.Abs(here) < GentleTurn && Math.Abs(after) < GentleTurn &&
                   Math.Sign(before) == Math.Sign(here) && Math.Sign(here) == Math.Sign(after);
        }

        private static double TurnAt(Node node) => Geo.Turn(node.Prev.P, node.P, node.Next.P);

        private void Add(
            Node from, int interior, Node to, Vec2[] points, EdgeKind[] kinds, Node chain, int chainEdges, double cost,
            double areaCap = MaxAreaChange) =>
            _candidates.Add(new Repair(from, interior, to, points, kinds, chain, chainEdges, cost, areaCap));

        private static Vec2[] Path(Node from, Vec2[] points, Node to)
        {
            var path = new Vec2[points.Length + 2];
            path[0] = from.P;
            points.CopyTo(path, 1);
            path[^1] = to.P;
            return path;
        }

        private static Vec2[] OldPath(Node from, int interior)
        {
            var path = new Vec2[interior + 2];
            var node = from;
            for (var i = 0; i < path.Length; i++, node = node.Next) path[i] = node.P;
            return path;
        }

        private static double Distance(Vec2[] path, Vec2 p)
        {
            var best = double.MaxValue;
            for (var e = 1; e < path.Length; e++) best = Math.Min(best, Geo.DistanceToSegment(p, path[e - 1], path[e]));
            return best;
        }

        // ---------- Conferências ----------

        /// <summary>Todo trecho entre as duas paredes que ficam precisa ser do tipo que pode sumir.</summary>
        private bool Removable(Repair repair)
        {
            var node = repair.Chain;
            for (var i = 0; i < repair.ChainEdges; i++, node = node.Next)
            {
                var length = Length(node);
                if (length < ShortEdge) continue;
                var kind = KindOf(node);
                if (kind == EdgeKind.Stroke ? length > LongStroke : kind == EdgeKind.Fixed || length >= SmallFeature)
                    return false;
            }
            return true;
        }

        /// <summary>Se a forma continua a mesma por dentro e a mudança é pequena.</summary>
        private bool Check(Repair repair, out List<Vec2> swept)
        {
            var old = OldPath(repair.From, repair.Interior);
            var path = Path(repair.From, repair.Points, repair.To);
            // A área entre o caminho antigo e o novo.
            swept = [.. old];
            for (var i = repair.Points.Length - 1; i >= 0; i--) swept.Add(repair.Points[i]);

            return NoSpikes(repair, path) && KeepsTopology(repair, old, path, swept) && KeepsOrientation(repair, old, path) &&
                   StaysClose(repair, old, path) && AreasAllowed(swept, repair.AreaCap);
        }

        /// <summary>As viradas novas nunca fecham numa ponta (a não ser que ela já estivesse ali).</summary>
        private static bool NoSpikes(Repair repair, Vec2[] path)
        {
            var before = repair.From.Prev.P;
            var after = repair.To.Next.P;
            for (var i = 0; i < path.Length; i++)
            {
                var previous = i == 0 ? before : path[i - 1];
                var next = i == path.Length - 1 ? after : path[i + 1];
                var turn = Math.Abs(Geo.Turn(previous, path[i], next));
                if (turn <= MaxTurn) continue;
                var node = i == 0 ? repair.From : i == path.Length - 1 ? repair.To : null;
                if (node is null || turn > Math.Abs(Geo.Turn(node.Prev.P, node.P, node.Next.P)) + 1) return false;
            }
            return true;
        }

        /// <summary>
        /// Nenhum trecho novo cruza outro contorno, nenhum vértice de fora passa para o outro lado e nada
        /// que estava perto fica bem mais apertado.
        /// </summary>
        private bool KeepsTopology(Repair repair, Vec2[] old, Vec2[] path, List<Vec2> swept)
        {
            var reach = Geo.Bounds(swept);
            reach.Inflate((float)Clearance + 0.05f, (float)Clearance + 0.05f);
            _grid.Query(reach, _near);

            // Os vértices do trecho antigo (inclusive as pontas) e as arestas dele.
            var own = ++_mark;
            var node = repair.From;
            for (var i = 0; i < repair.Interior + 2; i++, node = node.Next) node.Mark = own;

            foreach (var other in _near)
            {
                var inside = other.Mark == own;
                if (!inside && reach.Contains((float)other.P.X, (float)other.P.Y) &&
                    (Geo.PointInPolygon(swept, other.P) || Distance(path, other.P) < 0.01))
                    return false;

                if (inside && other != repair.To) continue; // trecho do próprio caminho antigo
                Vec2 a = other.P, b = other.Next.P;
                if (Math.Max(a.X, b.X) < reach.Left || Math.Min(a.X, b.X) > reach.Right ||
                    Math.Max(a.Y, b.Y) < reach.Top || Math.Min(a.Y, b.Y) > reach.Bottom) continue;

                var follows = other == repair.To;                // sai do fim do trecho
                var leads = other.Next == repair.From;           // chega no começo dele
                for (var e = 1; e < path.Length; e++)
                    if (Geo.SegmentsCross(path[e - 1], path[e], a, b)) return false;

                // O trecho vizinho encosta no pedaço novo pela ponta comum; o resto do caminho não pode.
                var first = leads ? 2 : 1;
                var last = follows ? path.Length - 2 : path.Length - 1;
                var closest = double.MaxValue;
                for (var e = first; e <= last; e++)
                    closest = Math.Min(closest, Geo.SegmentDistance(path[e - 1], path[e], a, b));
                if (closest >= Clearance) continue;

                var before = double.MaxValue;
                for (var e = first; e < old.Length - (follows ? 1 : 0); e++)
                    before = Math.Min(before, Geo.SegmentDistance(old[e - 1], old[e], a, b));
                if (closest < before - 0.01) return false;
            }
            return true;
        }

        private bool KeepsOrientation(Repair repair, Vec2[] old, Vec2[] path)
        {
            var area = _areas[repair.From.Loop];
            var changed = area + Half(path) - Half(old);
            return Math.Sign(changed) == Math.Sign(area) && Math.Abs(changed) > 0.02;
        }

        /// <summary>A parte da área (com sinal) que um caminho aberto contribui.</summary>
        private static double Half(Vec2[] path)
        {
            var sum = 0.0;
            for (var i = 1; i < path.Length; i++) sum += path[i - 1].Cross(path[i]);
            return sum / 2;
        }

        /// <summary>
        /// Consertos em cadeia não podem arrastar a parede aos poucos: o trecho novo fica perto do
        /// contorno original, e nenhum vértice original fica longe do contorno novo.
        /// </summary>
        private bool StaysClose(Repair repair, Vec2[] old, Vec2[] path)
        {
            var loop = repair.From.Loop;
            for (var e = 1; e < path.Length; e++)
            {
                var samples = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(path[e - 1], path[e]) / 0.25));
                for (var k = 0; k <= samples; k++)
                    if (!NearOriginal(loop, Vec2.Lerp(path[e - 1], path[e], (double)k / samples))) return false;
            }

            // Só mudam as distâncias de quem estava perto do que saiu.
            var reach = Geo.Bounds(old);
            reach.Inflate((float)MaxDrift, (float)MaxDrift);
            _original.Query(reach.Left, reach.Top, reach.Right, reach.Bottom, _nearOriginal);
            var own = ++_mark;
            var node = repair.From;
            for (var i = 0; i < repair.Interior + 1; i++, node = node.Next) node.Mark = own; // arestas que saem
            foreach (var index in _nearOriginal)
            {
                if (_originalLoop[index] != loop) continue;
                var vertex = _originalStart[index];
                if (!reach.Contains((float)vertex.X, (float)vertex.Y) || Distance(path, vertex) <= MaxDrift) continue;
                if (NearCurrent(loop, vertex, own)) continue;
                if (Distance(old, vertex) <= MaxDrift) return false;
            }
            return true;
        }

        private bool NearOriginal(int loop, Vec2 point)
        {
            _original.Query(
                point.X - MaxDrift, point.Y - MaxDrift, point.X + MaxDrift, point.Y + MaxDrift, _nearOriginal);
            foreach (var index in _nearOriginal)
                if (_originalLoop[index] == loop &&
                    Geo.DistanceToSegment(point, _originalStart[index], _originalEnd[index]) <= MaxDrift)
                    return true;
            return false;
        }

        /// <summary>Se um trecho atual do contorno, fora os marcados, passa perto do ponto.</summary>
        private bool NearCurrent(int loop, Vec2 point, int skip)
        {
            var box = SKRect.Create((float)point.X, (float)point.Y, 0, 0);
            box.Inflate((float)MaxDrift, (float)MaxDrift);
            var near = new List<Node>();
            _grid.Query(box, near);
            foreach (var node in near)
                if (node.Loop == loop && node.Mark != skip &&
                    Geo.DistanceToSegment(point, node.P, node.Next.P) <= MaxDrift)
                    return true;
            return false;
        }

        /// <summary>
        /// Mede o que o conserto muda: quanto chão sai, quanta rocha vira chão e quanto disso a borracha
        /// tinha apagado (um corredor estreitado com a borracha fica estreito).
        /// </summary>
        private bool AreasAllowed(List<Vec2> swept, double cap)
        {
            var bounds = Geo.Bounds(swept);
            double width = bounds.Width, height = bounds.Height;
            // Mudanças minúsculas não precisam ser medidas.
            if (Math.Abs(Geo.SignedArea(swept)) < 0.05 && width * height < 0.1) return true;

            var step = Math.Max(SampleStep, Math.Sqrt(width * height / 4000));
            var cell = step * step;
            double restored = 0, removed = 0, added = 0;
            for (var y = bounds.Top + step / 2; y < bounds.Bottom; y += step)
            {
                for (var x = bounds.Left + step / 2; x < bounds.Right; x += step)
                {
                    var p = new Vec2(x, y);
                    if (!Geo.PointInPolygon(swept, p)) continue;
                    if (_context.WasFloor(p))
                    {
                        removed += cell;
                    }
                    else if (_context.Erased?.Invoke(p) == true)
                    {
                        restored += cell;
                    }
                    else added += cell;

                    if (restored > MaxRestored || removed > cap || added > cap) return false;
                }
            }
            return true;
        }

        // ---------- Aplicar ----------

        private void Apply(Repair repair, List<Vec2> swept)
        {
            var loop = repair.From.Loop;
            var old = OldPath(repair.From, repair.Interior);
            var path = Path(repair.From, repair.Points, repair.To);
            _areas[loop] += Half(path) - Half(old);

            var node = repair.From;
            for (var i = 0; i < repair.Interior + 1; i++, node = node.Next) _grid.Remove(node);
            node = repair.From.Next;
            for (var i = 0; i < repair.Interior; i++, node = node.Next) node.Alive = false;
            if (!_heads[loop].Alive) _heads[loop] = repair.From;

            var previous = repair.From;
            previous.Kind = repair.Kinds[0];
            for (var i = 0; i < repair.Points.Length; i++)
            {
                var added = new Node(repair.Points[i], loop) { Kind = repair.Kinds[i + 1], Prev = previous };
                previous.Next = added;
                previous = added;
            }
            previous.Next = repair.To;
            repair.To.Prev = previous;
            _counts[loop] += repair.Points.Length - repair.Interior;

            node = repair.From;
            for (var i = 0; i <= repair.Points.Length; i++, node = node.Next) _grid.Add(node);

            _changes++;
            _swept += Math.Abs(Geo.SignedArea(swept));
            _touched.Add(Geo.Bounds(swept));

            // Pontos que ficaram repetidos ou em linha reta saem; os vizinhos são olhados de novo.
            node = repair.From;
            for (var i = 0; i <= repair.Points.Length + 1; i++)
            {
                var next = node.Next;
                Tidy(node);
                node = next;
            }
            var around = repair.From;
            while (!around.Alive) around = around.Prev;
            for (var i = 0; i < MaxChain + 2; i++) around = around.Prev;
            for (var i = 0; i < 2 * MaxChain + 6 && i < _counts[loop]; i++, around = around.Next) Enqueue(around);
        }

        /// <summary>As regras de <see cref="Contours.Tidy"/> para um vértice só.</summary>
        private void Tidy(Node node)
        {
            if (!node.Alive || _counts[node.Loop] <= 3) return;
            Vec2 a = node.Prev.P, b = node.P, c = node.Next.P;
            if (!Contours.IsRedundant(a, b, c)) return;

            // O trecho que sobra é do tipo do pedaço mais comprido.
            var kind = Vec2.Distance(a, b) >= Vec2.Distance(b, c) ? KindOf(node.Prev) : KindOf(node);
            var previous = node.Prev;
            _grid.Remove(previous);
            _grid.Remove(node);
            _areas[node.Loop] += (a.Cross(c) - a.Cross(b) - b.Cross(c)) / 2;
            previous.Next = node.Next;
            node.Next.Prev = previous;
            previous.Kind = kind;
            node.Alive = false;
            _counts[node.Loop]--;
            if (_heads[node.Loop] == node) _heads[node.Loop] = previous;
            _grid.Add(previous);
        }
    }

    /// <summary>Uma grade com os trechos atuais dos contornos, que mudam a cada conserto.</summary>
    private sealed class EdgeGrid
    {
        private const double Epsilon = 1e-6;
        private readonly double _left;
        private readonly double _top;
        private readonly int _columns;
        private readonly int _rows;
        private readonly List<Node>?[] _cells;
        private readonly HashSet<Node> _seen = new(ReferenceEqualityComparer.Instance);

        public EdgeGrid(double left, double top, double right, double bottom)
        {
            if (right < left) (left, top, right, bottom) = (0, 0, 1, 1);
            _left = Math.Floor(left);
            _top = Math.Floor(top);
            _columns = (int)Math.Ceiling(right - _left) + 1;
            _rows = (int)Math.Ceiling(bottom - _top) + 1;
            _cells = new List<Node>?[_columns * _rows];
        }

        private int Column(double x) => Math.Clamp((int)Math.Floor(x - _left), 0, _columns - 1);
        private int Row(double y) => Math.Clamp((int)Math.Floor(y - _top), 0, _rows - 1);

        /// <summary>Põe o trecho do vértice em todas as células por onde ele passa.</summary>
        public void Add(Node node)
        {
            Vec2 a = node.P, b = node.Next.P;
            var cells = node.Cells ??= [];
            cells.Clear();
            int first = Column(Math.Min(a.X, b.X) - Epsilon), last = Column(Math.Max(a.X, b.X) + Epsilon);
            for (var column = first; column <= last; column++)
            {
                double from = a.Y, to = b.Y;
                if (Math.Abs(b.X - a.X) > 1e-12)
                {
                    var left = _left + column - Epsilon;
                    var t0 = Math.Clamp((left - a.X) / (b.X - a.X), 0, 1);
                    var t1 = Math.Clamp((left + 1 + 2 * Epsilon - a.X) / (b.X - a.X), 0, 1);
                    from = a.Y + (b.Y - a.Y) * t0;
                    to = a.Y + (b.Y - a.Y) * t1;
                }
                int top = Row(Math.Min(from, to) - Epsilon), bottom = Row(Math.Max(from, to) + Epsilon);
                for (var row = top; row <= bottom; row++)
                {
                    var cell = row * _columns + column;
                    (_cells[cell] ??= []).Add(node);
                    cells.Add(cell);
                }
            }
        }

        public void Remove(Node node)
        {
            if (node.Cells is null) return;
            foreach (var cell in node.Cells) _cells[cell]!.Remove(node);
            node.Cells.Clear();
        }

        /// <summary>Os vértices cujos trechos passam pelas células do retângulo, sem repetição.</summary>
        public void Query(SKRect box, List<Node> result)
        {
            result.Clear();
            _seen.Clear();
            int c0 = Column(box.Left), c1 = Column(box.Right), r0 = Row(box.Top), r1 = Row(box.Bottom);
            for (var row = r0; row <= r1; row++)
            {
                for (var column = c0; column <= c1; column++)
                {
                    if (_cells[row * _columns + column] is not { } cell) continue;
                    foreach (var node in cell)
                        if (_seen.Add(node)) result.Add(node);
                }
            }
        }
    }
}
