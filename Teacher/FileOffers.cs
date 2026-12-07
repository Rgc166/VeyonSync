using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using VeyonSync.Shared;

namespace VeyonSync.Teacher;

/// <summary>
/// 2.2.6 — Envio de arquivos do professor para os alunos.
/// Antes, o envio dependia da transferência do Veyon (pela conexão de tela), que fica lenta com arquivos grandes e
/// não retoma quando a rede oscila. Agora o THC só "oferece" o arquivo e cada aluno BAIXA do THC pela porta 5443
/// (a mesma do relatório), com pedidos por faixa (Range): se a conexão cair, o aluno continua de onde parou.
///  - arquivo: servido direto do lugar original (sem cópia); o SHA-256 é calculado uma vez;
///  - pasta: compactada em .zip (opção de deixar de fora pastas que Unity/Android Studio recriam);
///  - no máximo <see cref="MaxConcurrent"/> downloads ao mesmo tempo (os outros esperam e tentam de novo).
/// </summary>
public sealed class FileOffers
{
    public const int MaxConcurrent = 6;
    public static string Dir => Path.Combine(AppInfo.TeacherData, "Envios");

    /// <summary>Pastas que Unity e Android Studio recriam sozinhos (deixam o envio muito menor).</summary>
    public static readonly string[] RebuildableDirs = { "Library", "Temp", "Logs", "obj", "Build", "Builds", "build", ".gradle", ".vs", ".idea" };

    sealed class Offer
    {
        public string Id = "", Path = "", Name = "", Sha = "";
        public long Size;
        public bool Temp;
        public DateTimeOffset Created;
        public readonly ConcurrentDictionary<string, byte> Allowed = new(StringComparer.OrdinalIgnoreCase);
    }

    readonly ConcurrentDictionary<string, Offer> offers = new();
    readonly SemaphoreSlim slots = new(MaxConcurrent, MaxConcurrent);

    /// <summary>Prepara um arquivo ou pasta para envio. Pode demorar (SHA-256 / compactação de pasta grande).</summary>
    public FileOfferItem Prepare(string path, bool skipRebuildable, CancellationToken ct)
    {
        path = (path ?? "").Trim().Trim('"');
        if (path.Length == 0) throw new IpcException("Nenhum arquivo escolhido.");
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant();
        var o = new Offer { Id = id, Created = DateTimeOffset.Now };
        if (Directory.Exists(path))
        {
            var name = new DirectoryInfo(path).Name;
            Directory.CreateDirectory(Dir);
            var zip = System.IO.Path.Combine(Dir, id + ".zip");
            ZipFolder(path, zip, skipRebuildable, ct);
            o.Path = zip; o.Name = Clean(name) + ".zip"; o.Temp = true;
        }
        else if (File.Exists(path))
        {
            o.Path = path; o.Name = Clean(System.IO.Path.GetFileName(path));
        }
        else throw new IpcException("Arquivo ou pasta não encontrado: " + path);

        o.Size = new FileInfo(o.Path).Length;
        using (var fs = new FileStream(o.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            o.Sha = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        offers[id] = o;
        return new FileOfferItem { OfferId = id, Name = o.Name, Size = o.Size, Sha256 = o.Sha, Extract = o.Temp };
    }

    /// <summary>Libera o download desta oferta para os computadores do envio.</summary>
    public void Allow(string offerId, IEnumerable<string> agentIds)
    {
        if (!offers.TryGetValue(offerId, out var o)) return;
        foreach (var a in agentIds) o.Allowed[a] = 1;
    }

    public (string path, string name)? Resolve(string offerId, string agentId)
    {
        if (!offers.TryGetValue(offerId ?? "", out var o) || !o.Allowed.ContainsKey(agentId) || !File.Exists(o.Path)) return null;
        return (o.Path, o.Name);
    }

    public bool TryEnter() => slots.Wait(0);
    public void Leave() => slots.Release();

    /// <summary>Esquece ofertas com mais de 3 dias e apaga os .zip temporários.</summary>
    public void Sweep()
    {
        foreach (var (id, o) in offers)
            if (DateTimeOffset.Now - o.Created > TimeSpan.FromDays(3) && offers.TryRemove(id, out _) && o.Temp)
                try { File.Delete(o.Path); } catch (Exception) { }
        try
        {
            if (Directory.Exists(Dir))
                foreach (var f in Directory.GetFiles(Dir, "*.zip"))
                    if (DateTime.Now - File.GetLastWriteTime(f) > TimeSpan.FromDays(3) && !offers.Values.Any(o => o.Path == f))
                        File.Delete(f);
        }
        catch (Exception) { }
    }

    static string Clean(string name)
    {
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length == 0 ? "arquivo" : name;
    }

    static void ZipFolder(string src, string zip, bool skipRebuildable, CancellationToken ct)
    {
        var root = new DirectoryInfo(src);
        using var fs = new FileStream(zip, FileMode.Create, FileAccess.Write);
        using var z = new ZipArchive(fs, ZipArchiveMode.Create);
        var stack = new Stack<DirectoryInfo>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var d = stack.Pop();
            IEnumerable<FileSystemInfo> items;
            try { items = d.EnumerateFileSystemInfos(); } catch (Exception) { continue; }
            foreach (var it in items)
            {
                // Atalhos de pasta (junction/symlink) não são seguidos.
                if (it.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (it is DirectoryInfo sub)
                {
                    if (skipRebuildable && RebuildableDirs.Contains(sub.Name, StringComparer.OrdinalIgnoreCase)) continue;
                    stack.Push(sub);
                    continue;
                }
                var rel = System.IO.Path.GetRelativePath(root.FullName, it.FullName).Replace('\\', '/');
                try
                {
                    using var input = new FileStream(it.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var e = z.CreateEntry(rel, CompressionLevel.Fastest);
                    e.LastWriteTime = it.LastWriteTime;
                    using var output = e.Open();
                    input.CopyTo(output);
                }
                catch (IOException) { /* arquivo em uso: fica de fora */ }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
