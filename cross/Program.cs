using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VideoStudio;

/// <summary>
/// 跨平台（macOS / Linux / Windows）入口：
///   不带参数 → 起本机界面服务，用浏览器打开（默认浏览器）
///   --cli    → 命令行模式，参数同 Windows 版
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }

        if (args.Length > 0 && args[0] == "--cli")
            return await CliRunner.RunAsync(args).ConfigureAwait(false);

        if (args.Length > 0 && (args[0] == "-h" || args[0] == "--help"))
        {
            PrintUsage();
            return 0;
        }

        // 服务模式（图形界面走浏览器）
        var server = new WebServer();
        int port;
        try { port = server.Start(); }
        catch (Exception ex)
        {
            Console.WriteLine("启动本机界面服务失败：" + ex.Message);
            Console.WriteLine("可能是端口被占用或没有监听本机地址的权限，稍后再试。");
            return 1;
        }
        var line = $"超清视频工坊 v{AppVersion.Text} 已启动：{server.Url}";
        Console.WriteLine(line);
        Console.WriteLine("界面开在浏览器里，关掉这个窗口或按 Ctrl+C 就退出。");
        Console.WriteLine("（不想开浏览器就用命令行：VideoStudio --cli --input 视频 --out 目录）");

        if (!args.Contains("--no-browser"))
        {
            try
            {
                if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(server.Url) { UseShellExecute = true });
                else if (OperatingSystem.IsMacOS()) Process.Start("open", server.Url);
                else Process.Start("xdg-open", server.Url);
            }
            catch { Console.WriteLine("没能自动打开浏览器，手动访问上面的地址就行。"); }
        }

        var quit = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Set(); };
        PosixSignalRegistration sigterm = null, sigint = null;
        try
        {
            sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; quit.Set(); });
            if (!OperatingSystem.IsWindows())
                sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; quit.Set(); });
        }
        catch { }
        quit.Wait();
        try { sigterm?.Dispose(); sigint?.Dispose(); } catch { }
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("超清视频工坊（跨平台版） v" + AppVersion.Text);
        Console.WriteLine();
        Console.WriteLine("  不带参数运行 → 打开图形界面（浏览器）");
        Console.WriteLine("  --no-browser → 只起服务，不自动开浏览器");
        Console.WriteLine("  --cli ...    → 命令行模式");
        Console.WriteLine();
        Console.WriteLine("命令行例子：");
        Console.WriteLine("  VideoStudio --cli --input 片子.mp4 --out 输出目录 --scale 4k --fps 144 --audio dolby");
        Console.WriteLine();
        Console.WriteLine("命令行参数：");
        Console.WriteLine("  --input/--out/--name   输入文件 / 输出目录 / 输出文件名");
        Console.WriteLine("  --scale   4k|2k|1080|off        --fps  数字（如 60/120/144/240，最高 360）或 off");
        Console.WriteLine("  --fpsq    blend 帧混合|high 高精度|std 均衡   --blur 0|1|2");
        Console.WriteLine("  --strength/--angle/--sharp     模糊强度/角度/锐化");
        Console.WriteLine("  --gray on|off / --graystyle 0~6  黑白开关/影调档位");
        Console.WriteLine("  --codec 0 H264|1 HEVC           --accel 0 自动|1 纯CPU");
        Console.WriteLine("  --quality 0 极速|1 均衡|2 高画质  --hdr 0|1|2|3");
        Console.WriteLine("  --bitrate 码率Mbps              --audio 0|1|2|3|4|5|dolby");
        Console.WriteLine("  --format 0 MP4|1 MKV|2 MOV|3 WebM|4 GIF|5 MP3|6 AVI");
        Console.WriteLine("  --audio-format mp3|flac|wav|aac|ogg  单独转音频格式（配 --audio-quality std|high|small）");
        Console.WriteLine("  --range 秒数（只处理前几秒）");
    }
}
