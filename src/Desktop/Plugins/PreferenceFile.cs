namespace AtlasForge;

/// <summary>Helpers for saving small local settings files.</summary>
public static class PreferenceFile
{
    /// <summary>Replace a file with the supplied bytes. Returns an error message on failure.</summary>
    /// <param name="path">Full path to a file you own, usually under PluginBuilder.DataDirectory. Missing directories are created.</param>
    /// <param name="data">Complete file contents to replace the previous file.</param>
    /// <returns>Null on success, or a message for a file or permission error.</returns>
    public static string? Write(string path, byte[] data)
    {
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                File.WriteAllBytes(temp, data);
                File.Move(temp, path, true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }
}
