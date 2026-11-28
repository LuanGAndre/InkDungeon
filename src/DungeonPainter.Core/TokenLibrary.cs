using System.IO.Compression;

namespace DungeonPainter.Core;

/// <summary>De onde o desenhista tira a imagem de cada token.</summary>
public interface ITokenImageSource
{
    /// <summary>Conteúdo do arquivo de imagem do token.</summary>
    byte[] ReadImage(TokenInfo token);
}

/// <summary>
/// Índice dos tokens da Forgotten Adventures, lido direto do zip ou de uma pasta extraída.
/// As imagens só são lidas quando pedidas, e nada é copiado para o projeto.
/// </summary>
public sealed class TokenLibrary : ITokenImageSource, IDisposable
{
    private static readonly string[] Categories = ["Adventurers", "Adversaries", "Creatures", "NPCs"];

    private readonly ZipArchive? _zip;
    private readonly Dictionary<string, Func<Stream>> _files;

    private TokenLibrary(ZipArchive? zip, Dictionary<string, Func<Stream>> files)
    {
        _zip = zip;
        _files = files;

        // Ordem fixa: os encontros não podem depender de como o zip ou o disco listam os arquivos.
        Tokens = files.Keys.Order(StringComparer.Ordinal).Select(TokenNameParser.Parse).ToList();
    }

    /// <summary>Todos os tokens, ordenados pelo caminho.</summary>
    public IReadOnlyList<TokenInfo> Tokens { get; }

    /// <param name="path">O zip da biblioteca, ou a pasta onde ele foi extraído.</param>
    public static TokenLibrary Open(string path)
    {
        TokenLibrary library;
        if (Directory.Exists(path)) library = OpenFolder(path);
        else if (File.Exists(path)) library = OpenZip(path);
        else throw new FileNotFoundException($"Não achei o zip nem a pasta de tokens: {path}", path);

        if (library.Tokens.Count > 0) return library;

        library.Dispose();
        throw new InvalidDataException(
            $"Nenhum token encontrado em {path}. Aponte para o zip da biblioteca ou para a pasta " +
            $"que contém {string.Join(", ", Categories)}.");
    }

    private static TokenLibrary OpenZip(string path)
    {
        var zip = ZipFile.OpenRead(path);
        var files = new Dictionary<string, Func<Stream>>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            if (TryNormalize(entry.FullName, out var relative))
                files.TryAdd(relative, entry.Open);
        }
        return new TokenLibrary(zip, files);
    }

    private static TokenLibrary OpenFolder(string root)
    {
        // Na biblioteca completa, os tokens ficam em tokens/webp, ao lado de milhares de outros arquivos.
        string[] inside = [Path.Combine("FA Library", "tokens", "webp"), Path.Combine("tokens", "webp")];
        root = inside.Select(relative => Path.Combine(root, relative)).FirstOrDefault(Directory.Exists) ?? root;

        var search = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive,
        };

        var files = new Dictionary<string, Func<Stream>>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*", search).Order(StringComparer.Ordinal))
        {
            if (TryNormalize(Path.GetRelativePath(root, file), out var relative))
                files.TryAdd(relative, () => File.OpenRead(file));
        }
        return new TokenLibrary(null, files);
    }

    /// <summary>Corta tudo que vem antes da categoria, como a pasta "FA_Tokens/".</summary>
    private static bool TryNormalize(string path, out string relative)
    {
        relative = "";
        if (!TokenNameParser.ImageExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            return false;

        var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Arquivos "._nome" são metadados que o macOS põe dentro de zips.
        if (segments.Contains("__MACOSX") || segments[^1].StartsWith("._", StringComparison.Ordinal)) return false;
        if (segments.Contains(".thumbnails")) return false; // só miniaturas

        var first = Array.FindIndex(segments, s => Categories.Contains(s, StringComparer.OrdinalIgnoreCase));
        if (first < 0 || first == segments.Length - 1) return false;

        relative = string.Join('/', segments[first..]);
        return true;
    }

    public byte[] ReadImage(TokenInfo token)
    {
        if (!_files.TryGetValue(token.RelativePath, out var open))
            throw new ArgumentException($"Token fora desta biblioteca: {token.RelativePath}", nameof(token));

        using var source = open();
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }

    public void Dispose() => _zip?.Dispose();
}
