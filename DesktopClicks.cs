using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GameWall;

/// <summary>
/// Observa os cliques do mouse. Quando o clique cai numa capa, sobre a área de trabalho vazia
/// (sem janela por cima e sem ícone no lugar), avisa para abrir o jogo.
/// </summary>
public sealed class DesktopClicks : IDisposable
{
    const int WH_MOUSE_LL = 14, WM_LBUTTONDOWN = 0x0201;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct LVHITTESTINFO { public POINT pt; public uint flags; public int iItem, iSubItem, iGroup; }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr proc, IntPtr addr, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr proc, IntPtr addr, UIntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr proc, IntPtr addr, ref LVHITTESTINFO buf, UIntPtr size, out UIntPtr written);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr proc, IntPtr addr, out LVHITTESTINFO buf, UIntPtr size, out UIntPtr read);

    readonly Control ui;
    readonly Action<Game> launch;
    readonly HookProc proc;
    IntPtr hook;

    volatile List<CardHit> cards = new();
    volatile List<Rectangle> gears = new();
    public bool DoubleClick { get; set; } = true;
    public Action? OpenSettings { get; set; }

    Game? lastGame;
    uint lastTime;
    POINT lastPt;

    public DesktopClicks(Control ui, Action<Game> launch)
    {
        this.ui = ui;
        this.launch = launch;
        proc = Hook; // mantém referência viva para o coletor de lixo não apagar o callback
    }

    public void SetTargets(List<CardHit> c, List<Rectangle> g) { cards = c; gears = g; }

    public void Start()
    {
        if (hook == IntPtr.Zero)
            hook = SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);
    }

    IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && wParam == WM_LBUTTONDOWN)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            if (OpenSettings != null && gears.Any(r => r.Contains(info.pt.X, info.pt.Y)))
            {
                var pt = info.pt;
                ui.BeginInvoke(() => { if (IsEmptyDesktopAt(pt)) OpenSettings(); });
                return CallNextHookEx(hook, code, wParam, lParam);
            }
            var game = cards.FirstOrDefault(c => c.Bounds.Contains(info.pt.X, info.pt.Y))?.Game;
            if (game == null) lastGame = null;
            else if (!DoubleClick) Fire(game, info.pt);
            else if (game == lastGame && info.time - lastTime <= GetDoubleClickTime()
                     && Math.Abs(info.pt.X - lastPt.X) <= GetSystemMetrics(36) && Math.Abs(info.pt.Y - lastPt.Y) <= GetSystemMetrics(37))
            {
                lastGame = null;
                Fire(game, info.pt);
            }
            else { lastGame = game; lastTime = info.time; lastPt = info.pt; }
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }

    // O callback do mouse precisa ser rápido; a checagem e a abertura rodam depois.
    void Fire(Game game, POINT pt) => ui.BeginInvoke(() =>
    {
        if (IsEmptyDesktopAt(pt)) launch(game);
    });

    static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(64);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Verdadeiro se o ponto mostra a área de trabalho e não há ícone ali.</summary>
    static bool IsEmptyDesktopAt(POINT pt)
    {
        var h = WindowFromPoint(pt);
        var cls = ClassOf(h);
        if (cls is "SHELLDLL_DefView" or "WorkerW" or "Progman") return true;
        if (cls != "SysListView32" || ClassOf(GetParent(h)) != "SHELLDLL_DefView") return false;
        return !IconAt(h, pt);
    }

    /// <summary>Pergunta à lista de ícones da área de trabalho (no Explorer) se há um ícone no ponto.</summary>
    static bool IconAt(IntPtr list, POINT screenPt)
    {
        var p = screenPt;
        ScreenToClient(list, ref p);
        GetWindowThreadProcessId(list, out var pid);
        var proc = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);
        if (proc == IntPtr.Zero) return false;
        var size = (UIntPtr)Marshal.SizeOf<LVHITTESTINFO>();
        var mem = VirtualAllocEx(proc, IntPtr.Zero, size, 0x3000, 0x04);
        try
        {
            if (mem == IntPtr.Zero) return false;
            var info = new LVHITTESTINFO { pt = p, iItem = -1 };
            if (!WriteProcessMemory(proc, mem, ref info, size, out _)) return false;
            SendMessage(list, 0x1012 /*LVM_HITTEST*/, IntPtr.Zero, mem);
            return ReadProcessMemory(proc, mem, out info, size, out _) && info.iItem >= 0;
        }
        finally
        {
            if (mem != IntPtr.Zero) VirtualFreeEx(proc, mem, UIntPtr.Zero, 0x8000);
            CloseHandle(proc);
        }
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }
}

public static class Launcher
{
    static readonly string[] BadExe =
        { "unins", "uninstall", "setup", "install", "crash", "redist", "dxsetup", "dotnet", "vcredist", "vc_redist",
          "report", "updater", "prereq", "helper", "easyanticheat", "be_service", "battleye", "cefprocess", "cefsubprocess", "server",
          "crs-", "handler", "uploader", "crashpad", "quicksfv", "dxweb", "launcherpatcher" };

    static void Open(string target, string? workDir = null) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = workDir ?? "" });

    public static void Launch(Game g, AppConfig cfg)
    {
        try
        {
            if (cfg.CustomExes.TryGetValue(g.Id, out var custom) && File.Exists(custom))
            { Open(custom, Path.GetDirectoryName(custom)); return; }
            if (g.SteamAppId != null) { Open($"steam://rungameid/{g.SteamAppId}"); return; }
            if (g.EpicLaunchUri != null) { Open(g.EpicLaunchUri); return; }
            if (g.XboxAppId != null) { Process.Start("explorer.exe", $"shell:AppsFolder\\{g.XboxAppId}"); return; }

            var exe = g.ExePath != null && File.Exists(g.ExePath) ? g.ExePath : FindExe(g.InstallDir);
            if (exe == null)
            {
                MessageBox.Show($"Não achei o executável de \"{g.DisplayName}\".\nDefina qual é nas configurações (Definir executável).",
                    "Mural de Jogos", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Open(exe, Path.GetDirectoryName(exe));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Não consegui abrir \"{g.DisplayName}\":\n{ex.Message}", "Mural de Jogos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Escolhe o .exe mais provável do jogo: nome parecido com a pasta, ou o maior.</summary>
    public static string? FindExe(string? dir)
    {
        if (dir == null || !Directory.Exists(dir)) return null;
        var folder = Norm(Path.GetFileName(dir.TrimEnd('\\')));

        string? Pick(IEnumerable<string> files)
        {
            var good = files.Where(f => !BadExe.Any(b => Path.GetFileName(f).Contains(b, StringComparison.OrdinalIgnoreCase))).ToList();
            if (good.Count == 0) return null;
            return good.FirstOrDefault(f => { var n = Norm(Path.GetFileNameWithoutExtension(f)); return n.Length > 2 && (folder.StartsWith(n) || n.StartsWith(folder)); })
                ?? good.OrderByDescending(f => new FileInfo(f).Length).First();
        }

        try
        {
            return Pick(Directory.EnumerateFiles(dir, "*.exe"))
                ?? Pick(Directory.EnumerateFiles(dir, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true }));
        }
        catch { return null; }
    }
}
