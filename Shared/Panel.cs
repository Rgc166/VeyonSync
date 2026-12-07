using System.Text.Json;

namespace VeyonSync.Shared;

// 2.2.3 — Quick Panel, energia e módulos (plugins).

/// <summary>
/// O que o Quick Panel mostra SEM elevação. De propósito não tem código de credenciamento, token, IP, MAC nem
/// nome de usuário: qualquer pessoa sentada no computador do professor consegue ler este resumo.
/// </summary>
public sealed class PanelStatus
{
    public string Version { get; set; } = AppInfo.Version;
    public string Lab { get; set; } = "";
    public string LabName { get; set; } = "";
    public string TeacherName { get; set; } = "";
    public int Online { get; set; }
    public int Offline { get; set; }
    public int VeyonPending { get; set; }
    public int ErrorsPending { get; set; }
    public bool PairingActive { get; set; }
    public int PairingCount { get; set; }
    public bool VeyonCliFound { get; set; }
    public List<PanelMachine> Machines { get; set; } = new();
    public LabMap? Map { get; set; }
    public List<PanelEvent> Recent { get; set; } = new();
    /// <summary>2.2.4: versão nova encontrada no GitHub (null = nenhuma). Só o número; nada sensível.</summary>
    public string? UpdateVersion { get; set; }
    /// <summary>2.2.4: uma atualização está sendo baixada/instalada agora.</summary>
    public bool UpdateBusy { get; set; }
    public string UpdateStage { get; set; } = "";
    /// <summary>2.2.5: pedidos de ajuda recentes (computador e horário; sem nome de usuário).</summary>
    public List<PanelEvent> Help { get; set; } = new();
}

public sealed class PanelMachine
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Position { get; set; } = "";
    public string? Alias { get; set; }
    public bool Online { get; set; }
    public DateTimeOffset? LastSeen { get; set; }
}

public sealed class PanelEvent
{
    public DateTimeOffset Ts { get; set; }
    public string Kind { get; set; } = "";
    public string Machine { get; set; } = "";
}

/// <summary>Resultado, por computador, de uma ação de energia (ligar/desligar).</summary>
public sealed class PowerResult
{
    public string Machine { get; set; } = "";
    public bool Ok { get; set; }
    public string Detail { get; set; } = "";
}

public sealed class PowerReport
{
    public string Action { get; set; } = "";
    public int Sent { get; set; }
    public int Failed { get; set; }
    public int Skipped { get; set; }
    public List<PowerResult> Items { get; set; } = new();
}

// ---------------------------------------------------------------- módulos (plugins)

/// <summary>
/// plugin.json de um módulo do Toolkit. Um módulo é um programa SEPARADO (exe, script .ps1 ou .bat) dentro da
/// própria pasta: roda em outro processo, então um erro nele não derruba o Veyon Sync.
/// </summary>
public sealed class PluginManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    /// <summary>Arquivo a abrir, relativo à pasta do módulo (ex.: "Relatorio.exe" ou "coletar.ps1").</summary>
    public string Entry { get; set; } = "";
    public string Args { get; set; } = "";
    public bool RequiresAdmin { get; set; }
    /// <summary>Menor versão do Veyon Sync que o módulo aceita ("" = qualquer).</summary>
    public string MinVersion { get; set; } = "";
    /// <summary>Ids de outros módulos que precisam estar instalados.</summary>
    public List<string> Requires { get; set; } = new();
}

public sealed class PluginInfo
{
    public PluginManifest Manifest { get; set; } = new();
    public string Folder { get; set; } = "";
    public string EntryPath { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Vazio = pode ser usado. Senão, o motivo pelo qual o módulo foi recusado.</summary>
    public string Problem { get; set; } = "";
    public bool Usable => Problem == "" && Enabled;
}

public static class Plugins
{
    static readonly string[] AllowedEntry = { ".exe", ".ps1", ".bat", ".cmd" };
    public const string DisabledMarker = "desativado.txt";

    /// <summary>Lê todos os módulos de <paramref name="root"/>. Nunca lança: um plugin.json ruim vira um item com Problem.</summary>
    public static List<PluginInfo> Discover(string? root = null)
    {
        root ??= AppInfo.PluginsRoot;
        var list = new List<PluginInfo>();
        if (!Directory.Exists(root)) return list;
        foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            // 2.2.4: pastas internas do Toolkit (_backup, _tmp-…) e ocultas não são módulos.
            var name = Path.GetFileName(dir);
            if (name.StartsWith('_') || name.StartsWith('.')) continue;
            var file = Path.Combine(dir, "plugin.json");
            if (!File.Exists(file)) continue;
            var info = new PluginInfo { Folder = dir, Enabled = !File.Exists(Path.Combine(dir, DisabledMarker)) };
            try
            {
                if (new FileInfo(file).Length > 64 * 1024) throw new InvalidDataException("plugin.json grande demais.");
                info.Manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(file), IpcJson.Options)
                                ?? throw new InvalidDataException("plugin.json vazio.");
                info.Problem = Validate(info, dir);
            }
            catch (Exception e)
            {
                info.Manifest = new PluginManifest { Id = Path.GetFileName(dir), Name = Path.GetFileName(dir) };
                info.Problem = "plugin.json inválido: " + e.Message;
            }
            list.Add(info);
        }
        // Dependências e ids repetidos só dá para conferir com a lista inteira.
        foreach (var p in list.Where(p => p.Problem == ""))
        {
            if (list.Count(o => string.Equals(o.Manifest.Id, p.Manifest.Id, StringComparison.OrdinalIgnoreCase)) > 1)
                p.Problem = $"Há outro módulo com o mesmo id ({p.Manifest.Id}).";
            else if (p.Manifest.Requires.FirstOrDefault(r => !list.Any(o => o.Problem == "" && o.Enabled && string.Equals(o.Manifest.Id, r, StringComparison.OrdinalIgnoreCase))) is { } missing)
                p.Problem = $"Depende do módulo '{missing}', que não está instalado ou está desativado.";
        }
        return list;
    }

    internal static string Validate(PluginInfo info, string dir)
    {
        var m = info.Manifest;
        if (!System.Text.RegularExpressions.Regex.IsMatch(m.Id ?? "", "^[a-z0-9][a-z0-9._-]{1,63}$")) return "Id ausente ou inválido (use letras minúsculas, números, ponto e hífen).";
        if (string.IsNullOrWhiteSpace(m.Name)) return "Nome ausente.";
        if (string.IsNullOrWhiteSpace(m.Entry)) return "Campo 'entry' ausente.";
        // O arquivo de entrada tem de ficar DENTRO da pasta do módulo (nada de ..\ ou caminho absoluto).
        var full = Path.GetFullPath(Path.Combine(dir, m.Entry));
        var baseDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)) return "O arquivo de entrada aponta para fora da pasta do módulo.";
        if (!AllowedEntry.Contains(Path.GetExtension(full).ToLowerInvariant())) return "Tipo de arquivo de entrada não aceito (use .exe, .ps1, .bat ou .cmd).";
        if (!File.Exists(full)) return "Arquivo de entrada não encontrado: " + m.Entry;
        info.EntryPath = full;
        if (!string.IsNullOrWhiteSpace(m.MinVersion) && AppInfo.CompareVersions(AppInfo.Version, m.MinVersion) < 0)
            return $"Exige Veyon Sync {m.MinVersion} ou mais novo (instalado: {AppInfo.Version}).";
        return "";
    }
}
