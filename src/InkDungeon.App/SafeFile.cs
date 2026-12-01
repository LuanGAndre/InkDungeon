namespace InkDungeon.App;

/// <summary>Gravação que não deixa um arquivo pela metade.</summary>
internal static class SafeFile
{
    /// <summary>
    /// Escreve num arquivo temporário ao lado e só então troca: uma queda no meio não estraga o que já
    /// estava gravado. A versão anterior fica no mesmo lugar, com ".bak" no fim.
    /// </summary>
    public static void WriteAllText(string path, string text) =>
        Swap(path, temporary => File.WriteAllText(temporary, text), keepBackup: true);

    /// <summary>A mesma troca, sem ".bak": para o que dá para gerar de novo, como o PNG.</summary>
    public static void WriteAllBytes(string path, byte[] bytes) =>
        Swap(path, temporary => File.WriteAllBytes(temporary, bytes), keepBackup: false);

    private static void Swap(string path, Action<string> write, bool keepBackup)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            write(temporary);
            if (!File.Exists(path))
            {
                File.Move(temporary, path);
                return;
            }
            try
            {
                File.Replace(temporary, path, keepBackup ? path + ".bak" : null, ignoreMetadataErrors: true);
            }
            catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
            {
                // Há discos que não fazem a troca (ou o ".bak" está preso): vale mover por cima.
                File.Move(temporary, path, overwrite: true);
            }
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Um temporário que sobrou não atrapalha nada.
            }
        }
    }
}
