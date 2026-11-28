using DungeonPainter.Core;

namespace DungeonPainter.Tests;

public sealed class DotEnvTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-env-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void LeOArquivoDePastaAcimaSemTrocarOQueJaExiste()
    {
        File.WriteAllText(Path.Combine(_folder, ".env"),
            "# comentário\nMASMORRA_TESTE_NOVA=\"C:\\Pasta com espaço\"\nMASMORRA_TESTE_VELHA=outra\nsem-igual\n");
        Environment.SetEnvironmentVariable("MASMORRA_TESTE_VELHA", "a do sistema");
        var inner = Directory.CreateDirectory(Path.Combine(_folder, "bin", "Debug")).FullName;

        DotEnv.Load(inner);

        Assert.Equal("C:\\Pasta com espaço", Environment.GetEnvironmentVariable("MASMORRA_TESTE_NOVA"));
        Assert.Equal("a do sistema", Environment.GetEnvironmentVariable("MASMORRA_TESTE_VELHA"));
        Environment.SetEnvironmentVariable("MASMORRA_TESTE_NOVA", null);
        Environment.SetEnvironmentVariable("MASMORRA_TESTE_VELHA", null);
    }
}