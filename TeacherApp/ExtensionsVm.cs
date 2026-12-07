using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using VeyonSync.Desktop;
using VeyonSync.Shared;

namespace VeyonSync.TeacherApp;

/// <summary>
/// Extensões na aba Atualizações (2.2.3+). Hoje: VeyonSync ToolKit.
/// Fluxo: catálogo → cartão "Nova extensão disponível" → o administrador decide → requisitos → download →
/// SHA-256 → extração segura → conferência de cada arquivo → instalador da extensão → registro → tela atualizada.
/// Nada é instalado sem o clique do administrador. A atualização do Core e a da extensão são independentes.
/// </summary>
public sealed class ExtensionsVm : ObservableObject
{
    readonly Func<string> repo;
    readonly Func<bool> includePre;
    bool checkedOnce, busy, dismissed;
    ExtensionEntry? available;
    InstalledExtension? installed;
    string catalogText = "Catálogo ainda não consultado.", step = "", resultText = "", resultKind = "info";
    double? percent;

    public ExtensionsVm(Func<string> repo, Func<bool> includePrerelease)
    {
        this.repo = repo;
        includePre = includePrerelease;
        CheckCmd = new AsyncCommand(_ => CheckAsync(true), _ => !Busy);
        LearnCmd = new RelayCommand(_ => Learn());
        InstallCmd = new AsyncCommand(_ => InstallOnlineAsync(), _ => !Busy && Available != null && (!IsInstalled || HasUpdate));
        InstallFileCmd = new AsyncCommand(_ => InstallFromFileAsync(), _ => !Busy);
        OpenCmd = new RelayCommand(_ => OpenConsole(), _ => IsInstalled && File.Exists(installed?.ConsoleExe ?? ""));
        RollbackCmd = new AsyncCommand(_ => RollbackAsync(), _ => !Busy && CanRollback);
        UninstallCmd = new AsyncCommand(_ => UninstallAsync(), _ => !Busy && IsInstalled);
        DismissCmd = new RelayCommand(_ => { dismissed = true; Raise(nameof(ShowNewCard)); });
        LoadInstalled();
    }

    public ICommand CheckCmd { get; }
    public ICommand LearnCmd { get; }
    public ICommand InstallCmd { get; }
    public ICommand InstallFileCmd { get; }
    public ICommand OpenCmd { get; }
    public ICommand RollbackCmd { get; }
    public ICommand UninstallCmd { get; }
    public ICommand DismissCmd { get; }

    public ExtensionEntry? Available { get => available; private set { Set(ref available, value); RaiseAll(); } }
    public bool IsInstalled => installed != null;
    public bool HasUpdate => installed != null && available != null && AppInfo.CompareVersions(available.Version, installed.Version) > 0;
    public bool CanRollback => installed?.Rollback is { Length: > 0 } r && File.Exists(r) && installed.PreviousVersion != null;
    public bool ShowNewCard => !dismissed && !IsInstalled && Available != null;
    public bool ShowUpdateCard => HasUpdate;
    public bool Busy { get => busy; private set { Set(ref busy, value); Raise(nameof(Indeterminate)); } }
    public string Step { get => step; private set => Set(ref step, value); }
    public double PercentValue => percent ?? 0;
    public bool Indeterminate => Busy && percent == null;
    public string ResultText { get => resultText; private set => Set(ref resultText, value); }
    public string ResultKind { get => resultKind; private set => Set(ref resultKind, value); }
    public string CatalogText { get => catalogText; private set => Set(ref catalogText, value); }

    public string Name => Available?.Name ?? "VeyonSync ToolKit";
    public string Description => Available?.Description ?? ExtensionManager.BuiltInToolKit.Description;
    public string AvailableVersion => Available?.Version ?? "—";
    public string SizeText => Available is { Size: > 0 } a ? $"{a.Size / 1048576.0:0.0} MB" : "tamanho informado após a publicação";
    public string InstalledText => installed == null ? "Não instalado neste computador."
        : $"Instalado: versão {installed.Version} em {installed.InstalledAt.ToLocalTime():dd/MM/yyyy HH:mm}" + (string.IsNullOrEmpty(installed.Profile) ? "" : $" · perfil {installed.Profile}")
          + (installed.PreviousVersion != null ? $" · versão anterior guardada: {installed.PreviousVersion}" : "");
    public string StateKind => HasUpdate ? "warn" : IsInstalled ? "ok" : "info";
    public string StateText => HasUpdate ? $"Atualização disponível: {Available!.Version}" : IsInstalled ? "Instalado e atualizado" : "Disponível para instalar";
    public string InstallLabel => HasUpdate ? $"Atualizar para {Available!.Version}" : "Instalar VeyonSync ToolKit";
    public string ChangelogText => string.IsNullOrWhiteSpace(Available?.Changelog) ? "—" : Available!.Changelog;
    public bool CanDownload => !string.IsNullOrWhiteSpace(Available?.PackageUrl);
    public string SourceText => Available == null ? "" : "Origem: " + Available.Source + (CanDownload ? "" : " · sem pacote para download: use \"Instalar de arquivo ZIP\".");

    void RaiseAll()
    {
        foreach (var n in new[] { nameof(IsInstalled), nameof(HasUpdate), nameof(CanRollback), nameof(ShowNewCard), nameof(ShowUpdateCard), nameof(Name), nameof(Description),
                     nameof(AvailableVersion), nameof(SizeText), nameof(InstalledText), nameof(StateKind), nameof(StateText), nameof(InstallLabel), nameof(ChangelogText),
                     nameof(CanDownload), nameof(SourceText) })
            Raise(n);
        CommandManager.InvalidateRequerySuggested();
    }

    void LoadInstalled() { installed = ExtensionManager.Installed(ExtensionManager.ToolKitId); RaiseAll(); }

    /// <summary>Somente para a ferramenta de capturas de tela (tools/UiShot): mostra uma entrada sem consultar a rede.</summary>
    public void Preview(ExtensionEntry e) { checkedOnce = true; Available = e; CatalogText = "Pré-visualização (captura de tela)."; }

    /// <summary>Chamado ao abrir a aba Atualizações: consulta o catálogo uma vez por sessão.</summary>
    public Task OnOpenAsync() => checkedOnce ? Task.Run(LoadInstalled) : CheckAsync(false);

    async Task CheckAsync(bool userAsked)
    {
        checkedOnce = true;
        LoadInstalled();
        var r = repo();
        try
        {
            CatalogText = "Consultando o catálogo de extensões...";
            var list = await ExtensionManager.FetchCatalogAsync(r, includePre(), CancellationToken.None);
            var tk = list.FirstOrDefault(x => x.Id == ExtensionManager.ToolKitId);
            if (tk != null)
            {
                Available = tk;
                CatalogText = $"Catálogo consultado em {DateTime.Now:HH:mm}: {Name} {tk.Version} publicado em {r}.";
                if (HasUpdate) Notice.Info($"Atualização disponível para o {Name}: {installed!.Version} → {tk.Version}.");
                return;
            }
            Available = ExtensionManager.BuiltInToolKit;
            CatalogText = $"Nenhum catálogo de extensões publicado em {r} ainda. Mostrando a informação embutida; instale pelo ZIP do pendrive.";
        }
        catch (Exception e)
        {
            Available = ExtensionManager.BuiltInToolKit;
            CatalogText = e.Message + " Mostrando a informação embutida; é possível instalar pelo ZIP.";
            if (userAsked) Notice.Error(e.Message);
        }
    }

    void Learn()
    {
        var a = Available ?? ExtensionManager.BuiltInToolKit;
        var body = "Funcionalidades:\n• " + string.Join("\n• ", a.Features.DefaultIfEmpty("Consulte o README do pacote.")) +
                   "\n\nRequisitos:\n• " + string.Join("\n• ", a.Requirements.DefaultIfEmpty("Windows 64 bits")) +
                   "\n\nNovidades desta versão:\n" + (string.IsNullOrWhiteSpace(a.Changelog) ? "—" : a.Changelog);
        ThemedDialog.Details(a.Name, new (string, string?)[]
        {
            ("Versão disponível", a.Version), ("Descrição", a.Description), ("Tamanho do pacote", SizeText),
            ("Compatibilidade", a.Compatibility), ("VeyonSync mínimo", a.MinVeyonSync),
            ("Publicado em", a.Published?.ToLocalTime().ToString("dd/MM/yyyy")), ("SHA-256", a.Sha256), ("Origem", a.Source),
            ("Situação aqui", InstalledText)
        }, body);
    }

    void Report(ExtensionStep s) => Application.Current.Dispatcher.BeginInvoke(() =>
    {
        Step = s.Text; percent = s.Percent; Raise(nameof(PercentValue)); Raise(nameof(Indeterminate));
    });

    string? Requirements()
    {
        if (!Environment.Is64BitOperatingSystem) return "O VeyonSync ToolKit exige Windows 64 bits.";
        if (Environment.OSVersion.Version.Build < 17763) return "O VeyonSync ToolKit exige Windows 10 1809 ou mais recente.";
        if (!AdminInfo.IsElevated) return "Abra o VeyonSync THC como administrador para instalar extensões.";
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        if (drive.AvailableFreeSpace < 600L * 1024 * 1024) return "Espaço insuficiente no disco do sistema (são necessários cerca de 600 MB).";
        return null;
    }

    async Task InstallOnlineAsync()
    {
        var a = Available;
        if (a == null) return;
        if (!a.Source.StartsWith("catálogo") || !CanDownload)
        {
            if (ThemedDialog.Confirm("Instalar pelo arquivo ZIP", "Ainda não há pacote publicado no GitHub para download automático.",
                    new[] { "Selecione o arquivo VeyonSync-ToolKit-v" + a.Version + ".zip (pasta Release do pendrive).", "O pacote é conferido arquivo por arquivo antes de instalar." },
                    primary: "Selecionar ZIP"))
                await InstallFromFileAsync();
            return;
        }
        var update = HasUpdate;
        if (!ThemedDialog.Confirm(update ? $"Atualizar {a.Name}" : $"Instalar {a.Name}",
                update ? $"Atualizar de {installed!.Version} para {a.Version}?" : $"Instalar {a.Name} {a.Version} neste computador?",
                new[] { a.Description, "Pacote: " + (a.PackageName ?? "") + " · " + SizeText, "Origem: " + a.Source, "SHA-256: " + a.Sha256 }
                    .Concat(update ? new[] { "Configurações, histórico e PIN são preservados; a versão atual fica guardada para restauração." } : Array.Empty<string>()),
                warning: "A extensão é instalada em pasta própria (Program Files\\VeyonSync ToolKit) e registra o serviço VeyonSyncToolKit. Nenhum arquivo do VeyonSync Core é alterado.",
                primary: update ? "Atualizar" : "Instalar")) return;
        await RunInstallAsync(async () => await ExtensionManager.DownloadAsync(a, Report, CancellationToken.None), a.Sha256, a.Version);
    }

    async Task InstallFromFileAsync()
    {
        var d = new OpenFileDialog { Filter = "Pacote do ToolKit (VeyonSync-ToolKit-*.zip)|*.zip", Title = "Selecione o pacote do VeyonSync ToolKit" };
        if (d.ShowDialog() != true) return;
        var file = d.FileName;
        // Se o catálogo conhece um pacote com o mesmo nome, o SHA-256 dele é exigido.
        var known = Available != null && Available.Source.StartsWith("catálogo") && string.Equals(Available.PackageName, Path.GetFileName(file), StringComparison.OrdinalIgnoreCase) ? Available : null;
        if (!ThemedDialog.Confirm("Instalar de arquivo", $"Instalar o pacote {Path.GetFileName(file)}?",
                new[] { known != null ? "O SHA-256 será comparado com o catálogo publicado." : "Sem catálogo para este arquivo: a integridade será conferida pelo manifesto interno do pacote (SHA-256 de cada arquivo).",
                        "Configurações, histórico e PIN existentes são preservados." },
                warning: "Use somente pacotes gerados pelo publicador do VeyonSync (pasta Release do pendrive ou GitHub Releases).", primary: "Instalar")) return;
        await RunInstallAsync(() => Task.FromResult(file), known?.Sha256, known?.Version);
    }

    async Task RunInstallAsync(Func<Task<string>> getZip, string? sha, string? version)
    {
        var req = Requirements();
        if (req != null) { Notice.Error(req); return; }
        Busy = true; ResultText = "";
        Notice.Info("Instalação do VeyonSync ToolKit iniciada.");
        try
        {
            Report(new ExtensionStep("Verificando requisitos"));
            var zip = await getZip();
            var (folder, m) = await Task.Run(() => ExtensionManager.VerifyAndExtract(zip, ExtensionManager.ToolKitId, sha, version, Report));
            Report(new ExtensionStep($"Executando o instalador do {m.Name} {m.Version}"));
            var r = await ExtensionManager.RunScriptAsync(Path.Combine(folder, "Installer", "install.ps1"), "-Silent -Perfil Professor", Report, CancellationToken.None);
            LoadInstalled();
            if (r.Ok && IsInstalled)
            {
                ResultKind = "ok";
                ResultText = $"{m.Name} {m.Version} instalado. {r.Message}";
                Notice.Ok($"{m.Name} {m.Version} está disponível. Abra pelo botão \"Abrir Console\" ou pelo Menu Iniciar.");
            }
            else
            {
                ResultKind = "err";
                ResultText = $"A instalação não foi concluída: {r.Message}. Log: {r.LogPath}";
                Notice.Error(ResultText);
            }
        }
        catch (Exception e)
        {
            ResultKind = "err";
            ResultText = "Instalação cancelada: " + e.Message;
            Diagnostic(e);
            Notice.Error(ResultText);
        }
        finally { Busy = false; Step = ""; RaiseAll(); }
    }

    static void Diagnostic(Exception e)
    {
        try
        {
            Directory.CreateDirectory(ExtensionManager.LogDir);
            File.AppendAllText(Path.Combine(ExtensionManager.LogDir, "diagnostico.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception) { }
    }

    async Task RollbackAsync()
    {
        if (installed?.Rollback == null) return;
        if (!ThemedDialog.Confirm("Restaurar versão anterior", $"Voltar o {installed.Name} da versão {installed.Version} para a {installed.PreviousVersion}?",
                warning: "Configurações e histórico são mantidos.", primary: "Restaurar")) return;
        await RunScript(installed.Rollback, "-Silent", "Versão anterior restaurada.");
    }

    async Task UninstallAsync()
    {
        if (installed == null) return;
        if (!ThemedDialog.Confirm($"Desinstalar {installed.Name}", $"Remover o {installed.Name} {installed.Version} deste computador?",
                new[] { "Remove o serviço VeyonSyncToolKit, o Quick Panel, o Console e os atalhos.", "O VeyonSync Core, suas configurações, credenciamento e histórico NÃO são tocados." },
                warning: "Histórico, configurações e PIN do ToolKit são mantidos em ProgramData\\VeyonSync ToolKit para uma reinstalação. Para apagá-los, use o Desinstalar.bat do pacote.",
                primary: "Desinstalar", danger: true)) return;
        await RunScript(installed.Uninstaller, "-Silent", "VeyonSync ToolKit desinstalado.");
    }

    async Task RunScript(string script, string args, string ok)
    {
        if (!AdminInfo.IsElevated) { Notice.Error("Abra o VeyonSync THC como administrador."); return; }
        Busy = true;
        try
        {
            // O script roda a partir de uma cópia temporária: o desinstalador apaga a própria pasta.
            var tmp = Path.Combine(ExtensionManager.CacheDir, "script-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tmp);
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(script)!, "*.ps1")) File.Copy(f, Path.Combine(tmp, Path.GetFileName(f)));
            var r = await ExtensionManager.RunScriptAsync(Path.Combine(tmp, Path.GetFileName(script)), args, Report, CancellationToken.None);
            try { Directory.Delete(tmp, true); } catch (Exception) { }
            LoadInstalled();
            ResultKind = r.Ok ? "ok" : "err";
            ResultText = r.Ok ? ok + " " + r.Message : $"Falhou: {r.Message}. Log: {r.LogPath}";
            if (r.Ok) Notice.Ok(ResultText); else Notice.Error(ResultText);
        }
        catch (Exception e) { Diagnostic(e); Notice.Error(e.Message); }
        finally { Busy = false; Step = ""; RaiseAll(); }
    }

    void OpenConsole()
    {
        try { Process.Start(new ProcessStartInfo(installed!.ConsoleExe) { UseShellExecute = true }); }
        catch (Exception e) { Notice.Error("Não foi possível abrir o Console: " + e.Message); }
    }
}
