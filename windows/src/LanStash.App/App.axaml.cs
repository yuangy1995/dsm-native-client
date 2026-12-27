using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.App.Theme;
using LanStash.Application.Appearance;
using Semi.Avalonia;

namespace LanStash.App;

public sealed partial class App : Avalonia.Application
{
    public static MainWindow? MainAppWindow { get; private set; }

    private TrayIcon? _trayIcon;
    private NativeMenuItem? _trayToggleWindowItem;
    private NativeMenuItem? _trayTransfersStatusItem;
    private NativeMenuItem? _trayQuitItem;
    private bool _applyingAppearance;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        LocalizationService.Current.Initialize();
        ApplySemiLocale();

        LocalizationService.Current.LanguageChanged += (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                ApplySemiLocale();
                UpdateTrayMenuTexts();
            });

        AppRuntimeServices.Current.AppearanceStore.Changed += (_, _) =>
            Dispatcher.UIThread.Post(ApplyAppearance);

        ActualThemeVariantChanged += (_, _) => ApplyAppearance();
        if (PlatformSettings is { } platformSettings)
        {
            platformSettings.ColorValuesChanged += (_, _) =>
                Dispatcher.UIThread.Post(ApplyAppearance);
        }

        ApplyAppearance();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            MainAppWindow = new MainWindow();
            desktop.MainWindow = MainAppWindow;
            InitializeTrayIcon(desktop);
            desktop.Exit += (_, _) => CleanupTrayIcon();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// 同步 Semi.Avalonia 内置控件语言（右键菜单、日期选择器等）到当前应用语言。
    /// </summary>
    public void ApplySemiLocale()
    {
        var semiTheme = Styles.OfType<SemiTheme>().FirstOrDefault();
        if (semiTheme is null)
        {
            return;
        }

        try
        {
            var tag = LocalizationService.Current.ResolvedLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                ? "zh-CN"
                : "en-US";
            semiTheme.Locale = new CultureInfo(tag);
        }
        catch
        {
            // 忽略区域设置异常，保持默认内置文案。
        }
    }

    /// <summary>
    /// 解析当前系统高对比度、降低透明度及深浅色主题，刷新全部语义画刷与主窗口材质。
    /// </summary>
    public void ApplyAppearance()
    {
        if (_applyingAppearance)
        {
            return;
        }

        _applyingAppearance = true;
        try
        {
            var preferences = AppRuntimeServices.Current.AppearanceStore.Current;
            var requested = preferences.Mode switch
            {
                MacAppearanceMode.Fog => ThemeVariant.Light,
                MacAppearanceMode.Ink => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };

            if (RequestedThemeVariant != requested)
            {
                RequestedThemeVariant = requested;
            }

            var platformColors = PlatformSettings?.GetColorValues();
            var systemIsDark = platformColors is not null
                ? platformColors.ThemeVariant == PlatformThemeVariant.Dark
                : ActualThemeVariant == ThemeVariant.Dark;
            var increasedContrast = platformColors?.ContrastPreference == ColorContrastPreference.High;
            var reducesTransparency = MacAppearanceColors.IsSystemReducedTransparency();

            var effective = requested == ThemeVariant.Default
                ? (systemIsDark ? ThemeVariant.Dark : ThemeVariant.Light)
                : requested;

            MacAppearanceColors.ApplyToResources(
                Resources,
                preferences,
                effective,
                increasedContrast,
                reducesTransparency);
            MainAppWindow?.RefreshWindowSurface();
        }
        finally
        {
            _applyingAppearance = false;
        }
    }

    internal void RefreshTrayState()
    {
        Dispatcher.UIThread.Post(UpdateTrayMenuTexts);
    }

    private void InitializeTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            WindowIcon trayWindowIcon;
            using (var iconStream = AssetLoader.Open(new Uri("avares://LanStash.App/Assets/AppIcon.ico")))
            {
                trayWindowIcon = new WindowIcon(iconStream);
            }

            _trayToggleWindowItem = new NativeMenuItem();
            _trayToggleWindowItem.Click += (_, _) => ToggleMainWindowVisibility();

            _trayTransfersStatusItem = new NativeMenuItem
            {
                IsEnabled = false,
            };

            _trayQuitItem = new NativeMenuItem();
            _trayQuitItem.Click += async (_, _) =>
            {
                if (MainAppWindow is not null)
                {
                    await MainAppWindow.RequestExplicitExitAsync();
                }
                else
                {
                    desktop.Shutdown();
                }
            };

            var menu = new NativeMenu();
            menu.Items.Add(_trayToggleWindowItem);
            menu.Items.Add(_trayTransfersStatusItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(_trayQuitItem);
            menu.NeedsUpdate += (_, _) => UpdateTrayMenuTexts();

            _trayIcon = new TrayIcon
            {
                Icon = trayWindowIcon,
                ToolTipText = LocalizationService.Current.GetString("AppName"),
                IsVisible = true,
                Menu = menu,
            };
            _trayIcon.Clicked += (_, _) => ShowAndActivateMainWindow();

            var trayIcons = new TrayIcons { _trayIcon };
            TrayIcon.SetIcons(this, trayIcons);
            AppRuntimeServices.Current.TransferCenter.TaskUpdated += (_, _) => RefreshTrayState();
            AppRuntimeServices.Current.TransferCenter.TaskRemoved += (_, _) => RefreshTrayState();
            UpdateTrayMenuTexts();
        }
        catch
        {
            // 若在无托盘的无头测试环境中运行，安全降级不阻断主窗口启动。
        }
    }

    private void ToggleMainWindowVisibility()
    {
        if (MainAppWindow is null)
        {
            return;
        }

        if (MainAppWindow.IsVisible && MainAppWindow.WindowState != WindowState.Minimized)
        {
            MainAppWindow.Hide();
        }
        else
        {
            ShowAndActivateMainWindow();
        }

        UpdateTrayMenuTexts();
    }

    internal void ShowAndActivateMainWindow()
    {
        if (MainAppWindow is null)
        {
            return;
        }

        if (!MainAppWindow.IsVisible)
        {
            MainAppWindow.Show();
        }

        if (MainAppWindow.WindowState == WindowState.Minimized)
        {
            MainAppWindow.WindowState = WindowState.Normal;
        }

        MainAppWindow.Activate();
        UpdateTrayMenuTexts();
    }

    private void UpdateTrayMenuTexts()
    {
        if (_trayIcon is null)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var activeCount = AppRuntimeServices.Current.TransferCenter.TotalActiveCount;
        var windowVisible = MainAppWindow is { IsVisible: true, WindowState: not WindowState.Minimized };

        _trayIcon.ToolTipText = activeCount > 0
            ? l10n.Format("TrayTooltipActiveTransfers", activeCount)
            : l10n.GetString("AppName");

        if (_trayToggleWindowItem is not null)
        {
            _trayToggleWindowItem.Header = l10n.GetString(windowVisible ? "TrayHideWindow" : "TrayShowWindow");
        }

        if (_trayTransfersStatusItem is not null)
        {
            _trayTransfersStatusItem.Header = activeCount > 0
                ? l10n.Format("TrayActiveTransfersCount", activeCount)
                : l10n.GetString("TrayNoActiveTransfers");
        }

        if (_trayQuitItem is not null)
        {
            _trayQuitItem.Header = l10n.GetString("TrayQuitApp");
        }
    }

    private void CleanupTrayIcon()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        AppRuntimeServices.Current.Dispose();
    }
}
