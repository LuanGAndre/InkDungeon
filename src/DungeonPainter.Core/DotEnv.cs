namespace DungeonPainter.Core;

/// <summary>O arquivo .env: os caminhos desta máquina, que ficam fora do repositório.</summary>
public static class DotEnv
{
    /// <summary>
    /// Lê o primeiro ".env" achado subindo a partir de cada pasta dada. Cada linha é NOME=valor; uma
    /// variável que o sistema já tem não é trocada. Sem o arquivo, não faz nada.
    /// </summary>
    public static void Load(params string[] folders)
    {
        foreach (var start in folders)
            for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
            {
                var file = Path.Combine(folder.FullName, ".env");
                if (!File.Exists(file)) continue;
                foreach (var line in File.ReadAllLines(file))
                {
                    var parts = line.Split('=', 2);
                    var name = parts[0].Trim();
                    if (parts.Length < 2 || name.Length == 0 || name.StartsWith('#')) continue;
                    if (Environment.GetEnvironmentVariable(name) is null)
                        Environment.SetEnvironmentVariable(name, parts[1].Trim().Trim('"'));
                }
                return;
            }
    }
}