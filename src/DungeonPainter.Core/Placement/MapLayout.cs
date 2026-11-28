namespace DungeonPainter.Core;

/// <summary>As peças de um desenho, na ordem de pintura, e as perguntas que o mouse faz sobre elas.</summary>
public sealed class MapLayout
{
    internal MapLayout(IEnumerable<Piece> pieces, IReadOnlyList<Exception> errors)
    {
        Pieces = pieces.Select((piece, i) => (piece, i))
            .OrderBy(t => t.piece.Layer)
            .ThenBy(t => t.i)
            .Select(t => t.piece)
            .ToList();
        Errors = errors;
    }

    public static MapLayout Empty { get; } = new([], []);

    /// <summary>De baixo para cima.</summary>
    public IReadOnlyList<Piece> Pieces { get; }

    /// <summary>Falhas de quem arruma as peças; no uso normal, vazio. Os testes exigem vazio.</summary>
    internal IReadOnlyList<Exception> Errors { get; }

    /// <summary>
    /// A peça de cima sob o ponto, como se vê: manda a camada em que cada parte é pintada (o ouro de um
    /// tesouro fica por baixo de uma armadilha em cima dele) e, na mesma camada, a peça posta depois.
    /// Primeiro quem cobre o ponto, depois quem passa perto.
    /// </summary>
    public Piece? PieceAt(Vec2 point, double tolerance = 0.12) =>
        TopAt(point, 0) ?? (tolerance > 0 ? TopAt(point, tolerance) : null);

    private Piece? TopAt(Vec2 point, double tolerance)
    {
        Piece? best = null;
        PieceLayer? top = null;
        for (var i = Pieces.Count - 1; i >= 0; i--)
        {
            var piece = Pieces[i];
            // Quem não pinta acima do que já se achou nem precisa ser conferido.
            if (best is not null && piece.PaintLayers[^1] <= top) continue;
            if (piece.TopLayerAt(point, tolerance) is not { } layer || layer <= top) continue;
            (best, top) = (piece, layer);
        }
        return best;
    }

    /// <summary>As peças que usam o objeto.</summary>
    public IEnumerable<Piece> PiecesOf(SketchItem item) =>
        Pieces.Where(p => p.Sources.Any(s => ReferenceEquals(s, item)));
}
