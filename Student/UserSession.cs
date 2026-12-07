using System.ComponentModel;
using System.Runtime.InteropServices;

namespace VeyonSync.Student;

/// <summary>
/// 2.2.6 — O serviço do STD roda como SYSTEM (sessão 0), que não consegue mostrar janelas ao aluno.
/// Para a mensagem grande e o aviso de arquivo, ele abre o VeyonSync.Student.Notify.exe DENTRO da sessão do usuário
/// conectado (WTSQueryUserToken + CreateProcessAsUser), como o próprio usuário e sem elevação.
/// </summary>
public static class UserSession
{
    public sealed class NoUserException() : Exception("Ninguém está conectado neste computador agora.");

    public static string NotifyExe => Path.Combine(AppContext.BaseDirectory, "App", "VeyonSync.Student.Notify.exe");

    /// <summary>Sessão do usuário conectado (ativa; senão a do console), ou null.</summary>
    public static int? ActiveSession()
    {
        if (WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var buf, out var count))
        {
            try
            {
                var size = Marshal.SizeOf<WTS_SESSION_INFO>();
                for (int i = 0; i < count; i++)
                {
                    var s = Marshal.PtrToStructure<WTS_SESSION_INFO>(buf + i * size);
                    if (s.State == 0 /* WTSActive */ && s.SessionId != 0 && WTSQueryUserToken(s.SessionId, out var t)) { CloseHandle(t); return s.SessionId; }
                }
            }
            finally { WTSFreeMemory(buf); }
        }
        var c = WTSGetActiveConsoleSessionId();
        if (c != 0xFFFFFFFF && WTSQueryUserToken((int)c, out var tk)) { CloseHandle(tk); return (int)c; }
        return null;
    }

    /// <summary>Pasta Área de Trabalho do usuário conectado (respeita pasta redirecionada), ou null.</summary>
    public static string? UserDesktop()
    {
        var sid = ActiveSession();
        if (sid == null || !WTSQueryUserToken(sid.Value, out var token)) return null;
        try
        {
            var desktop = new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
            if (SHGetKnownFolderPath(ref desktop, 0, token, out var p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }
        finally { CloseHandle(token); }
    }

    /// <summary>
    /// Abre o Notify na sessão do aluno e espera ele fechar. Devolve o código de saída do Notify.
    /// </summary>
    public static async Task<int> RunNotifyAsync(IEnumerable<string> args, TimeSpan max, CancellationToken ct)
    {
        var exe = NotifyExe;
        if (!File.Exists(exe)) throw new FileNotFoundException("VeyonSync.Student.Notify.exe não encontrado nesta instalação.", exe);
        var sid = ActiveSession() ?? throw new NoUserException();
        if (!WTSQueryUserToken(sid, out var userToken)) throw new NoUserException();
        IntPtr primary = IntPtr.Zero, env = IntPtr.Zero;
        PROCESS_INFORMATION pi = default;
        try
        {
            if (!DuplicateTokenEx(userToken, 0x02000000 /* MAXIMUM_ALLOWED */, IntPtr.Zero, 2 /* Impersonation */, 1 /* Primary */, out primary))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CreateEnvironmentBlock(out env, primary, false);
            var cmd = "\"" + exe + "\" " + string.Join(" ", args.Select(Quote));
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = "winsta0\\default" };
            const uint CREATE_UNICODE_ENVIRONMENT = 0x400, CREATE_NO_WINDOW = 0x08000000;
            if (!CreateProcessAsUser(primary, null, new System.Text.StringBuilder(cmd), IntPtr.Zero, IntPtr.Zero, false,
                    CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW, env, Path.GetDirectoryName(exe), ref si, out pi))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var until = DateTimeOffset.Now + max;
            while (WaitForSingleObject(pi.hProcess, 0) != 0)
            {
                if (DateTimeOffset.Now > until || ct.IsCancellationRequested)
                {
                    TerminateProcess(pi.hProcess, 2);
                    return 2;
                }
                await Task.Delay(400, CancellationToken.None);
            }
            return GetExitCodeProcess(pi.hProcess, out var code) ? (int)code : -1;
        }
        finally
        {
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            if (env != IntPtr.Zero) DestroyEnvironmentBlock(env);
            if (primary != IntPtr.Zero) CloseHandle(primary);
            CloseHandle(userToken);
        }
    }

    static string Quote(string a) => "\"" + a.Replace("\"", "\\\"") + "\"";

    /// <summary>Texto para a linha de comando do Notify (base64 URL-safe de UTF-8, sem aspas nem espaços).</summary>
    public static string Pack(string json) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    // ------------------------------------------------------------------ Win32
    [StructLayout(LayoutKind.Sequential)]
    struct WTS_SESSION_INFO { public int SessionId; public IntPtr pWinStationName; public int State; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr info, out int count);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);
    [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSQueryUserToken(int sessionId, out IntPtr token);
    [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attrs, int impersonation, int tokenType, out IntPtr newToken);
    [DllImport("userenv.dll", SetLastError = true)] static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);
    [DllImport("userenv.dll", SetLastError = true)] static extern bool DestroyEnvironmentBlock(IntPtr env);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessAsUser(IntPtr token, string? app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit,
        uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
