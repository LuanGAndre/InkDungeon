using System.Collections.Concurrent;
using SkiaSharp;

namespace InkDungeon.Core;

/// <summary>
/// A arte do próprio usuário usada como peça. O desenho guarda só o caminho do arquivo no computador dele (nada é
/// copiado); 200 pixels ocupam um quadrado, como na biblioteca.
/// </summary>
public static class CustomArt
{
    public const string Prefix = "minha:";

    /// <summary>O começo do caminho de catálogo que já é um arquivo do disco.</summary>
    internal const string FileMark = "*|";

    private const double PixelsPerSquare = 200;

    private static readonly string[] Extensions = [".png", ".webp", ".jpg", ".jpeg"];
    private static readonly ConcurrentDictionary<string, DecorRole> Known = new(StringComparer.OrdinalIgnoreCase);

    public static string IdOf(string file) => Prefix + file;

    public static string NameOf(string file) => Path.GetFileNameWithoutExtension(file);

    /// <summary>
    /// Se o arquivo pode virar peça: uma imagem num disco deste computador. Caminho de rede não vale, porque um
    /// desenho recebido de outra pessoa faria o programa falar com o servidor dela só de ser aberto.
    /// </summary>
    public static bool Accepts(string file) =>
        Path.IsPathFullyQualified(file) && !file.StartsWith(@"\\", StringComparison.Ordinal) &&
        !file.StartsWith("//", StringComparison.Ordinal) &&
        Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    internal static DecorRole? Role(string id)
    {
        var file = id[Prefix.Length..];
        if (!Accepts(file)) return null;
        if (Known.TryGetValue(id, out var known)) return known;

        double width = 1, height = 1;
        var found = false;
        if (File.Exists(file))
        {
            using var codec = SKCodec.Create(file);
            if (codec is not null)
            {
                (width, height) = (codec.Info.Width / PixelsPerSquare, codec.Info.Height / PixelsPerSquare);
                found = true;
            }
        }
        var role = new DecorRole
        {
            Id = id, Name = NameOf(file), Parts = [new DecorPart([new DecorArt(FileMark + file, width, height)])],
        };
        // Um arquivo que sumiu pode voltar: só o que foi lido fica guardado.
        if (found) Known[id] = role;
        return role;
    }
}
