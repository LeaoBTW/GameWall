namespace GameWall;

/// <summary>
/// Progresso real de um download da Steam. Durante o download a Steam não atualiza o appmanifest
/// (fica "BytesDownloaded 0"); o que muda é steamapps\downloading\state_{app}_{depot}.patch, que lista
/// os blocos já baixados. O índice do depot (Steam\depotcache\{depot}_*.manifest) diz quanto cada bloco pesa.
/// </summary>
static class SteamDownload
{
    // cache dos índices já lidos: caminho → (data, blocos e tamanho baixado de cada um)
    static readonly Dictionary<string, (DateTime when, Dictionary<string, long> chunks, long total)> Manifests = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>0 a 1, ou null se não der para saber.</summary>
    public static double? Progress(string steamRoot, string appsDir, string appId)
    {
        try
        {
            var downloading = Path.Combine(appsDir, "downloading");
            if (!Directory.Exists(downloading)) return null;
            long done = 0, total = 0;
            var any = false;
            foreach (var state in Directory.EnumerateFiles(downloading, $"state_{appId}_*.patch"))
            {
                var depot = Path.GetFileNameWithoutExtension(state).Split('_').ElementAtOrDefault(2);
                if (depot == null) continue;
                var manifest = NewestManifest(steamRoot, appsDir, depot);
                if (manifest == null) continue;
                var (chunks, sum) = ReadManifest(manifest);
                if (sum == 0) continue;
                any = true;
                total += sum;
                foreach (var sha in ReadState(state))
                    if (chunks.TryGetValue(sha, out var size)) done += size;
            }
            return any && total > 0 ? Math.Clamp(done / (double)total, 0, 1) : null;
        }
        catch { return null; }
    }

    static string? NewestManifest(string steamRoot, string appsDir, string depot)
    {
        var dirs = new[] { Path.Combine(steamRoot, "depotcache"), Path.Combine(appsDir, "depotcache") };
        return dirs.Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, depot + "_*.manifest"))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// Lê os blocos do índice (protobuf). Cada bloco: 0A 14 &lt;sha 20&gt; 15 &lt;crc 4&gt; 18 &lt;posição&gt; 20 &lt;tamanho&gt; 28 &lt;tamanho comprimido&gt;.
    /// Usa o comprimido, que é o que a Steam baixa (e mostra como progresso).
    /// </summary>
    static (Dictionary<string, long> chunks, long total) ReadManifest(string path)
    {
        var when = File.GetLastWriteTimeUtc(path);
        lock (Manifests)
            if (Manifests.TryGetValue(path, out var c) && c.when == when) return (c.chunks, c.total);

        var m = File.ReadAllBytes(path);
        var chunks = new Dictionary<string, long>();
        for (var i = 0; i + 27 < m.Length; i++)
        {
            if (m[i] != 0x0A || m[i + 1] != 0x14 || m[i + 22] != 0x15) continue;
            var sha = Convert.ToHexString(m, i + 2, 20);
            long original = 0, compressed = 0;
            var j = i + 27;
            while (j < m.Length && m[j] is 0x18 or 0x20 or 0x28)
            {
                var tag = m[j++];
                ulong v = 0; var shift = 0;
                byte b;
                do { b = m[j++]; v |= (ulong)(b & 0x7F) << shift; shift += 7; } while ((b & 0x80) != 0 && j < m.Length);
                if (tag == 0x20) original = (long)v; else if (tag == 0x28) compressed = (long)v;
            }
            chunks.TryAdd(sha, compressed > 0 ? compressed : original);
            i = j - 1;
        }
        var total = chunks.Values.Sum();
        lock (Manifests) Manifests[path] = (when, chunks, total);
        return (chunks, total);
    }

    /// <summary>Arquivo de estado: "MO42", cabeçalho de 24 bytes e um registro de 24 bytes por bloco baixado (sha de 20 + 4).</summary>
    static IEnumerable<string> ReadState(string path)
    {
        byte[] s;
        // a Steam está escrevendo nele: abre sem bloquear
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            s = new byte[fs.Length];
            var read = 0;
            while (read < s.Length) { var n = fs.Read(s, read, s.Length - read); if (n == 0) break; read += n; }
        }
        if (s.Length < 24 || s[0] != (byte)'M' || s[1] != (byte)'O') yield break;
        for (var i = 24; i + 24 <= s.Length; i += 24)
            yield return Convert.ToHexString(s, i, 20);
    }
}
