namespace InkDungeon.Core;

/// <summary>Os hexágonos de bico para cima, com um quadrado de um lado chato ao outro.</summary>
public static class HexGridShape
{
    private static readonly double Radius = 1 / Math.Sqrt(3); // do meio ao bico
    private static readonly double RowHeight = Radius * 1.5;

    /// <summary>Os cantos de cada hexágono que encosta num papel desse tamanho, em quadrados.</summary>
    public static IEnumerable<StrokePoint[]> Cells(int width, int height)
    {
        for (var row = 0; row * RowHeight - Radius < height; row++)
        for (var column = 0; column + (row % 2) * 0.5 - 0.5 < width; column++)
        {
            var (x, y) = (column + (row % 2) * 0.5, row * RowHeight);
            yield return
            [
                new(x, y - Radius), new(x + 0.5, y - Radius / 2), new(x + 0.5, y + Radius / 2),
                new(x, y + Radius), new(x - 0.5, y + Radius / 2), new(x - 0.5, y - Radius / 2),
            ];
        }
    }
}
