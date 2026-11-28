namespace DungeonPainter.Core;

/// <summary>Tudo que define um mapa pronto. Caminhos nulos deixam a respectiva arte de fora.</summary>
public sealed record MapRequest
{
    public int Seed { get; init; }
    public GeneratorOptions Options { get; init; } = new();

    /// <summary>Zip ou pasta dos tokens. Sem ele não há criaturas.</summary>
    public string? TokensPath { get; init; }
    public string Themes { get; init; } = "";
    public EncounterOptions Encounters { get; init; } = new();

    /// <summary>JSON do tileset. Sem ele o terreno é desenhado em cores chapadas.</summary>
    public string? TilesetPath { get; init; }

    /// <summary>Tileset já montado; tem prioridade sobre <see cref="TilesetPath"/>.</summary>
    public Tileset? Tileset { get; init; }

    /// <summary>Null = 64 com alguma arte, 32 sem.</summary>
    public int? CellSize { get; init; }
}

/// <param name="Png">A imagem pronta, em memória; quem chama decide se e onde gravar.</param>
public sealed record MapResult(
    byte[] Png, Dungeon Dungeon, IReadOnlyList<Encounter> Encounters, int CellSize,
    IReadOnlyList<string> Warnings);

/// <summary>Gera a masmorra, povoa as salas e desenha o PNG, sem gravar nada.</summary>
public static class MapBuilder
{
    /// <summary>Limite de pixels da imagem; acima disso a prévia gastaria memória demais.</summary>
    public const long MaxPixels = 100_000_000;

    public static MapResult Build(MapRequest request)
    {
        var hasArt = request.TokensPath is not null || request.TilesetPath is not null || request.Tileset is not null;
        var cellSize = request.CellSize
            ?? (hasArt ? PngRenderer.DefaultTokenCellSize : PngRenderer.DefaultCellSize);
        var pixels = (long)request.Options.Width * cellSize * request.Options.Height * cellSize;
        if (pixels > MaxPixels)
            throw new ArgumentException(
                $"A imagem teria {pixels / 1_000_000} megapixels (o limite é {MaxPixels / 1_000_000}). " +
                "Diminua o mapa ou os pixels por célula.");

        var warnings = new List<string>();
        var dungeon = DungeonGenerator.Generate(request.Seed, request.Options);

        var tileset = request.Tileset
            ?? (request.TilesetPath is null ? null : Core.Tileset.Load(request.TilesetPath));
        warnings.AddRange((tileset?.MissingFiles ?? []).Select(f => $"Arte não encontrada, usando cor chapada: {f}"));

        using var library = request.TokensPath is null ? null : TokenLibrary.Open(request.TokensPath);
        IReadOnlyList<Encounter> encounters = [];
        if (library is not null)
        {
            var themes = TokenPool.ParseThemes(request.Themes);
            var pool = TokenPool.Select(library.Tokens, themes);
            if (pool.Count == 0)
                throw new ArgumentException($"Nenhum token disponível para os temas \"{request.Themes}\".");

            warnings.AddRange(TokenPool.UnmatchedThemes(library.Tokens, themes)
                .Select(theme => $"Nenhum token no tema \"{theme}\"."));
            encounters = EncounterGenerator.Generate(dungeon, pool, request.Encounters);
        }

        using var png = new MemoryStream();
        PngRenderer.Save(
            dungeon, png, cellSize,
            encounters.SelectMany(e => e.Creatures).ToList(), library, tileset);

        return new MapResult(png.ToArray(), dungeon, encounters, cellSize, warnings);
    }
}
