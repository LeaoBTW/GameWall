using Microsoft.Win32;

namespace GameWall;

/// <summary>O programa se chamava "Mural de Jogos": leva as configurações, capas e a inicialização para o nome novo.</summary>
static class Migration
{
    public const string OldName = "MuralDeJogos";

    public static void Run(bool touchStartup)
    {
        MoveFolder(Environment.SpecialFolder.ApplicationData);
        MoveFolder(Environment.SpecialFolder.LocalApplicationData);
        if (touchStartup) MoveStartup();
    }

    static void MoveFolder(Environment.SpecialFolder root)
    {
        var baseDir = Environment.GetFolderPath(root);
        var oldDir = Path.Combine(baseDir, OldName);
        var newDir = Path.Combine(baseDir, "GameWall");
        if (!Directory.Exists(oldDir) || Directory.Exists(newDir)) return;
        try { Directory.Move(oldDir, newDir); }
        catch
        {
            // algum arquivo preso (ex.: o programa antigo aberto): copia o que dá, o resto é refeito sozinho
            try
            {
                foreach (var f in Directory.EnumerateFiles(oldDir, "*", SearchOption.AllDirectories))
                {
                    var dest = Path.Combine(newDir, Path.GetRelativePath(oldDir, f));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    try { File.Copy(f, dest, false); } catch { }
                }
            }
            catch { }
        }
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Se o nome antigo iniciava com o Windows, o novo passa a iniciar no lugar dele.</summary>
    static void MoveStartup()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k?.GetValue(OldName) == null) return;
            k.DeleteValue(OldName, false);
            if (Environment.ProcessPath is { } exe) k.SetValue("GameWall", $"\"{exe}\"");
        }
        catch { }
    }
}
