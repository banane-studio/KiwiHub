using System.Runtime.InteropServices;
using System.Text;

namespace KiwiHub;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Any(a => a.Equals("--apply-update", StringComparison.OrdinalIgnoreCase)))
            Environment.Exit(AppUpdater.RunHelper(args));

        AppPaths.Ensure();
        var settings = SettingsStore.Load();

        if (args.Any(a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.Run(settings));
        }

        if (args.Any(a => a.Equals("--selftest-install", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunInstall(settings).GetAwaiter().GetResult());
        }

        if (args.Any(a => a.Equals("--selftest-cw", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunCw(settings).GetAwaiter().GetResult());
        }

        if (args.Any(a => a.Equals("--selftest-mc", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunMinecraft(settings).GetAwaiter().GetResult());
        }

        if (args.Any(a => a.Equals("--selftest-games", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunGames(settings).GetAwaiter().GetResult());
        }

        if (args.Any(a => a.Equals("--selftest-scan", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunScan(settings).GetAwaiter().GetResult());
        }

        if (args.Any(a => a.Equals("--selftest-bridge", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunBridge(settings).GetAwaiter().GetResult());
        }

        if (args.Any(a => a.Equals("--selftest-minecraft", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunMinecraftLaunch(settings).GetAwaiter().GetResult());
        }

        if (args.Any(a => a.Equals("--selftest-java", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunJava(settings).GetAwaiter().GetResult());
        }

        if (args.Any(a => a.Equals("--scan-report", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Environment.Exit(SelfTest.RunScanReport().GetAwaiter().GetResult());
        }

        var launchArg = args.FirstOrDefault(a => a.StartsWith("--launch=", StringComparison.OrdinalIgnoreCase));
        if (launchArg != null)
        {
            Environment.Exit(AppBridge.HeadlessLaunch(settings, launchArg["--launch=".Length..]));
        }

        int? debugPort = null;
        foreach (var a in args)
        {
            if (a.StartsWith("--debug-port=", StringComparison.OrdinalIgnoreCase) && int.TryParse(a["--debug-port=".Length..], out var port) && port > 0)
                debugPort = port;
        }

        var nxmArg = args.FirstOrDefault(a => a.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase));
        Mutex? uiMutex = null;
        try
        {
            uiMutex = new Mutex(true, NexusIpc.MutexName, out var createdNew);
            if (!createdNew)
            {
                if (nxmArg != null && NexusIpc.Send(nxmArg)) AppPaths.Log("Lien nxm transmis a l'instance KiwiHub deja ouverte.");
                uiMutex.Dispose();
                return;
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("Instance unique indisponible : " + ex.Message);
            try { uiMutex?.Dispose(); } catch { }
            uiMutex = null;
        }

        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) =>
            {
                AppPaths.Log("Erreur UI : " + e.Exception);
                MessageBox.Show(e.Exception.Message, "KiwiHub", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            ApplicationConfiguration.Initialize();
            Application.Run(new AppHost(settings, debugPort, nxmArg));
        }
        finally
        {
            try { uiMutex?.ReleaseMutex(); } catch { }
            try { uiMutex?.Dispose(); } catch { }
        }
    }
}
