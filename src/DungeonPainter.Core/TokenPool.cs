namespace DungeonPainter.Core;

/// <summary>Escolhe quais tokens podem aparecer nos encontros.</summary>
/// <remarks>
/// O padrão é Adversaries + Creatures, sem montarias. Um tema que cite a pasta ("NPCs",
/// "Adventurers/Elves", "Mounts") libera o que estava de fora. Gargantuanos e criaturas
/// subaquáticas nunca entram.
/// </remarks>
public static class TokenPool
{
    private static readonly string[] DefaultCategories = ["Adversaries", "Creatures"];
    private const string Mounts = "Mounts";

    /// <summary>Quebra uma lista como "Undead,Goblinoids" em temas.</summary>
    public static IReadOnlyList<string> ParseThemes(string list) =>
        list.Replace('\\', '/').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <param name="themes">Trechos procurados na pasta do token, sem diferenciar maiúsculas. Vazio = padrão.</param>
    public static IReadOnlyList<TokenInfo> Select(IEnumerable<TokenInfo> tokens, IReadOnlyList<string>? themes = null)
    {
        var all = themes is null || themes.Count == 0;
        return tokens
            .Where(t => all ? IsDefault(t) && IsUsable(t) : themes!.Any(theme => Matches(t, theme)))
            .ToList();
    }

    /// <summary>Temas que não trazem nenhum token, em geral por erro de digitação.</summary>
    public static IReadOnlyList<string> UnmatchedThemes(IReadOnlyList<TokenInfo> tokens, IReadOnlyList<string> themes) =>
        themes.Where(theme => !tokens.Any(t => Matches(t, theme))).ToList();

    private static bool Matches(TokenInfo token, string theme)
    {
        if (!IsUsable(token) || !token.GroupPath.Contains(theme, StringComparison.OrdinalIgnoreCase))
            return false;
        if (IsDefault(token)) return true;

        // Fora do padrão, só entra se o tema citar a pasta que ficou de fora.
        var segments = theme.Split('/');
        if (!DefaultCategories.Contains(token.Category, StringComparer.OrdinalIgnoreCase))
            return segments.Contains(token.Category, StringComparer.OrdinalIgnoreCase);
        return segments.Contains(Mounts, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsUsable(TokenInfo token) =>
        token.Size != CreatureSize.Gargantuan &&
        !token.RelativePath.Contains("Underwater", StringComparison.OrdinalIgnoreCase);

    private static bool IsDefault(TokenInfo token) =>
        DefaultCategories.Contains(token.Category, StringComparer.OrdinalIgnoreCase) &&
        !token.GroupPath.Split('/').Contains(Mounts, StringComparer.OrdinalIgnoreCase);
}
