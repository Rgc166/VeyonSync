using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VeyonSync.Student;

/// <summary>
/// 2.2.5 — Conversa com o serviço do VeyonSync ToolKit NESTE computador (pipe local "VeyonSync.ToolKit.v1").
/// O STD roda como SYSTEM; o ToolKit só aceita os comandos remote.* de quem é SYSTEM e executa a partir de uma
/// lista fechada de operações. Mensagem = tamanho (4 bytes) + JSON UTF-8 (mesmo formato do ToolKit).
/// </summary>
public static class ToolKitLink
{
    public const string PipeName = "VeyonSync.ToolKit.v1";
    const int MaxMessage = 4 * 1024 * 1024;
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public sealed class NotInstalledException() : Exception("O VeyonSync ToolKit não está instalado neste computador (ou o serviço dele está parado).");

    public static async Task<JsonNode?> CallAsync(string cmd, object? args, CancellationToken ct, int connectMs = 3000)
    {
        // Impersonation: o ToolKit confere que quem chama é SYSTEM (este serviço) personificando o cliente.
        await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Impersonation);
        try { await pipe.ConnectAsync(connectMs, ct); }
        catch (TimeoutException) { throw new NotInstalledException(); }
        var req = new JsonObject { ["cmd"] = cmd, ["args"] = args == null ? null : JsonSerializer.SerializeToNode(args, Json) };
        var b = Encoding.UTF8.GetBytes(req.ToJsonString());
        await pipe.WriteAsync(BitConverter.GetBytes(b.Length), ct);
        await pipe.WriteAsync(b, ct);
        await pipe.FlushAsync(ct);

        var len = new byte[4]; var got = 0;
        while (got < 4) { var n = await pipe.ReadAsync(len.AsMemory(got), ct); if (n == 0) throw new IOException("O serviço do ToolKit encerrou a conexão."); got += n; }
        var size = BitConverter.ToInt32(len);
        if (size < 0 || size > MaxMessage) throw new IOException("Resposta inválida do ToolKit.");
        var buf = new byte[size]; got = 0;
        while (got < size) { var n = await pipe.ReadAsync(buf.AsMemory(got), ct); if (n == 0) throw new IOException("O serviço do ToolKit encerrou a conexão."); got += n; }
        var resp = JsonNode.Parse(Encoding.UTF8.GetString(buf)) as JsonObject ?? throw new IOException("Resposta vazia do ToolKit.");
        if (resp["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException(resp["error"]?.GetValue<string>() ?? "Erro no ToolKit.");
        return resp["data"];
    }
}
