namespace InkDungeon.App;

/// <summary>
/// As cópias de segurança, na pasta das preferências: o desenho feito à mão que ia ser trocado ou
/// cortado sem estar salvo, e o desenho guardado que não deu para ler. O desfazer só vale com o
/// programa aberto; estas cópias continuam lá depois de fechar.
/// </summary>
internal static class DrawingBackups
{
    /// <summary>Quantas cópias de cada tipo ficam; as mais velhas saem.</summary>
    internal const int Kept = 12;

    public static string Folder => Path.Combine(AppSettings.Folder, "anteriores");

    /// <summary>Guarda um desenho. Devolve o arquivo, ou null se não deu para gravar.</summary>
    public static string? Keep(string json) => Write("desenho", System.Text.Encoding.UTF8.GetBytes(json));

    /// <summary>Copia um arquivo que não deu para entender. Null se nem ler os bytes dá.</summary>
    public static string? KeepUnreadable(string file)
    {
        try
        {
            return Write("ilegivel", File.ReadAllBytes(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool Any() => Directory.Exists(Folder) && Directory.EnumerateFiles(Folder, "*.json").Any();

    private static string? Write(string prefix, byte[] content)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var existing = new DirectoryInfo(Folder).GetFiles($"{prefix}-*.json");
            // A mesma coisa não é guardada duas vezes: só passa a ser a mais recente.
            if (existing.FirstOrDefault(f => f.Length == content.Length &&
                    File.ReadAllBytes(f.FullName).AsSpan().SequenceEqual(content)) is { } same)
            {
                same.LastWriteTimeUtc = DateTime.UtcNow;
                return same.FullName;
            }

            var stamp = $"{prefix}-{DateTime.Now:yyyy-MM-dd-HHmmss-fff}";
            var path = Path.Combine(Folder, $"{stamp}.inkdungeon.json");
            for (var n = 2; File.Exists(path); n++) path = Path.Combine(Folder, $"{stamp}-{n}.inkdungeon.json");
            File.WriteAllBytes(path, content);

            foreach (var old in existing.OrderByDescending(f => f.LastWriteTimeUtc).Skip(Kept - 1)) old.Delete();
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
