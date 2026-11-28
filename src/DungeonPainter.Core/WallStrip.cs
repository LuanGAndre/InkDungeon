using System.Runtime.CompilerServices;
using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>Uma borda da imagem de uma faixa: a de cima (linha 0) ou a de baixo.</summary>
internal enum StripEdge
{
    Top,
    Bottom,
}

/// <summary>Como uma faixa é posta sobre um contorno. O padrão é a parede: o meio em cima da linha.</summary>
internal sealed record StripOptions
{
    /// <summary>
    /// A linha da imagem que fica sobre o contorno, como fração da altura: 0 é a borda de cima,
    /// 0,5 o meio e 1 a borda de baixo.
    /// </summary>
    public double Anchor { get; init; } = 0.5;

    /// <summary>
    /// Para faixas de um lado só (paredes de caverna): onde há chão, em células. O contorno é virado
    /// para a borda <see cref="FloorEdge"/> da imagem ficar desse lado, e as quinas desse lado são
    /// arredondadas em vez de virarem pontas. Null usa o contorno como vier.
    /// </summary>
    public Func<SKPoint, bool>? IsFloor { get; init; }

    public StripEdge FloorEdge { get; init; } = StripEdge.Bottom;

    /// <summary>
    /// Onde a faixa pode ser pintada, em células; null pinta em todo lugar. Para a caverna, use
    /// <see cref="WallStrip.RockAndBand"/>: assim a rocha de um contorno não cobre o chão vizinho.
    /// </summary>
    public SKPath? Clip { get; init; }
}

/// <summary>
/// Dobra a faixa de parede da Forgotten Adventures ("Straight_Path") ao longo de qualquer contorno.
/// A faixa tem uma célula de altura, com a parede no meio, e se repete na horizontal.
/// </summary>
internal static class WallStrip
{
    private const double MiterLimit = 2.2;       // por fora, uma ponta mais comprida que isto x a largura é cortada
    private const double FloorMiterLimit = 1.2;  // nas faixas de um lado só, o lado do chão é cortado mais cedo
    private const double SeamStretch = 0.15;     // quanto a textura pode esticar para fechar sem emenda
    private const double FloorProbe = 0.03;      // células, de cada lado da linha, para saber onde é o chão

    private static readonly StripOptions Wall = new();

    /// <summary>
    /// Os contornos de uma área como sequências fechadas de pontos, com os vértices exatos do caminho.
    /// </summary>
    public static IEnumerable<List<SKPoint>> Contours(SKPath area) =>
        DungeonPainter.Core.Contours.Tidied(area).Select(loop => loop.Select(p => p.ToSKPoint()).ToList());

    /// <summary>Desenha a faixa por um contorno fechado.</summary>
    /// <param name="corners">Contorno em células.</param>
    /// <param name="strip">Faixa já reduzida: altura de uma célula.</param>
    public static void Draw(
        SKCanvas canvas, IReadOnlyList<SKPoint> corners, SKImage strip, int cellSize, StripOptions? options = null)
    {
        var o = options ?? Wall;
        if (o.IsFloor is { } isFloor) corners = Orient(corners, isFloor, o.FloorEdge);

        // A malha cobre só as linhas da imagem que têm algo para ver, com a linha-âncora no contorno.
        var (first, end) = ContentRows(strip);
        var anchorRow = o.Anchor * strip.Height;
        double topRow = Math.Min(first, anchorRow), bottomRow = Math.Max(end, anchorRow);
        var oneSided = o.IsFloor is not null;
        var topMiter = oneSided && o.FloorEdge == StripEdge.Top ? FloorMiterLimit : MiterLimit;
        var bottomMiter = oneSided && o.FloorEdge == StripEdge.Bottom ? FloorMiterLimit : MiterLimit;

        var points = corners.Select(p => new Vec2(p.X * (double)cellSize, p.Y * (double)cellSize)).ToList();
        var (positions, textures) =
            Mesh(points, strip.Width, anchorRow, topRow, bottomRow, topMiter, bottomMiter);
        if (positions.Length == 0) return;

        using var shader = SKShader.CreateImage(
            strip, SKShaderTileMode.Repeat, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));
        using var paint = new SKPaint { IsAntialias = true, Shader = shader };
        using var mesh = SKVertices.CreateCopy(SKVertexMode.Triangles, positions, textures, colors: null);
        if (o.Clip is null)
        {
            canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
            return;
        }
        using var clip = new SKPath();
        o.Clip.Transform(SKMatrix.CreateScale(cellSize, cellSize), clip);
        canvas.Save();
        canvas.ClipPath(clip, SKClipOperation.Intersect, antialias: true);
        canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
        canvas.Restore();
    }

    /// <summary>
    /// A área da rocha mais uma beirada de chão de <paramref name="band"/> células: onde uma faixa de um
    /// lado só pode ser pintada. Em células, como o chão.
    /// </summary>
    public static SKPath RockAndBand(SKPath floor, double band = 0.18)
    {
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)(2 * band) };
        using var edge = pen.GetFillPath(floor) ?? new SKPath();
        var inner = floor.Op(edge, SKPathOp.Difference) ?? new SKPath(floor);
        // Preenchimento invertido: tudo o que não é o miolo do chão.
        inner.FillType = inner.FillType is SKPathFillType.Winding or SKPathFillType.InverseWinding
            ? SKPathFillType.InverseWinding
            : SKPathFillType.InverseEvenOdd;
        return inner;
    }

    private static readonly ConditionalWeakTable<SKImage, StrongBox<(int, int)>> Rows = [];

    /// <summary>As linhas da imagem que têm algo para ver (a última não incluída), com uma de folga.</summary>
    internal static (int First, int End) ContentRows(SKImage strip)
    {
        if (Rows.TryGetValue(strip, out var cached)) return cached.Value;

        using var bitmap = SKBitmap.FromImage(strip);
        var pixels = bitmap.Pixels;
        int first = -1, last = -1;
        for (var i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].Alpha <= 8) continue;
            var y = i / bitmap.Width;
            if (first < 0) first = y;
            last = y;
            i = (y + 1) * bitmap.Width - 1; // o resto da linha não muda nada
        }
        var rows = first < 0 ? (0, strip.Height) : (Math.Max(0, first - 1), Math.Min(strip.Height, last + 2));
        Rows.AddOrUpdate(strip, new StrongBox<(int, int)>(rows));
        return rows;
    }

    /// <summary>
    /// Os triângulos da faixa e as posições deles na imagem. Cada trecho recebe a textura projetada
    /// na própria direção, então as quinas não entortam as pedras, e a textura segue pelo
    /// comprimento, sem recomeçar a cada trecho.
    /// </summary>
    /// <param name="contour">Contorno fechado, em pixels.</param>
    /// <param name="period">Largura da imagem, que se repete.</param>
    /// <param name="anchorRow">A linha da imagem que fica sobre o contorno.</param>
    /// <param name="topRow">A primeira linha coberta, do lado <see cref="Vec2.Perp"/> de cada trecho.</param>
    /// <param name="bottomRow">A última linha coberta, do outro lado.</param>
    internal static (SKPoint[] Positions, SKPoint[] Textures) Mesh(
        IReadOnlyList<Vec2> contour, double period, double anchorRow, double topRow, double bottomRow,
        double topMiter = MiterLimit, double bottomMiter = MiterLimit)
    {
        var points = Distinct(contour);
        var count = points.Count;
        if (count < 3) return ([], []);

        var top = Side(points, anchorRow - topRow, 1, topMiter);
        var bottom = Side(points, bottomRow - anchorRow, -1, bottomMiter);

        // Se der para repetir a imagem um número inteiro de vezes esticando pouco, não há emenda.
        var total = Geo.Perimeter(points);
        var stretch = Math.Max(1, Math.Round(total / period)) * period / total;
        if (Math.Abs(stretch - 1) > SeamStretch) stretch = 1;

        var positions = new List<SKPoint>(count * 6);
        var textures = new List<SKPoint>(count * 6);
        var along = 0.0;
        for (var i = 0; i < count; i++)
        {
            var direction = Direction(points, i);
            var start = points[i];
            var end = points[(i + 1) % count];
            var offset = along;
            void Corners(ReadOnlySpan<(Vec2 At, double V)> corners)
            {
                foreach (var (at, v) in corners)
                {
                    positions.Add(at.ToSKPoint());
                    textures.Add(new SKPoint((float)((offset + (at - start).Dot(direction)) * stretch), (float)v));
                }
            }

            if (ThroughPoint(top.Start[i], bottom.Start[i], start) && ThroughPoint(top.End[i], bottom.End[i], end))
            {
                // As duas pontas passam pelo vértice: um quadrilátero só.
                Corners(
                [
                    (top.Start[i], topRow), (top.End[i], topRow), (bottom.End[i], bottomRow),
                    (top.Start[i], topRow), (bottom.End[i], bottomRow), (bottom.Start[i], bottomRow),
                ]);
            }
            else
            {
                // Os lados acabam de jeitos diferentes: duas metades presas à linha do contorno.
                Corners(
                [
                    (start, anchorRow), (top.Start[i], topRow), (top.End[i], topRow),
                    (start, anchorRow), (top.End[i], topRow), (end, anchorRow),
                    (start, anchorRow), (end, anchorRow), (bottom.End[i], bottomRow),
                    (start, anchorRow), (bottom.End[i], bottomRow), (bottom.Start[i], bottomRow),
                ]);
            }
            along += Vec2.Distance(start, end);
        }

        // Nas pontas cortadas, um triângulo entre os cortes dos dois trechos fecha a ponta.
        along = 0;
        for (var j = 0; j < count; j++)
        {
            Cap(j, top, topRow, along);
            Cap(j, bottom, bottomRow, along);
            along += Vec2.Distance(points[j], points[(j + 1) % count]);
        }
        return (positions.ToArray(), textures.ToArray());

        void Cap(int j, in SideEdges side, double row, double at)
        {
            if (!side.Cut[j]) return;
            var before = (j + count - 1) % count;
            Vec2 corner = points[j], arriving = side.End[before], leaving = side.Start[j];
            // A textura segue de cada trecho para dentro do triângulo, sem emenda com nenhum dos dois.
            positions.Add(corner.ToSKPoint());
            textures.Add(new SKPoint((float)(at * stretch), (float)anchorRow));
            positions.Add(arriving.ToSKPoint());
            textures.Add(new SKPoint((float)((at + (arriving - corner).Dot(Direction(points, before))) * stretch), (float)row));
            positions.Add(leaving.ToSKPoint());
            textures.Add(new SKPoint((float)((at + (leaving - corner).Dot(Direction(points, j))) * stretch), (float)row));
        }
    }

    /// <summary>Se a reta de uma ponta de a até b passa pelo vértice, entre os dois.</summary>
    private static bool ThroughPoint(Vec2 a, Vec2 b, Vec2 vertex)
    {
        Vec2 u = a - vertex, v = b - vertex;
        return u.Dot(v) <= 1e-6 && Math.Abs(u.Cross(v)) <= 1e-6 * Math.Max(1, u.Length * v.Length);
    }

    private static List<Vec2> Distinct(IReadOnlyList<Vec2> contour)
    {
        var points = new List<Vec2>(contour.Count);
        foreach (var p in contour)
            if (points.Count == 0 || Vec2.Distance(points[^1], p) > 0.01) points.Add(p);
        if (points.Count > 1 && Vec2.Distance(points[0], points[^1]) <= 0.01) points.RemoveAt(points.Count - 1);
        return points;
    }

    private static Vec2 Direction(IReadOnlyList<Vec2> points, int i)
    {
        var count = points.Count;
        var from = points[((i % count) + count) % count];
        return (points[((i + 1) % count + count) % count] - from).Unit;
    }

    /// <summary>Os quatro cantos do pedaço de faixa de um trecho, do começo ao fim dele.</summary>
    internal readonly record struct Quad(Vec2 StartTop, Vec2 EndTop, Vec2 StartBottom, Vec2 EndBottom);

    /// <summary>
    /// A faixa trecho a trecho: a borda de cima do lado <see cref="Vec2.Perp"/> e a de baixo do outro,
    /// em meia-esquadria. Nenhuma borda anda para trás, então nenhum pedaço se dobra sobre si, e a
    /// largura nunca afina.
    /// </summary>
    internal static Quad[] Quads(IReadOnlyList<Vec2> points, double topWidth, double bottomWidth)
    {
        var top = Side(points, topWidth, 1, MiterLimit);
        var bottom = Side(points, bottomWidth, -1, MiterLimit);
        return Enumerable.Range(0, points.Count)
            .Select(i => new Quad(top.Start[i], top.End[i], bottom.Start[i], bottom.End[i]))
            .ToArray();
    }

    /// <summary>Uma borda da faixa, trecho a trecho.</summary>
    /// <param name="Cut">Os vértices em que a ponta de fora é cortada reta.</param>
    private readonly record struct SideEdges(Vec2[] Start, Vec2[] End, bool[] Cut);

    /// <summary>
    /// A borda afastada <paramref name="width"/> para o lado Perp (<paramref name="sign"/> 1) ou para o
    /// outro (-1). Numa quina, o lado de dentro se encontra onde as duas bordas se cruzam; se esse ponto
    /// passa de um dos dois trechos (um trecho curto), os dois terminam retos e se sobrepõem, sem buraco.
    /// Do lado de fora, as bordas se encontram na ponta; se ela passa de <paramref name="miterLimit"/>
    /// larguras, é cortada reta ali, e as bordas dos trechos continuam onde estavam: a parede nunca afina.
    /// </summary>
    private static SideEdges Side(IReadOnlyList<Vec2> points, double width, int sign, double miterLimit)
    {
        var count = points.Count;
        var arriving = new Vec2?[count]; // onde acaba a borda do trecho que chega no vértice
        var leaving = new Vec2?[count];  // onde começa a do trecho que sai dele
        var inner = new bool[count];
        var cut = new bool[count];
        for (var j = 0; j < count; j++)
        {
            Vec2 into = Direction(points, j - 1), outOf = Direction(points, j);
            Vec2 from = into.Perp * sign, to = outOf.Perp * sign;
            var cosine = from.Dot(to);
            inner[j] = into.Cross(outOf) * sign > 0;
            Vec2? miter = 1 + cosine < 1e-6 ? null : points[j] + (from + to) * (width / (1 + cosine));
            // A razão entre a ponta e a largura é 1 / cos(metade da virada).
            if (!inner[j] && width > 0 && (miter is null || 2 / (1 + cosine) > miterLimit * miterLimit))
            {
                cut[j] = true;
                // O corte é atravessado na bissetriz (numa volta completa, ela aponta para a frente).
                var axis = (from + to).Length > 1e-6 ? (from + to).Unit : into;
                arriving[j] = points[j] + from * width + into * Reach(from, into, axis);
                leaving[j] = points[j] + to * width - outOf * Reach(to, -outOf, axis);
                continue;
            }
            (arriving[j], leaving[j]) = (miter, miter);

            double Reach(Vec2 normal, Vec2 direction, Vec2 axis) =>
                Math.Max(0, width * (miterLimit - normal.Dot(axis)) / Math.Max(1e-6, direction.Dot(axis)));
        }

        // O encontro de dentro precisa caber nos dois trechos: se um terminasse nele e o outro não, ficaria
        // um buraco entre os dois.
        for (var j = 0; j < count; j++)
        {
            if (!inner[j] || arriving[j] is not { } point) continue;
            var before = (j + count - 1) % count;
            if ((point - points[before]).Dot(Direction(points, before)) < -1e-9 ||
                (point - points[j]).Dot(Direction(points, j)) > Vec2.Distance(points[j], points[(j + 1) % count]) + 1e-9)
                (arriving[j], leaving[j]) = (null, null);
        }

        var start = new Vec2[count];
        var end = new Vec2[count];
        bool Place(int i)
        {
            var next = (i + 1) % count;
            var normal = Direction(points, i).Perp * (sign * width);
            (start[i], end[i]) = (leaving[i] ?? points[i] + normal, arriving[next] ?? points[next] + normal);
            return (end[i] - start[i]).Dot(Direction(points, i)) >= -1e-9;
        }

        // Os dois encontros de um trecho também não podem se cruzar. Cada volta só desfaz encontros.
        for (var changed = true; changed;)
        {
            changed = false;
            for (var i = 0; i < count; i++)
            {
                if (Place(i)) continue;
                var drop = inner[i] && leaving[i] is not null ? i : (i + 1) % count;
                if (!inner[drop] || arriving[drop] is null) continue;
                (arriving[drop], leaving[drop]) = (null, null);
                changed = true;
            }
        }
        for (var i = 0; i < count; i++) Place(i);
        return new SideEdges(start, end, cut);
    }

    /// <summary>Vira o contorno, se preciso, para a borda escolhida da faixa ficar do lado do chão.</summary>
    /// <param name="contour">Em células, como <paramref name="isFloor"/>.</param>
    internal static IReadOnlyList<SKPoint> Orient(
        IReadOnlyList<SKPoint> contour, Func<SKPoint, bool> isFloor, StripEdge floorEdge)
    {
        // Olha o chão dos dois lados das maiores arestas, pesando pelo comprimento.
        var edges = Enumerable.Range(0, contour.Count)
            .Select(i => (A: (Vec2)contour[i], B: (Vec2)contour[(i + 1) % contour.Count]))
            .OrderByDescending(e => Vec2.DistanceSquared(e.A, e.B))
            .Take(8);
        var vote = 0.0;
        foreach (var (a, b) in edges)
        {
            var middle = Vec2.Lerp(a, b, 0.5);
            var side = (b - a).Unit.Perp * FloorProbe;
            var length = Vec2.Distance(a, b);
            if (isFloor((middle + side).ToSKPoint())) vote += length;
            if (isFloor((middle - side).ToSKPoint())) vote -= length;
        }

        // A borda de cima da imagem vai para o lado Perp.
        var floorOnTop = vote > 0;
        return vote == 0 || floorOnTop == (floorEdge == StripEdge.Top) ? contour : contour.Reverse().ToList();
    }
}
