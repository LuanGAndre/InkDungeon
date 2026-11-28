using System.Globalization;
using System.Text.RegularExpressions;

namespace DungeonPainter.Core;

/// <summary>
/// Lê os metadados que a Forgotten Adventures põe no nome do arquivo, como em
/// "Wyrmling_Red_Dragon_A1_Medium_Scale300_Dragon_01.png".
/// </summary>
public static partial class TokenNameParser
{
    /// <summary>A biblioteca é distribuída em PNG ou em WebP.</summary>
    internal static readonly string[] ImageExtensions = [".png", ".webp"];

    /// <summary>Código da variação, que encerra o nome da criatura: "A1", "F12" ou "001A".</summary>
    [GeneratedRegex(@"^([A-Z]\d+|\d{3}[A-Z])$")]
    private static partial Regex VariantCode();

    /// <summary>"Scale" sozinho pode ser parte do nome (Kobold_Scale_Sorcerer); só conta com número.</summary>
    [GeneratedRegex(@"^scale(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScaleTag();

    /// <summary>Dimensões dos gargantuanos ("20x33") ou o número final ("01").</summary>
    [GeneratedRegex(@"^\d+(x\d+)?$")]
    private static partial Regex Numbers();

    public static TokenInfo Parse(string relativePath)
    {
        var path = relativePath.Replace('\\', '/').Trim('/');
        var slash = path.LastIndexOf('/');
        var group = slash < 0 ? "" : path[..slash];
        var fileName = path[(slash + 1)..];
        var stem = ImageExtensions.FirstOrDefault(e => fileName.EndsWith(e, StringComparison.OrdinalIgnoreCase))
            is { } extension ? fileName[..^extension.Length] : fileName;
        var words = stem.Split('_', StringSplitOptions.RemoveEmptyEntries);

        var size = CreatureSize.Medium; // sem palavra de tamanho = Medium
        var scale = 100;
        foreach (var word in words)
        {
            if (TryParseSize(word, out var parsed)) size = parsed;
            else if (ScaleTag().Match(word) is { Success: true } match &&
                     int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var percent))
                scale = percent;
        }

        return new TokenInfo(path, DisplayName(words, stem), group, size, scale);
    }

    private static bool TryParseSize(string word, out CreatureSize size)
    {
        foreach (var candidate in Enum.GetValues<CreatureSize>())
        {
            if (word.Equals(candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                size = candidate;
                return true;
            }
        }
        size = default;
        return false;
    }

    private static string DisplayName(string[] words, string stem)
    {
        // O nome vai até o código da variação. Sem código, vai até o primeiro metadado.
        var end = Array.FindIndex(words, w => VariantCode().IsMatch(w));
        if (end < 0)
            end = Array.FindIndex(words, w => TryParseSize(w, out _) || ScaleTag().IsMatch(w) || Numbers().IsMatch(w));
        if (end < 0) end = words.Length;

        // "!Core_" só serve para ordenar as pastas.
        var start = end > 1 && words[0] == "!Core" ? 1 : 0;

        // Letras soltas no fim indicam sexo ou série: "Elf_Commoner_F_001A".
        while (end - start > 1 && words[end - 1].Length == 1 && char.IsAsciiLetterUpper(words[end - 1][0]))
            end--;

        return end > start ? string.Join(' ', words[start..end]) : stem;
    }
}
