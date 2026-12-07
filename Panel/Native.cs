using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows;

namespace VeyonSync.Panel;

public static class Native
{
    public static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// Canto onde o painel abre. "auto" = junto da bandeja: no fim da barra de tarefas, esteja ela embaixo,
    /// em cima ou dos lados (comparando a área de trabalho com a tela inteira).
    /// </summary>
    public static Point Place(string position, double w, double h, Rect work, double screenW, double screenH)
    {
        const double m = 10;
        bool top, left;
        switch (position)
        {
            case "inferior-esquerdo": top = false; left = true; break;
            case "superior-direito": top = true; left = false; break;
            case "superior-esquerdo": top = true; left = true; break;
            case "inferior-direito": top = false; left = false; break;
            default:
                top = work.Top > 0.5 && work.Bottom >= screenH - 0.5;   // barra em cima: bandeja no canto superior direito
                left = work.Left > 0.5 && work.Right >= screenW - 0.5;  // barra à esquerda: bandeja no canto inferior esquerdo
                break;
        }
        var x = left ? work.Left + m : work.Right - w - m;
        var y = top ? work.Top + m : work.Bottom - h - m;
        return new Point(Math.Max(work.Left, x), Math.Max(work.Top, y));
    }

    /// <summary>Abre com permissão de administrador (o Windows pergunta). Só quando o usuário pediu.</summary>
    public static void RunElevated(string path, string args = "")
    {
        Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = true, Verb = "runas", WorkingDirectory = WorkDir(path) });
    }

    /// <summary>
    /// Abre um programa como usuário comum, mesmo que o painel esteja desbloqueado (elevado): um atalho do
    /// mini menu nunca herda a permissão de administrador do painel.
    /// </summary>
    public static void RunAsUser(string path, string args = "")
    {
        if (!IsElevated())
        {
            Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = true, WorkingDirectory = WorkDir(path) });
            return;
        }
        // Elevado: cria o processo com o token do Explorer (a sessão normal do usuário).
        string app, cmd;
        if (string.Equals(System.IO.Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)) { app = path; cmd = $"\"{path}\" {args}".TrimEnd(); }
        else
        {
            // Atalhos (.lnk), scripts e documentos: quem abre é o próprio Explorer.
            app = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            cmd = $"\"{app}\" \"{path}\"";
        }
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero) throw new InvalidOperationException("Não achei a área de trabalho do Windows para abrir o programa sem elevação.");
        GetWindowThreadProcessId(shell, out var pid);
        IntPtr proc = IntPtr.Zero, tok = IntPtr.Zero, dup = IntPtr.Zero;
        try
        {
            proc = OpenProcess(0x0400 /* QUERY_INFORMATION */, false, pid);
            if (proc == IntPtr.Zero || !OpenProcessToken(proc, 0x0002 /* DUPLICATE */, out tok)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!DuplicateTokenEx(tok, 0x018B, IntPtr.Zero, 2 /* Impersonation */, 1 /* Primary */, out dup)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            if (!CreateProcessWithTokenW(dup, 0, app, new StringBuilder(cmd), 0, IntPtr.Zero, WorkDir(path), ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(pi.hProcess); CloseHandle(pi.hThread);
        }
        finally
        {
            if (dup != IntPtr.Zero) CloseHandle(dup);
            if (tok != IntPtr.Zero) CloseHandle(tok);
            if (proc != IntPtr.Zero) CloseHandle(proc);
        }
    }

    static string WorkDir(string path)
    {
        try { return System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) ?? Environment.SystemDirectory; }
        catch (Exception) { return Environment.SystemDirectory; }
    }

    /// <summary>Ícone do próprio programa, para o botão do atalho.</summary>
    public static System.Windows.Media.ImageSource? IconOf(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (ico == null) return null;
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch (Exception) { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr tok, uint access, IntPtr attrs, int level, int type, out IntPtr dup);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessWithTokenW(IntPtr tok, uint logonFlags, string? app, StringBuilder cmd, uint flags, IntPtr env, string? cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
}
