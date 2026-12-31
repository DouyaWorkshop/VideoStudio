namespace VideoStudio;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--cli")
        {
            return CliRunner.RunAsync(args).GetAwaiter().GetResult();
        }

        ApplicationConfiguration.Initialize();
        try { FfmpegService.KillOrphanHelpers(); } catch { }
        Application.Run(new MainForm());
        // 兜底：窗口关掉后清理辅助进程并强制结束进程，避免留在后台关不掉
        try { FfmpegService.AbortCurrentAndCleanup(); } catch { }
        try { FfmpegService.KillHelperProcesses(); } catch { }
        Environment.Exit(0);
        return 0;
    }
}