namespace VideoStudio;

internal static class Program
{
    private static int _crashShown;

    [STAThread]
    private static int Main(string[] args)
    {
        // 全局兜底：以前界面线程或后台线程里漏掉的异常会让窗口直接消失、啥也看不到。
        // 现在先落一份崩溃日志，再弹一个能看懂的中文提示。
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => ReportCrash(e.Exception, "界面线程");
        AppDomain.CurrentDomain.UnhandledException += (s, e) => ReportCrash(e.ExceptionObject as Exception, "后台线程");
        TaskScheduler.UnobservedTaskException += (s, e) => { ReportCrash(e.Exception, "后台任务"); e.SetObserved(); };

        if (args.Length > 0 && args[0] == "--cli")
        {
            return CliRunner.RunAsync(args).GetAwaiter().GetResult();
        }

        ApplicationConfiguration.Initialize();
        // 清理上次残留的辅助进程放到后台做，别挡着窗口出来
        Task.Run(() => { try { FfmpegService.KillOrphanHelpers(); } catch { } });
        Application.Run(new MainForm());
        // 兜底：窗口关掉后清理辅助进程并强制结束进程，避免留在后台关不掉
        try { FfmpegService.AbortCurrentAndCleanup(); } catch { }
        try { FfmpegService.KillHelperProcesses(); } catch { }
        Environment.Exit(0);
        return 0;
    }

    /// <summary>把未处理异常写进 crash.log，并（只在第一次）弹中文提示。</summary>
    private static void ReportCrash(Exception ex, string where)
    {
        string path = "";
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoStudio");
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "crash.log");
            File.AppendAllText(path,
                "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + where + " 出错\r\n" + (ex?.ToString() ?? "未知错误") + "\r\n\r\n");
        }
        catch { }

        if (Interlocked.Exchange(ref _crashShown, 1) != 0) return;
        try
        {
            MessageBox.Show(
                "程序出了个错：\n" + (ex?.Message ?? "未知错误") +
                (string.IsNullOrEmpty(path) ? "" : "\n\n错误记录已保存到：\n" + path + "\n（发给我就能查原因）"),
                "超清视频工坊 · 出错", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch { }
    }
}
