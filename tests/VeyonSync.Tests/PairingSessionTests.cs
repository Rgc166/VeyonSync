using Microsoft.Data.Sqlite;
using VeyonSync.Shared;
using VeyonSync.Teacher;
using Xunit;

namespace VeyonSync.Tests;

/// <summary>2.2.3 — credenciamento automático: rotação, uso único, expiração, parar/iniciar, concorrência e alias.</summary>
public class PairingSessionTests
{
    static Db NewDb(out string file)
    {
        file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "teacher.db");
        return new Db(file);
    }

    static string Id() => Guid.NewGuid().ToString();

    [Fact]
    public void Success_RotatesCode_AutomaticallyForNextComputer()
    {
        var db = NewDb(out _);
        var s0 = db.StartPairing();
        Assert.True(s0.Active);
        Assert.NotNull(s0.Code);

        var r1 = db.Pair(s0.Code!, Id(), "B", "PC01", "DESK-1");
        Assert.NotNull(r1.Token);

        var s1 = db.Pairing();
        Assert.True(s1.Active);
        Assert.NotNull(s1.Code);
        Assert.NotEqual(s0.Code, s1.Code);          // código novo sem ação manual
        Assert.Equal(1, s1.EnrolledInSession);

        Assert.Equal(401, db.Pair(s0.Code!, Id(), "B", "PC02", "DESK-2").Status); // o antigo não serve mais
        Assert.NotNull(db.Pair(s1.Code!, Id(), "B", "PC02", "DESK-2").Token);   // o novo serve
        Assert.Equal(2, db.Pairing().EnrolledInSession);
    }

    [Fact]
    public void FailedAttempts_DoNotRotateCode()
    {
        var db = NewDb(out _);
        var code = db.StartPairing().Code!;
        var wrong = code == "00000000" ? "11111111" : "00000000";
        for (int i = 0; i < 5; i++) Assert.Equal(401, db.Pair(wrong, Id(), "B", "PC0" + i, "X").Status);
        Assert.Equal(code, db.Pairing().Code);

        // Conflito de posição também não consome nem renova.
        Assert.NotNull(db.Pair(code, Id(), "B", "PC01", "A").Token);
        var next = db.Pairing().Code!;
        var a = Id();
        db.Upsert(new ReportDto(a, "A", "B", "PC01", null, "10.0.0.1", null, DateTimeOffset.UtcNow, 1, "2.2.3", ReportReasons.Pairing));
        Assert.Equal(409, db.Pair(next, Id(), "B", "PC01", "C").Status);
        Assert.Equal(next, db.Pairing().Code);
    }

    [Fact]
    public void Stop_InvalidatesCodes_BlocksPairing_KeepsEnrolled()
    {
        var db = NewDb(out _);
        var code = db.StartPairing().Code!;
        var agent = Id();
        var tok = db.Pair(code, agent, "B", "PC01", "DESK-1").Token!;
        var pending = db.Pairing().Code!;

        var st = db.StopPairing();
        Assert.False(st.Active);
        Assert.Null(st.Code);
        var r = db.Pair(pending, Id(), "B", "PC02", "DESK-2");
        Assert.Equal(403, r.Status);                      // pausado
        Assert.Contains("PARADO", r.Error);
        Assert.True(db.CheckToken(agent, tok, "B"));      // credenciado preservado
        Assert.False(db.Pairing().Active);                // background não reabre sozinho

        var again = db.StartPairing();
        Assert.True(again.Active);
        Assert.Equal(401, db.Pair(pending, Id(), "B", "PC02", "DESK-2").Status); // código anterior à parada continua inválido
        Assert.NotNull(db.Pair(again.Code!, Id(), "B", "PC02", "DESK-2").Token);
    }

    [Fact]
    public void ExpiredCode_RenewedOnlyWhileSessionOpen()
    {
        var db = NewDb(out var file);
        var code = db.StartPairing().Code!;
        ExpireAll(file);
        Assert.Equal(401, db.Pair(code, Id(), "B", "PC01", "X").Status); // expirado é recusado
        var renewed = db.Pairing();
        Assert.NotNull(renewed.Code);
        Assert.NotEqual(code, renewed.Code);

        db.StopPairing();
        ExpireAll(file);
        Assert.Null(db.Pairing().Code);
    }

    static void ExpireAll(string file)
    {
        using var c = new SqliteConnection($"Data Source={file}");
        c.Open();
        using var m = c.CreateCommand();
        m.CommandText = "UPDATE codes SET expires=@e";
        m.Parameters.AddWithValue("@e", DateTimeOffset.UtcNow.AddMinutes(-1).ToString("o"));
        m.ExecuteNonQuery();
    }

    [Fact]
    public async Task Concurrent_SameCode_OnlyOneSucceeds()
    {
        var db = NewDb(out _);
        var code = db.StartPairing().Code!;
        var tasks = Enumerable.Range(1, 12).Select(i => Task.Run(() => db.Pair(code, Id(), "B", "PC" + i.ToString("D2"), "M" + i))).ToArray();
        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, results.Count(r => r.Token != null));
        Assert.Equal(11, results.Count(r => r.Status == 401));
        Assert.Equal(1, db.Pairing().EnrolledInSession);
    }

    [Fact]
    public void Alias_AppliedOnFirstReport_AndConflictRejected()
    {
        var db = NewDb(out _);
        db.StartPairing();
        var a = Id();
        Assert.NotNull(db.Pair(db.Pairing().Code!, a, "B", "PC01", "DESK-1", "lab-01").Token);
        db.Upsert(new ReportDto(a, "DESK-1", "B", "PC01", null, "10.0.0.1", null, DateTimeOffset.UtcNow, 1, "2.2.3", ReportReasons.Pairing));
        var m = Assert.Single(db.Machines(Naming.WindowsName, 180));
        Assert.Equal("LAB-01", m.FriendlyOverride);

        var code = db.Pairing().Code!;
        var dup = db.Pair(code, Id(), "B", "PC02", "DESK-2", "LAB-01");
        Assert.Equal(409, dup.Status);
        Assert.Equal(code, db.Pairing().Code);           // conflito não consome o código
        Assert.Equal(400, db.Pair(code, Id(), "B", "PC02", "DESK-2", "LAB 01!").Status);
        Assert.NotNull(db.Pair(code, Id(), "B", "PC02", "DESK-2", "LAB-02").Token);
    }

    [Fact]
    public void Alias_RePairSameAgent_KeepsOwnAlias()
    {
        var db = NewDb(out _);
        db.StartPairing();
        var a = Id();
        db.Pair(db.Pairing().Code!, a, "B", "PC01", "DESK-1", "LAB-01");
        db.Upsert(new ReportDto(a, "DESK-1", "B", "PC01", null, "10.0.0.1", null, DateTimeOffset.UtcNow, 1, "2.2.3", ReportReasons.Pairing));
        Assert.NotNull(db.Pair(db.Pairing().Code!, a, "B", "PC01", "DESK-1", "LAB-01").Token); // mesmo PC, mesmo alias: ok
    }

    [Fact]
    public void LegacyCode_WithoutSessionKey_StillWorks()
    {
        var db = NewDb(out _);
        var code = db.NewPairingCode();   // botão antigo "Gerar código" / --new-code
        Assert.True(db.Pairing().Active);
        Assert.NotNull(db.Pair(code, Id(), "B", "PC01", "X").Token);
        Assert.True(db.Pairing().Active); // a sessão segue aberta com código novo
    }

    [Fact]
    public void PeerConsume_RotatesWhileOpen()
    {
        var db = NewDb(out _);
        var code = db.StartPairing().Code!;
        Assert.True(db.ConsumeCode(code));
        Assert.False(db.ConsumeCode(code));
        Assert.NotEqual(code, db.Pairing().Code);
    }
}
