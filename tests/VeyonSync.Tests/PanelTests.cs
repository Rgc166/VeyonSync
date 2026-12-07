using VeyonSync.Panel;
using VeyonSync.Shared;
using VeyonSync.Teacher;
using Xunit;

namespace VeyonSync.Tests;

/// <summary>2.2.3 — Quick Panel: módulos (plugins), preferências/atalhos, posição perto da bandeja e alias.</summary>
public class PanelTests
{
    static string Tmp() => Directory.CreateTempSubdirectory().FullName;

    static string Plugin(string root, string folder, string json, params string[] files)
    {
        var dir = Path.Combine(root, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "plugin.json"), json);
        foreach (var f in files) File.WriteAllText(Path.Combine(dir, f), "");
        return dir;
    }

    [Fact]
    public void Plugins_ValidModuleIsUsable_BrokenOnesAreReportedNotThrown()
    {
        var root = Tmp();
        Plugin(root, "relatorio", """{ "id": "relatorio", "name": "Relatórios", "version": "1.0", "entry": "rel.exe", "category": "Reports Center" }""", "rel.exe");
        Plugin(root, "quebrado", "{ isto não é json");
        Plugin(root, "sem-arquivo", """{ "id": "sem-arquivo", "name": "X", "entry": "nao-existe.exe" }""");
        Plugin(root, "fuga", """{ "id": "fuga", "name": "Fuga", "entry": "..\\..\\Windows\\System32\\cmd.exe" }""");
        Plugin(root, "tipo", """{ "id": "tipo", "name": "Tipo", "entry": "macro.vbs" }""", "macro.vbs");
        Plugin(root, "futuro", """{ "id": "futuro", "name": "Futuro", "entry": "a.exe", "minVersion": "99.0.0" }""", "a.exe");
        Directory.CreateDirectory(Path.Combine(root, "pasta-sem-manifesto"));

        var list = Plugins.Discover(root);
        Assert.Equal(6, list.Count); // a pasta sem plugin.json é ignorada
        PluginInfo P(string id) => list.Single(p => p.Manifest.Id == id || Path.GetFileName(p.Folder) == id);

        Assert.True(P("relatorio").Usable);
        Assert.EndsWith("rel.exe", P("relatorio").EntryPath);
        Assert.Contains("inválido", P("quebrado").Problem);
        Assert.Contains("não encontrado", P("sem-arquivo").Problem);
        Assert.Contains("fora da pasta", P("fuga").Problem);
        Assert.Contains("não aceito", P("tipo").Problem);
        Assert.Contains("99.0.0", P("futuro").Problem);
        Assert.All(list.Where(p => p.Manifest.Id != "relatorio"), p => Assert.False(p.Usable));
    }

    [Fact]
    public void Plugins_DisabledMarker_Dependencies_AndDuplicateIds()
    {
        var root = Tmp();
        var baseDir = Plugin(root, "base", """{ "id": "base", "name": "Base", "entry": "b.cmd" }""", "b.cmd");
        Plugin(root, "extra", """{ "id": "extra", "name": "Extra", "entry": "e.ps1", "requires": ["base"] }""", "e.ps1");
        Plugin(root, "orfao", """{ "id": "orfao", "name": "Órfão", "entry": "o.bat", "requires": ["nao-instalado"] }""", "o.bat");
        Assert.True(Plugins.Discover(root).Single(p => p.Manifest.Id == "extra").Usable);
        Assert.Contains("nao-instalado", Plugins.Discover(root).Single(p => p.Manifest.Id == "orfao").Problem);

        // Desativar "base" (arquivo marcador) deixa "extra" sem a dependência.
        File.WriteAllText(Path.Combine(baseDir, Plugins.DisabledMarker), "");
        var list = Plugins.Discover(root);
        Assert.False(list.Single(p => p.Manifest.Id == "base").Usable);
        Assert.Equal("", list.Single(p => p.Manifest.Id == "base").Problem);
        Assert.Contains("base", list.Single(p => p.Manifest.Id == "extra").Problem);

        Plugin(root, "base-copia", """{ "id": "base", "name": "Cópia", "entry": "c.exe" }""", "c.exe");
        Assert.All(Plugins.Discover(root).Where(p => p.Manifest.Id == "base"), p => Assert.Contains("mesmo id", p.Problem));
        Assert.Empty(Plugins.Discover(Path.Combine(root, "nao-existe")));
    }

    [Fact]
    public void Prefs_RoundTrip_ShortcutsPerProfile_AndCorruptFileFallsBack()
    {
        var file = Path.Combine(Tmp(), "prefs.json");
        var p = PanelPrefs.Load(file);
        Assert.True(p.StartWithWindows);
        Assert.Equal("Professor", p.Profile);
        p.Current.Add(new Shortcut { Name = "Bloco", Path = @"C:\Windows\notepad.exe", Category = "Aula" });
        p.Profile = "Técnico";
        p.Current.Add(new Shortcut { Name = "CMD", Path = @"C:\Windows\System32\cmd.exe", Admin = true });
        p.Opacity = 0.8; p.Compact = false; p.Position = "superior-esquerdo"; p.LastTab = 4;
        p.Save();

        var q = PanelPrefs.Load(file);
        Assert.Equal("Técnico", q.Profile);
        Assert.Equal("CMD", Assert.Single(q.Current).Name);
        Assert.True(q.Current[0].Admin);
        q.Profile = "Professor";
        Assert.Equal("Bloco", Assert.Single(q.Current).Name);   // cada perfil guarda os seus atalhos
        Assert.False(q.Current[0].Admin);                       // nada vira administrador sozinho
        Assert.Equal(0.8, q.Opacity); Assert.False(q.Compact); Assert.Equal("superior-esquerdo", q.Position); Assert.Equal(4, q.LastTab);
        q.Profile = "Administrador";
        Assert.Empty(q.Current);

        File.WriteAllText(file, "{ estragado");
        var r = PanelPrefs.Load(file);
        Assert.Equal("Professor", r.Profile);
        Assert.True(File.Exists(file + ".invalido"));

        File.WriteAllText(file, """{ "opacity": 0.1, "lastTab": 99, "profile": "Hacker" }""");
        var s = PanelPrefs.Load(file);
        Assert.Equal(0.7, s.Opacity); Assert.Equal(5, s.LastTab); Assert.Equal("Professor", s.Profile);
    }

    [Theory]
    // tela 1920x1080, painel 420x588, margem 10
    [InlineData("auto", 0, 0, 1920, 1040, 1490, 442)]              // barra embaixo  -> canto inferior direito
    [InlineData("auto", 0, 40, 1920, 1040, 1490, 50)]              // barra em cima  -> canto superior direito
    [InlineData("auto", 60, 0, 1860, 1080, 70, 482)]               // barra esquerda -> canto inferior esquerdo
    [InlineData("auto", 0, 0, 1860, 1080, 1430, 482)]              // barra direita  -> canto inferior direito, ao lado dela
    [InlineData("auto", 0, 0, 1920, 1080, 1490, 482)]              // barra oculta   -> canto inferior direito
    [InlineData("superior-esquerdo", 0, 0, 1920, 1040, 10, 10)]
    [InlineData("inferior-esquerdo", 0, 0, 1920, 1040, 10, 442)]
    public void Place_FollowsTaskbarEdge(string pos, double l, double t, double w, double h, double x, double y)
    {
        var p = Native.Place(pos, 420, 588, new System.Windows.Rect(l, t, w, h), 1920, 1080);
        Assert.Equal(x, p.X); Assert.Equal(y, p.Y);
    }

    [Fact]
    public void Place_PanelBiggerThanScreen_StaysInsideWorkArea()
    {
        var p = Native.Place("auto", 420, 588, new System.Windows.Rect(0, 0, 400, 500), 400, 540);
        Assert.Equal(0, p.X); Assert.Equal(0, p.Y);
    }

    [Theory]
    [InlineData("LAB-01", 7, "LAB-01")]
    [InlineData("PROFESSOR-01", 7, "PROFES…")]
    [InlineData("LAB-01", 10, "01")]
    [InlineData("PC12", 12, "12")]
    [InlineData("SERVIDOR", 10, "SER")]
    public void MapLabel_ShortensForWideRooms(string label, int cols, string expected) => Assert.Equal(expected, PanelVm.Short(label, cols));

    [Fact]
    public void Alias_SetClearAndConflict_OnExistingMachines()
    {
        var db = new Db(Path.Combine(Tmp(), "teacher.db"));
        string a = Guid.NewGuid().ToString(), b = Guid.NewGuid().ToString();
        ReportDto R(string id, string name, string pos) => new(id, name, "B", pos, null, "10.0.0.1", null, DateTimeOffset.UtcNow, 1, "2.2.3", ReportReasons.Start);
        db.Upsert(R(a, "DESK-1", "PC01")); db.Upsert(R(b, "DESK-2", "PC02"));

        Assert.Null(db.SetAlias(a, "lab-01"));
        Assert.Equal("LAB-01", db.Machines(Naming.WindowsName, 180).Single(m => m.AgentId == a).FriendlyOverride);
        Assert.Contains("já pertence", db.SetAlias(b, "LAB-01"));
        Assert.Contains("inválido", db.SetAlias(b, "tem espaço"));
        Assert.Null(db.SetAlias(a, "LAB-01"));                 // o próprio dono pode regravar
        Assert.Null(db.SetAlias(a, ""));                       // vazio remove
        Assert.Null(db.Machines(Naming.WindowsName, 180).Single(m => m.AgentId == a).FriendlyOverride);
        Assert.Null(db.SetAlias(b, "LAB-01"));                 // liberado para outro
        Assert.Contains("não encontrado", db.SetAlias(Guid.NewGuid().ToString(), "LAB-09"));
    }
}
