using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VeyonSync.Desktop;
using VeyonSync.Shared;

namespace VeyonSync.TeacherApp.Views;

/// <summary>
/// 2.2.6 — Veyon Master dentro do THC: seleção no mapa + ações (ver/controlar tela, bloquear, mensagem grande,
/// envio de arquivos, abrir site, executar programa, energia). O que é do Veyon passa pelo veyon-cli no serviço do
/// THC; mensagem e arquivos passam pelo canal de comandos do Veyon Sync (com "entregue/lido/recebido" por computador).
/// </summary>
public partial class MapView
{
    static readonly string[] MessageTemplates =
    {
        "Salvem o projeto agora, por favor.",
        "Faltam 5 minutos para acabar a aula.",
        "Olhem para a frente, por favor.",
        "Fechem os jogos e voltem para a atividade.",
        "Não desliguem o computador, vou enviar um arquivo."
    };

    // ------------------------------------------------------------ seleção

    void RefreshSelection()
    {
        // Redesenha só o visual dos cartões (sem recriar o mapa).
        var ms = Machines;
        foreach (var (id, card) in cards)
        {
            var sel = selected.Contains(id);
            card.Background = (Brush)FindResource(sel ? "AccentSoft" : "Surface2");
            card.BorderBrush = (Brush)FindResource(sel ? "Accent" : "BorderBrush");
            card.BorderThickness = new Thickness(sel ? 2 : 1);
            if (card.Child is DockPanel outer && outer.Children.Count > 1 && outer.Children[1] is StackPanel inner && inner.Children[0] is Grid g && g.Children[0] is Grid mon)
            {
                while (mon.Children.Count > 1) mon.Children.RemoveAt(1);
                var on = ms.TryGetValue(id, out var m) && m.Recent;
                ((TextBlock)mon.Children[0]).Foreground = (Brush)FindResource(on ? (sel ? "Accent" : "Text") : "TextMuted");
                if (sel)
                {
                    var tick = new Border
                    {
                        Width = 15, Height = 15, CornerRadius = new CornerRadius(8), Background = (Brush)FindResource("Accent"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -4, -2),
                        Child = new TextBlock { Text = "\uE73E", Style = (Style)FindResource("Icon"), FontSize = 9, Foreground = (Brush)FindResource("Bg"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                        RenderTransformOrigin = new Point(0.5, 0.5)
                    };
                    mon.Children.Add(tick);
                    Pop(tick);
                }
            }
        }
        UpdateSelText();
    }

    void UpdateSelText()
    {
        if (SelText == null) return;
        SelText.Text = selected.Count switch { 0 => "Nenhum selecionado", 1 => "1 selecionado", var n => $"{n} selecionados" };
    }

    void SelectRange(string fromId, string toId)
    {
        var flat = map.Rows.SelectMany(r => r.Slots).Where(x => x != null && cards.ContainsKey(x!)).Select(x => x!).ToList();
        int a = flat.IndexOf(fromId), b = flat.IndexOf(toId);
        if (a < 0 || b < 0) { selected.Add(toId); return; }
        for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) selected.Add(flat[i]);
    }

    void SelectAll(object? sender, RoutedEventArgs? e) { foreach (var id in Machines.Keys) selected.Add(id); RefreshSelection(); }
    void SelectOnline(object sender, RoutedEventArgs e) { selected.Clear(); foreach (var m in Machines.Values.Where(m => m.Recent)) selected.Add(m.AgentId); RefreshSelection(); }
    void ClearSelection(object? sender, RoutedEventArgs? e) { selected.Clear(); RefreshSelection(); }

    void MapKeyDown(object sender, KeyEventArgs e)
    {
        if (editing || e.OriginalSource is TextBox) return;
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { SelectAll(null, null); e.Handled = true; }
        else if (e.Key == Key.Escape && selected.Count > 0) { ClearSelection(null, null); e.Handled = true; }
    }

    // ------------------------------------------------------------ animações

    static void Hover(Border card, bool on)
    {
        if (card.RenderTransform is not ScaleTransform st) return;
        var to = on ? 1.035 : 1.0;
        if (!Motion.Enabled) { st.ScaleX = st.ScaleY = to; return; }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        card.Effect = on ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.35, Color = Colors.Black } : null;
    }

    static void Pop(FrameworkElement e)
    {
        if (!Motion.Enabled) return;
        var st = new ScaleTransform(0.4, 0.4);
        e.RenderTransform = st;
        var a = new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    // ------------------------------------------------------------ selos de resultado

    void SetBadge(string agentId, string glyph, string brush, string text)
    {
        badges[agentId] = (glyph, brush, text);
        FillBadge(agentId, animate: true);
    }

    void FillBadge(string agentId, bool animate = false)
    {
        if (!badgeHosts.TryGetValue(agentId, out var host)) return;
        host.Children.Clear();
        if (!badges.TryGetValue(agentId, out var b)) return;
        var pill = new Border
        {
            Background = (Brush)FindResource(b.Brush + "Soft"), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(0, 7, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, ToolTip = b.Text
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = b.Glyph, Style = (Style)FindResource("Icon"), FontSize = 11, Foreground = (Brush)FindResource(b.Brush), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = b.Text, FontSize = 11.5, Foreground = (Brush)FindResource(b.Brush), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 });
        pill.Child = sp;
        host.Children.Add(pill);
        if (animate) Motion.FadeIn(pill, 200);
    }

    // ------------------------------------------------------------ menu do botão direito

    ContextMenu BuildMenu(MachineRow m)
    {
        var menu = new ContextMenu();
        MenuItem Item(string text, string glyph, RoutedEventHandler click)
        {
            var i = new MenuItem { Header = text, Icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 13 } };
            i.Click += click;
            return i;
        }
        menu.Items.Add(Item("Ver tela", "\uE7B3", (_, _) => RemoteAccess(m, false)));
        menu.Items.Add(Item("Controlar", "\uE962", (_, _) => RemoteAccess(m, true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Bloquear tela", "\uE72E", LockScreens));
        menu.Items.Add(Item("Desbloquear tela", "\uE785", UnlockScreens));
        menu.Items.Add(Item("Bloquear teclado e mouse", "\uE765", (_, _) => _ = RunVeyonAsync(VeyonActions.InputLock)));
        menu.Items.Add(Item("Liberar teclado e mouse", "\uE765", (_, _) => _ = RunVeyonAsync(VeyonActions.InputUnlock)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Mensagem…", "\uE8BD", SendMessage));
        menu.Items.Add(Item("Enviar arquivos…", "\uE8B7", SendFiles));
        menu.Items.Add(Item("Abrir site…", "\uE774", OpenSite));
        menu.Items.Add(Item("Executar programa…", "\uE768", RunProgram));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Ligar", "\uE7E8", PowerOn));
        menu.Items.Add(Item("Reiniciar", "\uE777", Reboot));
        menu.Items.Add(Item("Desligar", "\uE7E8", PowerOff));
        menu.Items.Add(Item("Fazer logoff", "\uF3B1", Logoff));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Detalhes do computador", "\uE946", (_, _) => OpenMachine(m)));
        return menu;
    }

    // ------------------------------------------------------------ alvos

    /// <summary>Computadores selecionados; sem seleção, pergunta se é para a sala inteira.</summary>
    List<MachineRow>? Targets(string what)
    {
        var ms = Machines;
        var list = selected.Where(ms.ContainsKey).Select(id => ms[id]).ToList();
        if (list.Count > 0) return list;
        if (ms.Count == 0) { Notice.Error("Nenhum computador credenciado neste laboratório."); return null; }
        if (!ThemedDialog.Confirm(what, $"Nenhum computador selecionado. Fazer isso na sala inteira ({ms.Count} computadores)?", primary: "Sala inteira")) return null;
        return ms.Values.ToList();
    }

    // ------------------------------------------------------------ Veyon (veyon-cli)

    string? CliPath()
    {
        var configured = Vm.Settings?.VeyonCliPath;
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured)) list.Add(configured!);
        list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Veyon", "veyon-cli.exe"));
        list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Veyon", "veyon-cli.exe"));
        return list.FirstOrDefault(File.Exists);
    }

    void RemoteAccess(MachineRow m, bool control)
    {
        var cli = CliPath();
        if (cli == null) { Notice.Error("Veyon não encontrado neste computador (veyon-cli.exe). Confira o caminho em Configurações."); return; }
        var host = !string.IsNullOrWhiteSpace(m.Ip) ? m.Ip! : m.WindowsName;
        if (!m.Recent && !ThemedDialog.Confirm("Computador sem comunicação", $"{m.DisplayName} está sem comunicação recente (pode estar desligado). Tentar mesmo assim?", primary: "Tentar")) return;
        // veyon-wcli: mesma coisa que o veyon-cli, mas sem a janela preta do console.
        var exe = Path.Combine(Path.GetDirectoryName(cli)!, "veyon-wcli.exe");
        if (!File.Exists(exe)) exe = cli;
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe)! };
            psi.ArgumentList.Add("remoteaccess");
            psi.ArgumentList.Add(control ? "control" : "view");
            psi.ArgumentList.Add(host);
            Process.Start(psi);
            SetBadge(m.AgentId, control ? "\uE962" : "\uE7B3", "Accent", control ? "Controlando" : "Vendo a tela");
            Notice.Info($"{(control ? "Controle" : "Visualização")} de {m.DisplayName} abrindo em outra janela…");
        }
        catch (Exception ex) { Notice.Error("Não foi possível abrir o acesso remoto: " + ex.Message); }
    }

    void ViewScreen(object sender, RoutedEventArgs e) => OneTarget(m => RemoteAccess(m, false));
    void ControlScreen(object sender, RoutedEventArgs e) => OneTarget(m => RemoteAccess(m, true));

    void OneTarget(Action<MachineRow> act)
    {
        var ms = Machines;
        var list = selected.Where(ms.ContainsKey).Select(id => ms[id]).ToList();
        if (list.Count == 0) { Notice.Info("Clique em um computador do mapa primeiro (ou dê duplo clique nele)."); return; }
        if (list.Count > 4 && !ThemedDialog.Confirm("Abrir várias janelas", $"Isso abre {list.Count} janelas de acesso remoto. Continuar?", primary: "Abrir")) return;
        foreach (var m in list) act(m);
    }

    void OpenMaster(object sender, RoutedEventArgs e)
    {
        var cli = CliPath();
        var master = cli == null ? null : Path.Combine(Path.GetDirectoryName(cli)!, "veyon-master.exe");
        if (master == null || !File.Exists(master)) { Notice.Error("Veyon Master não encontrado neste computador."); return; }
        try { Process.Start(new ProcessStartInfo(master) { UseShellExecute = true }); }
        catch (Exception ex) { Notice.Error(ex.Message); }
    }

    void LockScreens(object sender, RoutedEventArgs e) => _ = RunVeyonAsync(VeyonActions.Lock);
    void UnlockScreens(object sender, RoutedEventArgs e) => _ = RunVeyonAsync(VeyonActions.Unlock);
    void PowerOn(object sender, RoutedEventArgs e) => _ = RunVeyonAsync(VeyonActions.On);

    void Reboot(object sender, RoutedEventArgs e) => _ = RunVeyonAsync(VeyonActions.Reboot, confirm: "Os computadores reiniciam na hora. Trabalho não salvo dos alunos pode ser perdido.");
    void PowerOff(object sender, RoutedEventArgs e) => _ = RunVeyonAsync(VeyonActions.Off, confirm: "Os computadores desligam na hora. Trabalho não salvo dos alunos pode ser perdido.");
    void Logoff(object sender, RoutedEventArgs e) => _ = RunVeyonAsync(VeyonActions.Logoff, confirm: "Os alunos saem da conta do Windows. Trabalho não salvo pode ser perdido.");

    void OpenSite(object sender, RoutedEventArgs e)
    {
        var url = ThemedDialog.Prompt("Abrir site", "Endereço do site que vai abrir nos computadores selecionados:", "https://", "Abrir");
        if (string.IsNullOrWhiteSpace(url) || url.Trim() == "https://") return;
        _ = RunVeyonAsync(VeyonActions.Website, text: url);
    }

    void RunProgram(object sender, RoutedEventArgs e)
    {
        var prog = ThemedDialog.Prompt("Executar programa",
            "Programa que vai abrir nos computadores selecionados (caminho completo, como está no PC do aluno). Exemplo: C:\\Program Files\\Unity Hub\\Unity Hub.exe", "", "Executar");
        if (string.IsNullOrWhiteSpace(prog)) return;
        _ = RunVeyonAsync(VeyonActions.StartApp, text: prog);
    }

    async Task RunVeyonAsync(string action, string? text = null, string? confirm = null, List<MachineRow>? only = null)
    {
        var targets = only ?? Targets(VeyonActions.Label(action));
        if (targets == null) return;
        if (confirm != null && !ThemedDialog.Confirm(VeyonActions.Label(action), $"{VeyonActions.Label(action)} {targets.Count} computador(es)?", targets.Take(12).Select(t => t.DisplayName).Concat(targets.Count > 12 ? new[] { $"… e mais {targets.Count - 12}" } : Array.Empty<string>()), confirm, primary: VeyonActions.Label(action), danger: true))
            return;
        foreach (var t in targets) SetBadge(t.AgentId, "\uE895", "Warn", VeyonActions.Label(action) + "…");
        try
        {
            var r = await Vm.Api.CallAsync<PowerReport>("veyon.action", new { action, agentIds = targets.Select(t => t.AgentId).ToList(), text }, TimeSpan.FromMinutes(5)) ?? new PowerReport();
            var byName = targets.GroupBy(t => t.DisplayName).ToDictionary(g => g.Key, g => g.First().AgentId);
            foreach (var i in r.Items)
                if (byName.TryGetValue(i.Machine, out var id))
                {
                    if (i.Ok) SetBadge(id, Glyph(action), "Ok", Done(action));
                    else if (i.Detail.StartsWith("Ignorado")) SetBadge(id, "\uE946", "Warn", i.Detail.Replace("Ignorado: ", ""));
                    else SetBadge(id, "\uE783", "Err", i.Detail);
                }
            var msg = $"{VeyonActions.Label(action)}: {r.Sent} ok" + (r.Failed > 0 ? $", {r.Failed} falha(s)" : "") + (r.Skipped > 0 ? $", {r.Skipped} ignorado(s)" : "");
            if (r.Failed > 0) Notice.Error(msg + ". Passe o mouse no selo do computador para ver o motivo."); else Notice.Ok(msg);
        }
        catch (Exception ex)
        {
            foreach (var t in targets) badges.Remove(t.AgentId);
            foreach (var t in targets) FillBadge(t.AgentId);
            Notice.Error(ex.Message);
        }
    }

    static string Glyph(string action) => action switch
    {
        VeyonActions.Lock or VeyonActions.InputLock => "\uE72E",
        VeyonActions.Unlock or VeyonActions.InputUnlock => "\uE785",
        VeyonActions.On or VeyonActions.Off => "\uE7E8",
        VeyonActions.Reboot => "\uE777",
        VeyonActions.Website => "\uE774",
        VeyonActions.StartApp => "\uE768",
        VeyonActions.Logoff => "\uF3B1",
        _ => "\uE73E"
    };

    static string Done(string action) => action switch
    {
        VeyonActions.Lock => "Tela bloqueada",
        VeyonActions.Unlock => "Tela liberada",
        VeyonActions.InputLock => "Teclado/mouse bloqueados",
        VeyonActions.InputUnlock => "Teclado/mouse liberados",
        VeyonActions.On => "Sinal de ligar enviado",
        VeyonActions.Off => "Desligando",
        VeyonActions.Reboot => "Reiniciando",
        VeyonActions.Logoff => "Logoff feito",
        VeyonActions.Website => "Site aberto",
        VeyonActions.StartApp => "Programa aberto",
        VeyonActions.TextMessage => "Mensagem do Veyon enviada",
        _ => "Feito"
    };

    // ------------------------------------------------------------ mensagem grande

    async void SendMessage(object sender, RoutedEventArgs e)
    {
        var targets = Targets("Mensagem para os alunos");
        if (targets == null) return;
        var r = ThemedDialog.ComposeMessage("Mensagem para os alunos",
            $"Aparece numa janela grande, no centro da tela de {(targets.Count == 1 ? targets[0].DisplayName : $"{targets.Count} computadores")}. O aluno fecha clicando em \"Entendi\".", MessageTemplates);
        if (r == null) return;
        try
        {
            var batch = await Vm.Api.CallAsync<CommandBatchStatus>("agent.send", new
            {
                kind = AgentCommandKinds.Message, title = "Mensagem: " + (r.Value.Text.Length > 60 ? r.Value.Text[..60] + "…" : r.Value.Text),
                agentIds = targets.Select(t => t.AgentId).ToList(), args = new { text = r.Value.Text, requireAck = r.Value.RequireAck }
            });
            if (batch == null) return;
            Notice.Ok($"Mensagem enviada para {targets.Count} computador(es). Acompanhe no mapa: entregue → na tela → lida.");
            var final = await WatchAsync(batch, message: true);
            // Quem não recebeu pelo Veyon Sync (desligado do STD, versão antiga): oferece o aviso do próprio Veyon.
            var missing = final?.Targets.Where(t => t.State == AgentCommandStates.NoAnswer || (t.State == AgentCommandStates.Failed && t.Message.StartsWith("Comando desconhecido"))).ToList();
            if (missing is { Count: > 0 })
            {
                var ms = Machines;
                var rows = missing.Where(t => ms.ContainsKey(t.AgentId)).Select(t => ms[t.AgentId]).ToList();
                if (rows.Count > 0 && ThemedDialog.Confirm("Alguns não receberam",
                        $"{rows.Count} computador(es) não receberam pela janela grande. Enviar pela mensagem simples do Veyon (sem confirmação de leitura)?",
                        rows.Take(12).Select(x => x.DisplayName), primary: "Enviar pelo Veyon"))
                    await RunVeyonAsync(VeyonActions.TextMessage, r.Value.Text, only: rows);
            }
        }
        catch (Exception ex) { Notice.Error(ex.Message); }
    }

    // ------------------------------------------------------------ arquivos

    async void SendFiles(object sender, RoutedEventArgs e)
    {
        var targets = Targets("Enviar arquivos");
        if (targets == null) return;
        var pick = ThemedDialog.Choose("Enviar para os alunos", "O que você quer enviar? Os alunos recebem na Área de Trabalho, na pasta \"Arquivos do Professor\", e aparece um aviso com o botão Abrir.", "Uma pasta inteira", "Arquivos");
        if (pick < 0) return;
        var paths = new List<string>();
        bool skip = true;
        if (pick == 0)
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "Escolha a pasta (ex.: projeto Unity) para enviar" };
            if (d.ShowDialog() != true) return;
            paths.Add(d.FolderName);
            var c = ThemedDialog.ConfirmCheck("Enviar pasta", $"Enviar \"{Path.GetFileName(d.FolderName)}\" para {targets.Count} computador(es)?",
                new[] { "A pasta é compactada em .zip e extraída sozinha no aluno.", "Se a conexão cair, o download continua de onde parou." },
                "Deixar de fora as pastas que o Unity/Android Studio recriam sozinhos (Library, Temp, Logs, obj, build, .gradle). Deixa o envio muito menor.", true, "Enviar");
            if (!c.Ok) return;
            skip = c.Checked;
        }
        else
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Escolha os arquivos para enviar", Multiselect = true };
            if (d.ShowDialog() != true) return;
            paths.AddRange(d.FileNames);
        }

        foreach (var t in targets) SetBadge(t.AgentId, "\uE895", "Warn", "Preparando…");
        Notice.Info("Preparando o envio (pastas grandes podem levar alguns minutos para compactar)…");
        try
        {
            var batch = await Vm.Api.CallAsync<CommandBatchStatus>("files.send", new { paths, agentIds = targets.Select(t => t.AgentId).ToList(), skipRebuildable = skip }, TimeSpan.FromMinutes(40));
            if (batch == null) return;
            Notice.Ok($"Envio de {batch.Title} começou. Acompanhe a porcentagem em cada computador do mapa.");
            var final = await WatchAsync(batch, message: false);
            if (final != null)
            {
                int ok = final.Targets.Count(t => t.State == AgentCommandStates.Done), bad = final.Targets.Count - ok;
                if (bad == 0) Notice.Ok($"{batch.Title}: recebido em todos os {ok} computador(es).");
                else Notice.Error($"{batch.Title}: {ok} recebido(s), {bad} com problema. Selecione os que falharam e envie de novo.");
            }
        }
        catch (Exception ex)
        {
            foreach (var t in targets) { badges.Remove(t.AgentId); FillBadge(t.AgentId); }
            Notice.Error(ex.Message);
        }
    }

    // ------------------------------------------------------------ acompanhamento por computador

    async Task<CommandBatchStatus?> WatchAsync(CommandBatchStatus batch, bool message)
    {
        CommandBatchStatus? st = batch;
        var until = DateTimeOffset.Now.AddHours(message ? 3 : 6);
        while (st != null && DateTimeOffset.Now < until)
        {
            foreach (var t in st.Targets) ShowState(t, message);
            if (st.Finished) return st;
            await Task.Delay(1500);
            try { st = await Vm.Api.CallAsync<CommandBatchStatus>("agent.status", new { id = batch.Id }); }
            catch (Exception) { await Task.Delay(3000); }
        }
        return st;
    }

    void ShowState(CommandTargetStatus t, bool message)
    {
        switch (t.State)
        {
            case AgentCommandStates.Waiting: SetBadgeQuiet(t.AgentId, "\uE916", "Warn", "Aguardando o computador"); break;
            case AgentCommandStates.Delivered: SetBadgeQuiet(t.AgentId, "\uE73E", "Accent", "Entregue"); break;
            case AgentCommandStates.Running:
                if (message) SetBadgeQuiet(t.AgentId, "\uE7B3", "Accent", t.Message.Contains("fila") ? "Na fila" : "Na tela do aluno");
                else SetBadgeQuiet(t.AgentId, "\uE896", "Accent", t.Percent is { } p && p < 100 ? $"{p:0}% · {t.Message.Split('·').LastOrDefault()?.Trim()}" : "Recebido");
                break;
            case AgentCommandStates.Done: SetBadgeQuiet(t.AgentId, message ? "\uE8FB" : "\uE73E", "Ok", message ? "✓ " + t.Message : t.Message.Contains("aberto") ? "✓ Recebido e aberto" : "✓ Recebido"); break;
            case AgentCommandStates.NoAnswer: SetBadgeQuiet(t.AgentId, "\uE7BA", "Warn", "Sem resposta"); break;
            default: SetBadgeQuiet(t.AgentId, "\uE783", "Err", t.Message); break;
        }
    }

    /// <summary>Atualiza o selo sem piscar quando o texto não mudou.</summary>
    void SetBadgeQuiet(string agentId, string glyph, string brush, string text)
    {
        var changed = !badges.TryGetValue(agentId, out var b) || b.Text != text || b.Brush != brush;
        badges[agentId] = (glyph, brush, text);
        if (changed) FillBadge(agentId, animate: b.Brush != brush);
    }
}
