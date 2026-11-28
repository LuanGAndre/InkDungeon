using DungeonPainter.App;

namespace DungeonPainter.Tests;

public sealed class RenameTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dungeon-nome-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void APastaDoNomeAntigoEhCopiadaUmaVezSemSerApagada()
    {
        var old = Path.Combine(_root, "Masmorra");
        Directory.CreateDirectory(Path.Combine(old, "anteriores"));
        File.WriteAllText(Path.Combine(old, "settings.json"), "opções");
        File.WriteAllText(Path.Combine(old, "anteriores", "copia.json"), "cópia");
        var next = Path.Combine(_root, "DungeonPainter");

        AppSettings.CopyOnce(old, next);

        Assert.Equal("opções", File.ReadAllText(Path.Combine(next, "settings.json")));
        Assert.Equal("cópia", File.ReadAllText(Path.Combine(next, "anteriores", "copia.json")));
        Assert.True(File.Exists(Path.Combine(old, "settings.json")));

        File.WriteAllText(Path.Combine(old, "settings.json"), "mudou depois");
        AppSettings.CopyOnce(old, next); // a pasta nova já existe: nada é trocado
        Assert.Equal("opções", File.ReadAllText(Path.Combine(next, "settings.json")));
    }
}