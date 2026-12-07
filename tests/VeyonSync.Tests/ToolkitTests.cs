using System.IO.Compression;
using VeyonSync.Panel;
using VeyonSync.Shared;
using Xunit;

namespace VeyonSync.Tests;

/// <summary>2.2.4 — Toolkit: categorias, pacote ZIP de módulo, instalar/atualizar/desativar/remover e registro de execuções.</summary>
public class ToolkitTests
{
    static string Tmp() => Directory.CreateTempSubdirectory().FullName;

    /// <summary>Cria um ZIP com os arquivos dados (caminho dentro do ZIP → conteúdo).</summary>
    static string Zip(params (string path, string content)[] files)
    {
        var f = Path.Combine(Tmp(), "modulo.zip");
        using var z = ZipFile.Open(f, ZipArchiveMode.Create);
        foreach (var (p, c) in files)
        {
            using var w = new StreamWriter(z.CreateEntry(p).Open());
            w.Write(c);
        }
        return f;
    }

    static string Manifest(string id = "cronometro", string version = "1.0.0", string entry = "run.ps1", string extra = "") =>
        $$"""{ "id": "{{id}}", "name": "Cronômetro", "version": "{{version}}", "category": "Time Center", "entry": "{{entry}}"{{extra}} }""";

    [Fact]
    public void Catalog_HasEightCategories_AndResolvesEnglishPortugueseAndUnknown()
    {
        Assert.Equal(8, ToolkitCatalog.Categories.Count);
        Assert.Equal(8, ToolkitCatalog.Categories.Select(c => c.Key).Distinct().Count());
        Assert.Equal("veyon", ToolkitCatalog.Resolve("Veyon Control").Key);
        Assert.Equal("windows", ToolkitCatalog.Resolve("windows management").Key);
        Assert.Equal(ToolkitCatalog.ModuleCenter, ToolkitCatalog.Resolve("Module Center").Key);
        Assert.Equal("automacao", ToolkitCatalog.Resolve("Automation Center").Key);
        Assert.Equal("tempo", ToolkitCatalog.Resolve("Time Center").Key);
        Assert.Equal("implantacao", ToolkitCatalog.Resolve("Task & Deployment").Key);
        Assert.Equal("relatorios", ToolkitCatalog.Resolve("Reports Center").Key);
        Assert.Equal("diagnostico", ToolkitCatalog.Resolve("Diagnostics").Key);
        Assert.Equal("diagnostico", ToolkitCatalog.Resolve("  Diagnóstico ").Key);
        Assert.Equal("relatorios", ToolkitCatalog.Resolve("Relatórios").Key);
        Assert.Equal(ToolkitCatalog.Other, ToolkitCatalog.Resolve("qualquer coisa").Key);
        Assert.Equal(ToolkitCatalog.Other, ToolkitCatalog.Resolve(null).Key);
    }

    [Fact]
    public void Inspect_AcceptsRootOrSingleFolder_AndRejectsBadPackages()
    {
        Assert.True(ModuleManager.Inspect(Zip(("plugin.json", Manifest()), ("run.ps1", "x"))).Ok);
        var inFolder = ModuleManager.Inspect(Zip(("cronometro/plugin.json", Manifest()), ("cronometro/run.ps1", "x"), ("cronometro/lib/a.txt", "y")));
        Assert.True(inFolder.Ok, inFolder.Problem);
        Assert.Equal("cronometro/", inFolder.Prefix);
        Assert.Equal(3, inFolder.Files);

        Assert.Contains("caminho inválido", ModuleManager.Inspect(Zip(("plugin.json", Manifest()), ("run.ps1", "x"), ("../fora.txt", "!"))).Problem, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("não está no ZIP", ModuleManager.Inspect(Zip(("plugin.json", Manifest()))).Problem);
        Assert.Contains("mais de um", ModuleManager.Inspect(Zip(("plugin.json", Manifest()), ("run.ps1", "x"), ("b/plugin.json", Manifest("b")))).Problem);
        Assert.Contains("Não há plugin.json", ModuleManager.Inspect(Zip(("a/b/plugin.json", Manifest()), ("a/b/run.ps1", "x"))).Problem);
        Assert.Contains("fora da pasta", ModuleManager.Inspect(Zip(("m/plugin.json", Manifest()), ("m/run.ps1", "x"), ("outro.txt", "x"))).Problem);
        Assert.Contains("99.0.0", ModuleManager.Inspect(Zip(("plugin.json", Manifest(extra: """, "minVersion": "99.0.0" """)), ("run.ps1", "x"))).Problem);
        Assert.Contains("Id", ModuleManager.Inspect(Zip(("plugin.json", Manifest(id: "Com Espaço")), ("run.ps1", "x"))).Problem);
        Assert.Contains("entry", ModuleManager.Inspect(Zip(("plugin.json", Manifest(entry: "..\\\\..\\\\cmd.exe")), ("run.ps1", "x"))).Problem);
        Assert.Contains("inválido", ModuleManager.Inspect(Zip(("plugin.json", "{ não é json"), ("run.ps1", "x"))).Problem);
        Assert.False(ModuleManager.Inspect(Path.Combine(Tmp(), "nao-existe.zip")).Ok);
    }

    [Fact]
    public void Install_Update_KeepsBackups_AndDiscoverIgnoresInternalFolders()
    {
        var root = Tmp();
        var msg = ModuleManager.Install(Zip(("cronometro/plugin.json", Manifest(version: "1.0.0")), ("cronometro/run.ps1", "v1")), root);
        Assert.Contains("instalado", msg);
        var p = Assert.Single(Plugins.Discover(root));
        Assert.True(p.Usable, p.Problem);
        Assert.Equal("v1", File.ReadAllText(p.EntryPath));

        // Atualizar: a versão anterior vai para _backup; a lista continua com um módulo só.
        for (int v = 2; v <= 5; v++)
        {
            var m = ModuleManager.Install(Zip(("plugin.json", Manifest(version: $"{v}.0.0")), ("run.ps1", "v" + v)), root);
            Assert.Contains("atualizado", m);
        }
        p = Assert.Single(Plugins.Discover(root));
        Assert.Equal("5.0.0", p.Manifest.Version);
        Assert.Equal("v5", File.ReadAllText(p.EntryPath));
        Assert.Equal(3, Directory.GetDirectories(Path.Combine(root, ModuleManager.BackupDir), "cronometro_*").Length);
        Assert.Empty(Directory.GetDirectories(root, "_tmp-*"));
    }

    [Fact]
    public void Install_RejectedPackage_LeavesInstalledModuleUntouched()
    {
        var root = Tmp();
        ModuleManager.Install(Zip(("plugin.json", Manifest(version: "1.0.0")), ("run.ps1", "v1")), root);
        var bad = Zip(("plugin.json", Manifest(version: "2.0.0", entry: "run.vbs")), ("run.vbs", "x"));
        var e = Assert.Throws<InvalidOperationException>(() => ModuleManager.Install(bad, root));
        Assert.Contains("não aceito", e.Message);
        var p = Assert.Single(Plugins.Discover(root));
        Assert.Equal("1.0.0", p.Manifest.Version);
        Assert.Empty(Directory.GetDirectories(root, "_tmp-*"));
    }

    [Fact]
    public void Disable_Enable_AndUninstallMovesToBackup()
    {
        var root = Tmp();
        ModuleManager.Install(Zip(("plugin.json", Manifest()), ("run.ps1", "x")), root);
        var p = Plugins.Discover(root).Single();

        ModuleManager.SetEnabled(p, false);
        Assert.False(Plugins.Discover(root).Single().Usable);
        ModuleManager.SetEnabled(p, true);
        Assert.True(Plugins.Discover(root).Single().Usable);

        var where = ModuleManager.Uninstall(p, root);
        Assert.Empty(Plugins.Discover(root));
        Assert.True(File.Exists(Path.Combine(where, "run.ps1")));
        Assert.StartsWith(Path.Combine(root, ModuleManager.BackupDir), where);

        // Nunca remove algo fora da pasta de módulos.
        var outside = new PluginInfo { Folder = Tmp(), Manifest = new PluginManifest { Id = "x" } };
        Assert.Throws<InvalidOperationException>(() => ModuleManager.Uninstall(outside, root));
        var backup = new PluginInfo { Folder = Path.Combine(root, ModuleManager.BackupDir), Manifest = new PluginManifest { Id = "x" } };
        Assert.Throws<InvalidOperationException>(() => ModuleManager.Uninstall(backup, root));
    }

    static string Bundled(string root, string id, string version, string script = "x")
    {
        var d = Path.Combine(root, id);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), $$"""{ "id": "{{id}}", "name": "{{id}}", "version": "{{version}}", "entry": "run.ps1" }""");
        File.WriteAllText(Path.Combine(d, "run.ps1"), script);
        return d;
    }

    [Fact]
    public void SeedBundled_InstallsOnce_UpdatesOnlyNewer_KeepsDisabled_AndRespectsRemoval()
    {
        Environment.SetEnvironmentVariable("VEYONSYNC_PLUGINS_NOACL", "1");
        var pkg = Tmp(); var root = Path.Combine(Tmp(), "Plugins"); // pasta ainda não existe
        Bundled(pkg, "diag", "1.0.0", "v1");
        Bundled(pkg, "cron", "1.0.0");
        Directory.CreateDirectory(Path.Combine(pkg, "sem-manifesto"));
        var log = new List<string>();

        Assert.Equal(2, ModuleManager.SeedBundled(pkg, root, log.Add));
        Assert.Equal(2, Plugins.Discover(root).Count(p => p.Usable));
        Assert.Contains(log, l => l.Contains("sem-manifesto")); // problema vira linha de log, não exceção
        Assert.Equal(0, ModuleManager.SeedBundled(pkg, root, log.Add)); // nada novo

        // Professor desativa "diag" e remove "cron".
        var diag = Plugins.Discover(root).Single(p => p.Manifest.Id == "diag");
        ModuleManager.SetEnabled(diag, false);
        ModuleManager.Uninstall(Plugins.Discover(root).Single(p => p.Manifest.Id == "cron"), root);

        // Versão nova de diag no pacote: atualiza, continua desativado; cron não volta.
        Bundled(pkg, "diag", "1.1.0", "v2");
        Assert.Equal(1, ModuleManager.SeedBundled(pkg, root, log.Add));
        var list = Plugins.Discover(root);
        var d = Assert.Single(list);
        Assert.Equal("1.1.0", d.Manifest.Version);
        Assert.False(d.Enabled);
        Assert.Equal("v2", File.ReadAllText(Path.Combine(d.Folder, "run.ps1")));

        // Versão igual ou mais velha no pacote nunca sobrescreve uma mais nova instalada à mão.
        Bundled(pkg, "diag", "1.0.5", "velho");
        Assert.Equal(0, ModuleManager.SeedBundled(pkg, root, log.Add));
        Assert.Equal("1.1.0", Plugins.Discover(root).Single().Manifest.Version);
        Assert.Equal(0, ModuleManager.SeedBundled(Path.Combine(pkg, "nao-existe"), root, log.Add));
    }

    [Fact]
    public void BundledModules_InSource_AreValid()
    {
        // Os módulos de exemplo que vão no pacote (src\modulos) passam pelas mesmas regras do painel.
        var dir = AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "modulos"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var mods = Plugins.Discover(Path.Combine(dir!, "modulos"));
        Assert.Equal(2, mods.Count);
        Assert.All(mods, m =>
        {
            Assert.Equal("", m.Problem);
            Assert.NotEqual(ToolkitCatalog.Other, ToolkitCatalog.Resolve(m.Manifest.Category).Key);
            Assert.False(m.Manifest.RequiresAdmin);
        });
    }

    [Fact]
    public void FindToolKitConsole_UsesProgramFilesFolder()
    {
        var pf = Tmp();
        Assert.Null(ToolkitCatalog.FindToolKitConsole(pf));
        var app = Path.Combine(pf, "VeyonSync ToolKit", "app");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "VeyonSync.ToolKit.Console.exe"), "");
        var found = ToolkitCatalog.FindToolKitConsole(pf);
        Assert.NotNull(found);
        Assert.EndsWith("VeyonSync.ToolKit.Console.exe", found!.Value.exe);
    }

    [Fact]
    public void RunLog_NewestFirst_SkipsCorruptLines_AndTrims()
    {
        var file = Path.Combine(Tmp(), "execucoes.jsonl");
        ToolkitLog.Append(new ToolkitRun { Tool = "A", Result = "aberto" }, file);
        File.AppendAllText(file, "{ linha corrompida\n");
        ToolkitLog.Append(new ToolkitRun { Tool = "B", Result = "cancelado", Detail = "linha 1\nlinha 2" }, file);
        var r = ToolkitLog.Recent(10, file);
        Assert.Equal(new[] { "B", "A" }, r.Select(x => x.Tool));
        Assert.Equal("cancelado", r[0].Result);
        Assert.Empty(ToolkitLog.Recent(10, Path.Combine(Tmp(), "nada.jsonl")));

        for (int i = 0; i < 1500; i++) ToolkitLog.Append(new ToolkitRun { Tool = "T" + i, Detail = new string('x', 300) }, file);
        Assert.True(File.ReadAllLines(file).Length <= 1000);
        Assert.Equal("T1499", ToolkitLog.Recent(1, file)[0].Tool);
    }

    [Fact]
    public void OneClickUpdate_BannerAppearsOncePerVersion_AndAutoCheckIsOnByDefault()
    {
        Assert.True(new ReleaseSettings().AutoCheck);
        Exception? err = null;
        var t = new Thread(() =>
        {
            try
            {
                var vm = PanelVm.Demo(false, 0);
                var found = new List<string>();
                vm.UpdateFound += found.Add;
                Assert.False(vm.ShowUpdate);
                vm.ApplyUpdate("2.2.5", false, "");
                vm.ApplyUpdate("2.2.5", false, "");   // o painel consulta a cada 5 s: avisa uma vez só
                Assert.True(vm.ShowUpdate);
                Assert.Equal("NOVA VERSÃO 2.2.5", vm.UpdateTitle);
                Assert.Equal("ATUALIZAR AGORA", vm.UpdateButton);
                vm.ApplyUpdate("2.2.5", true, "Baixando VeyonSync-THC-2.2.5-win-x64.vsupd");
                Assert.Equal("ATUALIZANDO O VEYON SYNC", vm.UpdateTitle);
                Assert.Contains("Baixando", vm.UpdateText);
                vm.ApplyUpdate("2.2.6", false, "");
                Assert.Equal(new[] { "2.2.5", "2.2.6" }, found);
                vm.ApplyUpdate(null, false, "");
                Assert.False(vm.ShowUpdate);
                Assert.True(vm.UpdateNowCmd.CanExecute(null));
            }
            catch (Exception e) { err = e; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (err != null) throw new Xunit.Sdk.XunitException(err.ToString());
    }

    [Fact]
    public void ToolkitVm_GroupsToolsByCategory_SearchesAll_AndListsModules()
    {
        Exception? err = null;
        var t = new Thread(() =>
        {
            try
            {
                var vm = new ToolkitVm(PanelVm.Demo(false, 3), "veyon", demo: true);
                Assert.Equal(8, vm.Categories.Count);
                Assert.Contains(vm.Items, i => i.Title == "Veyon Master");
                Assert.All(vm.Items, i => Assert.Equal("veyon", i.Category));

                // Sem a extensão, as telas do ToolKit aparecem indisponíveis, com o caminho para instalar.
                vm.Selected = vm.Categories.Single(c => c.Key == "windows");
                Assert.NotEmpty(vm.Items);
                Assert.All(vm.Items, i => { Assert.Equal("TOOLKIT", i.Source); Assert.False(i.Available); Assert.Equal("COMO INSTALAR", i.ActionLabel); });

                // Módulos vão para a categoria do plugin.json; desativados aparecem com aviso.
                vm.Selected = vm.Categories.Single(c => c.Key == "tempo");
                Assert.Contains(vm.Items, i => i.Title == "Cronômetro de aula" && i.IsModule && i.Available);
                vm.Selected = vm.Categories.Single(c => c.Key == ToolkitCatalog.ModuleCenter);
                Assert.True(vm.IsModuleCenter);
                Assert.Equal(3, vm.Modules.Count);
                Assert.Contains(vm.Modules, m => !m.ModuleEnabled && m.ToggleLabel == "ATIVAR");

                // Busca em todas as categorias: ignora acento, maiúsculas e a ordem das palavras.
                vm.SearchText = "historico TOOLKIT";
                Assert.False(vm.IsModuleCenter);
                Assert.Single(vm.Items);
                vm.SearchText = "toolkit histórico";
                Assert.Single(vm.Items);
                vm.SearchText = "cronometro";
                Assert.Contains(vm.Items, i => i.Title == "Cronômetro de aula");
                vm.SearchText = "rede";
                Assert.Contains(vm.Items, i => i.Title == "Rede");
                vm.SearchText = "";
                Assert.True(vm.IsModuleCenter);
            }
            catch (Exception e) { err = e; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (err != null) throw new Xunit.Sdk.XunitException(err.ToString());
    }
}
