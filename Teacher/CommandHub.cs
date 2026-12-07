using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using VeyonSync.Shared;

namespace VeyonSync.Teacher;

/// <summary>
/// 2.2.5 — Fila de comandos do professor para os alunos (em memória: um comando que o THC esquece ao reiniciar
/// simplesmente não é entregue; nada fica pela metade no aluno).
///  - Send: cria um envio para vários computadores;
///  - PollAsync: o aluno espera até <c>wait</c> por comandos (long-poll) e recebe todos os pendentes;
///  - Update: andamento/resultado vindo do aluno (só do próprio aluno e só de um envio que era para ele);
///  - Status: como está cada computador; quem não buscou no prazo vira "sem resposta".
/// </summary>
public sealed class CommandHub
{
    public static readonly TimeSpan DeliveryDeadline = TimeSpan.FromMinutes(3);
    public const int MaxArgsBytes = 16 * 1024;
    const int MaxTargets = 500;

    sealed class Inbox
    {
        public readonly ConcurrentQueue<AgentCommand> Queue = new();
        public readonly SemaphoreSlim Signal = new(0, int.MaxValue);
    }

    readonly ConcurrentDictionary<string, Inbox> inboxes = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, CommandBatchStatus> batches = new();
    readonly ConcurrentQueue<HelpRequest> help = new();
    readonly Func<DateTimeOffset> now;
    readonly object gate = new();

    /// <summary>Avisos para quem quiser registrar (histórico do THC).</summary>
    public event Action<HelpRequest>? HelpReceived;

    public CommandHub(Func<DateTimeOffset>? clock = null) => now = clock ?? (() => DateTimeOffset.Now);

    Inbox Box(string agentId) => inboxes.GetOrAdd(agentId, _ => new Inbox());

    public CommandBatchStatus Send(string kind, string title, JsonObject? args, IEnumerable<(string agentId, string machine)> targets)
    {
        if (!AgentCommandKinds.Known(kind)) throw new IpcException("Tipo de comando não permitido: " + kind);
        var list = targets.Where(t => !string.IsNullOrWhiteSpace(t.agentId)).DistinctBy(t => t.agentId, StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) throw new IpcException("Nenhum computador escolhido.");
        if (list.Count > MaxTargets) throw new IpcException($"No máximo {MaxTargets} computadores por envio.");
        if (args != null && JsonSerializer.SerializeToUtf8Bytes(args).Length > MaxArgsBytes) throw new IpcException("Parâmetros grandes demais.");
        title = string.IsNullOrWhiteSpace(title) ? kind : title.Trim();
        if (title.Length > 120) title = title[..120];

        var t0 = now();
        var batch = new CommandBatchStatus
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(),
            Kind = kind, Title = title, Created = t0,
            Targets = list.Select(t => new CommandTargetStatus { AgentId = t.agentId, Machine = t.machine, State = AgentCommandStates.Waiting, Message = "Aguardando o computador buscar", Updated = t0 }).ToList()
        };
        batches[batch.Id] = batch;
        foreach (var t in list)
        {
            var box = Box(t.agentId);
            box.Queue.Enqueue(new AgentCommand { Id = batch.Id, Kind = kind, Title = title, Args = args?.DeepClone() as JsonObject, Created = t0 });
            box.Signal.Release();
        }
        return Snapshot(batch);
    }

    /// <summary>Entrega os comandos pendentes do aluno. Sem nada na fila, espera até <paramref name="wait"/>.</summary>
    public async Task<List<AgentCommand>> PollAsync(string agentId, TimeSpan wait, CancellationToken ct)
    {
        var box = Box(agentId);
        var got = Drain(agentId, box);
        if (got.Count > 0) return got;
        try { await box.Signal.WaitAsync(wait, ct); }
        catch (OperationCanceledException) { return got; }
        return Drain(agentId, box);
    }

    List<AgentCommand> Drain(string agentId, Inbox box)
    {
        var list = new List<AgentCommand>();
        while (box.Queue.TryDequeue(out var c))
        {
            // Esvazia os sinais que sobraram (um por comando).
            box.Signal.Wait(0);
            if (!batches.TryGetValue(c.Id, out var b)) continue;
            lock (gate)
            {
                var t = b.Targets.FirstOrDefault(x => string.Equals(x.AgentId, agentId, StringComparison.OrdinalIgnoreCase));
                // Prazo vencido: já foi marcado "sem resposta" e não é mais entregue.
                if (t == null || t.State != AgentCommandStates.Waiting) continue;
                t.State = AgentCommandStates.Delivered; t.Message = "Recebido pelo computador"; t.Updated = now();
            }
            list.Add(c);
        }
        return list;
    }

    /// <summary>Andamento vindo do aluno. Recusa envio que não existe ou que não era para este aluno.</summary>
    public bool Update(string agentId, AgentCommandUpdate u)
    {
        if (!batches.TryGetValue(u.CommandId ?? "", out var b)) return false;
        lock (gate)
        {
            var t = b.Targets.FirstOrDefault(x => string.Equals(x.AgentId, agentId, StringComparison.OrdinalIgnoreCase));
            if (t == null || AgentCommandStates.Final(t.State)) return false;
            var state = u.State is AgentCommandStates.Running or AgentCommandStates.Done or AgentCommandStates.Failed ? u.State : AgentCommandStates.Running;
            t.State = state;
            t.Message = Clip(u.Message, 500);
            t.Percent = u.Percent is { } p ? Math.Clamp(p, 0, 100) : null;
            t.Bytes = Math.Max(0, u.Bytes);
            t.Lines = (u.Lines ?? new()).Take(200).Select(l => Clip(l, 300)).ToList();
            t.Updated = now();
            return true;
        }
    }

    public CommandBatchStatus? Status(string id)
    {
        if (!batches.TryGetValue(id ?? "", out var b)) return null;
        Expire(b);
        return Snapshot(b);
    }

    /// <summary>Marca "sem resposta" quem não buscou no prazo e esquece envios com mais de 24 h.</summary>
    public void Sweep()
    {
        foreach (var (id, b) in batches)
        {
            Expire(b);
            if (now() - b.Created > TimeSpan.FromHours(24)) batches.TryRemove(id, out _);
        }
        while (help.TryPeek(out var h) && now() - h.At > TimeSpan.FromHours(2)) help.TryDequeue(out _);
    }

    void Expire(CommandBatchStatus b)
    {
        lock (gate)
        {
            foreach (var t in b.Targets.Where(t => t.State == AgentCommandStates.Waiting && now() - b.Created > DeliveryDeadline))
            {
                t.State = AgentCommandStates.NoAnswer;
                t.Message = "O computador não buscou o comando a tempo (desligado, sem rede ou Veyon Sync STD antigo).";
                t.Updated = now();
            }
        }
    }

    CommandBatchStatus Snapshot(CommandBatchStatus b)
    {
        lock (gate) return JsonSerializer.Deserialize<CommandBatchStatus>(JsonSerializer.Serialize(b))!;
    }

    // ------------------------------------------------------------------ eventos vindos do aluno

    public void Events(string agentId, string machine, IEnumerable<AgentEvent>? events)
    {
        foreach (var e in (events ?? Enumerable.Empty<AgentEvent>()).Take(10))
        {
            if (e.Kind != AgentEventKinds.Help) continue;
            // Um pedido por computador a cada 30 s (o botão do aluno pode ser apertado várias vezes).
            if (help.Any(h => h.AgentId == agentId && now() - h.At < TimeSpan.FromSeconds(30))) continue;
            var r = new HelpRequest { AgentId = agentId, Machine = machine, User = Clip(e.User, 100), Text = Clip(e.Text, 200), At = now() };
            help.Enqueue(r);
            HelpReceived?.Invoke(r);
        }
    }

    /// <summary>Pedidos de ajuda das últimas <paramref name="within"/> (padrão 30 min), mais recentes primeiro.</summary>
    public List<HelpRequest> RecentHelp(TimeSpan? within = null) =>
        help.Where(h => now() - h.At <= (within ?? TimeSpan.FromMinutes(30))).OrderByDescending(h => h.At).ToList();

    static string Clip(string? s, int max) => s == null ? "" : s.Length <= max ? s : s[..max];
}
