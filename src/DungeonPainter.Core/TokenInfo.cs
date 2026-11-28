namespace DungeonPainter.Core;

public enum CreatureSize
{
    Tiny,
    Small,
    Medium,
    Large,
    Huge,
    Gargantuan,
}

/// <summary>Um token da biblioteca, descrito só pelo caminho do arquivo.</summary>
/// <param name="RelativePath">Caminho a partir da categoria, com "/" (ex.: "Creatures/Undead/Ghoul_A1_Medium_Undead_01.png").</param>
/// <param name="DisplayName">Nome para mostrar ao mestre (ex.: "Ghoul").</param>
/// <param name="GroupPath">Pasta do token (ex.: "Creatures/Undead"). É nela que os temas são procurados.</param>
/// <param name="ScalePercent">O ScaleNNN do nome: quanto a arte passa da área ocupada. 100 quando não há.</param>
public sealed record TokenInfo(
    string RelativePath,
    string DisplayName,
    string GroupPath,
    CreatureSize Size,
    int ScalePercent)
{
    /// <summary>
    /// Lado, em células, da área que a criatura ocupa. A arte desenhada pode ser maior.
    /// Os gargantuanos variam, mas ficam fora dos encontros; 4 é o mínimo deles.
    /// </summary>
    public int Footprint => Size switch
    {
        CreatureSize.Large => 2,
        CreatureSize.Huge => 3,
        CreatureSize.Gargantuan => 4,
        _ => 1,
    };

    /// <summary>Primeira pasta do caminho: Adventurers, Adversaries, Creatures ou NPCs.</summary>
    public string Category => GroupPath.Split('/')[0];
}
