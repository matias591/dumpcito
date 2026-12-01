using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Dumpcito.App;

/// Stdout for a WinExe: the redirected pipe when there is one (Claude Code hooks), else the parent console.
public static class ConsoleOut
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    /// Writes one line and flushes it.
    public static void WriteLine(string line, bool allowConsole)
    {
        var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
        using var stdout = Console.OpenStandardOutput();
        if (stdout != Stream.Null || !allowConsole) { stdout.Write(bytes, 0, bytes.Length); stdout.Flush(); return; }
        try
        {
            AttachConsole(-1);
            using var h = CreateFile("CONOUT$", 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            using var fs = new FileStream(h, FileAccess.Write);
            fs.Write(bytes, 0, bytes.Length); fs.Flush();
        }
        catch { }
    }
}
