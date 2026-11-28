namespace DungeonPainter.App;

/// <summary>Gravação que não deixa um arquivo pela metade.</summary>
internal static class SafeFile
{
    /// <summary>
    /// Escreve num arquivo temporário ao lado e só então troca: uma queda no meio não estraga o que já
    /// estava gravado. A versão anterior fica no mesmo lugar, com ".bak" no fim.
    /// </summary>
    public static void WriteAllText(string path, string text)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, text);
            if (!File.Exists(path))
            {
                File.Move(temporary, path);
                return;
            }
            try
            {
                File.Replace(temporary, path, path + ".bak", ignoreMetadataErrors: true);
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
