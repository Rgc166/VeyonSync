using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using VeyonSync.Desktop;
using WF = System.Windows.Forms;
using GDI = System.Drawing;

namespace VeyonSync.Panel;

/// <summary>
/// Quick Panel: um ícone na bandeja e uma janela pequena. Uma instância por sessão.
///   --startup          aberto pelo Windows no login (sai se o usuário desligou "Iniciar com o Windows")
///   --show             já abre o painel
///   --tab N            aba inicial
///   --relaunch         reinício para desbloquear/bloquear: espera a instância anterior sair
///   --prefs ARQUIVO    preferências do usuário que estava usando o painel (mantidas ao desbloquear com outra conta)
/// </summary>
public partial class App : Application
{
    const string MutexName = @"Local\VeyonSync.QuickPanel", ShowName = @"Local\VeyonSync.QuickPanel.Show";
    Mutex? mutex; bool owned;
    EventWaitHandle? showEvent;
    WF.NotifyIcon? tray;
    PanelWindow? win;
    PanelVm? vm;
    PanelPrefs prefs = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    int ticks; string iconState = ""; IntPtr iconHandle;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var a = e.Args;
        string? Arg(string n) { var i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        bool relaunch = a.Contains("--relaunch");
        prefs = PanelPrefs.Load(Arg("--prefs"));
        if (a.Contains("--startup") && !prefs.StartWithWindows) { Shutdown(); return; }

        mutex = new Mutex(false, MutexName);
        try { owned = mutex.WaitOne(relaunch ? 8000 : 0); } catch (AbandonedMutexException) { owned = true; }
        if (!owned)
        {
            // Já existe um painel nesta sessão: pede para ele aparecer e sai.
            try { using var ev = EventWaitHandle.OpenExisting(ShowName); ev.Set(); } catch (Exception) { }
            Shutdown();
            return;
        }

        Palette.Thc.Apply(Resources);
        if (int.TryParse(Arg("--tab"), out var tab)) prefs.LastTab = Math.Clamp(tab, 0, 5);
        vm = new PanelVm(prefs, Native.IsElevated());
        Notice.Sink = (kind, msg) => vm.Say(kind, msg);
        DispatcherUnhandledException += (_, ex) => { vm.Say("err", "Erro inesperado: " + ex.Exception.Message); ex.Handled = true; };
        vm.ElevateRequested += () => Restart(elevated: true);
        vm.LockRequested += () => Restart(elevated: false);
        vm.StatusChanged += UpdateTray;
        vm.ToolkitRequested += OpenToolkit;
        vm.UpdateElevateRequested += () => Restart(elevated: true, updateNow: true);
        vm.UpdateStarting += ScheduleRelaunch;
        vm.UpdateFound += NotifyUpdate;
        // 2.2.5: aluno pediu ajuda pelo painel do ToolKit → aviso na bandeja; clicar abre o painel (aba Início).
        vm.HelpRequested += machine =>
        {
            if (tray == null) return;
            balloonIsUpdate = false;
            tray.ShowBalloonTip(15000, "Pedido de ajuda", $"{machine} pediu ajuda.", WF.ToolTipIcon.Warning);
        };

        win = new PanelWindow(vm);
        vm.ShowTab = t => { vm.Tab = t; win.ShowPanel(); };
        MainWindow = null; // diálogos (confirmações) abrem no centro da tela, não presos ao canto do painel

        var menu = new WF.ContextMenuStrip();
        menu.Items.Add("Abrir painel", null, (_, _) => win.ShowPanel());
        menu.Items.Add("Abrir Toolkit", null, (_, _) => OpenToolkit(null));
        menu.Items.Add("Abrir Veyon Sync THC", null, (_, _) => vm.OpenThcCmd.Execute(null));
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Fechar o painel (sair da bandeja)", null, (_, _) => Quit());
        tray = new WF.NotifyIcon { Visible = true, ContextMenuStrip = menu, Text = "Veyon Sync" };
        tray.MouseClick += (_, me) => { if (me.Button == WF.MouseButtons.Left) win.Toggle(); };
        // 2.2.4: clicar no aviso "versão nova" já começa a atualizar (um clique + o aviso do Windows).
        tray.BalloonTipClicked += (_, _) => { if (balloonIsUpdate) { vm.Tab = 0; win.ShowPanel(); vm.UpdateNowCmd.Execute(null); } else { vm.Tab = 0; win.ShowPanel(); } };
        UpdateTray();

        try
        {
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
            var t = new Thread(() => { while (showEvent.WaitOne()) Dispatcher.BeginInvoke(() => win?.ShowPanel()); }) { IsBackground = true };
            t.Start();
        }
        catch (Exception) { }

        // Com o painel aberto atualiza a cada 5 s; fechado, a cada 30 s (só para o ícone da bandeja).
        timer.Tick += async (_, _) => { ticks++; if (win.IsVisible || ticks % 6 == 0) await vm.RefreshAsync(); };
        timer.Start();
        _ = vm.RefreshAsync();
        if (a.Contains("--show")) win.ShowPanel();
        if (a.Contains("--toolkit")) OpenToolkit(Arg("--toolkit") is { } k && !k.StartsWith("--") ? k : null);
        // Reaberto desbloqueado a partir de "ATUALIZAR AGORA": instala sem pedir outro clique.
        if (a.Contains("--update-now") && vm.Elevated) Dispatcher.BeginInvoke(async () => { await vm.RefreshAsync(); await vm.UpdateNowAsync(); });
    }

    bool balloonIsUpdate;

    /// <summary>Aviso na bandeja uma vez por versão nova.</summary>
    void NotifyUpdate(string version)
    {
        if (tray == null || prefs.NotifiedUpdate == version) return;
        prefs.NotifiedUpdate = version; prefs.Save();
        balloonIsUpdate = true;
        tray.ShowBalloonTip(15000, $"Veyon Sync {version} disponível", "Clique aqui para atualizar agora. Leva alguns minutos e o computador não reinicia.", WF.ToolTipIcon.Info);
    }

    /// <summary>
    /// O atualizador fecha o painel antes de trocar os arquivos. Um PowerShell escondido, como usuário comum, espera o
    /// painel fechar e o serviço voltar e abre o painel de novo. Se o painel nunca fechar (atualização recusada antes de
    /// começar), ele desiste sozinho. Abrir duas vezes não cria dois painéis (o Mutex da instância única cuida disso).
    /// </summary>
    void ScheduleRelaunch()
    {
        try
        {
            var exe = Environment.ProcessPath!;
            var script =
                $"$p={Environment.ProcessId}; $exe='{exe.Replace("'", "''")}'; " +
                "for($i=0;$i -lt 1800;$i++){ if(-not (Get-Process -Id $p -ErrorAction SilentlyContinue)){break}; Start-Sleep 1 }; " +
                "if(Get-Process -Id $p -ErrorAction SilentlyContinue){exit}; " +
                "for($i=0;$i -lt 300;$i++){ $s=Get-Service VeyonSyncTeacher -ErrorAction SilentlyContinue; if($s -and $s.Status -eq 'Running' -and (Test-Path $exe)){break}; Start-Sleep 2 }; " +
                "Start-Sleep 5; if(Test-Path $exe){ Start-Process -FilePath $exe -ArgumentList '--show' }";
            var b64 = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            Native.RunAsUser(System.IO.Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand " + b64);
        }
        catch (Exception ex) { vm?.Say("info", "O painel não volta sozinho depois da atualização (" + ex.Message + "): abra pelo Menu Iniciar."); }
    }

    /// <summary>2.2.4 — abre (ou traz para a frente) a janela do Toolkit, opcionalmente numa categoria.</summary>
    void OpenToolkit(string? category)
    {
        if (vm == null) return;
        if (toolkit is { IsLoaded: true })
        {
            if (category != null && toolkit.Vm.Categories.FirstOrDefault(c => c.Key == category) is { } c) toolkit.Vm.Selected = c;
            if (toolkit.WindowState == WindowState.Minimized) toolkit.WindowState = WindowState.Normal;
            toolkit.Activate();
            return;
        }
        toolkit = new ToolkitWindow(new ToolkitVm(vm, category));
        toolkit.Closed += (_, _) => toolkit = null;
        win?.HidePanelIfLoose();
        toolkit.Show();
        toolkit.Activate();
    }
    ToolkitWindow? toolkit;

    /// <summary>Desbloquear (reabre com permissão de administrador) ou bloquear (reabre como usuário comum).</summary>
    void Restart(bool elevated, bool updateNow = false)
    {
        var exe = Environment.ProcessPath!;
        // Desbloqueio pedido de dentro do Toolkit: reabre o Toolkit na mesma categoria em vez do painel.
        var reopen = updateNow ? null : vm!.ReopenToolkit ?? (toolkit is { IsLoaded: true } ? toolkit.Vm.Selected?.Key : null);
        var args = $"--relaunch {(reopen != null ? "--toolkit " + reopen : "--show")} --tab {(updateNow ? 0 : vm!.Tab)} --prefs \"{prefs.File}\"" + (updateNow ? " --update-now" : "");
        try
        {
            if (elevated) Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas" });
            else Native.RunAsUser(exe, args);
            Quit();
        }
        catch (Win32Exception) { vm!.Say("info", elevated ? (updateNow ? "Atualização cancelada no aviso do Windows." : "Desbloqueio cancelado. O painel continua só para leitura.") : "Não foi possível bloquear agora."); }
        catch (Exception ex) { vm!.Say("err", ex.Message); }
    }

    void UpdateTray()
    {
        if (tray == null || vm == null) return;
        var text = vm.TrayText;
        tray.Text = text.Length > 63 ? text[..63] : text;
        var state = !vm.ServiceOk ? "down" : vm.Offline > 0 ? "some" : "ok";
        if (state == iconState) return;
        iconState = state;
        var old = iconHandle;
        tray.Icon = MakeIcon(state, out iconHandle);
        if (old != IntPtr.Zero) Native.DestroyIcon(old);
    }

    /// <summary>
    /// Ícone desenhado em código (não há .ico definitivo no repositório): placa azul-escura com o "V" ciano
    /// e uma luz de estado — verde tudo ligado, âmbar alguém sem comunicação, cinza serviço sem resposta.
    /// </summary>
    static GDI.Icon MakeIcon(string state, out IntPtr handle)
    {
        using var bmp = new GDI.Bitmap(32, 32);
        using (var g = GDI.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = GDI.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(GDI.Color.Transparent);
            using var plate = new GDI.SolidBrush(GDI.Color.FromArgb(0x0B, 0x12, 0x20));
            using var edge = new GDI.Pen(GDI.Color.FromArgb(0x25, 0x63, 0xEB), 2f);
            using var path = new GDI.Drawing2D.GraphicsPath();
            const int r = 7;
            path.AddArc(1, 1, r, r, 180, 90); path.AddArc(30 - r, 1, r, r, 270, 90); path.AddArc(30 - r, 30 - r, r, r, 0, 90); path.AddArc(1, 30 - r, r, r, 90, 90); path.CloseFigure();
            g.FillPath(plate, path); g.DrawPath(edge, path);
            using var v = new GDI.Pen(GDI.Color.FromArgb(0x22, 0xD3, 0xEE), 3.4f) { StartCap = GDI.Drawing2D.LineCap.Round, EndCap = GDI.Drawing2D.LineCap.Round, LineJoin = GDI.Drawing2D.LineJoin.Round };
            g.DrawLines(v, new[] { new GDI.PointF(7.5f, 8f), new GDI.PointF(14.5f, 23f), new GDI.PointF(21.5f, 8f) });
            var led = state switch { "ok" => GDI.Color.FromArgb(0x34, 0xD3, 0x99), "some" => GDI.Color.FromArgb(0xF5, 0xB5, 0x24), _ => GDI.Color.FromArgb(0x7A, 0x86, 0x99) };
            using var ledBrush = new GDI.SolidBrush(led);
            using var ledEdge = new GDI.Pen(GDI.Color.FromArgb(0x0B, 0x12, 0x20), 2f);
            g.FillEllipse(ledBrush, 20, 19, 10, 10); g.DrawEllipse(ledEdge, 20, 19, 10, 10);
        }
        handle = bmp.GetHicon();
        return GDI.Icon.FromHandle(handle);
    }

    void Quit()
    {
        timer.Stop();
        if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
        if (iconHandle != IntPtr.Zero) { Native.DestroyIcon(iconHandle); iconHandle = IntPtr.Zero; }
        if (owned && mutex != null) { try { mutex.ReleaseMutex(); } catch (Exception) { } owned = false; }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        base.OnExit(e);
    }
}
