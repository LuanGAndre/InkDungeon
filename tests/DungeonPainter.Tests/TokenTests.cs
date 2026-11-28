using System.IO.Compression;
using DungeonPainter.Core;

namespace DungeonPainter.Tests;

public class TokenNameParserTests
{
    [Theory]
    [InlineData("Creatures/Dragon/5e_Red_Dragon/Wyrmling_Red_Dragon_A1_Medium_Scale300_Dragon_01.png",
        "Wyrmling Red Dragon", CreatureSize.Medium, 300, 1)]
    [InlineData("Creatures/Undead/Ghoul_A1_Medium_Undead_01.png", "Ghoul", CreatureSize.Medium, 100, 1)]
    [InlineData("Creatures/Fey/Redcap_A1_Small_Fey_01.png", "Redcap", CreatureSize.Small, 100, 1)]
    [InlineData("Creatures/Beast/Birds/Parrot_A1_Tiny_Beast_01.png", "Parrot", CreatureSize.Tiny, 100, 1)]
    [InlineData("Creatures/Monstrosity/Hook_Monster_A1_Large_Scale200_Monstrosity_01.png",
        "Hook Monster", CreatureSize.Large, 200, 2)]
    [InlineData("Creatures/Giant/Frost_Giant_Dragon_Hunter_A1_Huge_Scale133_Giant_01.png",
        "Frost Giant Dragon Hunter", CreatureSize.Huge, 133, 3)]
    // Sem palavra de tamanho: Medium.
    [InlineData("Adversaries/Goblinoids/Goblin_Fighter_F1_Sword_01.png", "Goblin Fighter", CreatureSize.Medium, 100, 1)]
    // "Scale" sem número faz parte do nome.
    [InlineData("Adversaries/Kobolds/Kobold_Scale_Sorcerer_A1_Magic_Scale300_Dragon_01.png",
        "Kobold Scale Sorcerer", CreatureSize.Medium, 300, 1)]
    // A biblioteca tem um "scale200" em minúsculas.
    [InlineData("Adversaries/Hellfire/Hellfire_Corrupted_Angel_A1_Unarmed_Large_scale200_Fiend_01.png",
        "Hellfire Corrupted Angel", CreatureSize.Large, 200, 2)]
    // Variação no formato "001A" e letra solta antes dela.
    [InlineData("NPCs/Commoners/Elves/Children/Elf_Commoner_C_001A_01.png", "Elf Commoner", CreatureSize.Medium, 100, 1)]
    [InlineData("NPCs/Workers/Miner_Human_A_B1_01.png", "Miner Human", CreatureSize.Medium, 100, 1)]
    [InlineData("Adventurers/!Core_Adventurers/!Core_Monk_A1_Quarterstaff_01.png", "Monk", CreatureSize.Medium, 100, 1)]
    [InlineData("Creatures/Elemental/Boul-Duhr_A1_Medium_Scale300_Elemental_01.png",
        "Boul-Duhr", CreatureSize.Medium, 300, 1)]
    // "Smallfolk" não é a palavra de tamanho "Small".
    [InlineData("Adventurers/Smallfolk/Smallfolk_Ranger_A2_Crossbow_01.png", "Smallfolk Ranger", CreatureSize.Medium, 100, 1)]
    // Gargantuanos terminam em NxM; um deles não tem código de variação.
    [InlineData("Creatures/Monstrosity/Cloud_Ray_A1_Gargantuan_Monstrosity_20x33_01.png",
        "Cloud Ray", CreatureSize.Gargantuan, 100, 4)]
    [InlineData("Creatures/Dragon/5e_Silver_Dragon/Ancient_Silver_Dragon_Gargantuan_Dragon_36x33_01.png",
        "Ancient Silver Dragon", CreatureSize.Gargantuan, 100, 4)]
    public void LeNomeTamanhoEEscala(string path, string name, CreatureSize size, int scale, int footprint)
    {
        var token = TokenNameParser.Parse(path);

        Assert.Equal(name, token.DisplayName);
        Assert.Equal(size, token.Size);
        Assert.Equal(scale, token.ScalePercent);
        Assert.Equal(footprint, token.Footprint);
    }

    [Fact]
    public void SeparaAPastaDoArquivo()
    {
        var token = TokenNameParser.Parse(@"Adversaries\Undead\Skeletons\Skeleton_A2_Unarmed_Undead_01.png");

        Assert.Equal("Adversaries/Undead/Skeletons", token.GroupPath);
        Assert.Equal("Adversaries", token.Category);
        Assert.Equal("Adversaries/Undead/Skeletons/Skeleton_A2_Unarmed_Undead_01.png", token.RelativePath);
    }
}

public class TokenPoolTests
{
    private static readonly TokenInfo[] Library = new[]
    {
        "Adversaries/Undead/Skeletons/Skeleton_A1_Sword_01.png",
        "Adversaries/Goblinoids/Bugbears/Bugbear_A1_Mace_01.png",
        "Creatures/Undead/Ghoul_A1_Medium_Undead_01.png",
        "Creatures/Undead/Dragon_Skeleton_A1_Gargantuan_Undead_16x21_01.png",
        "Creatures/Mounts/Mount_Warhorse_A2_Large_Scale125_Beast_01.png",
        "Creatures/Aberration/Fishfolk_Underwater_A4_Medium_Aberration_01.png",
        "Creatures/Fiend/Imp_A1_Tiny_Fiend_01.png",
        "Adventurers/Elves/Elf_Wizard_A1_Staff_01.png",
        "NPCs/Workers/Worker_Human_F_A1_01.png",
    }.Select(TokenNameParser.Parse).ToArray();

    private static IEnumerable<string> Names(params string[] themes) =>
        TokenPool.Select(Library, themes).Select(t => t.DisplayName);

    [Fact]
    public void PadraoUsaAdversariosECriaturasSemGargantuanosMontariasESubaquaticos()
    {
        Assert.Equal(new[] { "Skeleton", "Bugbear", "Ghoul", "Imp" }, Names());
    }

    [Fact]
    public void TemasSomamEIgnoramMaiusculas()
    {
        Assert.Equal(new[] { "Skeleton", "Bugbear", "Ghoul" }, Names("undead", "Goblinoids"));
    }

    [Fact]
    public void TemaProcuraNaPastaENaoNoNomeDoArquivo()
    {
        Assert.Empty(Names("Ghoul"));
        Assert.Equal(new[] { "Skeleton" }, Names("Undead/Skeletons"));
    }

    [Fact]
    public void CategoriaDeForaSoEntraQuandoCitada()
    {
        Assert.Empty(Names("Elves"));
        Assert.Equal(new[] { "Elf Wizard" }, Names("Adventurers/Elves"));
        Assert.Equal(new[] { "Worker Human" }, Names("NPCs"));
        Assert.Equal(new[] { "Mount Warhorse" }, Names("Mounts"));
    }

    [Fact]
    public void GargantuanosESubaquaticosNuncaEntram()
    {
        Assert.Equal(new[] { "Skeleton", "Ghoul" }, Names("Undead"));
        Assert.Empty(Names("Aberration"));
    }

    [Fact]
    public void ApontaTemasQueNaoTrazemNada()
    {
        var themes = TokenPool.ParseThemes(" Undead , Dinossauros,, ");

        Assert.Equal(new[] { "Undead", "Dinossauros" }, themes);
        Assert.Equal(new[] { "Dinossauros" }, TokenPool.UnmatchedThemes(Library, themes));
    }
}

public sealed class TokenLibraryTests : IDisposable
{
    // Arquivos falsos: os testes nunca usam arte da Forgotten Adventures.
    private static readonly string[] Files =
    [
        "FA_Tokens/Creatures/Undead/Ghoul_A1_Medium_Undead_01.png",
        "FA_Tokens/Adversaries/Orcs/Orc_A1_Axe_01.png",
        "FA_Tokens/Copyright.url",
        "__MACOSX/FA_Tokens/Adversaries/Orcs/._Orc_A1_Axe_01.png",
    ];

    private readonly string _root = Directory.CreateTempSubdirectory("masmorra-testes-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ZipEPastaDaoOMesmoIndice()
    {
        var zipPath = Path.Combine(_root, "tokens.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var file in Files)
            {
                using var stream = zip.CreateEntry(file).Open();
                stream.Write(System.Text.Encoding.UTF8.GetBytes(file));
            }
        }

        var folder = Path.Combine(_root, "extraido");
        foreach (var file in Files)
        {
            var target = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, file);
        }

        using var fromZip = TokenLibrary.Open(zipPath);
        using var fromFolder = TokenLibrary.Open(folder);
        using var fromInnerFolder = TokenLibrary.Open(Path.Combine(folder, "FA_Tokens"));

        string[] expected =
        [
            "Adversaries/Orcs/Orc_A1_Axe_01.png",
            "Creatures/Undead/Ghoul_A1_Medium_Undead_01.png",
        ];
        Assert.Equal(expected, fromZip.Tokens.Select(t => t.RelativePath));
        Assert.Equal(expected, fromFolder.Tokens.Select(t => t.RelativePath));
        Assert.Equal(expected, fromInnerFolder.Tokens.Select(t => t.RelativePath));

        Assert.Equal(Files[1], System.Text.Encoding.UTF8.GetString(fromZip.ReadImage(fromZip.Tokens[0])));
        Assert.Equal(Files[1], System.Text.Encoding.UTF8.GetString(fromFolder.ReadImage(fromFolder.Tokens[0])));
    }

    [Fact]
    public void BibliotecaEmWebpUsaTokensWebpEIgnoraMiniaturas()
    {
        foreach (var file in new[]
                 {
                     "FA Library/tokens/webp/Creatures/Undead/Ghoul_A1_Medium_Undead_01.webp",
                     "FA Library/tokens/.thumbnails/Creatures/Undead/Lich_A1_Medium_Undead_01.webp",
                     "FA Library/assets/webp/Creatures/Estatua_A1_1x1.webp",
                 })
        {
            var target = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, file);
        }

        using var library = TokenLibrary.Open(_root);

        var token = Assert.Single(library.Tokens);
        Assert.Equal("Ghoul", token.DisplayName);
        Assert.Equal("Creatures/Undead", token.GroupPath);
    }

    [Fact]
    public void CaminhoErradoOuSemTokensTemMensagemClara()
    {
        Assert.Throws<FileNotFoundException>(() => TokenLibrary.Open(Path.Combine(_root, "nao-existe.zip")));
        Assert.Throws<InvalidDataException>(() => TokenLibrary.Open(_root));
    }
}
