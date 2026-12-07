using System.Net.Http.Json;
using System.Text.Json.Nodes;
using VeyonSync.Shared;

namespace VeyonSync.Student;

/// <summary>
/// 2.2.5 — Recebe comandos do professor. Mantém uma consulta aberta com o THC (até 25 s; o THC responde na hora
/// em que houver comando), usando o mesmo certificado conferido e a mesma credencial do relatório.
/// Cada comando roda em paralelo e manda o andamento de volta. Nunca derruba o serviço.
/// </summary>
public sealed class CommandLoop(ILogger<CommandLoop> log) : BackgroundService
{
    HttpClient? http;
    string? httpPin = "\0";
    readonly List<AgentEvent> outbox = new();
    DateTimeOffset lastEventCheck = DateTimeOffset.MinValue;

    HttpClient Client(AgentConfig cfg)
    {
        if (http == null || httpPin != cfg.TeacherCertSha256)
        {
            http?.Dispose();
            // 40 s: a consulta fica aberta até 25 s no THC.
            http = Tls.CreateClient(cfg.TeacherCertSha256, new Tls.Probe(), TimeSpan.FromSeconds(40));
            httpPin = cfg.TeacherCertSha256;
        }
        return http;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), ct); // deixa o primeiro relatório sair antes
        var backoff = TimeSpan.FromSeconds(5);
        while (!ct.IsCancellationRequested)
        {
            AgentConfig cfg;
            try { cfg = AgentConfig.Load(); }
            catch (Exception) { await Task.Delay(TimeSpan.FromSeconds(30), ct); continue; }
            if (!cfg.Paired || cfg.Token == null) { await Task.Delay(TimeSpan.FromSeconds(15), ct); continue; }
            try
            {
                await CollectEventsAsync(ct);
                List<AgentEvent> events;
                lock (outbox) { events = outbox.ToList(); }
                using var req = new HttpRequestMessage(HttpMethod.Post, cfg.TeacherUrl.TrimEnd('/') + "/api/agent/poll")
                { Content = JsonContent.Create(new AgentPollRequest { AgentId = cfg.AgentId, Events = events }) };
                Auth(req, cfg);
                using var resp = await Client(cfg).SendAsync(req, ct);
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    // THC antigo (sem o canal de comandos): tenta de novo bem devagar.
                    await Task.Delay(TimeSpan.FromMinutes(10), ct);
                    continue;
                }
                resp.EnsureSuccessStatusCode();
                lock (outbox) { outbox.RemoveAll(events.Contains); }
                var cmds = await resp.Content.ReadFromJsonAsync<List<AgentCommand>>(ct) ?? new();
                foreach (var c in cmds) _ = Task.Run(() => RunAsync(cfg, c, ct), ct);
                backoff = TimeSpan.FromSeconds(5);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                log.LogDebug(e, "Consulta de comandos falhou");
                await Task.Delay(backoff, ct);
                backoff = TimeSpan.FromSeconds(Math.Min(120, backoff.TotalSeconds * 2));
            }
        }
    }

    static void Auth(HttpRequestMessage req, AgentConfig cfg)
    {
        req.Headers.Add("X-Agent-Id", cfg.AgentId);
        req.Headers.Authorization = new("Bearer", cfg.Token);
    }

    /// <summary>Pedidos de ajuda feitos no painel do ToolKit (o serviço do ToolKit guarda; o STD leva ao professor).</summary>
    async Task CollectEventsAsync(CancellationToken ct)
    {
        if (DateTimeOffset.Now - lastEventCheck < TimeSpan.FromSeconds(4)) return;
        lastEventCheck = DateTimeOffset.Now;
        try
        {
            var data = await ToolKitLink.CallAsync("remote.events", null, ct, connectMs: 500) as JsonArray;
            if (data == null) return;
            lock (outbox)
                foreach (var e in data.OfType<JsonObject>().Take(10))
                    outbox.Add(new AgentEvent { Kind = AgentEventKinds.Help, User = e["user"]?.GetValue<string>() ?? "", Text = e["text"]?.GetValue<string>() ?? "", At = DateTimeOffset.Now });
        }
        catch (Exception) { /* ToolKit ausente ou antigo: sem pedidos de ajuda */ }
    }

    async Task RunAsync(AgentConfig cfg, AgentCommand c, CancellationToken ct)
    {
        var lastSent = DateTimeOffset.MinValue;
        async Task Send(string state, string msg, double? pct = null, long bytes = 0, List<string>? lines = null, bool force = false)
        {
            // Andamento no máximo a cada 1,5 s; o resultado final sempre vai.
            if (!force && DateTimeOffset.Now - lastSent < TimeSpan.FromSeconds(1.5)) return;
            lastSent = DateTimeOffset.Now;
            for (int attempt = 0; attempt < (force ? 3 : 1); attempt++)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, cfg.TeacherUrl.TrimEnd('/') + "/api/agent/update")
                    {
                        Content = JsonContent.Create(new AgentCommandUpdate { CommandId = c.Id, AgentId = cfg.AgentId, State = state, Message = msg, Percent = pct, Bytes = bytes, Lines = lines ?? new() })
                    };
                    Auth(req, cfg);
                    using var r = await Client(cfg).SendAsync(req, ct);
                    return;
                }
                catch (Exception) when (!ct.IsCancellationRequested) { await Task.Delay(2000, ct); }
            }
        }

        try
        {
            switch (c.Kind)
            {
                case AgentCommandKinds.Ping:
                {
                    var snap = Collector.Collect(cfg.TeacherUrl);
                    await Send(AgentCommandStates.Done, $"{Environment.MachineName} respondeu · usuário: {(string.IsNullOrEmpty(snap.User) ? "ninguém conectado" : snap.User)} · STD {AppInfo.Version}", 100, force: true);
                    break;
                }
                case AgentCommandKinds.ToolKit:
                {
                    await Send(AgentCommandStates.Running, "Iniciando no VeyonSync ToolKit", force: true);
                    var start = await ToolKitLink.CallAsync("remote.run", c.Args, ct) as JsonObject ?? throw new InvalidOperationException("O ToolKit não iniciou a tarefa.");
                    var id = start["id"]?.GetValue<string>() ?? "";
                    // Acompanha a tarefa do ToolKit até terminar (máximo 2 h).
                    var until = DateTimeOffset.Now.AddHours(2);
                    while (DateTimeOffset.Now < until)
                    {
                        var j = await ToolKitLink.CallAsync("remote.status", new { id }, ct) as JsonObject ?? new JsonObject();
                        var finished = j["finished"]?.GetValue<bool>() == true;
                        var msg = finished ? j["message"]?.GetValue<string>() ?? "" : j["step"]?.GetValue<string>() ?? "";
                        double? pct = j["percent"] is JsonValue pv && pv.TryGetValue<double>(out var p) ? p : null;
                        var bytes = j["bytes"] is JsonValue bv && bv.TryGetValue<long>(out var bb) ? bb : 0;
                        var lines = (j["lines"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? "").ToList();
                        if (finished)
                        {
                            await Send(j["success"]?.GetValue<bool>() == true ? AgentCommandStates.Done : AgentCommandStates.Failed, msg, 100, bytes, lines, force: true);
                            return;
                        }
                        await Send(AgentCommandStates.Running, msg, pct, bytes);
                        await Task.Delay(1000, ct);
                    }
                    await Send(AgentCommandStates.Failed, "A tarefa passou de 2 horas e deixou de ser acompanhada.", force: true);
                    break;
                }
                case AgentCommandKinds.Message:
                    await RunMessageAsync(cfg, c, Send, ct);
                    break;
                case AgentCommandKinds.File:
                    await RunFileAsync(cfg, c, Send, ct);
                    break;
                default:
                    await Send(AgentCommandStates.Failed, "Comando desconhecido para esta versão do STD: " + c.Kind, force: true);
                    break;
            }
        }
        catch (ToolKitLink.NotInstalledException e) { await Send(AgentCommandStates.Failed, e.Message, force: true); }
        catch (UserSession.NoUserException e) { await Send(AgentCommandStates.Failed, e.Message, force: true); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            log.LogWarning(e, "Comando {Kind} falhou", c.Kind);
            await Send(AgentCommandStates.Failed, e.Message, force: true);
        }
    }

    // ------------------------------------------------------------------ 2.2.6: mensagem grande


    /// <summary>Uma mensagem por vez na tela do aluno (as outras esperam na fila).</summary>
    static readonly SemaphoreSlim messageQueue = new(1, 1);

    async Task RunMessageAsync(AgentConfig cfg, AgentCommand c, Func<string, string, double?, long, List<string>?, bool, Task> send, CancellationToken ct)
    {
        var text = (c.Args?["text"]?.GetValue<string>() ?? "").Trim();
        if (text.Length == 0) { await send(AgentCommandStates.Failed, "Mensagem vazia.", null, 0, null, true); return; }
        if (text.Length > 2000) text = text[..2000];
        var from = c.Args?["from"]?.GetValue<string>() ?? cfg.TeacherName ?? "Professor";
        var ack = c.Args?["requireAck"]?.GetValue<bool>() ?? false;
        await send(AgentCommandStates.Running, "Na fila da tela do aluno", null, 0, null, true);
        await messageQueue.WaitAsync(ct);
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new { text, from, lab = cfg.LabName ?? cfg.Lab, at = DateTimeOffset.Now.ToString("HH:mm"), ack });
            var shown = DateTimeOffset.Now;
            await send(AgentCommandStates.Running, "Mensagem na tela do aluno", null, 0, null, true);
            var code = await UserSession.RunNotifyAsync(new[] { "--message", UserSession.Pack(json) }, TimeSpan.FromHours(3), ct);
            if (code == 0) await send(AgentCommandStates.Done, $"Lida às {DateTimeOffset.Now:HH:mm}", 100, 0, null, true);
            else if (code == 2) await send(AgentCommandStates.Failed, "Ninguém confirmou a leitura em 3 horas.", null, 0, null, true);
            else await send(AgentCommandStates.Failed, "A janela da mensagem foi fechada sem confirmar (código " + code + ").", null, 0, null, true);
        }
        finally { messageQueue.Release(); }
    }

    // ------------------------------------------------------------------ 2.2.6: arquivos do professor

    /// <summary>
    /// Baixa cada arquivo do THC em partes, com retomada (Range), novas tentativas e conferência SHA-256.
    /// Destino: Área de Trabalho do aluno \ Arquivos do Professor (ou a Área de Trabalho Pública se ninguém estiver
    /// conectado). O .part fica oculto até terminar; no fim, avisa o aluno com [Abrir] e [Abrir pasta].
    /// </summary>
    async Task RunFileAsync(AgentConfig cfg, AgentCommand c, Func<string, string, double?, long, List<string>?, bool, Task> send, CancellationToken ct)
    {
        var items = c.Args?["files"] is System.Text.Json.Nodes.JsonArray arr ? IpcJson.From<List<FileOfferItem>>(arr) ?? new() : new();
        if (items.Count == 0) { await send(AgentCommandStates.Failed, "Envio sem arquivos.", null, 0, null, true); return; }
        string desktop;
        try { desktop = UserSession.UserDesktop() ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory); }
        catch (Exception) { desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory); }
        var folder = Path.Combine(desktop, "Arquivos do Professor");
        Directory.CreateDirectory(folder);

        var free = new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        long total = items.Sum(i => i.Size), done = 0;
        if (free < total * (items.Any(i => i.Extract) ? 2.2 : 1.05) + 200L * 1024 * 1024)
        {
            await send(AgentCommandStates.Failed, $"Pouco espaço no disco: precisa de {total / 1048576.0:0} MB, há {free / 1048576.0:0} MB livres.", null, 0, null, true);
            return;
        }

        using var dl = Tls.CreateClient(cfg.TeacherCertSha256, new Tls.Probe(), Timeout.InfiniteTimeSpan);
        var saved = new List<string>();
        foreach (var it in items)
        {
            var name = Path.GetFileName(it.Name);
            var part = Path.Combine(folder, "." + it.OfferId + ".part");
            var started = DateTimeOffset.Now;
            long baseDone = done;
            await DownloadAsync(cfg, dl, it, part, (got) =>
            {
                var secs = Math.Max(1, (DateTimeOffset.Now - started).TotalSeconds);
                var speed = got / secs / 1048576.0;
                var pct = total > 0 ? (baseDone + got) * 100.0 / total : 0;
                return send(AgentCommandStates.Running, $"Baixando {name}: {(baseDone + got) / 1048576.0:0.#} de {total / 1048576.0:0.#} MB · {speed:0.0} MB/s", pct, baseDone + got, null, false);
            }, ct);
            done += it.Size;

            File.SetAttributes(part, FileAttributes.Normal);
            if (it.Extract)
            {
                var dir = Unique(Path.Combine(folder, Path.GetFileNameWithoutExtension(name)), isDir: true);
                await send(AgentCommandStates.Running, "Extraindo " + name, done * 100.0 / Math.Max(1, total), done, null, true);
                System.IO.Compression.ZipFile.ExtractToDirectory(part, dir);
                File.Delete(part);
                saved.Add(dir);
            }
            else
            {
                var dest = Unique(Path.Combine(folder, name), isDir: false);
                File.Move(part, dest);
                saved.Add(dest);
            }
        }

        await send(AgentCommandStates.Running, "Recebido · avisando o aluno", 100, total, saved.Select(Path.GetFileName).ToList()!, true);
        var opened = false;
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new { from = c.Args?["from"]?.GetValue<string>() ?? cfg.TeacherName ?? "Professor", title = c.Title, path = saved.Count == 1 ? saved[0] : folder, folder });
            opened = await UserSession.RunNotifyAsync(new[] { "--file", UserSession.Pack(json) }, TimeSpan.FromMinutes(3), ct) == 10;
        }
        catch (UserSession.NoUserException) { }
        catch (Exception e) { log.LogDebug(e, "Aviso de arquivo não exibido"); }
        await send(AgentCommandStates.Done, opened ? "Recebido e aberto pelo aluno" : "Recebido em Arquivos do Professor", 100, total, saved.Select(Path.GetFileName).ToList()!, true);
    }

    async Task DownloadAsync(AgentConfig cfg, HttpClient dl, FileOfferItem it, string part, Func<long, Task> progress, CancellationToken ct)
    {
        var url = cfg.TeacherUrl.TrimEnd('/') + "/api/agent/file/" + Uri.EscapeDataString(it.OfferId);
        var failures = 0;
        var restartedAfterBadHash = false;
        while (true)
        {
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (have > it.Size) { File.Delete(part); have = 0; }
            if (have < it.Size)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    Auth(req, cfg);
                    if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                    using var resp = await dl.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                    if ((int)resp.StatusCode == 503)
                    {
                        // THC com muitos downloads ao mesmo tempo: espera a vez (não conta como falha).
                        var wait = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5);
                        await Task.Delay(wait + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 3000)), ct);
                        continue;
                    }
                    if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) throw new InvalidOperationException("O professor não oferece mais este arquivo (envio expirado).");
                    resp.EnsureSuccessStatusCode();
                    var append = have > 0 && resp.StatusCode == System.Net.HttpStatusCode.PartialContent;
                    if (!append) have = 0;
                    await using (var fs = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                    {
                        try { File.SetAttributes(part, FileAttributes.Hidden); } catch (Exception) { }
                        await using var net = await resp.Content.ReadAsStreamAsync(ct);
                        var buf = new byte[1 << 20];
                        while (true)
                        {
                            // Rede parada por 60 s = tenta de novo (retomando do ponto atual).
                            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            stall.CancelAfter(TimeSpan.FromSeconds(60));
                            var n = await net.ReadAsync(buf, stall.Token);
                            if (n == 0) break;
                            await fs.WriteAsync(buf.AsMemory(0, n), ct);
                            have += n;
                            await progress(have);
                        }
                    }
                    failures = 0;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (InvalidOperationException) { throw; }
                catch (Exception e)
                {
                    if (++failures > 6) throw new IOException("O download falhou várias vezes seguidas: " + e.Message, e);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, 2 << failures)), ct);
                    continue;
                }
                if (new FileInfo(part).Length < it.Size) continue;
            }
            // Conferência de integridade.
            string sha;
            await using (var fs = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                sha = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
            if (string.Equals(sha, it.Sha256, StringComparison.OrdinalIgnoreCase)) return;
            File.Delete(part);
            if (restartedAfterBadHash) throw new IOException("O arquivo chegou diferente do original duas vezes (SHA-256 não confere).");
            restartedAfterBadHash = true;
        }
    }

    static string Unique(string path, bool isDir)
    {
        bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
        if (!Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var stem = isDir ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
        var ext = isDir ? "" : Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!Exists(p)) return p;
        }
    }
}
