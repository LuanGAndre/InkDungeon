using System.Globalization;

namespace InkDungeon.Core;

/// <summary>
/// O acervo: peças mapeadas por família (uma pasta da biblioteca e um porte), em Acervo.tsv. Lá só há nomes de
/// arquivo e a caixa do que se vê, nenhuma arte. Linhas: "G id título" é um grupo de pincéis; "P id nome grupo
/// apoio escala verde temas pasta" abre uma peça (apoio: s no chão, w na parede, c miudeza que não ocupa); as
/// outras são as imagens dela: "arquivo largura altura desvioX desvioY".
/// </summary>
internal static partial class DecorCatalog
{
    private sealed record AcervoData(
        List<DecorRole> Roles, List<PropGroup> Groups, ILookup<DecorTheme, string> Themes);

    private static AcervoData? _acervo; // sem inicializador: ById o lê durante a inicialização da classe

    private static AcervoData AcervoLoaded => _acervo ??= ReadAcervo("InkDungeon.Core.Acervo.tsv");

    private static AcervoData? _library;

    private static AcervoData LibraryLoaded => _library ??= ReadAcervo("InkDungeon.Core.Biblioteca.tsv");

    internal static IReadOnlyList<DecorRole> Acervo() => AcervoLoaded.Roles;

    /// <summary>
    /// O resto da biblioteca, um pincel por pasta, com o nome dela: só carimbo, fora do Mobiliar. Há pedaços de
    /// parede, efeitos e texturas, no tamanho natural (o que passa de 5 quadrados é reduzido).
    /// </summary>
    internal static IReadOnlyList<DecorRole> Library() => LibraryLoaded.Roles;

    internal static ILookup<DecorTheme, string> AcervoThemes => AcervoLoaded.Themes;

    private static AcervoData ReadAcervo(string resource)
    {
        using var stream = typeof(DecorCatalog).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Falta o recurso {resource}.");
        using var reader = new StreamReader(stream);
        var roles = new List<DecorRole>();
        var groups = new List<(string Id, string Name, List<PropBrush> Brushes)>();
        var themes = new List<(DecorTheme Theme, string Id)>();
        string[]? head = null;
        var art = new List<DecorArt>();
        // Miudeza solta pelo chão só combina onde a natureza (ou o descuido de séculos) espalha as coisas.
        DecorTheme[] looseThemes =
            [DecorTheme.Garden, DecorTheme.CaveLair, DecorTheme.FungalGrotto, DecorTheme.Ossuary];

        void Close()
        {
            if (head is null) return;
            var (id, name, kind) = (head[1], head[2], head[4]);
            var solid = kind != "c";
            roles.Add(new DecorRole
            {
                Id = id, Name = name, Shape = solid ? DecorShape.Rounded : DecorShape.Box, Solid = solid,
                Anchor = kind == "w" ? DecorAnchor.Wall : DecorAnchor.Free,
                Layer = solid ? PieceLayer.Object : PieceLayer.Clutter, Green = head[6] == "1",
                Parts = [new DecorPart(art.ToArray()) { Scale = Number(head[5]), Shadow = solid }],
            });
            groups.Single(g => g.Id == head[3]).Brushes.Add(new PropBrush(id, name));
            foreach (var theme in head[7].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<DecorTheme>))
                if (solid || looseThemes.Contains(theme)) themes.Add((theme, id));
            art.Clear();
        }

        while (reader.ReadLine() is { } line)
        {
            var field = line.Split('\t');
            if (field[0] == "G") groups.Add((field[1], field[2], []));
            else if (field[0] == "P")
            {
                Close();
                head = field;
            }
            else
                art.Add(new DecorArt(head![8] + field[0], Number(field[1]), Number(field[2]),
                    Number(field[3]), Number(field[4])));
        }
        Close();
        return new AcervoData(
            roles,
            groups.Where(g => g.Brushes.Count > 0).Select(g => new PropGroup(g.Id, g.Name, g.Brushes)).ToList(),
            themes.ToLookup(t => t.Theme, t => t.Id));
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
