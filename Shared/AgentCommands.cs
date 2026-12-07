using System.Text.Json.Nodes;

namespace VeyonSync.Shared;

// 2.2.5 — Canal de comandos THC → STD.
// O STD continua sendo quem abre a conexão (só o THC escuta, porta 5443, TLS com certificado conferido e o mesmo
// X-Agent-Id + token do relatório). O aluno deixa uma consulta aberta ("long-poll") e o professor responde nela
// quando tem algo para aquele computador. Nada de comando livre: só os tipos de AgentCommandKinds.

public static class AgentCommandKinds
{
    /// <summary>Teste de ida e volta: responde nome do computador e usuário conectado.</summary>
    public const string Ping = "ping";
    /// <summary>Operação do VeyonSync ToolKit no aluno, executada pelo serviço do ToolKit (lista fechada lá).</summary>
    public const string ToolKit = "toolkit";
    /// <summary>2.2.6 — Mensagem do professor numa janela grande na sessão do aluno (confirmação "Entendi").</summary>
    public const string Message = "mensagem";
    /// <summary>2.2.6 — Arquivos do professor: o aluno baixa do THC em partes, com retomada e SHA-256.</summary>
    public const string File = "arquivo";

    public static readonly string[] All = { Ping, ToolKit, Message, File };
    public static bool Known(string? k) => k != null && All.Contains(k);
}

/// <summary>Estado de um computador dentro de um envio.</summary>
public static class AgentCommandStates
{
    public const string Waiting = "aguardando";      // na fila do THC, o aluno ainda não buscou
    public const string Delivered = "entregue";      // o aluno buscou
    public const string Running = "executando";
    public const string Done = "concluido";
    public const string Failed = "falhou";
    public const string NoAnswer = "sem resposta";   // o aluno não buscou dentro do prazo

    public static bool Final(string s) => s is Done or Failed or NoAnswer;
}

public sealed class AgentCommand
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public JsonObject? Args { get; set; }
    public DateTimeOffset Created { get; set; }
}

/// <summary>O que o aluno manda de volta (andamento ou resultado final).</summary>
public sealed class AgentCommandUpdate
{
    public string CommandId { get; set; } = "";
    public string AgentId { get; set; } = "";
    public string State { get; set; } = AgentCommandStates.Running;
    public string Message { get; set; } = "";
    public double? Percent { get; set; }
    public long Bytes { get; set; }
    public List<string> Lines { get; set; } = new();
}

/// <summary>Algo que o aluno avisa por conta própria (hoje: pedido de ajuda pelo painel do ToolKit).</summary>
public sealed class AgentEvent
{
    public string Kind { get; set; } = "";
    public string User { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public static class AgentEventKinds
{
    public const string Help = "ajuda";
}

public sealed class AgentPollRequest
{
    public string AgentId { get; set; } = "";
    public List<AgentEvent> Events { get; set; } = new();
}

/// <summary>Um computador dentro de um envio, como o professor vê.</summary>
public sealed class CommandTargetStatus
{
    public string AgentId { get; set; } = "";
    public string Machine { get; set; } = "";
    public string State { get; set; } = AgentCommandStates.Waiting;
    public string Message { get; set; } = "";
    public double? Percent { get; set; }
    public long Bytes { get; set; }
    public List<string> Lines { get; set; } = new();
    public DateTimeOffset Updated { get; set; }
}

public sealed class CommandBatchStatus
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTimeOffset Created { get; set; }
    public List<CommandTargetStatus> Targets { get; set; } = new();
    public bool Finished => Targets.All(t => AgentCommandStates.Final(t.State));
}

/// <summary>Pedido de ajuda recente, para o painel do professor.</summary>
public sealed class HelpRequest
{
    public string AgentId { get; set; } = "";
    public string Machine { get; set; } = "";
    public string User { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

/// <summary>2.2.6 — Um arquivo oferecido pelo professor (o aluno baixa de /api/agent/file/{OfferId}).</summary>
public sealed class FileOfferItem
{
    public string OfferId { get; set; } = "";
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    /// <summary>Pasta enviada como .zip: o aluno extrai e apaga o .zip.</summary>
    public bool Extract { get; set; }
}

/// <summary>2.2.6 — Ações do Veyon pelo THC (veyon-cli no computador do professor).</summary>
public static class VeyonActions
{
    public const string Lock = "lock", Unlock = "unlock", InputLock = "inputlock", InputUnlock = "inputunlock",
        Reboot = "reboot", Off = "off", On = "on", Logoff = "logoff", StartApp = "startapp", Website = "website", TextMessage = "textmessage";
    public static readonly string[] All = { Lock, Unlock, InputLock, InputUnlock, Reboot, Off, On, Logoff, StartApp, Website, TextMessage };

    public static string Label(string a) => a switch
    {
        Lock => "Bloquear tela", Unlock => "Desbloquear tela", InputLock => "Bloquear teclado e mouse", InputUnlock => "Liberar teclado e mouse",
        Reboot => "Reiniciar", Off => "Desligar", On => "Ligar", Logoff => "Fazer logoff", StartApp => "Executar programa",
        Website => "Abrir site", TextMessage => "Mensagem pelo Veyon", _ => a
    };
}
