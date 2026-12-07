using System.Text.Json.Nodes;
using VeyonSync.Shared;
using VeyonSync.Teacher;
using Xunit;

namespace VeyonSync.Tests;

/// <summary>2.2.5 — Canal de comandos THC → STD (fila do professor, consulta aberta do aluno, andamento, prazo, ajuda).</summary>
public class CommandHubTests
{
    sealed class Clock { public DateTimeOffset Now = new(2026, 11, 26, 10, 0, 0, TimeSpan.FromHours(-3)); }

    [Fact]
    public async Task Send_PollDeliversImmediately_AndWaitingPollWakesUpOnSend()
    {
        var hub = new CommandHub();
        var b = hub.Send(AgentCommandKinds.Ping, "Teste", null, new[] { ("A", "PC01"), ("B", "PC02") });
        Assert.Equal(2, b.Targets.Count);
        Assert.All(b.Targets, t => Assert.Equal(AgentCommandStates.Waiting, t.State));

        var got = await hub.PollAsync("A", TimeSpan.FromSeconds(5), CancellationToken.None);
        var c = Assert.Single(got);
        Assert.Equal(b.Id, c.Id);
        Assert.Equal(AgentCommandStates.Delivered, hub.Status(b.Id)!.Targets.Single(t => t.AgentId == "A").State);
        Assert.Empty(await hub.PollAsync("A", TimeSpan.FromMilliseconds(50), CancellationToken.None)); // não entrega duas vezes

        // Aluno já esperando: acorda quando o professor envia, sem esperar o prazo da consulta.
        var waiting = hub.PollAsync("C", TimeSpan.FromSeconds(20), CancellationToken.None);
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        hub.Send(AgentCommandKinds.Ping, "Agora", null, new[] { ("C", "PC03") });
        var done = await Task.WhenAny(waiting, Task.Delay(3000));
        Assert.Same(waiting, done);
        Assert.Single(await waiting);
    }

    [Fact]
    public async Task Update_OnlyFromTheRightAgent_AndFinalStateSticks()
    {
        var hub = new CommandHub();
        var b = hub.Send(AgentCommandKinds.ToolKit, "Limpeza", new JsonObject { ["op"] = "info" }, new[] { ("A", "PC01") });
        await hub.PollAsync("A", TimeSpan.Zero, CancellationToken.None);

        Assert.False(hub.Update("INTRUSO", new AgentCommandUpdate { CommandId = b.Id, State = AgentCommandStates.Done }));
        Assert.False(hub.Update("A", new AgentCommandUpdate { CommandId = "nao-existe", State = AgentCommandStates.Done }));

        Assert.True(hub.Update("A", new AgentCommandUpdate { CommandId = b.Id, State = AgentCommandStates.Running, Message = "Analisando", Percent = 140 }));
        var t = hub.Status(b.Id)!.Targets.Single();
        Assert.Equal(AgentCommandStates.Running, t.State);
        Assert.Equal(100, t.Percent); // limitado a 0–100

        Assert.True(hub.Update("A", new AgentCommandUpdate { CommandId = b.Id, State = AgentCommandStates.Done, Message = "1,2 GB liberados", Bytes = 1_200_000_000 }));
        Assert.False(hub.Update("A", new AgentCommandUpdate { CommandId = b.Id, State = AgentCommandStates.Running })); // depois de concluído, não volta
        var s = hub.Status(b.Id)!;
        Assert.True(s.Finished);
        Assert.Equal(1_200_000_000, s.Targets.Single().Bytes);
    }

    [Fact]
    public async Task NotFetchedInTime_BecomesNoAnswer_AndIsNotDeliveredLate()
    {
        var clock = new Clock();
        var hub = new CommandHub(() => clock.Now);
        var b = hub.Send(AgentCommandKinds.Ping, "Teste", null, new[] { ("A", "PC01") });
        clock.Now += CommandHub.DeliveryDeadline + TimeSpan.FromSeconds(1);
        hub.Sweep();
        var t = hub.Status(b.Id)!.Targets.Single();
        Assert.Equal(AgentCommandStates.NoAnswer, t.State);
        Assert.Empty(await hub.PollAsync("A", TimeSpan.Zero, CancellationToken.None)); // ligou depois: não executa comando velho
    }

    [Fact]
    public void Send_RejectsUnknownKind_EmptyTargets_AndHugeArgs()
    {
        var hub = new CommandHub();
        Assert.Throws<IpcException>(() => hub.Send("cmd.exe", "x", null, new[] { ("A", "PC01") }));
        Assert.Throws<IpcException>(() => hub.Send(AgentCommandKinds.Ping, "x", null, Array.Empty<(string, string)>()));
        var big = new JsonObject { ["x"] = new string('a', CommandHub.MaxArgsBytes + 10) };
        Assert.Throws<IpcException>(() => hub.Send(AgentCommandKinds.ToolKit, "x", big, new[] { ("A", "PC01") }));
        // Repetido na lista: um envio só por computador.
        Assert.Single(hub.Send(AgentCommandKinds.Ping, "x", null, new[] { ("A", "PC01"), ("a", "PC01") }).Targets);
    }

    [Fact]
    public void HelpRequests_AreRecorded_Throttled_AndExpire()
    {
        var clock = new Clock();
        var hub = new CommandHub(() => clock.Now);
        var seen = new List<HelpRequest>();
        hub.HelpReceived += seen.Add;
        var help = new[] { new AgentEvent { Kind = AgentEventKinds.Help, User = "aluno1", Text = "Não abre o Unity" } };

        hub.Events("A", "PC01", help);
        hub.Events("A", "PC01", help);                          // apertou de novo: ignorado
        hub.Events("A", "PC01", new[] { new AgentEvent { Kind = "outra-coisa" } }); // tipo desconhecido: ignorado
        Assert.Single(seen);
        Assert.Equal("PC01", hub.RecentHelp().Single().Machine);

        clock.Now += TimeSpan.FromSeconds(31);
        hub.Events("A", "PC01", help);
        Assert.Equal(2, seen.Count);

        clock.Now += TimeSpan.FromHours(3);
        hub.Sweep();
        Assert.Empty(hub.RecentHelp());
    }
}
