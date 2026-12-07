using VeyonSync.Shared;
using VeyonSync.Teacher.Veyon;

namespace VeyonSync.Teacher;

/// <summary>
/// 2.2.3 — o que o Quick Panel consegue ler sem elevação (pipe de consulta) e as ações de energia (pipe administrativo).
/// </summary>
public sealed class PanelService(TeacherContext ctx, ReleaseService? release = null, CommandHub? hub = null)
{
    readonly SemaphoreSlim powerGate = new(1, 1);

    /// <summary>Único comando do pipe de consulta. Qualquer outro é recusado.</summary>
    public Task<object?> HandleStatusAsync(IpcRequest req, CancellationToken ct) => req.Cmd switch
    {
        "panel.status" => Task.FromResult<object?>(Status()),
        _ => throw new IpcException("Comando não disponível sem desbloquear o painel.")
    };

    public PanelStatus Status()
    {
        var s = ctx.Settings();
        var machines = ctx.Db.Machines(s.NameTemplate, s.RecentSeconds);
        var pairing = ctx.Db.Pairing();
        var rel = release?.Status();
        return new PanelStatus
        {
            UpdateVersion = rel?.AvailableVersion is { } v && AppInfo.CompareVersions(v, AppInfo.Version) > 0 ? v : null,
            UpdateBusy = rel?.Busy == true, UpdateStage = rel?.Stage ?? "",
            // 2.2.5: pedidos de ajuda dos últimos 30 min — só computador e horário (sem nome de usuário neste canal).
            Help = hub?.RecentHelp().Select(h => new PanelEvent { Ts = h.At, Kind = "Pedido de ajuda", Machine = h.Machine }).ToList() ?? new(),
            Lab = ctx.Lab, LabName = s.LabName, TeacherName = ctx.TeacherName,
            Online = machines.Count(m => m.Recent), Offline = machines.Count(m => !m.Recent),
            VeyonPending = machines.Count(m => m.VeyonState != VeyonStates.Applied),
            ErrorsPending = ctx.Db.Errors(false).Count,
            PairingActive = pairing.Active, PairingCount = pairing.EnrolledInSession,
            VeyonCliFound = VeyonCli.Locate(s.VeyonCliPath) != null,
            Machines = machines.Select(m => new PanelMachine
            {
                Id = m.AgentId, Name = m.DisplayName, Position = m.Position, Alias = m.FriendlyOverride, Online = m.Recent, LastSeen = m.LastSeen
            }).ToList(),
            Map = ctx.Db.GetMap(ctx.Lab),
            Recent = ctx.Db.RecentEvents(6).Select(e => new PanelEvent { Ts = e.Ts, Kind = e.Kind, Machine = e.Machine }).ToList()
        };
    }

    /// <summary>
    /// Ligar: "veyon-cli power on MAC" (Wake-on-LAN) para quem está sem comunicação.
    /// Desligar: "veyon-cli feature start HOST PowerDown" para quem está com comunicação.
    /// Só comandos que a ajuda do veyon-cli 4.x documenta; o resultado de cada computador é devolvido e registrado.
    /// </summary>
    public async Task<PowerReport> PowerAsync(string action, List<string>? agentIds, CancellationToken ct)
    {
        if (action is not ("on" or "off")) throw new IpcException("Ação de energia desconhecida.");
        var s = ctx.Settings();
        var path = VeyonCli.Locate(s.VeyonCliPath) ?? throw new IpcException("veyon-cli.exe não encontrado. Instale o Veyon ou informe o caminho em Configurações.");
        if (!await powerGate.WaitAsync(0, ct)) throw new IpcException("Já existe uma ação de energia em andamento. Aguarde terminar.");
        try
        {
            var cli = new VeyonCli(path);
            var all = ctx.Db.Machines(s.NameTemplate, s.RecentSeconds);
            var targets = agentIds is { Count: > 0 } ? all.Where(m => agentIds.Contains(m.AgentId)).ToList() : all;
            var report = new PowerReport { Action = action };
            var jobs = new List<Task>();
            using var limit = new SemaphoreSlim(4);
            foreach (var m in targets)
            {
                string[]? args = null; string? skip = null;
                if (string.Equals(m.WindowsName, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) skip = "é o computador do professor";
                else if (action == "on")
                {
                    var mac = VeyonCli.VeyonMac(m.Mac);
                    if (m.Recent) skip = "já está ligado";
                    else if (mac == "") skip = "sem endereço MAC registrado";
                    else args = new[] { "power", "on", mac };
                }
                else
                {
                    var host = !string.IsNullOrWhiteSpace(m.Ip) ? m.Ip! : m.WindowsName;
                    if (!m.Recent) skip = "sem comunicação (já desligado?)";
                    else if (string.IsNullOrWhiteSpace(host)) skip = "sem endereço";
                    else args = new[] { "feature", "start", host, "PowerDown" };
                }
                if (skip != null) { lock (report) { report.Skipped++; report.Items.Add(new PowerResult { Machine = m.DisplayName, Ok = false, Detail = "Ignorado: " + skip }); } continue; }
                jobs.Add(Task.Run(async () =>
                {
                    await limit.WaitAsync(ct);
                    try
                    {
                        var r = await cli.RunAsync(args!, TimeSpan.FromSeconds(25), ct);
                        lock (report)
                        {
                            if (r.Ok) report.Sent++; else report.Failed++;
                            report.Items.Add(new PowerResult { Machine = m.DisplayName, Ok = r.Ok, Detail = r.Ok ? (action == "on" ? "Sinal de ligar enviado" : "Comando de desligar enviado") : "Falhou (" + r.Summary + ")" });
                        }
                    }
                    finally { limit.Release(); }
                }, ct));
            }
            await Task.WhenAll(jobs);
            report.Items = report.Items.OrderBy(i => i.Machine, StringComparer.OrdinalIgnoreCase).ToList();
            ctx.Db.Hist("", ctx.Lab, ctx.TeacherName, "Energia",
                $"{(action == "on" ? "Ligar" : "Desligar")} computadores: {report.Sent} enviado(s), {report.Failed} falha(s), {report.Skipped} ignorado(s)",
                report.Failed > 0 ? "aviso" : "ok");
            return report;
        }
        finally { powerGate.Release(); }
    }

    /// <summary>
    /// 2.2.6 — Funções do Veyon pelo THC, sem abrir o Veyon Master: "veyon-cli feature start|stop HOST FUNÇÃO [JSON]"
    /// (sintaxe documentada em docs.veyon.io/en/latest/admin/cli.html). Ligar continua por Wake-on-LAN.
    /// Só computadores com comunicação recente (os desligados são ignorados e aparecem no relatório).
    /// </summary>
    public async Task<PowerReport> ActionAsync(string action, List<string>? agentIds, string? text, CancellationToken ct)
    {
        if (action is VeyonActions.On or VeyonActions.Off) return await PowerAsync(action, agentIds, ct);
        if (!VeyonActions.All.Contains(action)) throw new IpcException("Ação do Veyon desconhecida: " + action);
        text = (text ?? "").Trim();
        string verb = "start", feature;
        string? json = null;
        switch (action)
        {
            case VeyonActions.Lock: feature = "ScreenLock"; break;
            case VeyonActions.Unlock: feature = "ScreenLock"; verb = "stop"; break;
            case VeyonActions.InputLock: feature = "InputDevicesLock"; break;
            case VeyonActions.InputUnlock: feature = "InputDevicesLock"; verb = "stop"; break;
            case VeyonActions.Reboot: feature = "Reboot"; break;
            case VeyonActions.Logoff: feature = "UserLogoff"; break;
            case VeyonActions.StartApp:
                if (text.Length == 0) throw new IpcException("Informe o programa a executar.");
                feature = "StartApp"; json = System.Text.Json.JsonSerializer.Serialize(new { applications = new[] { text } }); break;
            case VeyonActions.Website:
                if (text.Length == 0) throw new IpcException("Informe o endereço do site.");
                if (!text.Contains("://")) text = "https://" + text;
                if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) throw new IpcException("Endereço de site inválido.");
                feature = "OpenWebsite"; json = System.Text.Json.JsonSerializer.Serialize(new { websiteUrls = new[] { text } }); break;
            case VeyonActions.TextMessage:
                if (text.Length == 0) throw new IpcException("Escreva a mensagem.");
                feature = "TextMessage"; json = System.Text.Json.JsonSerializer.Serialize(new { text }); break;
            default: throw new IpcException("Ação do Veyon desconhecida: " + action);
        }

        var s = ctx.Settings();
        var path = VeyonCli.Locate(s.VeyonCliPath) ?? throw new IpcException("veyon-cli.exe não encontrado. Instale o Veyon ou informe o caminho em Configurações.");
        var cli = new VeyonCli(path);
        var all = ctx.Db.Machines(s.NameTemplate, s.RecentSeconds);
        var targets = agentIds is { Count: > 0 } ? all.Where(m => agentIds.Contains(m.AgentId)).ToList() : all;
        var report = new PowerReport { Action = action };
        using var limit = new SemaphoreSlim(8);
        var jobs = new List<Task>();
        foreach (var m in targets)
        {
            var host = !string.IsNullOrWhiteSpace(m.Ip) ? m.Ip! : m.WindowsName;
            string? skip = null;
            if (string.Equals(m.WindowsName, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) skip = "é o computador do professor";
            else if (!m.Recent) skip = "sem comunicação (desligado?)";
            else if (string.IsNullOrWhiteSpace(host)) skip = "sem endereço";
            if (skip != null) { lock (report) { report.Skipped++; report.Items.Add(new PowerResult { Machine = m.DisplayName, Ok = false, Detail = "Ignorado: " + skip }); } continue; }
            var args = new List<string> { "feature", verb, host, feature };
            if (json != null) args.Add(json);
            jobs.Add(Task.Run(async () =>
            {
                await limit.WaitAsync(ct);
                try
                {
                    var r = await cli.RunAsync(args, TimeSpan.FromSeconds(25), ct);
                    lock (report)
                    {
                        if (r.Ok) report.Sent++; else report.Failed++;
                        report.Items.Add(new PowerResult { Machine = m.DisplayName, Ok = r.Ok, Detail = r.Ok ? "Feito" : "Falhou (" + r.Summary + ")" });
                    }
                }
                finally { limit.Release(); }
            }, ct));
        }
        await Task.WhenAll(jobs);
        report.Items = report.Items.OrderBy(i => i.Machine, StringComparer.OrdinalIgnoreCase).ToList();
        ctx.Db.Hist("", ctx.Lab, ctx.TeacherName, "Veyon",
            $"{VeyonActions.Label(action)}: {report.Sent} ok, {report.Failed} falha(s), {report.Skipped} ignorado(s)", report.Failed > 0 ? "aviso" : "ok");
        return report;
    }
}
