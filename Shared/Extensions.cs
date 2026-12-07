using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;

namespace VeyonSync.Shared;

// =====================================================================================
// 2.2.3+ — Extensões instaláveis (ex.: VeyonSync ToolKit).
// Uma extensão é um produto INDEPENDENTE do Core: tem pasta, serviço, dados, histórico e
// atualizador próprios. O Core apenas (1) consulta o catálogo, (2) baixa e confere o pacote,
// (3) executa o instalador DA EXTENSÃO e (4) lê o registro que esse instalador grava em
// ProgramData\VeyonSync\Extensions\<id>.json. Nenhum arquivo do Core é substituído.
// =====================================================================================

/// <summary>Arquivo de catálogo publicado como asset de uma GitHub Release: veyonsync-extensions.json.</summary>
public sealed class ExtensionCatalog
{
    public const string AssetName = "veyonsync-extensions.json";
    public string Format { get; set; } = "veyonsync-extension-catalog";
    public int FormatVersion { get; set; } = 1;
    public DateTimeOffset? Updated { get; set; }
    public List<ExtensionEntry> Extensions { get; set; } = new();
}

public sealed class ExtensionEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    public string? PackageUrl { get; set; }
    public string? PackageName { get; set; }
    public string? Sha256 { get; set; }
    public long Size { get; set; }
    public DateTimeOffset? Published { get; set; }
    public string MinVeyonSync { get; set; } = "2.2.3";
    public string Compatibility { get; set; } = "";
    public string Changelog { get; set; } = "";
    public List<string> Requirements { get; set; } = new();
    public List<string> Features { get; set; } = new();
    /// <summary>Origem desta informação (catálogo do GitHub ou dados embutidos nesta versão do Core).</summary>
    public string Source { get; set; } = "";
}

/// <summary>Registro gravado pelo instalador da extensão (lido, nunca escrito, pelo Core).</summary>
public sealed class InstalledExtension
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string? PreviousVersion { get; set; }
    public string InstallPath { get; set; } = "";
    public string DataPath { get; set; } = "";
    public string Profile { get; set; } = "";
    public DateTimeOffset InstalledAt { get; set; }
    public string ConsoleExe { get; set; } = "";
    public string Uninstaller { get; set; } = "";
    public string? Rollback { get; set; }
}

/// <summary>toolkit-package.json: manifesto dentro do ZIP (SHA-256 de cada arquivo do pacote).</summary>
public sealed class ExtensionPackageManifest
{
    public string Format { get; set; } = "";
    public int FormatVersion { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string MinVeyonSync { get; set; } = "";
    public string Arch { get; set; } = "";
    public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record ExtensionStep(string Text, double? Percent = null);

public sealed class ExtensionResult
{
    public bool Ok { get; init; }
    public string Message { get; init; } = "";
    public string? LogPath { get; init; }
}

public static class ExtensionManager
{
    public const string ToolKitId = "veyonsync-toolkit";
    public const string ManifestName = "toolkit-package.json";
    const long MaxPackage = 1_200_000_000;

    /// <summary>VEYONSYNC_EXT_ROOT existe só para os testes automatizados (pasta temporária).</summary>
    public static string Root => Environment.GetEnvironmentVariable("VEYONSYNC_EXT_ROOT") is { Length: > 0 } t ? t : Path.Combine(AppInfo.DataRoot, "Extensions");
    public static string CacheDir => Path.Combine(Root, "cache");
    public static string LogDir => Path.Combine(Root, "logs");
    public static string RegistrationFile(string id) => Path.Combine(Root, id + ".json");

    /// <summary>Informação embutida no Core: permite mostrar o cartão mesmo sem internet ou antes da publicação no GitHub.</summary>
    public static ExtensionEntry BuiltInToolKit => new()
    {
        Id = ToolKitId, Name = "VeyonSync ToolKit", Version = "0.1.0", Source = "informação embutida nesta versão do VeyonSync",
        Description = "Central de ferramentas para limpeza, manutenção, gerenciamento de aplicativos e administração das estações.",
        MinVeyonSync = "2.2.3", Compatibility = "Windows 10 1809+ / Windows 11, 64 bits",
        Changelog = "Primeira versão (0.1.0): Teacher Console, Student Quick Panel com PIN, Cleanup Center, Browser Manager, Project Manager, Application Manager, Driver Doctor, diagnóstico de rede e de armazenamento, Central de Tarefas e histórico próprio. Execução remota nas estações: prevista para a 0.2.",
        Features = new()
        {
            "Cleanup Center: limpeza rápida, completa, personalizada e profunda com pré-visualização",
            "Browser Manager: cache, cookies e histórico (opcionais) de Chrome, Edge, Firefox, Opera e Opera GX",
            "Project Manager: projetos Unity, Adobe e Android Studio, com exclusão em dupla confirmação",
            "Application Manager: instalados, em execução e instalação EXE/MSI com verificação de assinatura",
            "Driver Doctor: teclado, mouse, USB e HID; reparo rápido seguro",
            "Student Quick Panel na bandeja dos alunos, protegido por PIN",
            "Central de Tarefas com progresso por computador, notificações e histórico próprio"
        },
        Requirements = new() { "Windows 64 bits (10 1809 ou mais recente)", "Permissão de administrador para instalar", "Nenhuma dependência extra: .NET incluído no pacote" }
    };

    public static InstalledExtension? Installed(string id)
    {
        try
        {
            var f = RegistrationFile(id);
            return File.Exists(f) ? JsonSerializer.Deserialize<InstalledExtension>(File.ReadAllText(f), IpcJson.Options) : null;
        }
        catch (Exception) { return null; }
    }

    // ------------------------------------------------------------------ catálogo no GitHub

    static HttpClient Client()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("VeyonSync-Updater", AppInfo.Version.Split('-')[0]));
        h.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return h;
    }

    /// <summary>
    /// Procura o asset veyonsync-extensions.json nas Releases públicas do repositório configurado (sem token).
    /// Devolve a entrada de maior versão para cada extensão. Repositório privado: use o arquivo do pendrive.
    /// </summary>
    public static async Task<List<ExtensionEntry>> FetchCatalogAsync(string repo, bool includePrerelease, CancellationToken ct)
    {
        if (!GitHubReleases.ValidRepo(repo)) throw new GitHubException("Repositório de atualizações não configurado (Configurações → Atualizações).");
        using var h = Client();
        string body;
        try
        {
            using var r = await h.GetAsync($"https://api.github.com/repos/{repo}/releases?per_page=40", ct);
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound) throw new GitHubException($"Repositório '{repo}' não encontrado ou privado.");
            if (!r.IsSuccessStatusCode) throw new GitHubException($"O GitHub respondeu HTTP {(int)r.StatusCode} ao consultar o catálogo de extensões.");
            body = await r.Content.ReadAsStringAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new GitHubException("Sem acesso ao GitHub para consultar extensões (verifique a internet).");
        }

        var urls = new List<string>();
        using (var doc = JsonDocument.Parse(body))
        {
            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (rel.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
                if (!includePrerelease && rel.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) continue;
                if (!rel.TryGetProperty("assets", out var assets)) continue;
                foreach (var a in assets.EnumerateArray())
                    if (a.GetProperty("name").GetString() == ExtensionCatalog.AssetName)
                        urls.Add(a.GetProperty("browser_download_url").GetString() ?? "");
            }
        }

        var all = new List<ExtensionEntry>();
        foreach (var url in urls.Where(u => u.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)).Take(5))
        {
            try
            {
                var json = await h.GetStringAsync(url, ct);
                if (json.Length > 512 * 1024) continue;
                var cat = JsonSerializer.Deserialize<ExtensionCatalog>(json, IpcJson.Options);
                if (cat?.Format != "veyonsync-extension-catalog" || cat.FormatVersion != 1) continue;
                foreach (var e in cat.Extensions) { e.Source = "catálogo publicado no GitHub (" + repo + ")"; all.Add(e); }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
        }
        return all.Where(e => e.Id.Length > 0).GroupBy(e => e.Id)
                  .Select(g => g.OrderByDescending(x => x.Version, Comparer<string>.Create(AppInfo.CompareVersions)).First()).ToList();
    }

    // ------------------------------------------------------------------ instalação

    /// <summary>Baixa o pacote para o cache (ou reaproveita um ZIP já baixado com o mesmo SHA-256).</summary>
    public static async Task<string> DownloadAsync(ExtensionEntry e, Action<ExtensionStep> step, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(e.PackageUrl)) throw new InvalidOperationException("O catálogo não informa o endereço do pacote. Use \"Instalar de arquivo ZIP\".");
        if (string.IsNullOrWhiteSpace(e.Sha256)) throw new InvalidDataException("O catálogo não informa o SHA-256 do pacote: download recusado.");
        Directory.CreateDirectory(CacheDir);
        var name = SafeName(e.PackageName ?? $"{e.Id}-{e.Version}.zip");
        var dest = Path.Combine(CacheDir, name);
        if (File.Exists(dest) && string.Equals(UpdateSigning.FileSha256(dest), e.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            step(new ExtensionStep("Pacote já baixado e conferido no cache local.", 100));
            return dest;
        }
        step(new ExtensionStep("Baixando " + name, 0));
        await GitHubReleases.DownloadAsync(new GitHubAsset(name, e.PackageUrl!, e.Size), dest, p => step(new ExtensionStep("Baixando " + name, p * 100)), ct);
        return dest;
    }

    static string SafeName(string n)
    {
        n = Path.GetFileName(n);
        foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        return n.Length == 0 ? "pacote.zip" : n;
    }

    /// <summary>
    /// Confere e extrai o ZIP: SHA-256 do arquivo (quando o catálogo informa), caminhos seguros, manifesto da extensão
    /// e SHA-256 de cada arquivo listado. Devolve a pasta extraída e o manifesto. Nada é executado aqui.
    /// </summary>
    public static (string folder, ExtensionPackageManifest manifest) VerifyAndExtract(string zip, string expectedId, string? expectedSha256, string? expectedVersion, Action<ExtensionStep> step)
    {
        var fi = new FileInfo(zip);
        if (!fi.Exists) throw new FileNotFoundException("Pacote não encontrado.", zip);
        if (fi.Length > MaxPackage) throw new InvalidDataException("Arquivo grande demais para ser um pacote de extensão.");
        step(new ExtensionStep("Conferindo integridade (SHA-256)"));
        var sha = UpdateSigning.FileSha256(zip);
        if (!string.IsNullOrWhiteSpace(expectedSha256) && !string.Equals(sha, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("O SHA-256 do pacote não confere com o catálogo: arquivo corrompido ou alterado. Nada foi instalado.");

        step(new ExtensionStep("Extraindo o pacote"));
        var folder = Path.Combine(CacheDir, "extraido-" + Path.GetFileNameWithoutExtension(fi.Name));
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        try
        {
            using var z = ZipFile.OpenRead(zip);
            long total = 0;
            foreach (var en in z.Entries)
            {
                var name = en.FullName.Replace('\\', '/');
                if (name.StartsWith('/') || name.Contains("..") || name.Contains(':')) throw new InvalidDataException("Pacote recusado: caminho inválido " + name);
                total += en.Length;
                if (total > MaxPackage * 3) throw new InvalidDataException("Pacote recusado: tamanho descompactado excessivo.");
                var dest = Path.GetFullPath(Path.Combine(folder, name));
                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Pacote recusado: caminho fora da pasta " + name);
                if (name.EndsWith('/')) { Directory.CreateDirectory(dest); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                en.ExtractToFile(dest, true);
            }
        }
        catch (InvalidDataException) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new InvalidDataException("Não foi possível extrair o pacote: " + e.Message); }

        // O manifesto fica na raiz do ZIP ou numa única pasta de primeiro nível (VeyonSync-ToolKit-v0.1.0\).
        var mf = Directory.GetFiles(folder, ManifestName, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 }).FirstOrDefault()
                 ?? throw new InvalidDataException("Este ZIP não é um pacote de extensão do VeyonSync (falta " + ManifestName + ").");
        var pkgRoot = Path.GetDirectoryName(mf)!;
        var m = JsonSerializer.Deserialize<ExtensionPackageManifest>(File.ReadAllText(mf), IpcJson.Options) ?? throw new InvalidDataException("Manifesto vazio.");
        if (m.Format != "veyonsync-extension-package" || m.FormatVersion != 1) throw new InvalidDataException("Formato de pacote de extensão não suportado por esta versão do VeyonSync.");
        if (m.Id != expectedId) throw new InvalidDataException($"Este pacote é da extensão '{m.Id}', não de '{expectedId}'.");
        if (expectedVersion != null && AppInfo.CompareVersions(m.Version, expectedVersion) != 0)
            throw new InvalidDataException($"O pacote é da versão {m.Version}, mas o catálogo anuncia {expectedVersion}.");
        // Compara só X.Y.Z: uma versão de teste (2.2.3-beta.3) já atende a uma extensão que exige "2.2.3".
        if (AppInfo.CompareVersions(AppInfo.Version.Split('-')[0], (m.MinVeyonSync ?? "").Split('-')[0]) < 0)
            throw new InvalidDataException($"Esta extensão exige o VeyonSync {m.MinVeyonSync} ou mais recente (instalado: {AppInfo.Version}).");
        if (!string.IsNullOrEmpty(m.Arch) && m.Arch != ReleasePackage.CurrentArch) throw new InvalidDataException($"Pacote para {m.Arch}; este Windows é {ReleasePackage.CurrentArch}.");

        step(new ExtensionStep($"Conferindo {m.Files.Count} arquivos do pacote"));
        var proot = Path.GetFullPath(pkgRoot).TrimEnd('\\') + "\\";
        if (m.Files.Count == 0) throw new InvalidDataException("Manifesto sem lista de arquivos.");
        var i = 0;
        foreach (var (rel, hash) in m.Files)
        {
            var p = Path.GetFullPath(Path.Combine(pkgRoot, rel));
            if (!p.StartsWith(proot, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Manifesto com caminho inválido: " + rel);
            if (!File.Exists(p)) throw new InvalidDataException("Arquivo ausente no pacote: " + rel);
            if (!string.Equals(UpdateSigning.FileSha256(p), hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Arquivo alterado no pacote (SHA-256): " + rel);
            if (++i % 25 == 0) step(new ExtensionStep($"Conferindo arquivos ({i}/{m.Files.Count})", 100.0 * i / m.Files.Count));
        }
        if (!File.Exists(Path.Combine(pkgRoot, "Installer", "install.ps1"))) throw new InvalidDataException("O pacote não contém Installer\\install.ps1.");
        return (pkgRoot, m);
    }

    /// <summary>Executa um script PowerShell DA EXTENSÃO (instalar, restaurar, desinstalar) e devolve o resultado com o log.</summary>
    public static async Task<ExtensionResult> RunScriptAsync(string script, string args, Action<ExtensionStep> step, CancellationToken ct)
    {
        if (!File.Exists(script)) return new ExtensionResult { Ok = false, Message = "Script não encontrado: " + script };
        Directory.CreateDirectory(LogDir);
        var log = Path.Combine(LogDir, $"{Path.GetFileNameWithoutExtension(script)}-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var psi = new ProcessStartInfo(ps, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" {args} -LogFile \"{log}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(script)!
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Não foi possível iniciar o PowerShell.");
        var last = "";
        var outTask = Task.Run(async () =>
        {
            string? line;
            while ((line = await p.StandardOutput.ReadLineAsync()) != null)
            {
                if (line.StartsWith("STEP:")) step(new ExtensionStep(line[5..].Trim()));
                else if (line.Trim().Length > 0) last = line.Trim();
            }
        }, ct);
        var err = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        await outTask;
        var e = (await err).Trim();
        return p.ExitCode == 0
            ? new ExtensionResult { Ok = true, Message = last, LogPath = log }
            : new ExtensionResult { Ok = false, Message = (last.Length > 0 ? last : e.Split('\n').FirstOrDefault()?.Trim() ?? "") + $" (código {p.ExitCode})", LogPath = log };
    }
}
