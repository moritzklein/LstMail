namespace LstMail.Core.Alarm;

/// <summary>Legt Alarmdepeschen im Ablageordner ab.</summary>
public static class AlarmFileStore
{
    /// <summary>
    /// Speichert das Dokument als "yyyy-MM-dd_HH-mm-ss_Name.pdf". Die Datei wird zuerst unter
    /// einem temporaeren Namen geschrieben und dann umbenannt, damit Anzeigeprogramme, die den
    /// Ordner ueberwachen, nie eine halb geschriebene Datei sehen.
    /// </summary>
    public static string Save(AlarmDocument document, string folder, DateTime alarmTimeLocal)
    {
        Directory.CreateDirectory(folder);
        var baseName = $"{alarmTimeLocal:yyyy-MM-dd_HH-mm-ss}_{Path.GetFileNameWithoutExtension(document.FileName)}";
        var target = GetUniquePath(folder, baseName, ".pdf");
        var temp = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, document.Content);
            File.Move(temp, target);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
        return target;
    }

    public static string GetUniquePath(string folder, string baseName, string extension)
    {
        var path = Path.Combine(folder, baseName + extension);
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{baseName}_{i}{extension}");
        return path;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // ignorieren
        }
    }
}
