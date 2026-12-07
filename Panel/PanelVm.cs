using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using VeyonSync.Desktop;
using VeyonSync.Shared;

namespace VeyonSync.Panel;

public sealed class TabEntry(int index, string glyph, string label) : ObservableObject
{
    bool visible = true, selected;
    public int Index { get; } = index;
    public string Glyph { get; } = glyph;
    public string Label { get; } = label;
    public bool Visible { get => visible; set => Set(ref visible, value); }
    public bool Selected { get => selected; set => Set(ref selected, value); }
}

/// <summary>Um posto no mapa da sala.</summary>
public sealed class MachineCell : ObservableObject
{
    bool selected;
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public string Name { get; init; } = "";
    public string Tip { get; init; } = "";
    public bool Online { get; init; }
    public bool Empty { get; init; }
    /// <summary>Só ocupa lugar para alinhar as fileiras; não aparece.</summary>
    public bool Filler { get; init; }
    public bool Selected { get => selected; set => Set(ref selected, value); }
}

public sealed class MapLine
{
    public string Name { get; init; } = "";
    public List<MachineCell> Cells { get; init; } = new();
}

/// <summary>Ferramenta do Veyon ou módulo (plugin) listado no painel.</summary>
public sealed class ToolRow
{
    public string Name { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Path { get; init; } = "";
    public string Args { get; init; } = "";
    public string Glyph { get; init; } = "\uE74C";
    public string Kind { get; init; } = "veyon";
    public bool Admin { get; init; }
    /// <summary>Pode ser aberto por um clique (tem janela e não foi recusado).</summary>
    public bool Launchable { get; init; }
    public string Problem { get; init; } = "";
    public bool HasProblem => Problem != "";
}

public sealed class ShortcutVm(Shortcut model) : ObservableObject
{
    public Shortcut Model { get; } = model;
    public string Name { get => Model.Name; set { Model.Name = value ?? ""; Raise(); } }
    public string Category { get => Model.Category; set { Model.Category = value ?? ""; Raise(); } }
    public string Glyph { get => Model.Glyph; set { Model.Glyph = value ?? ""; Raise(); Raise(nameof(HasGlyph)); } }
    public bool Admin { get => Model.Admin; set { Model.Admin = value; Raise(); } }
    public bool HasGlyph => Model.Glyph != "";
    public ImageSource? Icon { get; } = Native.IconOf(model.Path);
    public bool Missing => !File.Exists(Model.Path);
    public string Tip => Missing ? $"{Model.Name}\nArquivo não encontrado: {Model.Path}" : Model.Name + (Model.Admin ? "\n(abre como administrador)" : "");
}

public sealed class PanelVm : ObservableObject
{
    readonly Ipc.Client admin = new(AppInfo.TeacherPipe);
    readonly Ipc.Client status = new(AppInfo.TeacherStatusPipe);
    static readonly TimeSpan T10 = TimeSpan.FromSeconds(10);
    public PanelPrefs Prefs { get; }
    public bool Elevated { get; }
    public bool Locked => !Elevated;
    readonly bool demo;

    // Pedidos que só a janela/aplicação sabem atender.
    public event Action? ElevateRequested, LockRequested, PrefsChanged, StatusChanged;
    public Func<Func<bool>, bool>? DialogHost;
    // 2.2.4 — Toolkit: abrir a janela (categoria opcional), mostrar uma aba do painel e reabrir o Toolkit após desbloquear.
    public event Action<string?>? ToolkitRequested;
    public Action<int>? ShowTab;
    public string? ReopenToolkit { get; set; }
    // 2.2.4 — atualização com um clique: desbloquear e já instalar; o App agenda a volta do painel.
    public event Action? UpdateElevateRequested, UpdateStarting;
    public event Action<string>? UpdateFound;
    // 2.2.5 — pedido de ajuda de um aluno (computador): o App mostra o aviso na bandeja.
    public event Action<string>? HelpRequested;
    DateTimeOffset helpSeen = DateTimeOffset.Now.AddMinutes(-2);

    public PanelVm(PanelPrefs prefs, bool elevated, bool demo = false)
    {
        Prefs = prefs; Elevated = elevated; this.demo = demo;
        Tabs = new()
        {
            new(0, "\uE80F", "INÍCIO"), new(1, "\uE8D7", "CREDENC."), new(2, "\uE7F4", "VEYON"),
            new(3, "\uEA86", "PLUGINS"), new(4, "\uE945", "AÇÕES"), new(5, "\uE713", "CONFIG.")
        };
        Tabs[2].Visible = prefs.ShowVeyon; Tabs[3].Visible = prefs.ShowPlugins;
        tab = Tabs[Math.Clamp(prefs.LastTab, 0, 5)].Visible ? prefs.LastTab : 0;
        Tabs[tab].Selected = true;

        GoCmd = new RelayCommand(p => { if (p is TabEntry t) Tab = t.Index; else if (p is string s && int.TryParse(s, out var n)) Tab = n; });
        UnlockCmd = new RelayCommand(_ => ElevateRequested?.Invoke(), _ => Locked);
        LockCmd = new RelayCommand(_ => LockRequested?.Invoke(), _ => Elevated);
        RefreshCmd = new AsyncCommand(_ => RefreshAsync());
        SelectCellCmd = new RelayCommand(p => SelectedCell = p is MachineCell c && !c.Empty && c != SelectedCell ? c : null);

        StartPairingCmd = new AsyncCommand(async _ => { if (!Need()) return; ApplyPairing(await admin.CallAsync<PairingInfo>("pairing.start")); Say("ok", "Credenciamento aberto. O código troca sozinho a cada computador."); }, _ => Locked || !PairingActive);
        StopPairingCmd = new AsyncCommand(async _ =>
        {
            if (!Need()) return;
            if (!Ask(() => ThemedDialog.Confirm("Parar credenciamento", "O código atual deixa de valer e nenhum computador novo consegue se credenciar.",
                    warning: "Os computadores já credenciados, os certificados e o histórico não são alterados.", primary: "Parar credenciamento"))) return;
            ApplyPairing(await admin.CallAsync<PairingInfo>("pairing.stop"));
            Say("info", "Credenciamento parado.");
        }, _ => Locked || PairingActive);
        NewCodeCmd = new AsyncCommand(async _ => { if (!Need()) return; await admin.CallAsync("code.new"); await LoadPairingAsync(); }, _ => Elevated && PairingActive);
        CopyCodeCmd = new RelayCommand(_ => { try { System.Windows.Clipboard.SetText(Code); Say("ok", "Código copiado."); } catch (Exception) { } }, _ => Code != "");
        SaveAliasCmd = new AsyncCommand(async _ =>
        {
            if (!Need() || AliasTarget == null) return;
            await admin.CallAsync("machine.alias", new { agentId = AliasTarget.Id, alias = AliasText });
            Say("ok", AliasText.Trim() == "" ? $"Alias de {AliasTarget.Name} removido." : $"{AliasTarget.Name} agora é {AliasText.Trim().ToUpperInvariant()}.");
            await RefreshAsync();
        }, _ => AliasTarget != null);

        CollectCmd = new AsyncCommand(async _ =>
        {
            if (!Need()) return;
            var ids = SelectedCell != null ? new List<string> { SelectedCell.Id } : new List<string>();
            var r = await admin.CallAsync<CollectRound>("collect.request", new { agentIds = ids });
            ActionResult = $"Coleta pedida para {r?.Total ?? ids.Count} computador(es). As respostas chegam na próxima comunicação de cada um.";
            Say("ok", "Coleta solicitada.");
        });
        OpenThcCmd = new RelayCommand(p => OpenThc(p as string));
        OpenVeyonCmd = new RelayCommand(_ => { var m = VeyonTools.FirstOrDefault(t => t.Launchable && t.Path.EndsWith("veyon-master.exe", StringComparison.OrdinalIgnoreCase)); if (m == null) Say("err", "Veyon Master não encontrado neste computador."); else RunTool(m); });
        PowerOnCmd = new AsyncCommand(_ => PowerAsync("on"), _ => !Busy);
        PowerOffCmd = new AsyncCommand(_ => PowerAsync("off"), _ => !Busy);

        RunToolCmd = new RelayCommand(p => { if (p is ToolRow t) RunTool(t); });
        AddToolCmd = new RelayCommand(p =>
        {
            if (p is not ToolRow t || !t.Launchable) return;
            if (Prefs.Current.Any(s => string.Equals(s.Path, t.Path, StringComparison.OrdinalIgnoreCase) && s.Args == t.Args)) { Say("info", $"{t.Name} já está no mini menu."); return; }
            Prefs.Current.Add(new Shortcut { Name = t.Name, Path = t.Path, Args = t.Args, Kind = t.Kind, Category = t.Kind == "plugin" ? "Plugins" : "Veyon", Admin = false });
            SaveShortcuts(); Say("ok", $"{t.Name} adicionado ao mini menu.");
        });
        RunShortcutCmd = new RelayCommand(p => { if (p is ShortcutVm s) RunShortcut(s); });
        RemoveShortcutCmd = new RelayCommand(p => { if (p is ShortcutVm s) { Prefs.Current.Remove(s.Model); SaveShortcuts(); Say("info", $"Atalho \"{s.Name}\" removido (o programa continua instalado)."); } });
        MoveUpCmd = new RelayCommand(p => Move(p as ShortcutVm, -1));
        MoveDownCmd = new RelayCommand(p => Move(p as ShortcutVm, +1));
        AddProgramCmd = new RelayCommand(_ => AddProgram());
        CycleGlyphCmd = new RelayCommand(p =>
        {
            // Troca o ícone: primeiro o do próprio programa, depois os símbolos da lista.
            if (p is not ShortcutVm s) return;
            var i = Array.IndexOf(Glyphs, s.Glyph);
            s.Glyph = Glyphs[(i + 1) % Glyphs.Length];
            Prefs.Save();
        });
        SaveShortcutsCmd = new RelayCommand(_ => { Prefs.Save(); Raise(nameof(Categories)); });
        OpenPluginsFolderCmd = new RelayCommand(_ => { try { Native.RunAsUser(Directory.Exists(AppInfo.PluginsRoot) ? AppInfo.PluginsRoot : AppInfo.DataRoot); } catch (Exception e) { Say("err", e.Message); } });
        OpenToolkitCmd = new RelayCommand(p => ToolkitRequested?.Invoke(p as string));
        UpdateNowCmd = new AsyncCommand(_ => UpdateNowAsync(), _ => !Busy && !updateBusy && !updateStarted);

        LoadShortcuts();
        LoadTools();
    }

    // ------------------------------------------------------------------ navegação e estado geral
    public ObservableCollection<TabEntry> Tabs { get; }
    int tab;
    public int Tab
    {
        get => tab;
        set
        {
            if (value < 0 || value > 5 || !Tabs[value].Visible) value = 0;
            if (!Set(ref tab, value)) return;
            foreach (var t in Tabs) t.Selected = t.Index == value;
            Prefs.LastTab = value; Prefs.Save();
            if (value is 2 or 3) LoadTools();
            if (!demo) _ = RefreshAsync();
        }
    }

    bool serviceOk, busy; string statusLine = "", statusKind = "info", commText = "aguardando o serviço…";
    public bool ServiceOk { get => serviceOk; set { if (Set(ref serviceOk, value)) StatusChanged?.Invoke(); } }
    public bool Busy { get => busy; set => Set(ref busy, value); }
    public string StatusLine { get => statusLine; set => Set(ref statusLine, value); }
    public string StatusKind { get => statusKind; set => Set(ref statusKind, value); }
    public string CommText { get => commText; set => Set(ref commText, value); }
    public string LockText => Elevated ? "LIBERADO" : "SÓ LEITURA";
    public string VersionText => "v" + AppInfo.Version;

    public void Say(string kind, string msg) { StatusKind = kind; StatusLine = msg; }

    /// <summary>Funções que mudam alguma coisa exigem o painel desbloqueado: se não estiver, pede.</summary>
    bool Need()
    {
        if (Elevated) return true;
        Say("info", "Esta função precisa do painel desbloqueado. Confirme o aviso do Windows.");
        ElevateRequested?.Invoke();
        return false;
    }

    bool Ask(Func<bool> dialog) => DialogHost != null ? DialogHost(dialog) : dialog();

    // ------------------------------------------------------------------ início: contadores, mapa, atividades
    PanelStatus? st;
    public string LabTitle => st == null ? "VEYON SYNC" : "LAB " + st.Lab.ToUpperInvariant();
    public string LabSub => st == null ? "" : (string.IsNullOrWhiteSpace(st.LabName) ? st.TeacherName : st.LabName);
    public int Online => st?.Online ?? 0;
    public int Offline => st?.Offline ?? 0;
    public string TotalText => st == null ? "" : $"{st.Machines.Count} computador(es) cadastrado(s)";
    public bool HasMachines => st is { Machines.Count: > 0 };
    public bool NoMachines => st != null && st.Machines.Count == 0;
    public string TrayText => st == null ? "Veyon Sync — sem resposta do serviço" : $"Veyon Sync · Lab {st.Lab} · {st.Online} ligado(s), {st.Offline} sem comunicação";
    public ObservableCollection<MapLine> MapLines { get; } = new();
    public ObservableCollection<string> Recent { get; } = new();
    public ObservableCollection<PanelMachine> AliasMachines { get; } = new();

    MachineCell? selectedCell;
    public MachineCell? SelectedCell
    {
        get => selectedCell;
        set
        {
            if (selectedCell != null) selectedCell.Selected = false;
            Set(ref selectedCell, value);
            if (value != null) value.Selected = true;
            Raise(nameof(HasSelection)); Raise(nameof(SelectionText)); Raise(nameof(CollectLabel));
            if (value != null) AliasTarget = AliasMachines.FirstOrDefault(m => m.Id == value.Id) ?? AliasTarget;
        }
    }
    public bool HasSelection => SelectedCell != null;
    public string SelectionText => SelectedCell == null ? "" : SelectedCell.Tip.Replace("\n", " · ");
    public string CollectLabel => SelectedCell == null ? "COLETAR DADOS" : "COLETAR DESTE PC";

    public void Apply(PanelStatus s)
    {
        st = s;
        var keep = SelectedCell?.Id;
        var byId = s.Machines.ToDictionary(m => m.Id);
        // Todas as fileiras com o mesmo número de colunas: 7 no mínimo, ou a fileira mais larga do mapa.
        int cols = Math.Max(7, s.Map?.Rows.Select(r => r.Slots.Count).DefaultIfEmpty(0).Max() ?? 0);
        MachineCell Cell(PanelMachine m) => new()
        {
            Id = m.Id, Name = m.Name, Online = m.Online,
            Label = Short(!string.IsNullOrWhiteSpace(m.Alias) ? m.Alias! : !string.IsNullOrWhiteSpace(m.Position) ? m.Position : m.Name, cols),
            Tip = $"{m.Name}{(string.IsNullOrWhiteSpace(m.Position) ? "" : " · " + m.Position)}\n{(m.Online ? "ligado" : "sem comunicação")}" +
                  (m.LastSeen is { } t ? $" · visto {t.ToLocalTime():dd/MM HH:mm}" : "")
        };
        MapLines.Clear();
        var placed = new HashSet<string>();
        if (s.Map is { Rows.Count: > 0 } && s.Map.Rows.Any(r => r.Slots.Any(x => x != null && byId.ContainsKey(x))))
        {
            foreach (var row in s.Map.Rows)
            {
                var line = new MapLine { Name = row.Name };
                foreach (var slot in row.Slots)
                {
                    if (slot != null && byId.TryGetValue(slot, out var m)) { line.Cells.Add(Cell(m)); placed.Add(slot); }
                    else line.Cells.Add(new MachineCell { Empty = true });
                }
                if (line.Cells.Count > 0) MapLines.Add(line);
            }
        }
        var rest = s.Machines.Where(m => !placed.Contains(m.Id))
            .OrderBy(m => Naming.PositionNumber(m.Position) ?? int.MaxValue).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        for (int i = 0; i < rest.Count; i += cols)
            MapLines.Add(new MapLine { Name = placed.Count > 0 && i == 0 ? "fora do mapa" : "", Cells = rest.Skip(i).Take(cols).Select(Cell).ToList() });
        foreach (var line in MapLines)
            while (line.Cells.Count < cols) line.Cells.Add(new MachineCell { Empty = true, Filler = true });
        SelectedCell = keep == null ? null : MapLines.SelectMany(l => l.Cells).FirstOrDefault(c => c.Id == keep);

        Recent.Clear();
        // 2.2.5: pedidos de ajuda dos últimos 30 min ficam no topo das atividades.
        foreach (var h in s.Help.Take(3)) Recent.Add($"{h.Ts.ToLocalTime():HH:mm}  ✋ {h.Machine} pediu ajuda");
        foreach (var e in s.Recent.Take(5 - Math.Min(3, s.Help.Count))) Recent.Add($"{e.Ts.ToLocalTime():HH:mm}  {e.Kind}{(string.IsNullOrWhiteSpace(e.Machine) ? "" : " · " + e.Machine)}");
        foreach (var h in s.Help.Where(h => h.Ts > helpSeen).OrderBy(h => h.Ts)) HelpRequested?.Invoke(h.Machine);
        if (s.Help.Count > 0) helpSeen = s.Help.Max(h => h.Ts) > helpSeen ? s.Help.Max(h => h.Ts) : helpSeen;

        var target = AliasTarget?.Id;
        AliasMachines.Clear();
        foreach (var m in s.Machines.OrderBy(m => Naming.PositionNumber(m.Position) ?? int.MaxValue).ThenBy(m => m.Name)) AliasMachines.Add(m);
        aliasTarget = AliasMachines.FirstOrDefault(m => m.Id == target);
        Raise(nameof(AliasTarget));

        if (!Elevated) { PairingActive = s.PairingActive; PairingCount = s.PairingCount; }
        ApplyUpdate(s.UpdateVersion, s.UpdateBusy, s.UpdateStage);
        CommText = $"serviço respondendo · {DateTime.Now:HH:mm:ss}";
        foreach (var n in new[] { nameof(LabTitle), nameof(LabSub), nameof(Online), nameof(Offline), nameof(TotalText), nameof(HasMachines), nameof(NoMachines), nameof(TrayText) }) Raise(n);
        StatusChanged?.Invoke();
    }

    /// <summary>Etiqueta do posto. Em salas largas (mais de 8 colunas) sobra pouco espaço: fica só o número.</summary>
    internal static string Short(string s, int cols = 7)
    {
        if (cols > 8)
        {
            var digits = new string(s.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (digits.Length > 0) return digits;
            return s.Length <= 3 ? s : s[..3];
        }
        return s.Length <= 7 ? s : s[..6] + "…";
    }

    public async Task RefreshAsync()
    {
        if (demo) return;
        try
        {
            var s = await (Elevated ? admin : status).CallAsync<PanelStatus>("panel.status", null, T10) ?? throw new IpcException("Resposta vazia do serviço.");
            Apply(s);
            ServiceOk = true;
            if (StatusKind == "err") Say("info", "");
            if (Elevated && Tab == 1) await LoadPairingAsync();
        }
        catch (Exception e)
        {
            ServiceOk = false; st = null;
            CommText = "sem resposta do serviço";
            Raise(nameof(TrayText));
            Say("err", e.Message);
            StatusChanged?.Invoke();
        }
    }

    // ------------------------------------------------------------------ atualização com um clique (2.2.4)
    string? updateVersion; bool updateBusy, updateStarted; string updateStage = "";
    public bool ShowUpdate => updateVersion != null || updateBusy || updateStarted;
    public string UpdateTitle => updateBusy || updateStarted ? "ATUALIZANDO O VEYON SYNC" : $"NOVA VERSÃO {updateVersion}";
    public string UpdateText => updateBusy || updateStarted
        ? (updateStage != "" ? updateStage : "Baixando e conferindo o pacote…") + " O painel fecha e volta sozinho."
        : $"Você tem a {AppInfo.Version}. Com backup; o computador não reinicia.";
    public string UpdateButton => updateBusy || updateStarted ? "AGUARDE…" : "ATUALIZAR AGORA";

    internal void ApplyUpdate(string? version, bool busy, string stage)
    {
        var isNew = version != null && version != updateVersion;
        updateVersion = version; updateBusy = busy; updateStage = stage ?? "";
        foreach (var n in new[] { nameof(ShowUpdate), nameof(UpdateTitle), nameof(UpdateText), nameof(UpdateButton) }) Raise(n);
        if (isNew) UpdateFound?.Invoke(version!);
    }

    /// <summary>
    /// Um clique: travado → pede o desbloqueio (UAC) e o painel reabre já instalando (--update-now);
    /// desbloqueado → manda o serviço baixar, conferir e instalar. O serviço faz backup e volta sozinho se falhar.
    /// </summary>
    internal async Task UpdateNowAsync()
    {
        if (!Elevated)
        {
            Say("info", "Confirme o aviso do Windows: a atualização começa logo em seguida.");
            UpdateElevateRequested?.Invoke();
            return;
        }
        updateStarted = true; ApplyUpdate(updateVersion, updateBusy, "Baixando e conferindo o pacote…");
        Say("info", updateVersion == null ? "Procurando a versão nova no GitHub…" : $"Baixando a versão {updateVersion}…");
        try
        {
            UpdateStarting?.Invoke();
            var r = await admin.CallAsync<ReleaseStatus>("release.install", null, TimeSpan.FromMinutes(30));
            Say("ok", "Pacote conferido. Instalando: o serviço reinicia e o painel volta sozinho em instantes.");
            ApplyUpdate(r?.AvailableVersion ?? updateVersion, true, "Instalando…");
        }
        catch (Exception e)
        {
            updateStarted = false;
            ApplyUpdate(updateVersion, false, "");
            Say("err", "Atualização não feita: " + e.Message);
        }
    }

    // ------------------------------------------------------------------ credenciamento
    bool pairingActive; int pairingCount; string code = "", codeInfo = ""; double codeLeftPct; DateTimeOffset? codeExpires;
    public bool PairingActive { get => pairingActive; set { Set(ref pairingActive, value); Raise(nameof(PairingStateText)); Raise(nameof(ShowCode)); Raise(nameof(ShowNoCode)); } }
    public string PairingStateText => PairingActive ? "CREDENCIAMENTO ABERTO" : "CREDENCIAMENTO PARADO";
    public int PairingCount { get => pairingCount; set { Set(ref pairingCount, value); Raise(nameof(PairingCountText)); } }
    public string PairingCountText => PairingCount == 0 ? "nenhum computador nesta sessão" : PairingCount == 1 ? "1 computador nesta sessão" : $"{PairingCount} computadores nesta sessão";
    public string Code { get => code; set { Set(ref code, value); Raise(nameof(CodeA)); Raise(nameof(CodeB)); } }
    public IReadOnlyList<string> CodeA => Code.Length == 8 ? Code[..4].Select(c => c.ToString()).ToList() : Array.Empty<string>();
    public IReadOnlyList<string> CodeB => Code.Length == 8 ? Code[4..].Select(c => c.ToString()).ToList() : Array.Empty<string>();
    public string CodeInfo { get => codeInfo; set => Set(ref codeInfo, value); }
    public double CodeLeftPct { get => codeLeftPct; set => Set(ref codeLeftPct, value); }
    public bool ShowCode => Elevated && PairingActive;
    public bool ShowNoCode => Elevated && !PairingActive;
    public ObservableCollection<string> PairingOps { get; } = new();

    PanelMachine? aliasTarget; string aliasText = "";
    public PanelMachine? AliasTarget { get => aliasTarget; set { Set(ref aliasTarget, value); AliasText = value?.Alias ?? ""; } }
    public string AliasText { get => aliasText; set => Set(ref aliasText, (value ?? "").ToUpperInvariant()); }

    public void ApplyPairing(PairingInfo? p)
    {
        if (p == null) return;
        if (PairingActive && p.Active && Code != "" && (p.Code ?? "") != Code && p.EnrolledInSession > PairingCount)
            Say("ok", $"{p.LastMachine ?? "Computador"} credenciado. Código novo na tela.");
        PairingActive = p.Active;
        Code = p.Code ?? "";
        codeExpires = p.Expires;
        PairingCount = p.EnrolledInSession;
        if (!PairingActive || codeExpires == null) { CodeInfo = ""; CodeLeftPct = 0; return; }
        var left = codeExpires.Value - DateTimeOffset.Now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        CodeLeftPct = Math.Clamp(left.TotalMinutes / 15.0 * 100, 0, 100);
        CodeInfo = left.TotalSeconds < 60 ? "troca em menos de 1 min" : $"vale por mais {Math.Ceiling(left.TotalMinutes):0} min";
    }

    async Task LoadPairingAsync()
    {
        ApplyPairing(await admin.CallAsync<PairingInfo>("pairing.status", null, T10));
        var rows = await admin.CallAsync<List<HistoryRow>>("history.query", new HistoryQuery { Kind = "Credenciamento", Limit = 4 }, T10) ?? new();
        PairingOps.Clear();
        foreach (var r in rows) PairingOps.Add($"{r.Ts.ToLocalTime():dd/MM HH:mm}  {r.Detail}");
    }

    // ------------------------------------------------------------------ Veyon e módulos
    public ObservableCollection<ToolRow> VeyonTools { get; } = new();
    public ObservableCollection<ToolRow> PluginRows { get; } = new();
    string veyonSummary = "";
    public string VeyonSummary { get => veyonSummary; set => Set(ref veyonSummary, value); }
    public bool NoPlugins => PluginRows.Count == 0;
    public string PluginsFolder => AppInfo.PluginsRoot;

    public void LoadTools()
    {
        if (demo) return;
        VeyonTools.Clear();
        var dirs = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }
            .Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.Combine(d, "Veyon")).Where(Directory.Exists).ToList();
        var dir = dirs.FirstOrDefault();
        if (dir == null) VeyonSummary = "Veyon não encontrado neste computador.";
        else
        {
            string Ver(string f) { try { return FileVersionInfo.GetVersionInfo(f).ProductVersion ?? ""; } catch (Exception) { return ""; } }
            void Add(string file, string name, string detail, string glyph, bool launch, bool adm)
            {
                var p = Path.Combine(dir, file);
                if (File.Exists(p)) VeyonTools.Add(new ToolRow { Name = name, Detail = detail, Path = p, Glyph = glyph, Launchable = launch, Admin = adm, Kind = "veyon" });
            }
            Add("veyon-master.exe", "Veyon Master", "Ver e controlar as telas da sala", "\uE7F4", true, false);
            Add("veyon-configurator.exe", "Veyon Configurator", "Configuração do Veyon (o Windows pede permissão)", "\uE713", true, false);
            Add("veyon-cli.exe", "Veyon CLI", "Linha de comando — usada pelo Veyon Sync para integrar e ligar/desligar", "\uE756", false, false);
            Add("veyon-wcli.exe", "Veyon WCLI", "Linha de comando sem janela — disponível para scripts e módulos", "\uE756", false, false);
            string svc;
            try { using var sc = new System.ServiceProcess.ServiceController("VeyonService"); svc = sc.Status == System.ServiceProcess.ServiceControllerStatus.Running ? "em execução" : "parado"; }
            catch (Exception) { svc = "não encontrado"; }
            VeyonSummary = $"Veyon {Ver(Path.Combine(dir, "veyon-master.exe"))} · serviço {svc}";
        }

        PluginRows.Clear();
        foreach (var p in Plugins.Discover())
            PluginRows.Add(new ToolRow
            {
                Name = p.Manifest.Name, Kind = "plugin", Path = p.EntryPath, Args = p.Manifest.Args, Admin = p.Manifest.RequiresAdmin, Glyph = "\uEA86",
                Detail = string.Join(" · ", new[] { p.Manifest.Version == "" ? "" : "v" + p.Manifest.Version, p.Manifest.Category, p.Manifest.Description }.Where(x => !string.IsNullOrWhiteSpace(x))),
                Launchable = p.Usable, Problem = p.Problem != "" ? p.Problem : p.Enabled ? "" : "Desativado"
            });
        Raise(nameof(NoPlugins));
    }

    void RunTool(ToolRow t)
    {
        if (!t.Launchable) return;
        try
        {
            if (t.Admin)
            {
                if (!Ask(() => ThemedDialog.Confirm("Abrir como administrador", $"\"{t.Name}\" pede permissão de administrador.", new[] { t.Path }, primary: "Abrir"))) return;
                Launch(t.Path, t.Args, true);
            }
            else Launch(t.Path, t.Args, false);
            Say("ok", t.Name + " aberto.");
        }
        catch (Exception e) { Say("err", $"Não foi possível abrir {t.Name}: {e.Message}"); }
    }

    /// <summary>Scripts .ps1 não abrem com duplo clique: passam pelo PowerShell do Windows.</summary>
    internal static void Launch(string path, string args, bool asAdmin)
    {
        if (string.Equals(Path.GetExtension(path), ".ps1", StringComparison.OrdinalIgnoreCase))
        {
            args = $"-NoProfile -ExecutionPolicy Bypass -File \"{path}\" {args}".TrimEnd();
            path = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        }
        if (asAdmin) Native.RunElevated(path, args); else Native.RunAsUser(path, args);
    }

    // ------------------------------------------------------------------ ações
    string actionResult = "";
    public string ActionResult { get => actionResult; set { Set(ref actionResult, value); Raise(nameof(HasActionResult)); } }
    public bool HasActionResult => ActionResult != "";

    void OpenThc(string? page) => OpenThcPage(page);

    /// <summary>Abre a interface completa do THC (opcionalmente numa página). Devolve false se não abriu.</summary>
    internal bool OpenThcPage(string? page)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "VeyonSync.Teacher.App.exe");
        if (!File.Exists(exe)) { Say("err", "Interface do Veyon Sync THC não encontrada ao lado do painel."); return false; }
        try
        {
            // A interface completa já pede a permissão sozinha (manifesto dela).
            Process.Start(new ProcessStartInfo(exe, page == null ? "" : "--page " + page) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory });
            Say("ok", "Abrindo o Veyon Sync THC…");
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { Say("info", "Abertura cancelada."); return false; }
    }

    internal void SaveShortcutsPublic() => SaveShortcuts();

    async Task PowerAsync(string action)
    {
        if (!Need()) return;
        bool on = action == "on";
        var ok = Ask(() => on
            ? ThemedDialog.Confirm("Ligar todos os computadores", "Envia o sinal de ligar (Wake-on-LAN) pelo Veyon para os computadores que estão sem comunicação.",
                new[] { "Só funciona em computadores com Wake-on-LAN ativado na BIOS e ligados por cabo.", "Quem já está ligado é ignorado." }, primary: "Ligar todos")
            : ThemedDialog.Confirm("Desligar todos os computadores", $"Desliga pelo Veyon os {Online} computador(es) que estão ligados agora.",
                new[] { "Trabalhos não salvos nos computadores dos alunos serão perdidos.", "O computador do professor não é desligado." },
                warning: "Não dá para desfazer depois de enviado.", primary: "Desligar todos", danger: true));
        if (!ok) return;
        Busy = true;
        ActionResult = on ? "Enviando sinal de ligar…" : "Enviando comando de desligar…";
        try
        {
            var r = await admin.CallAsync<PowerReport>(on ? "power.on" : "power.off", new { agentIds = new List<string>() }, TimeSpan.FromMinutes(3)) ?? new PowerReport();
            var bad = r.Items.Where(i => !i.Ok && !i.Detail.StartsWith("Ignorado")).Select(i => $"  {i.Machine}: {i.Detail}").Take(6).ToList();
            ActionResult = $"{(on ? "Ligar" : "Desligar")}: {r.Sent} enviado(s), {r.Failed} falha(s), {r.Skipped} ignorado(s)." + (bad.Count > 0 ? "\n" + string.Join("\n", bad) : "");
            Say(r.Failed > 0 ? "err" : "ok", r.Failed > 0 ? "Houve falhas — veja o resultado na aba Ações." : (on ? "Sinal de ligar enviado." : "Comando de desligar enviado."));
        }
        finally { Busy = false; }
    }

    // ------------------------------------------------------------------ mini menu (atalhos)
    public ObservableCollection<ShortcutVm> Shortcuts { get; } = new();
    public bool NoShortcuts => Shortcuts.Count == 0;
    public string[] ProfileNames => PanelPrefs.ProfileNames;
    public string Profile { get => Prefs.Profile; set { if (value == null || value == Prefs.Profile) return; Prefs.Profile = value; Prefs.Save(); Raise(); LoadShortcuts(); } }
    public string Categories => string.Join(" · ", Prefs.Current.Select(s => s.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase));
    public string[] Glyphs { get; } = { "", "\uE7F4", "\uE713", "\uE756", "\uE8A5", "\uE774", "\uE8B7", "\uE90F", "\uE9D9", "\uE77F", "\uE7C3", "\uEA86", "\uE946" };

    void LoadShortcuts()
    {
        Shortcuts.Clear();
        // Atalhos da mesma categoria ficam juntos, na ordem em que o usuário arrumou.
        foreach (var s in Prefs.Current) Shortcuts.Add(new ShortcutVm(s));
        Raise(nameof(NoShortcuts)); Raise(nameof(Categories));
    }

    void SaveShortcuts() { Prefs.Save(); LoadShortcuts(); }

    void Move(ShortcutVm? s, int delta)
    {
        if (s == null) return;
        var l = Prefs.Current; var i = l.IndexOf(s.Model); var j = i + delta;
        if (i < 0 || j < 0 || j >= l.Count) return;
        (l[i], l[j]) = (l[j], l[i]);
        SaveShortcuts();
    }

    void AddProgram()
    {
        var picked = Ask2(() =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Escolher programa para o mini menu", Filter = "Programas e atalhos (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|Todos os arquivos (*.*)|*.*" };
            return d.ShowDialog() == true ? d.FileName : null;
        });
        if (picked == null) return;
        if (Prefs.Current.Any(s => string.Equals(s.Path, picked, StringComparison.OrdinalIgnoreCase))) { Say("info", "Esse programa já está no mini menu."); return; }
        var name = Path.GetFileNameWithoutExtension(picked);
        try { var d = FileVersionInfo.GetVersionInfo(picked).FileDescription; if (!string.IsNullOrWhiteSpace(d)) name = d; } catch (Exception) { }
        Prefs.Current.Add(new Shortcut { Name = name, Path = picked, Kind = "app" });
        SaveShortcuts();
        Say("ok", $"\"{name}\" adicionado ao mini menu.");
    }

    string? Ask2(Func<string?> dialog) { string? r = null; Ask(() => { r = dialog(); return r != null; }); return r; }

    void RunShortcut(ShortcutVm s)
    {
        if (s.Missing) { Say("err", $"Arquivo não encontrado: {s.Model.Path}"); return; }
        try { Launch(s.Model.Path, s.Model.Args, s.Model.Admin); Say("ok", s.Name + " aberto."); }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { Say("info", "Abertura cancelada."); }
        catch (Exception e) { Say("err", $"Não foi possível abrir {s.Name}: {e.Message}"); }
    }

    // ------------------------------------------------------------------ configurações
    public double OpacityPct { get => Math.Round(Prefs.Opacity * 100); set { Prefs.Opacity = Math.Clamp(value / 100.0, 0.7, 1.0); Changed(); } }
    public bool Compact { get => Prefs.Compact; set { Prefs.Compact = value; Changed(); } }
    public bool Pinned { get => Prefs.Pinned; set { Prefs.Pinned = value; Changed(); } }
    public bool StartWithWindows { get => Prefs.StartWithWindows; set { Prefs.StartWithWindows = value; Changed(); } }
    public bool ShowVeyon { get => Prefs.ShowVeyon; set { Prefs.ShowVeyon = value; Tabs[2].Visible = value; Changed(); } }
    public bool ShowPlugins { get => Prefs.ShowPlugins; set { Prefs.ShowPlugins = value; Tabs[3].Visible = value; Changed(); } }
    public Choice[] Positions { get; } =
    {
        new("auto", "Automática (bandeja)"), new("inferior-direito", "Canto inferior direito"), new("inferior-esquerdo", "Canto inferior esquerdo"),
        new("superior-direito", "Canto superior direito"), new("superior-esquerdo", "Canto superior esquerdo")
    };
    public Choice Position { get => Positions.FirstOrDefault(p => p.Key == Prefs.Position) ?? Positions[0]; set { if (value == null) return; Prefs.Position = value.Key; Changed(); } }

    void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        Prefs.Save();
        Raise(name);
        PrefsChanged?.Invoke();
    }

    // ------------------------------------------------------------------ comandos
    public ICommand GoCmd { get; }
    public ICommand UnlockCmd { get; }
    public ICommand LockCmd { get; }
    public ICommand RefreshCmd { get; }
    public ICommand SelectCellCmd { get; }
    public ICommand StartPairingCmd { get; }
    public ICommand StopPairingCmd { get; }
    public ICommand NewCodeCmd { get; }
    public ICommand CopyCodeCmd { get; }
    public ICommand SaveAliasCmd { get; }
    public ICommand CollectCmd { get; }
    public ICommand OpenThcCmd { get; }
    public ICommand OpenVeyonCmd { get; }
    public ICommand PowerOnCmd { get; }
    public ICommand PowerOffCmd { get; }
    public ICommand RunToolCmd { get; }
    public ICommand AddToolCmd { get; }
    public ICommand RunShortcutCmd { get; }
    public ICommand RemoveShortcutCmd { get; }
    public ICommand MoveUpCmd { get; }
    public ICommand MoveDownCmd { get; }
    public ICommand AddProgramCmd { get; }
    public ICommand CycleGlyphCmd { get; }
    public ICommand SaveShortcutsCmd { get; }
    public ICommand OpenPluginsFolderCmd { get; }
    public ICommand OpenToolkitCmd { get; }
    public ICommand UpdateNowCmd { get; }

    /// <summary>Dados de exemplo para renderizar as telas sem serviço (ferramenta UiShot).</summary>
    internal static PanelVm Demo(bool elevated, int tabIndex)
    {
        var prefs = new PanelPrefs { LastTab = tabIndex };
        prefs.Current.Add(new Shortcut { Name = "Veyon Master", Path = @"C:\Program Files\Veyon\veyon-master.exe", Category = "Veyon", Glyph = "\uE7F4" });
        prefs.Current.Add(new Shortcut { Name = "Bloco de notas", Path = Path.Combine(Environment.SystemDirectory, "notepad.exe"), Category = "Aula" });
        prefs.Current.Add(new Shortcut { Name = "Calculadora", Path = Path.Combine(Environment.SystemDirectory, "calc.exe"), Category = "Aula" });
        var vm = new PanelVm(prefs, elevated, demo: true);
        var s = new PanelStatus { Lab = "A", LabName = "Laboratório de Informática A", TeacherName = "PROF-LABA", VeyonCliFound = true, PairingActive = true, PairingCount = 7 };
        var map = new LabMap { Lab = "A" };
        int n = 0;
        foreach (var rowName in new[] { "Fileira 1", "Fileira 2", "Fileira 3" })
        {
            var row = new MapRow { Name = rowName };
            for (int i = 0; i < 7; i++)
            {
                if (i == 3) { row.Slots.Add(null); continue; }
                n++;
                var m = new PanelMachine { Id = "id" + n, Name = $"DESKTOP-{n:D2}", Position = $"PC{n:D2}", Alias = n <= 12 ? $"LAB-{n:D2}" : null, Online = n % 5 != 0 && n != 13, LastSeen = DateTimeOffset.Now.AddMinutes(-n) };
                s.Machines.Add(m); row.Slots.Add(m.Id);
            }
            map.Rows.Add(row);
        }
        s.Map = map; s.Online = s.Machines.Count(m => m.Online); s.Offline = s.Machines.Count - s.Online;
        s.Recent.Add(new PanelEvent { Ts = DateTimeOffset.Now.AddMinutes(-2), Kind = "Primeiro credenciamento", Machine = "DESKTOP-07" });
        s.Recent.Add(new PanelEvent { Ts = DateTimeOffset.Now.AddMinutes(-9), Kind = "Comunicação recuperada", Machine = "DESKTOP-04" });
        s.Recent.Add(new PanelEvent { Ts = DateTimeOffset.Now.AddMinutes(-31), Kind = "Mudança de IP", Machine = "DESKTOP-11" });
        vm.Apply(s);
        vm.ServiceOk = true;
        if (elevated) vm.ApplyPairing(new PairingInfo { Active = true, Code = "48207315", Expires = DateTimeOffset.Now.AddMinutes(12), EnrolledInSession = 7, LastMachine = "LAB-07" });
        vm.PairingOps.Add("12/11 14:02  Código renovado automaticamente após credenciamento concluído");
        vm.PairingOps.Add("12/11 13:40  Credenciamento INICIADO: código renovado automaticamente a cada computador");
        vm.VeyonSummary = "Veyon 4.11.0 · serviço em execução";
        vm.VeyonTools.Add(new ToolRow { Name = "Veyon Master", Detail = "Ver e controlar as telas da sala", Path = "x", Glyph = "\uE7F4", Launchable = true });
        vm.VeyonTools.Add(new ToolRow { Name = "Veyon Configurator", Detail = "Configuração do Veyon (o Windows pede permissão)", Path = "x", Glyph = "\uE713", Launchable = true });
        vm.VeyonTools.Add(new ToolRow { Name = "Veyon CLI", Detail = "Linha de comando — usada pelo Veyon Sync", Path = "x", Glyph = "\uE756" });
        vm.ActionResult = "Ligar: 3 enviado(s), 0 falha(s), 14 ignorado(s).";
        return vm;
    }
}
