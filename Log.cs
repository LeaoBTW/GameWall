namespace GameWall;

/// <summary>Registro simples em %LOCALAPPDATA%\MuralDeJogos\registro.txt (para diagnosticar problemas).</summary>
static class Log
{
    static readonly object Gate = new();
    static string FilePath => Path.Combine(AppPaths.DataDir, "registro.txt");

    public static void Write(string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                var f = new FileInfo(FilePath);
                if (f.Exists && f.Length > 512 * 1024) f.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff} {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
