using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using VeyonSync.Desktop;
using VeyonSync.Shared;

namespace VeyonSync.Panel;

/// <summary>Categoria na barra lateral do Toolkit.</summary>
public sealed class ToolkitCategoryVm(ToolkitCategory c) : ObservableObject
{
    int count;
    public ToolkitCategory Model { get; } = c;
    public string Key => Model.Key;
    public string Glyph => Model.Glyph;
    public string Label => Model.Title;
    public int Count { get => count; set { Set(ref count, value); Raise(nameof(CountText)); } }
    public string CountText => Count == 0 ? "" : Count.ToString();
}

/// <summary>
/// Um cartão do Toolkit: ferramenta do Veyon Sync, do Veyon, do VeyonSync ToolKit (extensão) ou um módulo.
/// </summary>
public sealed class ToolkitItem : ObservableObject
{
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Glyph { get; init; } = "";
    /// <summary>De onde vem: "VEYON SYNC", "VEYON", "TOOLKIT" ou "MÓDULO".</summary>
    public string Source { get; init; } = "";
    public string Category { get; init; } = "";
    public bool Available { get; init; } = true;
    public string Problem { get; init; } = "";
    public bool HasProblem => Problem != "";
    public string ActionLabel { get; init; } = "ABRIR";
    public bool HasAction => Run != null;
    public bool Admin { get; init; }
    internal Func<ToolkitVm, bool>? Run { get; init; }
    /// <summary>Para "+ mini menu": só ferramentas que são um arquivo executável.</summary>
    public string Path { get; init; } = "";
    public string Args { get; init; } = "";
    public string Kind { get; init; } = "";
    public bool CanPin => Available && Path != "" && File.Exists(Path);
    // Só módulos:
    public PluginInfo? Plugin { get; init; }
    public bool IsModule => Plugin != null;
    public bool ModuleEnabled => Plugin?.Enabled == true;
    public string ToggleLabel => ModuleEnabled ? "DESATIVAR" : "ATIVAR";
    public string Search => ToolkitVm.Fold($"{Title} {Detail} {Source}");
}

public sealed class ToolkitVm : ObservableObject
{
    readonly PanelVm panel;
    readonly bool demo;
    readonly List<ToolkitItem> all = new();

    public ToolkitVm(PanelVm panel, string? startCategory = null, bool demo = false)
    {
        this.panel = panel; this.demo = demo;
        foreach (var c in ToolkitCatalog.Categories) Categories.Add(new ToolkitCategoryVm(c));
        OpenCmd = new RelayCommand(p => { if (p is ToolkitItem i) Execute(i); });
        PinCmd = new RelayCommand(p => { if (p is ToolkitItem i) Pin(i); });
        ToggleCmd = new RelayCommand(p => { if (p is ToolkitItem i) Toggle(i); });
        RemoveCmd = new RelayCommand(p => { if (p is ToolkitItem i) Remove(i); });
        InstallZipCmd = new RelayCommand(_ => InstallZip());
        OpenFolderCmd = new RelayCommand(_ => { try { Native.RunAsUser(Directory.Exists(AppInfo.PluginsRoot) ? AppInfo.PluginsRoot : AppInfo.DataRoot); } catch (Exception e) { Say("err", e.Message); } });
        ReloadCmd = new RelayCommand(_ => { Reload(); Say("info", "Lista atualizada."); });
        UnlockCmd = new RelayCommand(_ => Unlock(), _ => !panel.Elevated);
        ClearSearchCmd = new RelayCommand(_ => SearchText = "");
        Reload();
        Selected = Categories.FirstOrDefault(c => c.Key == startCategory) ?? Categories[0];
    }

    // ------------------------------------------------------------------ estado
    public ObservableCollection<ToolkitCategoryVm> Categories { get; } = new();
    public ObservableCollection<ToolkitItem> Items { get; } = new();
    public ObservableCollection<ToolkitItem> Modules { get; } = new();
    public ObservableCollection<string> Runs { get; } = new();
    public bool Elevated => panel.Elevated;
    public bool Locked => !panel.Elevated;
    public string VersionText => "Veyon Sync " + AppInfo.Version;
    public string PluginsFolder => AppInfo.PluginsRoot;

    ToolkitCategoryVm? selected;
    public ToolkitCategoryVm? Selected
    {
        get => selected;
        set
        {
            if (value == null) return;
            if (!Set(ref selected, value)) return;
            if (search != "") { search = ""; Raise(nameof(SearchText)); Raise(nameof(Searching)); }
            Filter();
        }
    }
    public bool IsModuleCenter => search == "" && Selected?.Key == ToolkitCatalog.ModuleCenter;
    public bool IsCatalog => !IsModuleCenter;
    public string Heading => search != "" ? "Resultado da busca" : Selected?.Model.Title ?? "";
    public string SubHeading => search != "" ? $"\"{search}\" em todas as categorias" : Selected?.Model.Subtitle ?? "";
    public bool NoItems => IsCatalog && Items.Count == 0;
    public string EmptyText => search != "" ? "Nada encontrado com esse texto."
        : "Nenhuma ferramenta nesta categoria ainda. Módulos com esta categoria no plugin.json aparecem aqui.";

    string search = "";
    public string SearchText
    {
        get => search;
        set { if (Set(ref search, (value ?? "").Trim())) { Raise(nameof(Searching)); Filter(); } }
    }
    public bool Searching => search != "";

    // ToolKit (extensão)
    string toolKitState = "", toolKitDetail = ""; string toolKitKind = "info"; bool toolKitInstalled;
    public string ToolKitState { get => toolKitState; set => Set(ref toolKitState, value); }
    public string ToolKitDetail { get => toolKitDetail; set => Set(ref toolKitDetail, value); }
    public string ToolKitKind { get => toolKitKind; set => Set(ref toolKitKind, value); }
    public bool ToolKitInstalled { get => toolKitInstalled; set => Set(ref toolKitInstalled, value); }

    string status = "", statusKind = "info";
    public string Status { get => status; set => Set(ref status, value); }
    public string StatusKind { get => statusKind; set => Set(ref statusKind, value); }
    void Say(string kind, string msg) { StatusKind = kind; Status = msg; }

    // ------------------------------------------------------------------ montagem do catálogo
    public void Reload()
    {
        all.Clear();
        if (!demo) panel.LoadTools();
        AddCore();
        AddToolKit();
        AddModules();
        foreach (var c in Categories) c.Count = c.Key == ToolkitCatalog.ModuleCenter ? Modules.Count : all.Count(i => i.Category == c.Key);
        var other = all.Any(i => i.Category == ToolkitCatalog.Other);
        var otherVm = Categories.FirstOrDefault(c => c.Key == ToolkitCatalog.Other);
        if (other && otherVm == null) Categories.Add(new ToolkitCategoryVm(ToolkitCatalog.OtherCategory) { Count = all.Count(i => i.Category == ToolkitCatalog.Other) });
        else if (!other && otherVm != null) { if (Selected == otherVm) Selected = Categories[0]; Categories.Remove(otherVm); }
        else if (otherVm != null) otherVm.Count = all.Count(i => i.Category == ToolkitCatalog.Other);
        LoadRuns();
        Filter();
    }

    void AddCore()
    {
        // Controle do Veyon: as ferramentas oficiais encontradas + o que o Veyon Sync faz com elas.
        foreach (var t in panel.VeyonTools.Where(t => t.Launchable))
            all.Add(new ToolkitItem
            {
                Title = t.Name, Detail = t.Detail, Glyph = t.Glyph, Source = "VEYON", Category = "veyon", Path = t.Path, Args = t.Args, Kind = "veyon",
                Run = vm => vm.Launch(t.Name, "Veyon", t.Path, t.Args, false)
            });
        if (!panel.VeyonTools.Any(t => t.Launchable))
            all.Add(new ToolkitItem { Title = "Veyon", Detail = "Ferramentas oficiais do Veyon", Glyph = "", Source = "VEYON", Category = "veyon", Available = false, Problem = "Veyon não encontrado neste computador." });
        all.Add(Thc("Integração com o Veyon", "Prévia e aplicação da lista de computadores no Veyon Master", "", "veyon", "6"));
        all.Add(new ToolkitItem
        {
            Title = "Energia da sala", Detail = "Ligar (Wake-on-LAN) e desligar todos os computadores, com confirmação", Glyph = "",
            Source = "VEYON SYNC", Category = "veyon", ActionLabel = "ABRIR NO PAINEL",
            Run = vm => { vm.panel.ShowTab?.Invoke(4); vm.Log("Energia da sala", "Veyon Sync", false, "aberto", "aba Ações do painel"); return true; }
        });
        all.Add(Thc("Credenciamento", "Código de credenciamento e computadores novos", "", "veyon", "3"));

        all.Add(Thc("Atualizações e extensões", "Atualizar o Veyon Sync e instalar o VeyonSync ToolKit", "", "implantacao", "7"));
        all.Add(Thc("Computadores", "Inventário: nome, posição, alias, IP, versão e última comunicação", "", "relatorios", "1"));
        all.Add(Thc("Histórico", "Tudo o que aconteceu na sala, com filtro e exportação", "", "relatorios", "4"));
        all.Add(Thc("Mapa da sala", "Fileiras, corredores e posição de cada computador", "", "relatorios", "2"));
        all.Add(Thc("Erros", "Falhas de comunicação, integração e atualização", "", "diagnostico", "5"));
    }

    ToolkitItem Thc(string title, string detail, string glyph, string category, string page) => new()
    {
        Title = title, Detail = detail, Glyph = glyph, Source = "VEYON SYNC", Category = category,
        Run = vm => { var ok = vm.panel.OpenThcPage(page); vm.Log(title, "Veyon Sync", false, ok ? "aberto" : "falhou", "THC página " + page); return ok; }
    };

    /// <summary>Página do VeyonSync ToolKit Console (--page N) e a categoria onde ela aparece.</summary>
    static readonly (string title, string detail, string glyph, string cat, int page)[] ToolKitPages =
    {
        ("Limpeza", "Limpeza rápida, completa e profunda, com pré-visualização", "", "windows", 3),
        ("Armazenamento", "Espaço das unidades e maiores pastas", "", "windows", 4),
        ("Reparo do Windows", "SFC e DISM com acompanhamento (beta)", "", "windows", 9),
        ("Papéis de parede", "Imagens aprovadas para os alunos", "", "windows", 10),
        ("Central de Tarefas", "Executar tarefas em lote, com progresso e repetir falhas", "", "automacao", 2),
        ("Aplicativos", "Instalados, em execução e instalação EXE/MSI", "", "implantacao", 6),
        ("Projetos", "Projetos Unity, Adobe e Android Studio", "", "implantacao", 5),
        ("Estações", "Estações conhecidas pelo Veyon Sync, para escolher onde executar", "", "implantacao", 1),
        ("Histórico do ToolKit", "Operações do ToolKit, com filtro e exportação CSV", "", "relatorios", 11),
        ("Driver Doctor", "Teclado, mouse, USB e HID", "", "diagnostico", 7),
        ("Rede", "Adaptador, gateway, DNS e internet", "", "diagnostico", 8),
    };

    void AddToolKit()
    {
        var inst = demo ? null : ExtensionManager.Installed(ExtensionManager.ToolKitId);
        var console = inst?.ConsoleExe is { Length: > 0 } c && File.Exists(c) ? c : null;
        // Sem elevação o registro em ProgramData não é legível: procura o Console na pasta de programas.
        var found = demo ? null : ToolkitCatalog.FindToolKitConsole();
        if (console == null && found != null) console = found.Value.exe;
        ToolKitInstalled = console != null;
        if (inst == null && found != null)
        {
            ToolKitState = $"v{(found.Value.version == "" ? "?" : found.Value.version)} · INSTALADO"; ToolKitKind = "ok";
            ToolKitDetail = $"Teacher Console em {System.IO.Path.GetDirectoryName(found.Value.exe)}. As telas do ToolKit aparecem nas categorias com a etiqueta TOOLKIT (o Windows pede permissão ao abrir).";
        }
        else if (inst == null)
        {
            ToolKitState = "NÃO INSTALADO"; ToolKitKind = "info";
            ToolKitDetail = "O VeyonSync ToolKit é uma extensão opcional (limpeza, aplicativos, drivers, rede, reparo). Instale em Veyon Sync THC → Atualizações → Extensões.";
        }
        else if (console == null)
        {
            ToolKitState = $"v{inst.Version} · SEM CONSOLE"; ToolKitKind = "warn";
            ToolKitDetail = $"O ToolKit está registrado (perfil {inst.Profile}), mas o Teacher Console não foi encontrado. Reinstale pelo Veyon Sync THC → Atualizações.";
        }
        else
        {
            ToolKitState = $"v{inst.Version} · INSTALADO"; ToolKitKind = "ok";
            ToolKitDetail = $"Instalado em {inst.InstallPath}. As telas do ToolKit aparecem nas categorias com a etiqueta TOOLKIT.";
        }
        foreach (var p in ToolKitPages)
            all.Add(new ToolkitItem
            {
                Title = p.title, Detail = p.detail, Glyph = p.glyph, Source = "TOOLKIT", Category = p.cat, Admin = true,
                Available = console != null,
                Problem = console != null ? "" : "Requer a extensão VeyonSync ToolKit.",
                ActionLabel = console != null ? "ABRIR" : "COMO INSTALAR",
                Run = console != null
                    ? vm => vm.Launch(p.title, "ToolKit", console, "--page " + p.page, false, viaShell: true)
                    : vm => { var ok = vm.panel.OpenThcPage("7"); if (ok) vm.Say("info", "Abrindo Atualizações: o ToolKit fica em Extensões."); return ok; }
            });
    }

    void AddModules()
    {
        Modules.Clear();
        var list = demo ? DemoModules() : Plugins.Discover();
        foreach (var p in list)
        {
            var m = p.Manifest;
            var cat = ToolkitCatalog.Resolve(m.Category);
            var item = new ToolkitItem
            {
                Title = m.Name, Glyph = "", Source = "MÓDULO", Category = cat.Key, Plugin = p, Admin = m.RequiresAdmin,
                Detail = string.Join(" · ", new[] { m.Version == "" ? "" : "v" + m.Version, m.Description }.Where(x => !string.IsNullOrWhiteSpace(x))),
                Available = p.Usable, Path = p.EntryPath, Args = m.Args, Kind = "plugin",
                Problem = p.Problem != "" ? p.Problem : p.Enabled ? "" : "Desativado.",
                Run = p.Usable ? vm => vm.Launch(m.Name, "Módulo " + m.Id, p.EntryPath, m.Args, m.RequiresAdmin) : null
            };
            Modules.Add(item);
            // Na Central de Módulos aparecem todos; na categoria do módulo, também os desativados (com o aviso).
            if (cat.Key != ToolkitCatalog.ModuleCenter) all.Add(item);
        }
        Raise(nameof(NoModules));
    }

    public bool NoModules => Modules.Count == 0;

    void Filter()
    {
        Items.Clear();
        var words = Fold(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<ToolkitItem> q = search != ""
            ? all.Where(i => words.All(w => i.Search.Contains(w)))
            : all.Where(i => i.Category == Selected?.Key);
        foreach (var i in q.OrderByDescending(i => i.Available).ThenBy(i => i.Source == "MÓDULO").ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)) Items.Add(i);
        foreach (var n in new[] { nameof(IsModuleCenter), nameof(IsCatalog), nameof(Heading), nameof(SubHeading), nameof(NoItems), nameof(EmptyText) }) Raise(n);
    }

    /// <summary>Minúsculas e sem acento: "Histórico" e "historico" casam.</summary>
    internal static string Fold(string s)
    {
        var d = (s ?? "").ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(d.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    // ------------------------------------------------------------------ abrir e registrar
    void Execute(ToolkitItem i)
    {
        if (i.Run == null) return;
        if (demo) { Say("ok", i.Title + " aberto."); return; }
        i.Run(this);
        LoadRuns();
    }

    /// <summary>Abre uma ferramenta e grava no registro. Módulos que pedem administrador confirmam antes.</summary>
    internal bool Launch(string name, string source, string path, string args, bool admin, bool viaShell = false)
    {
        try
        {
            if (admin && !Ask(() => ThemedDialog.Confirm("Abrir como administrador", $"\"{name}\" pede permissão de administrador.", new[] { path }, primary: "Abrir")))
            { Log(name, source, admin, "cancelado", ""); return false; }
            if (viaShell) Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(path) ?? "" });
            else PanelVm.Launch(path, args, admin);
            Say("ok", name + " aberto.");
            Log(name, source, admin, "aberto", "");
            return true;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            Say("info", "Abertura cancelada no aviso do Windows.");
            Log(name, source, admin, "cancelado", "aviso do Windows recusado");
            return false;
        }
        catch (Exception e)
        {
            Say("err", $"Não foi possível abrir {name}: {e.Message}");
            Log(name, source, admin, "falhou", e.Message);
            return false;
        }
    }

    internal void Log(string tool, string source, bool admin, string result, string detail)
    {
        if (demo) return;
        ToolkitLog.Append(new ToolkitRun { Tool = tool, Source = source, Admin = admin, Result = result, Detail = detail });
    }

    void LoadRuns()
    {
        if (demo) return;
        Runs.Clear();
        foreach (var r in ToolkitLog.Recent(8))
            Runs.Add($"{r.Ts.ToLocalTime():dd/MM HH:mm}  {r.Tool} · {r.Result}{(r.Detail == "" ? "" : " · " + r.Detail)}");
        Raise(nameof(NoRuns));
    }
    public bool NoRuns => Runs.Count == 0;

    bool Ask(Func<bool> dialog) => panel.DialogHost != null ? panel.DialogHost(dialog) : dialog();

    void Pin(ToolkitItem i)
    {
        if (!i.CanPin) return;
        if (panel.Prefs.Current.Any(s => string.Equals(s.Path, i.Path, StringComparison.OrdinalIgnoreCase) && s.Args == i.Args)) { Say("info", $"{i.Title} já está no mini menu."); return; }
        panel.Prefs.Current.Add(new Shortcut { Name = i.Title, Path = i.Path, Args = i.Args, Kind = i.Kind, Category = ToolkitCatalog.ByKey(i.Category)?.Title ?? "Toolkit", Admin = false });
        panel.SaveShortcutsPublic();
        Say("ok", $"{i.Title} adicionado ao mini menu (aba Início do painel).");
    }

    // ------------------------------------------------------------------ Central de Módulos (exige desbloqueio)
    bool NeedAdmin()
    {
        if (panel.Elevated) return true;
        Say("info", "Instalar, ativar e remover módulos precisa do painel desbloqueado. Confirme o aviso do Windows.");
        Unlock();
        return false;
    }

    void Unlock()
    {
        panel.ReopenToolkit = Selected?.Key ?? ToolkitCatalog.ModuleCenter;
        panel.UnlockCmd.Execute(null);
    }

    void InstallZip()
    {
        if (!NeedAdmin()) return;
        string? file = null;
        Ask(() =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Escolher pacote de módulo (.zip)", Filter = "Pacote de módulo (*.zip)|*.zip" };
            file = d.ShowDialog() == true ? d.FileName : null;
            return file != null;
        });
        if (file == null) return;
        var check = ModuleManager.Inspect(file);
        if (!check.Ok) { Say("err", "Pacote recusado: " + check.Problem); return; }
        var m = check.Manifest;
        var existing = Plugins.Discover().FirstOrDefault(p => string.Equals(p.Manifest.Id, m.Id, StringComparison.OrdinalIgnoreCase));
        var bullets = new List<string>
        {
            $"Id: {m.Id}" + (m.Version == "" ? "" : $" · versão {m.Version}"),
            $"Categoria: {ToolkitCatalog.Resolve(m.Category).Title}",
            $"Abre: {m.Entry}" + (m.RequiresAdmin ? " (como administrador)" : ""),
            $"{check.Files} arquivo(s), {check.Bytes / 1048576.0:0.0} MB",
        };
        if (m.Requires.Count > 0) bullets.Add("Depende de: " + string.Join(", ", m.Requires));
        if (existing != null) bullets.Add($"Substitui a versão instalada ({(existing.Manifest.Version == "" ? "sem versão" : existing.Manifest.Version)}); a anterior fica guardada em {ModuleManager.BackupDir}.");
        if (!Ask(() => ThemedDialog.Confirm(existing == null ? "Instalar módulo" : "Atualizar módulo", $"\"{m.Name}\" — {(m.Description == "" ? "sem descrição" : m.Description)}",
                bullets, warning: "Um módulo é um programa: instale só pacotes de quem você confia. Ele roda em processo separado e não altera o Veyon Sync.",
                primary: existing == null ? "Instalar" : "Atualizar"))) return;
        try
        {
            var msg = ModuleManager.Install(file);
            Log(m.Name, "Central de Módulos", true, "instalado", System.IO.Path.GetFileName(file));
            Reload();
            Say("ok", msg);
        }
        catch (Exception e) { Say("err", "Instalação recusada: " + e.Message); }
    }

    void Toggle(ToolkitItem i)
    {
        if (i.Plugin == null || !NeedAdmin()) return;
        var enable = !i.Plugin.Enabled;
        try
        {
            ModuleManager.SetEnabled(i.Plugin, enable);
            Log(i.Title, "Central de Módulos", true, enable ? "ativado" : "desativado", "");
            Reload();
            Say("ok", enable ? $"\"{i.Title}\" ativado." : $"\"{i.Title}\" desativado. Os arquivos continuam na pasta.");
        }
        catch (Exception e) { Say("err", e.Message); }
    }

    void Remove(ToolkitItem i)
    {
        if (i.Plugin == null || !NeedAdmin()) return;
        var dependents = Plugins.Discover().Where(p => p.Manifest.Requires.Contains(i.Plugin.Manifest.Id, StringComparer.OrdinalIgnoreCase)).Select(p => p.Manifest.Name).ToList();
        var bullets = new List<string> { "A pasta vai para " + ModuleManager.BackupDir + " (dá para recuperar copiando de volta).", "Atalhos do mini menu para este módulo ficam esmaecidos." };
        if (dependents.Count > 0) bullets.Add("Deixam de funcionar: " + string.Join(", ", dependents));
        if (!Ask(() => ThemedDialog.Confirm("Remover módulo", $"Remover \"{i.Title}\" deste computador?", bullets, primary: "Remover", danger: true))) return;
        try
        {
            var where = ModuleManager.Uninstall(i.Plugin);
            Log(i.Title, "Central de Módulos", true, "removido", where);
            Reload();
            Say("ok", $"\"{i.Title}\" removido. Cópia guardada em {where}.");
        }
        catch (Exception e) { Say("err", "Não foi possível remover: " + e.Message); }
    }

    // ------------------------------------------------------------------ comandos
    public ICommand OpenCmd { get; }
    public ICommand PinCmd { get; }
    public ICommand ToggleCmd { get; }
    public ICommand RemoveCmd { get; }
    public ICommand InstallZipCmd { get; }
    public ICommand OpenFolderCmd { get; }
    public ICommand ReloadCmd { get; }
    public ICommand UnlockCmd { get; }
    public ICommand ClearSearchCmd { get; }

    static List<PluginInfo> DemoModules() => new()
    {
        new() { Folder = "x", EntryPath = "x", Manifest = new PluginManifest { Id = "diagnostico-veyon", Name = "Diagnóstico do Veyon", Version = "1.0.0", Category = "Diagnostics", Description = "Confere serviços, portas e versões e salva um relatório" } },
        new() { Folder = "x", EntryPath = "x", Manifest = new PluginManifest { Id = "cronometro-aula", Name = "Cronômetro de aula", Version = "1.0.0", Category = "Time Center", Description = "Contagem regressiva em tela cheia ou janela" } },
        new() { Folder = "x", EntryPath = "x", Enabled = false, Manifest = new PluginManifest { Id = "relatorio-diario", Name = "Relatório diário", Version = "0.3.0", Category = "Reports Center", Description = "Resumo de uso da sala" } },
    };
}
