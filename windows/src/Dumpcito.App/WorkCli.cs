using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dumpcito.Core.Work;

namespace Dumpcito.App;

/// `--tool-guard <mode>` and `--work-run <check|scan|ask>`: no WPF, no WinForms.
public static class WorkCli
{
    public static int ToolGuard(string[] args)
    {
        ConsoleOut.WriteLine(WorkCliRunner.ToolGuardLine(args), allowConsole: false);
        return 0;
    }

    public static int WorkRun(string[] args) =>
        WorkCliRunner.WorkRun(args, Environment.ProcessPath ?? AgentConnector.InstalledExe, s => ConsoleOut.WriteLine(s, allowConsole: true));
}
