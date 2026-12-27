using Avalonia;
using LanStash.Domain.Storage;

namespace LanStash.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // 在初始化 Avalonia 与任何存储服务前先解析 --data-dir，确保测试与隔离配置不触碰真实用户目录。
        AppPaths.ConfigureExplicitOverride(AppPaths.ExtractDataDirArgument(args));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
