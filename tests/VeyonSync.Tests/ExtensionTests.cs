using System.IO.Compression;
using System.Text.Json;
using VeyonSync.Shared;
using Xunit;

namespace VeyonSync.Tests;

/// <summary>Extensões (VeyonSync ToolKit) na aba Atualizações: conferência do pacote antes de qualquer instalação.</summary>
[Collection("extensions")]
public class ExtensionTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "vs-ext-" + Guid.NewGuid().ToString("N")[..8]);

    public ExtensionTests()
    {
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("VEYONSYNC_EXT_ROOT", Path.Combine(dir, "Extensions"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("VEYONSYNC_EXT_ROOT", null);
        try { Directory.Delete(dir, true); } catch (Exception) { }
    }

    string Package(string id = ExtensionManager.ToolKitId, string version = "0.1.0", Action<string>? tamper = null, string? evilEntry = null, string minVs = "2.2.3")
    {
        var src = Path.Combine(dir, "src-" + Guid.NewGuid().ToString("N")[..6], "VeyonSync-ToolKit-v" + version);
        Directory.CreateDirectory(Path.Combine(src, "Installer"));
        Directory.CreateDirectory(Path.Combine(src, "app"));
        File.WriteAllText(Path.Combine(src, "Installer", "install.ps1"), "exit 0");
        File.WriteAllText(Path.Combine(src, "app", "VeyonSync.ToolKit.Console.exe"), "binario");
        var files = new Dictionary<string, string>();
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            files[Path.GetRelativePath(src, f)] = UpdateSigning.FileSha256(f);
        var m = new { format = "veyonsync-extension-package", formatVersion = 1, id, name = "VeyonSync ToolKit", version, minVeyonSync = minVs, arch = "x64", files };
        File.WriteAllText(Path.Combine(src, ExtensionManager.ManifestName), JsonSerializer.Serialize(m));
        tamper?.Invoke(src);
        var zip = Path.Combine(dir, $"VeyonSync-ToolKit-v{version}-{Guid.NewGuid().ToString("N")[..4]}.zip");
        ZipFile.CreateFromDirectory(Path.GetDirectoryName(src)!, zip);
        if (evilEntry != null)
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Update)) using (var w = new StreamWriter(z.CreateEntry(evilEntry).Open())) w.Write("x");
        return zip;
    }

    [Fact]
    public void ValidPackage_IsVerifiedAndExtracted()
    {
        var zip = Package();
        var (folder, m) = ExtensionManager.VerifyAndExtract(zip, ExtensionManager.ToolKitId, UpdateSigning.FileSha256(zip), "0.1.0", _ => { });
        Assert.Equal("0.1.0", m.Version);
        Assert.True(File.Exists(Path.Combine(folder, "Installer", "install.ps1")));
        Assert.StartsWith(Path.GetFullPath(ExtensionManager.CacheDir), Path.GetFullPath(folder));
    }

    [Fact]
    public void WrongCatalogHash_IsRefusedBeforeExtraction()
    {
        var zip = Package();
        var ex = Assert.Throws<InvalidDataException>(() => ExtensionManager.VerifyAndExtract(zip, ExtensionManager.ToolKitId, new string('0', 64), null, _ => { }));
        Assert.Contains("SHA-256", ex.Message);
        Assert.False(Directory.Exists(ExtensionManager.CacheDir) && Directory.GetDirectories(ExtensionManager.CacheDir).Length > 0);
    }

    [Fact]
    public void TamperedFile_WrongId_ZipSlip_AndNewerCoreRequirement_AreRefused()
    {
        var tampered = Package(tamper: src => File.WriteAllText(Path.Combine(src, "app", "VeyonSync.ToolKit.Console.exe"), "trocado"));
        Assert.Contains("alterado", Assert.Throws<InvalidDataException>(() => ExtensionManager.VerifyAndExtract(tampered, ExtensionManager.ToolKitId, null, null, _ => { })).Message);

        var other = Package(id: "outra-extensao");
        Assert.Contains("outra-extensao", Assert.Throws<InvalidDataException>(() => ExtensionManager.VerifyAndExtract(other, ExtensionManager.ToolKitId, null, null, _ => { })).Message);

        var evil = Package(evilEntry: "../../fora.txt");
        Assert.Throws<InvalidDataException>(() => ExtensionManager.VerifyAndExtract(evil, ExtensionManager.ToolKitId, null, null, _ => { }));
        Assert.False(File.Exists(Path.Combine(dir, "fora.txt")));

        var future = Package(minVs: "99.0.0");
        Assert.Contains("99.0.0", Assert.Throws<InvalidDataException>(() => ExtensionManager.VerifyAndExtract(future, ExtensionManager.ToolKitId, null, null, _ => { })).Message);

        var notPackage = Path.Combine(dir, "codigo-fonte.zip");
        using (var z = ZipFile.Open(notPackage, ZipArchiveMode.Create)) using (var w = new StreamWriter(z.CreateEntry("README.md").Open())) w.Write("x");
        Assert.Contains("não é um pacote", Assert.Throws<InvalidDataException>(() => ExtensionManager.VerifyAndExtract(notPackage, ExtensionManager.ToolKitId, null, null, _ => { })).Message);
    }

    [Fact]
    public void VersionMismatchWithCatalog_IsRefused()
    {
        var zip = Package(version: "0.1.0");
        Assert.Contains("0.2.0", Assert.Throws<InvalidDataException>(() => ExtensionManager.VerifyAndExtract(zip, ExtensionManager.ToolKitId, null, "0.2.0", _ => { })).Message);
    }

    [Fact]
    public void Registration_IsReadFromExtensionsFolder()
    {
        Assert.Null(ExtensionManager.Installed(ExtensionManager.ToolKitId));
        Directory.CreateDirectory(ExtensionManager.Root);
        File.WriteAllText(ExtensionManager.RegistrationFile(ExtensionManager.ToolKitId),
            """{"id":"veyonsync-toolkit","name":"VeyonSync ToolKit","version":"0.1.0","previousVersion":null,"installPath":"C:\\Program Files\\VeyonSync ToolKit","consoleExe":"x.exe","uninstaller":"u.ps1"}""");
        var r = ExtensionManager.Installed(ExtensionManager.ToolKitId);
        Assert.NotNull(r);
        Assert.Equal("0.1.0", r!.Version);
        File.WriteAllText(ExtensionManager.RegistrationFile(ExtensionManager.ToolKitId), "{ corrompido");
        Assert.Null(ExtensionManager.Installed(ExtensionManager.ToolKitId));
    }

    [Fact]
    public void BuiltInEntry_HasNoDownloadUrl_SoNothingIsInvented()
    {
        var b = ExtensionManager.BuiltInToolKit;
        Assert.Null(b.PackageUrl);
        Assert.Null(b.Sha256);
        Assert.Equal("0.1.0", b.Version);
        Assert.Contains("limpeza", b.Description);
    }

    /// <summary>
    /// Ponta a ponta com o ZIP REAL do ToolKit (variável VSTK_REAL_ZIP): o mesmo caminho do botão "Instalar de arquivo ZIP",
    /// com o instalador em modo de teste (pastas temporárias, sem serviço). Sem a variável, o teste não faz nada.
    /// </summary>
    [Fact]
    public async Task RealPackage_EndToEnd_InTestMode()
    {
        var zip = Environment.GetEnvironmentVariable("VSTK_REAL_ZIP");
        if (string.IsNullOrEmpty(zip) || !File.Exists(zip)) return;
        var steps = new List<string>();
        var (folder, m) = ExtensionManager.VerifyAndExtract(zip, ExtensionManager.ToolKitId, UpdateSigning.FileSha256(zip), null, s => steps.Add(s.Text));
        Assert.Equal(ExtensionManager.ToolKitId, m.Id);
        var ir = Path.Combine(dir, "pf"); var dr = Path.Combine(dir, "pd"); var rr = ExtensionManager.Root;
        var r = await ExtensionManager.RunScriptAsync(Path.Combine(folder, "Installer", "install.ps1"),
            $"-Silent -Perfil Professor -TestMode -InstallRoot \"{ir}\" -DataRoot \"{dr}\" -RegistryRoot \"{rr}\"", s => steps.Add(s.Text), CancellationToken.None);
        Assert.True(r.Ok, r.Message + " · log " + r.LogPath);
        var inst = ExtensionManager.Installed(ExtensionManager.ToolKitId);
        Assert.NotNull(inst);
        Assert.Equal(m.Version, inst!.Version);
        Assert.True(File.Exists(inst.ConsoleExe));
        Assert.Contains(steps, s => s.Contains("integridade", StringComparison.OrdinalIgnoreCase));
        var u = await ExtensionManager.RunScriptAsync(inst.Uninstaller, $"-Silent -TestMode -InstallRoot \"{ir}\" -DataRoot \"{dr}\" -RegistryRoot \"{rr}\"", _ => { }, CancellationToken.None);
        Assert.True(u.Ok, u.Message);
        Assert.Null(ExtensionManager.Installed(ExtensionManager.ToolKitId));
    }

    [Fact]
    public void Catalog_Deserializes()
    {
        var json = """{"format":"veyonsync-extension-catalog","formatVersion":1,"extensions":[{"id":"veyonsync-toolkit","name":"VeyonSync ToolKit","version":"0.1.0","packageUrl":"https://github.com/o/r/releases/download/toolkit-v0.1.0/VeyonSync-ToolKit-v0.1.0.zip","sha256":"AB","size":10,"requirements":["Windows 10"]}]}""";
        var c = JsonSerializer.Deserialize<ExtensionCatalog>(json, IpcJson.Options)!;
        Assert.Single(c.Extensions);
        Assert.Equal("AB", c.Extensions[0].Sha256);
        Assert.Equal("Windows 10", c.Extensions[0].Requirements[0]);
    }
}
