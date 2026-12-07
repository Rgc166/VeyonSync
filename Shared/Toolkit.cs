using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace VeyonSync.Shared;

// 2.2.4 — Toolkit: as 8 categorias, instalação/remoção de módulos por ZIP e registro de execuções.
// Nada aqui roda módulo nem pede elevação: quem decide isso é o Quick Panel.

/// <summary>Uma das categorias do Toolkit. <see cref="Aliases"/> aceita o nome em inglês do plugin.json e variações em português.</summary>
public sealed record ToolkitCategory(string Key, string Title, string Subtitle, string Glyph, string[] Aliases);

public static class ToolkitCatalog
{
    public const string ModuleCenter = "modulos";
    public const string Other = "outros";

    public static readonly IReadOnlyList<ToolkitCategory> Categories = new ToolkitCategory[]
    {
        new("veyon", "Controle do Veyon", "Veyon Master, configuração, integração e energia da sala", "",
            new[] { "veyon control", "veyon", "controle do veyon", "controle veyon" }),
        new("windows", "Gestão do Windows", "Limpeza, armazenamento, reparo e papel de parede", "",
            new[] { "windows management", "windows", "gerenciamento do windows", "manutencao", "manutenção" }),
        new(ModuleCenter, "Central de Módulos", "Instalar, ativar, desativar e remover módulos", "",
            new[] { "module center", "modules", "modulos", "módulos", "central de modulos", "central de módulos" }),
        new("automacao", "Automação", "Tarefas em lote e rotinas repetidas", "",
            new[] { "automation center", "automation", "automacao", "automação" }),
        new("tempo", "Tempo e Aula", "Cronômetro, horários e agendamentos", "",
            new[] { "time center", "time", "tempo", "horario", "horário", "aula" }),
        new("implantacao", "Tarefas e Implantação", "Aplicativos, projetos e atualizações nas estações", "",
            new[] { "task & deployment", "task and deployment", "deployment", "tasks", "implantacao", "implantação", "tarefas" }),
        new("relatorios", "Relatórios", "Histórico, inventário e exportações", "",
            new[] { "reports center", "reports", "relatorios", "relatórios" }),
        new("diagnostico", "Diagnóstico", "Rede, drivers, serviços e erros", "",
            new[] { "diagnostics", "diagnostic", "diagnostico", "diagnóstico" }),
    };

    /// <summary>Módulos com categoria desconhecida ou vazia.</summary>
    public static readonly ToolkitCategory OtherCategory = new(Other, "Outros", "Módulos sem categoria reconhecida", "", Array.Empty<string>());

    public static ToolkitCategory Resolve(string? category)
    {
        var c = (category ?? "").Trim().ToLowerInvariant();
        if (c == "") return OtherCategory;
        return Categories.FirstOrDefault(k => k.Key == c || k.Aliases.Contains(c) || string.Equals(k.Title, c, StringComparison.OrdinalIgnoreCase))
               ?? OtherCategory;
    }

    /// <summary>
    /// Console do VeyonSync ToolKit pela pasta de programas (%ProgramFiles%\VeyonSync ToolKit\app). Necessário porque o
    /// registro em ProgramData\VeyonSync\Extensions só é legível por administradores, e o painel roda sem elevação.
    /// </summary>
    public static (string exe, string version)? FindToolKitConsole(string? programFiles = null)
    {
        programFiles ??= Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var exe = Path.Combine(programFiles, "VeyonSync ToolKit", "app", "VeyonSync.ToolKit.Console.exe");
        if (!File.Exists(exe)) return null;
        string v;
        try { v = (System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "").Split('+')[0]; }
        catch (Exception) { v = ""; }
        return (exe, v);
    }

    public static ToolkitCategory? ByKey(string? key) =>
        key == Other ? OtherCategory : Categories.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Resultado da conferência de um pacote ZIP de módulo, antes de instalar.</summary>
public sealed class ModulePackageCheck
{
    public bool Ok => Problem == "";
    public string Problem { get; set; } = "";
    public PluginManifest Manifest { get; set; } = new();
    /// <summary>Prefixo da pasta do módulo dentro do ZIP ("" = plugin.json na raiz).</summary>
    public string Prefix { get; set; } = "";
    public int Files { get; set; }
    public long Bytes { get; set; }
}

/// <summary>
/// Instala, ativa/desativa e remove módulos em %ProgramData%\VeyonSync\Plugins. Gravar ali exige administrador:
/// o painel só chama estes métodos desbloqueado. Remover e substituir NUNCA apagam de vez: a pasta antiga vai para
/// _backup (as 3 mais recentes de cada módulo ficam guardadas).
/// </summary>
public static class ModuleManager
{
    public const string BackupDir = "_backup";
    public const long MaxPackageBytes = 300L * 1024 * 1024;
    public const int MaxFiles = 5000;
    const int KeepBackups = 3;

    /// <summary>Lê o plugin.json de dentro do ZIP e confere tudo o que dá para conferir sem extrair.</summary>
    public static ModulePackageCheck Inspect(string zipPath)
    {
        var r = new ModulePackageCheck();
        try
        {
            if (!File.Exists(zipPath)) { r.Problem = "Arquivo não encontrado."; return r; }
            using var zip = ZipFile.OpenRead(zipPath);
            var files = zip.Entries.Where(e => !e.FullName.EndsWith('/')).ToList();
            r.Files = files.Count;
            r.Bytes = files.Sum(e => e.Length);
            if (r.Files == 0) { r.Problem = "O ZIP está vazio."; return r; }
            if (r.Files > MaxFiles) { r.Problem = $"O ZIP tem arquivos demais ({r.Files}; máximo {MaxFiles})."; return r; }
            if (r.Bytes > MaxPackageBytes) { r.Problem = $"O módulo descompactado passa de {MaxPackageBytes / 1048576} MB."; return r; }
            if (files.FirstOrDefault(e => !SafeRelative(e.FullName)) is { } bad) { r.Problem = $"Caminho inválido dentro do ZIP: {bad.FullName}"; return r; }

            // plugin.json na raiz do ZIP ou dentro de UMA pasta (o jeito comum de compactar uma pasta no Windows).
            var manifests = files.Where(e => e.Name.Equals("plugin.json", StringComparison.OrdinalIgnoreCase))
                                 .Where(e => e.FullName.Count(ch => ch == '/') <= 1).ToList();
            if (manifests.Count == 0) { r.Problem = "Não há plugin.json na raiz do ZIP (nem dentro de uma pasta única)."; return r; }
            if (manifests.Count > 1) { r.Problem = "O ZIP tem mais de um plugin.json: instale um módulo por vez."; return r; }
            var m = manifests[0];
            r.Prefix = m.FullName[..^m.Name.Length];
            if (r.Prefix != "" && files.Any(e => !e.FullName.StartsWith(r.Prefix, StringComparison.Ordinal)))
            { r.Problem = "Há arquivos fora da pasta do módulo dentro do ZIP."; return r; }
            if (m.Length > 64 * 1024) { r.Problem = "plugin.json grande demais."; return r; }
            using (var s = m.Open())
                r.Manifest = JsonSerializer.Deserialize<PluginManifest>(s, IpcJson.Options) ?? throw new InvalidDataException("plugin.json vazio.");

            if (!System.Text.RegularExpressions.Regex.IsMatch(r.Manifest.Id ?? "", "^[a-z0-9][a-z0-9._-]{1,63}$")) { r.Problem = "Id ausente ou inválido no plugin.json."; return r; }
            if (string.IsNullOrWhiteSpace(r.Manifest.Name)) { r.Problem = "Nome ausente no plugin.json."; return r; }
            if (string.IsNullOrWhiteSpace(r.Manifest.Entry) || !SafeRelative(r.Manifest.Entry.Replace('\\', '/'))) { r.Problem = "Campo 'entry' ausente ou inválido."; return r; }
            var entry = r.Prefix + r.Manifest.Entry.Replace('\\', '/');
            if (!files.Any(e => e.FullName.Equals(entry, StringComparison.OrdinalIgnoreCase))) { r.Problem = $"O arquivo de entrada '{r.Manifest.Entry}' não está no ZIP."; return r; }
            if (!string.IsNullOrWhiteSpace(r.Manifest.MinVersion) && AppInfo.CompareVersions(AppInfo.Version, r.Manifest.MinVersion) < 0)
            { r.Problem = $"Exige Veyon Sync {r.Manifest.MinVersion} ou mais novo (instalado: {AppInfo.Version})."; return r; }
        }
        catch (InvalidDataException e) { r.Problem = "ZIP ou plugin.json inválido: " + e.Message; }
        catch (JsonException e) { r.Problem = "plugin.json inválido: " + e.Message; }
        catch (Exception e) { r.Problem = "Não foi possível ler o pacote: " + e.Message; }
        return r;
    }

    /// <summary>Sem caminho absoluto, sem "..", sem dois-pontos (fluxos alternativos) — evita "zip slip".</summary>
    internal static bool SafeRelative(string p)
    {
        if (string.IsNullOrWhiteSpace(p) || p.StartsWith('/') || p.StartsWith('\\') || p.Contains(':')) return false;
        return p.Replace('\\', '/').Split('/').All(part => part != ".." && part != ".");
    }

    /// <summary>
    /// Instala (ou substitui) o módulo do ZIP. Extrai numa pasta temporária ao lado, valida de novo com as mesmas regras
    /// do painel e só então troca as pastas. Devolve o texto para mostrar ao usuário; lança InvalidOperationException
    /// com o motivo quando recusa.
    /// </summary>
    public static string Install(string zipPath, string? root = null)
    {
        root ??= AppInfo.PluginsRoot;
        var check = Inspect(zipPath);
        if (!check.Ok) throw new InvalidOperationException(check.Problem);
        Directory.CreateDirectory(root);
        var id = check.Manifest.Id;
        var target = Path.Combine(root, id);
        var tmp = Path.Combine(root, "_tmp-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(tmp);
            var tmpFull = Path.GetFullPath(tmp).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var e in zip.Entries)
                {
                    if (e.FullName.EndsWith('/') || !e.FullName.StartsWith(check.Prefix, StringComparison.Ordinal)) continue;
                    var rel = e.FullName[check.Prefix.Length..];
                    var dest = Path.GetFullPath(Path.Combine(tmp, rel));
                    if (!dest.StartsWith(tmpFull, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Caminho inválido dentro do ZIP: " + e.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    e.ExtractToFile(dest, overwrite: false);
                }
            }
            var info = new PluginInfo { Folder = tmp, Manifest = check.Manifest };
            var problem = Plugins.Validate(info, tmp);
            if (problem != "") throw new InvalidOperationException(problem);

            string? replaced = null;
            if (Directory.Exists(target))
            {
                replaced = ReadVersion(target);
                MoveToBackup(root, target, id, replaced ?? "anterior");
            }
            Directory.Move(tmp, target);
            return replaced == null
                ? $"Módulo \"{check.Manifest.Name}\" {Ver(check.Manifest.Version)}instalado."
                : $"Módulo \"{check.Manifest.Name}\" atualizado de {replaced} para {(check.Manifest.Version == "" ? "a versão do pacote" : check.Manifest.Version)}. A versão anterior ficou em {BackupDir}.";
        }
        finally
        {
            if (Directory.Exists(tmp)) { try { Directory.Delete(tmp, true); } catch (Exception) { } }
        }
    }

    static string Ver(string v) => v == "" ? "" : v + " ";

    static string? ReadVersion(string folder)
    {
        try { return JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(folder, "plugin.json")), IpcJson.Options)?.Version is { Length: > 0 } v ? v : null; }
        catch (Exception) { return null; }
    }

    /// <summary>Ativar = apagar o marcador desativado.txt; desativar = criá-lo. O módulo não é tocado.</summary>
    public static void SetEnabled(PluginInfo p, bool enabled)
    {
        var marker = Path.Combine(p.Folder, Plugins.DisabledMarker);
        if (enabled) { if (File.Exists(marker)) File.Delete(marker); }
        else File.WriteAllText(marker, $"Desativado pelo Toolkit do Veyon Sync em {DateTime.Now:dd/MM/yyyy HH:mm}. Apague este arquivo para reativar.\r\n");
    }

    /// <summary>Remove o módulo da lista: a pasta vai para _backup (dá para recuperar). Devolve onde ficou.</summary>
    public static string Uninstall(PluginInfo p, string? root = null)
    {
        root ??= AppInfo.PluginsRoot;
        var full = Path.GetFullPath(p.Folder);
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        // Só pastas diretamente dentro da pasta de módulos, e nunca as internas.
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar)) is not { } parent
            || !string.Equals(Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, rootFull, StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(full).StartsWith('_'))
            throw new InvalidOperationException("A pasta do módulo não está na pasta de módulos do Veyon Sync.");
        if (!Directory.Exists(full)) throw new InvalidOperationException("A pasta do módulo não existe mais.");
        var id = p.Manifest.Id is { Length: > 0 } i ? i : Path.GetFileName(full);
        return MoveToBackup(root, full, id, "removido");
    }

    /// <summary>Lista dos módulos que o Veyon Sync já entregou neste computador (para não reinstalar o que o professor removeu).</summary>
    public const string SeededList = "_instalados-pelo-veyonsync.txt";

    /// <summary>
    /// Módulos que acompanham o Veyon Sync (Teacher\Modulos) → pasta de módulos. Chamado pelo serviço do THC (SYSTEM) ao
    /// iniciar, então vale para instalação, ZIP de atualização e .vsupd.
    ///  - primeira vez: instala;
    ///  - já instalado: só substitui se o pacote trouxer versão MAIS NOVA (anterior vai para _backup; desativado.txt é mantido);
    ///  - removido pelo professor: não volta.
    /// Nunca lança: cada problema vira uma linha em <paramref name="log"/>.
    /// </summary>
    public static int SeedBundled(string bundledDir, string root, Action<string> log)
    {
        int changed = 0;
        if (!Directory.Exists(bundledDir)) return 0;
        try { EnsureRoot(root); } catch (Exception e) { log("Pasta de módulos indisponível: " + e.Message); return 0; }
        var listFile = Path.Combine(root, SeededList);
        var seeded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try { if (File.Exists(listFile)) foreach (var l in File.ReadAllLines(listFile)) if (l.Trim() != "") seeded.Add(l.Trim()); } catch (Exception) { }

        foreach (var src in Directory.GetDirectories(bundledDir))
        {
            try
            {
                var info = new PluginInfo { Folder = src };
                info.Manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(src, "plugin.json")), IpcJson.Options) ?? throw new InvalidDataException("plugin.json vazio");
                var problem = Plugins.Validate(info, src);
                if (problem != "") { log($"Módulo do pacote ignorado ({Path.GetFileName(src)}): {problem}"); continue; }
                var id = info.Manifest.Id;
                var target = Path.Combine(root, id);
                if (!Directory.Exists(target))
                {
                    if (seeded.Contains(id)) continue; // o professor removeu: respeitar
                    CopyDir(src, target);
                    File.AppendAllText(listFile, id + Environment.NewLine);
                    seeded.Add(id);
                    log($"Módulo instalado: {info.Manifest.Name} {info.Manifest.Version}");
                    changed++;
                    continue;
                }
                var old = ReadVersion(target) ?? "0.0.0";
                if (AppInfo.CompareVersions(info.Manifest.Version, old) <= 0) { if (seeded.Add(id)) File.AppendAllText(listFile, id + Environment.NewLine); continue; }
                var wasOff = File.Exists(Path.Combine(target, Plugins.DisabledMarker));
                var bk = MoveToBackup(root, target, id, old);
                CopyDir(src, target);
                if (wasOff) File.Copy(Path.Combine(bk, Plugins.DisabledMarker), Path.Combine(target, Plugins.DisabledMarker), true);
                if (seeded.Add(id)) File.AppendAllText(listFile, id + Environment.NewLine);
                log($"Módulo atualizado: {info.Manifest.Name} {old} -> {info.Manifest.Version}");
                changed++;
            }
            catch (Exception e) { log($"Módulo do pacote não instalado ({Path.GetFileName(src)}): {e.Message}"); }
        }
        return changed;
    }

    /// <summary>
    /// Cria a pasta de módulos se não existir, com a mesma permissão do instalador: SYSTEM e Administradores gravam,
    /// Usuários só leem. Pasta existente não é tocada.
    /// </summary>
    static void EnsureRoot(string root)
    {
        if (Directory.Exists(root)) return;
        Directory.CreateDirectory(root);
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("VEYONSYNC_PLUGINS_NOACL") == "1") return;
        var sec = new System.Security.AccessControl.DirectorySecurity();
        sec.SetAccessRuleProtection(true, false);
        var inh = System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit;
        void Add(System.Security.Principal.WellKnownSidType sid, System.Security.AccessControl.FileSystemRights r) =>
            sec.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(sid, null), r, inh,
                System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
        Add(System.Security.Principal.WellKnownSidType.LocalSystemSid, System.Security.AccessControl.FileSystemRights.FullControl);
        Add(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, System.Security.AccessControl.FileSystemRights.FullControl);
        Add(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, System.Security.AccessControl.FileSystemRights.ReadAndExecute);
        new DirectoryInfo(root).SetAccessControl(sec);
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static string MoveToBackup(string root, string folder, string id, string tag)
    {
        var backups = Path.Combine(root, BackupDir);
        Directory.CreateDirectory(backups);
        var safeTag = string.Concat(tag.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_'));
        var dest = Path.Combine(backups, $"{id}_{safeTag}_{DateTime.Now:yyyyMMdd-HHmmss}");
        for (int n = 2; Directory.Exists(dest); n++) dest = Path.Combine(backups, $"{id}_{safeTag}_{DateTime.Now:yyyyMMdd-HHmmss}-{n}");
        Directory.Move(folder, dest);
        // Guarda só as mais recentes de cada módulo.
        foreach (var old in Directory.GetDirectories(backups, id + "_*").OrderByDescending(Directory.GetCreationTimeUtc).ThenByDescending(d => d, StringComparer.Ordinal).Skip(KeepBackups))
        {
            try { Directory.Delete(old, true); } catch (Exception) { }
        }
        return dest;
    }
}

/// <summary>Uma abertura de ferramenta ou módulo pelo Toolkit.</summary>
public sealed class ToolkitRun
{
    public DateTimeOffset Ts { get; set; } = DateTimeOffset.Now;
    public string Tool { get; set; } = "";
    public string Source { get; set; } = "";
    public bool Admin { get; set; }
    /// <summary>"aberto", "cancelado" ou "falhou".</summary>
    public string Result { get; set; } = "aberto";
    public string Detail { get; set; } = "";
}

/// <summary>
/// Registro de execuções do Toolkit, por usuário (%LocalAppData%\VeyonSync\Toolkit\execucoes.jsonl): o painel roda sem
/// elevação e não grava em ProgramData. Uma linha JSON por abertura; o arquivo é aparado nas 500 mais recentes.
/// </summary>
public static class ToolkitLog
{
    const int Keep = 500;
    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VeyonSync", "Toolkit", "execucoes.jsonl");
    static readonly object Gate = new();

    public static void Append(ToolkitRun run, string? file = null)
    {
        file ??= DefaultFile;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.AppendAllText(file, JsonSerializer.Serialize(run, IpcJson.Options).Replace("\r", "").Replace("\n", " ") + "\n", Encoding.UTF8);
                var fi = new FileInfo(file);
                if (fi.Length > 256 * 1024)
                {
                    var lines = File.ReadAllLines(file);
                    if (lines.Length > Keep) File.WriteAllLines(file, lines[^Keep..], Encoding.UTF8);
                }
            }
        }
        catch (Exception) { /* registro nunca derruba a abertura */ }
    }

    /// <summary>As mais recentes primeiro. Linhas corrompidas são ignoradas.</summary>
    public static List<ToolkitRun> Recent(int count = 20, string? file = null)
    {
        file ??= DefaultFile;
        var list = new List<ToolkitRun>();
        try
        {
            if (!File.Exists(file)) return list;
            foreach (var line in File.ReadLines(file).Reverse())
            {
                if (list.Count >= count) break;
                try { if (JsonSerializer.Deserialize<ToolkitRun>(line, IpcJson.Options) is { } r) list.Add(r); }
                catch (JsonException) { }
            }
        }
        catch (Exception) { }
        return list;
    }
}
