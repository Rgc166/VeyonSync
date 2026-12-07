using System.IO;
using System.Text.Json;

namespace VeyonSync.Panel;

/// <summary>Um atalho do mini menu. Remover o atalho nunca mexe no programa.</summary>
public sealed class Shortcut
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public string Category { get; set; } = "";
    /// <summary>"" = usa o ícone do próprio programa; senão, um símbolo do Segoe MDL2.</summary>
    public string Glyph { get; set; } = "";
    /// <summary>app | veyon | plugin</summary>
    public string Kind { get; set; } = "app";
    /// <summary>Só é verdadeiro quando o próprio usuário marcou. Nada é elevado sozinho.</summary>
    public bool Admin { get; set; }
}

public sealed class PanelPrefs
{
    public double Opacity { get; set; } = 0.95;
    public bool Compact { get; set; } = true;
    /// <summary>auto | inferior-direito | inferior-esquerdo | superior-direito | superior-esquerdo</summary>
    public string Position { get; set; } = "auto";
    public bool StartWithWindows { get; set; } = true;
    public bool Pinned { get; set; }
    public int LastTab { get; set; }
    public bool ShowVeyon { get; set; } = true;
    public bool ShowPlugins { get; set; } = true;
    /// <summary>2.2.4: última versão nova avisada na bandeja (o aviso aparece uma vez por versão).</summary>
    public string NotifiedUpdate { get; set; } = "";
    public string Profile { get; set; } = "Professor";
    /// <summary>Um conjunto de atalhos por perfil.</summary>
    public Dictionary<string, List<Shortcut>> Profiles { get; set; } = new();

    public static readonly string[] ProfileNames = { "Professor", "Técnico", "Administrador" };
    public static string DefaultFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VeyonSync", "QuickPanel", "prefs.json");

    [System.Text.Json.Serialization.JsonIgnore] public string File { get; private set; } = DefaultFile;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public List<Shortcut> Current
    {
        get
        {
            if (!Profiles.TryGetValue(Profile, out var l)) Profiles[Profile] = l = new List<Shortcut>();
            return l;
        }
    }

    /// <summary>Preferências ilegíveis não impedem o painel de abrir: volta ao padrão e guarda o arquivo ruim ao lado.</summary>
    public static PanelPrefs Load(string? file = null)
    {
        file ??= DefaultFile;
        PanelPrefs p;
        try
        {
            p = System.IO.File.Exists(file) ? JsonSerializer.Deserialize<PanelPrefs>(System.IO.File.ReadAllText(file), Json) ?? new PanelPrefs() : new PanelPrefs();
        }
        catch (Exception)
        {
            try { System.IO.File.Copy(file, file + ".invalido", true); } catch (Exception) { }
            p = new PanelPrefs();
        }
        p.File = file;
        p.Opacity = Math.Clamp(p.Opacity, 0.7, 1.0);
        if (!ProfileNames.Contains(p.Profile)) p.Profile = ProfileNames[0];
        p.LastTab = Math.Clamp(p.LastTab, 0, 5);
        foreach (var l in p.Profiles.Values) l.RemoveAll(s => s == null || string.IsNullOrWhiteSpace(s.Path));
        return p;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File)!);
            var tmp = File + ".tmp";
            System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            System.IO.File.Move(tmp, File, true);
        }
        catch (Exception) { /* sem disco/permissão: o painel segue funcionando com o que está na memória */ }
    }
}
