using System;
using System.Diagnostics;
using System.IO;

namespace Dumpcito.App;

/// First run from anywhere else: copy to %LOCALAPPDATA%\Dumpcito, add a Start Menu shortcut, launch at login, start the copy.
public static class SelfInstaller
{
    public static bool IsInstalled()
    {
        var current = Environment.ProcessPath;
        if (string.IsNullOrEmpty(current)) return true;
        return string.Equals(Path.GetFullPath(current), Path.GetFullPath(AgentConnector.InstalledExe), StringComparison.OrdinalIgnoreCase);
    }

    /// True when the installed copy was started and this process should exit.
    public static bool InstallAndRelaunch()
    {
        var current = Environment.ProcessPath;
        if (string.IsNullOrEmpty(current) || Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return false;
        var target = AgentConnector.InstalledExe;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            try { File.Copy(current, target, overwrite: true); } catch (IOException) { /* the installed copy is running: keep it */ }
            if (!File.Exists(target)) return false;
            try { CreateShortcut(target); } catch { }
            try { AgentConnector.LaunchAtLogin = true; } catch { }
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)! });
            return true;
        }
        catch { return false; }
    }

    /// Start Menu shortcut through WScript.Shell, late-bound so no COM reference is needed.
    public static void CreateShortcut(string exe)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Start Menu", "Programs");
        Directory.CreateDirectory(dir);
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(Path.Combine(dir, "Dumpcito.lnk"));
        link.TargetPath = exe;
        link.WorkingDirectory = Path.GetDirectoryName(exe);
        link.Description = "Dumpcito";
        link.Save();
    }
}
