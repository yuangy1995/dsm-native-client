using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using LanStash.App.Localization;
using LanStash.Domain.Auth;

namespace LanStash.App.Common;

/// <summary>
/// 三选一模态对话框结果；直接关闭窗口或按 Esc 始终返回 Cancel。
/// </summary>
public enum ThreeChoiceResult
{
    Cancel,
    Primary,
    Secondary,
}

/// <summary>
/// 统一的 Semi / macOS 风格模态对话框助手：
/// - 统一支持 Esc 取消、安全场景 Enter 确认（危险操作禁止 Enter 误触发）；
/// - 自动联动主窗口半透明模态遮罩（Scrim），提供清晰的视觉层次；
/// - 全部按钮与边框均使用主题 DynamicResource，零硬编码色值。
/// </summary>
public static class DialogHelper
{
    /// <summary>
    /// 显示二选一确认对话框（同时兼容旧调用方的 isDanger 与新调用方的 isDestructive 命名参数）。
    /// </summary>
    public static async Task<bool> ShowConfirmAsync(
        Window owner,
        string title,
        string message,
        string confirmLabel,
        string cancelLabel,
        bool isDanger = false,
        bool isDestructive = false)
    {
        var destructive = isDanger || isDestructive;
        var tcs = new TaskCompletionSource<bool>();
        var dialog = CreateBaseDialog(title, 430);

        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5,
            LineHeight = 20,
            Foreground = ResolveBrush("LanStashPrimaryTextBrush"),
        });

        var actions = CreateActionsRow();

        var cancelBtn = CreateSecondaryButton(cancelLabel, "DialogCancelButton");
        cancelBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(false);
            dialog.Close();
        };

        var confirmBtn = CreatePrimaryButton(confirmLabel, destructive, "DialogConfirmButton");
        confirmBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(true);
            dialog.Close();
        };

        actions.Children.Add(cancelBtn);
        actions.Children.Add(confirmBtn);
        body.Children.Add(actions);

        dialog.Content = WrapCard(dialog, title, body, () => tcs.TrySetResult(false));
        AttachKeyboardShortcuts(
            dialog,
            onCancel: () =>
            {
                tcs.TrySetResult(false);
                dialog.Close();
            },
            onConfirm: destructive
                ? null
                : () =>
                {
                    tcs.TrySetResult(true);
                    dialog.Close();
                });

        dialog.Closed += (_, _) => tcs.TrySetResult(false);
        await ShowWithScrimAsync(owner, dialog);
        return await tcs.Task;
    }

    /// <summary>
    /// 显示三选一模态对话框（如文件粘贴冲突：取消 / 跳过 / 替换）。关闭窗口或按 Esc 始终返回 Cancel。
    /// </summary>
    public static async Task<ThreeChoiceResult> ShowThreeChoiceAsync(
        Window owner,
        string title,
        string message,
        string primaryLabel,
        string secondaryLabel,
        string cancelLabel,
        bool isPrimaryDestructive = false)
    {
        var tcs = new TaskCompletionSource<ThreeChoiceResult>();
        var dialog = CreateBaseDialog(title, 460);

        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5,
            LineHeight = 20,
            Foreground = ResolveBrush("LanStashPrimaryTextBrush"),
        });

        var actions = CreateActionsRow();

        var cancelBtn = CreateSecondaryButton(cancelLabel, "DialogCancelButton");
        cancelBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(ThreeChoiceResult.Cancel);
            dialog.Close();
        };

        var secondaryBtn = CreateSecondaryButton(secondaryLabel, "DialogSecondaryButton");
        secondaryBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(ThreeChoiceResult.Secondary);
            dialog.Close();
        };

        var primaryBtn = CreatePrimaryButton(primaryLabel, isPrimaryDestructive, "DialogPrimaryButton");
        primaryBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(ThreeChoiceResult.Primary);
            dialog.Close();
        };

        actions.Children.Add(cancelBtn);
        actions.Children.Add(secondaryBtn);
        actions.Children.Add(primaryBtn);
        body.Children.Add(actions);

        dialog.Content = WrapCard(dialog, title, body, () => tcs.TrySetResult(ThreeChoiceResult.Cancel));
        AttachKeyboardShortcuts(
            dialog,
            onCancel: () =>
            {
                tcs.TrySetResult(ThreeChoiceResult.Cancel);
                dialog.Close();
            },
            onConfirm: null);

        dialog.Closed += (_, _) => tcs.TrySetResult(ThreeChoiceResult.Cancel);
        await ShowWithScrimAsync(owner, dialog);
        return await tcs.Task;
    }

    /// <summary>
    /// 保留既有调用签名的输入弹窗（转发至 ShowTextInputAsync）。
    /// </summary>
    public static Task<string?> ShowInputAsync(
        Window owner,
        string title,
        string placeholder,
        string? initialValue = null,
        string? confirmText = null) =>
        ShowTextInputAsync(
            owner,
            title,
            prompt: string.Empty,
            initialValue: initialValue,
            watermark: placeholder,
            confirmLabel: confirmText,
            isPassword: false);

    /// <summary>
    /// 显示单行文本或密码输入对话框，支持提示说明、初始值、占位符、密码遮罩与 Enter/Esc 快捷键。
    /// </summary>
    public static async Task<string?> ShowTextInputAsync(
        Window owner,
        string title,
        string prompt,
        string? initialValue = null,
        string? watermark = null,
        string? confirmLabel = null,
        bool isPassword = false)
    {
        var tcs = new TaskCompletionSource<string?>();
        var dialog = CreateBaseDialog(title, 440);

        var body = new StackPanel { Spacing = 12 };
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            body.Children.Add(new TextBlock
            {
                Text = prompt,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = ResolveBrush("LanStashSecondaryTextBrush"),
            });
        }

        var box = new TextBox
        {
            Text = initialValue ?? string.Empty,
            PlaceholderText = watermark,
        };
        box.Classes.Add("mac-input");
        AutomationProperties.SetAutomationId(box, "DialogTextInput");
        if (isPassword)
        {
            box.PasswordChar = '●';
            box.Classes.Add("revealPasswordButton");
        }

        body.Children.Add(box);

        var actions = CreateActionsRow();
        var cancelBtn = CreateSecondaryButton(LocalizationService.Current.GetString("ActionCancel"), "DialogCancelButton");
        cancelBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(null);
            dialog.Close();
        };

        var confirmBtn = CreatePrimaryButton(
            confirmLabel ?? LocalizationService.Current.GetString("ActionConfirm"),
            isDestructive: false,
            "DialogConfirmButton");

        void Submit()
        {
            tcs.TrySetResult(isPassword ? (box.Text ?? string.Empty) : box.Text?.Trim());
            dialog.Close();
        }

        confirmBtn.Click += (_, _) => Submit();
        actions.Children.Add(cancelBtn);
        actions.Children.Add(confirmBtn);
        body.Children.Add(actions);

        dialog.Content = WrapCard(dialog, title, body, () => tcs.TrySetResult(null));
        AttachKeyboardShortcuts(
            dialog,
            onCancel: () =>
            {
                tcs.TrySetResult(null);
                dialog.Close();
            },
            onConfirm: Submit);

        dialog.Opened += (_, _) =>
        {
            box.Focus();
            if (!string.IsNullOrEmpty(box.Text))
            {
                box.SelectAll();
            }
        };
        dialog.Closed += (_, _) => tcs.TrySetResult(null);

        await ShowWithScrimAsync(owner, dialog);
        return await tcs.Task;
    }

    public static async Task ShowInfoAsync(Window owner, string title, string message)
    {
        var dialog = CreateBaseDialog(title, 460);
        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(new SelectableTextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            LineHeight = 20,
            Foreground = ResolveBrush("LanStashPrimaryTextBrush"),
        });

        var okBtn = CreatePrimaryButton(LocalizationService.Current.GetString("ActionConfirm"), false, "DialogConfirmButton");
        okBtn.HorizontalAlignment = HorizontalAlignment.Right;
        okBtn.Click += (_, _) => dialog.Close();
        body.Children.Add(okBtn);

        dialog.Content = WrapCard(dialog, title, body, null);
        AttachKeyboardShortcuts(dialog, onCancel: () => dialog.Close(), onConfirm: () => dialog.Close());
        await ShowWithScrimAsync(owner, dialog);
    }

    /// <summary>
    /// 显示带可选择文本与一键复制按钮的信息弹窗（适用于分享链接、MD5 校验值、目录大小统计、脱敏诊断报告）。
    /// </summary>
    public static async Task ShowInfoWithCopyAsync(
        Window owner,
        string title,
        string message,
        string copyText,
        string? copyLabel = null)
    {
        var dialog = CreateBaseDialog(title, 540);
        var body = new StackPanel { Spacing = 12 };

        if (!string.IsNullOrWhiteSpace(message))
        {
            body.Children.Add(new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                LineHeight = 19,
                Foreground = ResolveBrush("LanStashSecondaryTextBrush"),
            });
        }

        var copyBox = new Border
        {
            Classes = { "mac-code-box" },
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10),
            Child = new ScrollViewer
            {
                MaxHeight = 260,
                Padding = new Thickness(0, 0, 12, 0),
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = new SelectableTextBlock
                {
                    Text = copyText,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
                    FontSize = 12,
                    Foreground = ResolveBrush("LanStashPrimaryTextBrush"),
                },
            },
        };
        body.Children.Add(copyBox);

        var actions = CreateActionsRow();
        var defaultCopyText = copyLabel ?? LocalizationService.Current.GetString("ActionCopy");
        var copyBtn = CreateSecondaryButton(defaultCopyText, "DialogCopyButton");
        copyBtn.Click += async (_, _) =>
        {
            if (owner.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(copyText);
                copyBtn.Content = LocalizationService.Current.GetString("ActionCopied");
            }
        };

        var closeBtn = CreatePrimaryButton(LocalizationService.Current.GetString("ActionClose"), false, "DialogCloseButton");
        closeBtn.Click += (_, _) => dialog.Close();

        actions.Children.Add(copyBtn);
        actions.Children.Add(closeBtn);
        body.Children.Add(actions);

        dialog.Content = WrapCard(dialog, title, body, null);
        AttachKeyboardShortcuts(dialog, onCancel: () => dialog.Close(), onConfirm: null);
        await ShowWithScrimAsync(owner, dialog);
    }

    /// <summary>
    /// 显示自签名证书或指纹变更核对弹窗：
    /// 先给出通俗安全说明，再展示格式化 SHA-256 指纹；指纹变更时突出红底警示并对比新旧指纹；不可钉扎时禁用信任按钮。
    /// </summary>
    public static async Task<bool> ShowCertificateReviewAsync(Window owner, CertificateReviewPrompt prompt)
    {
        var isChanged = prompt.FailureKind == CertificateTrustFailureKind.PinnedCertificateChanged;
        var normalizedPresented = NasProfile.NormalizeFingerprint(prompt.PresentedSha256);
        var isPinnable = normalizedPresented is not null && NasProfile.IsValidSha256Hex(normalizedPresented);

        var title = LocalizationService.Current.GetString(
            isChanged ? "CertificateChangedTitle" : "CertificateUntrustedTitle");
        var summary = LocalizationService.Current.Format(
            isChanged ? "CertificateChangedMessage" : "CertificateUntrustedMessage",
            prompt.Host,
            prompt.Port);

        var tcs = new TaskCompletionSource<bool>();
        var dialog = CreateBaseDialog(title, 540);
        var body = new StackPanel { Spacing = 12 };

        if (isChanged)
        {
            var warningBanner = new Border { Classes = { "mac-banner-danger" } };
            var bannerGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                ColumnSpacing = 10,
            };
            var warnIcon = new PathIcon
            {
                Width = 18,
                Height = 18,
                Data = MacIcons.Parse(MacIcons.Warning),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 0, 0),
                Foreground = ResolveBrush("LanStashDangerBrush"),
            };
            var warnText = new TextBlock
            {
                Text = summary,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                LineHeight = 19,
                Foreground = ResolveBrush("LanStashDangerBrush"),
            };
            Grid.SetColumn(warnIcon, 0);
            Grid.SetColumn(warnText, 1);
            bannerGrid.Children.Add(warnIcon);
            bannerGrid.Children.Add(warnText);
            warningBanner.Child = bannerGrid;
            body.Children.Add(warningBanner);
        }
        else
        {
            body.Children.Add(new TextBlock
            {
                Text = summary,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                LineHeight = 19,
                Foreground = ResolveBrush("LanStashPrimaryTextBrush"),
            });
        }

        // 证书基础元数据卡片
        var detailsCard = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(12, 10) };
        var detailsStack = new StackPanel { Spacing = 5 };
        detailsStack.Children.Add(BuildKeyValueLine(
            LocalizationService.Current.GetString("CertificateFieldHost"),
            $"{prompt.Host}:{prompt.Port}"));
        if (!string.IsNullOrWhiteSpace(prompt.Subject))
        {
            detailsStack.Children.Add(BuildKeyValueLine(
                LocalizationService.Current.GetString("CertificateFieldSubject"),
                prompt.Subject));
        }

        if (!string.IsNullOrWhiteSpace(prompt.Issuer))
        {
            detailsStack.Children.Add(BuildKeyValueLine(
                LocalizationService.Current.GetString("CertificateFieldIssuer"),
                prompt.Issuer));
        }

        detailsStack.Children.Add(BuildKeyValueLine(
            LocalizationService.Current.GetString("CertificateFieldValidity"),
            $"{prompt.NotBefore.ToLocalTime():yyyy-MM-dd} — {prompt.NotAfter.ToLocalTime():yyyy-MM-dd}"));
        detailsCard.Child = detailsStack;
        body.Children.Add(detailsCard);

        // 变更场景：突出展示此前已信任指纹与当前新指纹
        if (isChanged && !string.IsNullOrWhiteSpace(prompt.FormattedExpectedFingerprint))
        {
            body.Children.Add(BuildFingerprintBox(
                LocalizationService.Current.GetString("CertificatePreviousFingerprintHeader"),
                prompt.FormattedExpectedFingerprint));
        }

        body.Children.Add(BuildFingerprintBox(
            LocalizationService.Current.GetString(isChanged
                ? "CertificateNewFingerprintHeader"
                : "CertificateCurrentFingerprintHeader"),
            isPinnable
                ? prompt.FormattedPresentedFingerprint
                : LocalizationService.Current.GetString("CertificateNonPinnableNotice")));

        if (!isPinnable)
        {
            var nonPinnableBanner = new Border { Classes = { "mac-banner-warning" } };
            nonPinnableBanner.Child = new TextBlock
            {
                Text = LocalizationService.Current.GetString("CertificateNonPinnableNotice"),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Foreground = ResolveBrush("LanStashWarningBrush"),
            };
            body.Children.Add(nonPinnableBanner);
        }

        var actions = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(0, 4, 0, 0),
        };

        var copyFpBtn = CreateSecondaryButton(
            LocalizationService.Current.GetString("CertificateCopyFingerprintButton"),
            "DialogCopyFingerprintButton");
        copyFpBtn.IsEnabled = isPinnable;
        copyFpBtn.Click += async (_, _) =>
        {
            if (isPinnable && owner.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(prompt.FormattedPresentedFingerprint);
                copyFpBtn.Content = LocalizationService.Current.GetString("ActionCopied");
            }
        };

        var cancelBtn = CreateSecondaryButton(LocalizationService.Current.GetString("ActionCancel"), "DialogCancelButton");
        cancelBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(false);
            dialog.Close();
        };

        var trustBtn = CreatePrimaryButton(
            LocalizationService.Current.GetString("CertificateTrustAction"),
            isDestructive: isChanged,
            "DialogTrustCertificateButton");
        trustBtn.IsEnabled = isPinnable;
        trustBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(true);
            dialog.Close();
        };

        Grid.SetColumn(copyFpBtn, 0);
        Grid.SetColumn(cancelBtn, 2);
        Grid.SetColumn(trustBtn, 3);
        actions.Children.Add(copyFpBtn);
        actions.Children.Add(cancelBtn);
        actions.Children.Add(trustBtn);
        body.Children.Add(actions);

        dialog.Content = WrapCard(dialog, title, body, () => tcs.TrySetResult(false));
        // 安全核对弹窗禁止 Enter 自动信任，仅允许 Esc 取消。
        AttachKeyboardShortcuts(
            dialog,
            onCancel: () =>
            {
                tcs.TrySetResult(false);
                dialog.Close();
            },
            onConfirm: null);

        dialog.Closed += (_, _) => tcs.TrySetResult(false);
        await ShowWithScrimAsync(owner, dialog);
        return await tcs.Task;
    }

    public static async Task<bool> ShowCustomAsync(
        Window owner,
        string title,
        Control content,
        string confirmText,
        string cancelText,
        double width = 460)
    {
        var tcs = new TaskCompletionSource<bool>();
        var dialog = CreateBaseDialog(title, width);

        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(content);

        var actions = CreateActionsRow();
        var cancelBtn = CreateSecondaryButton(cancelText, "DialogCancelButton");
        cancelBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(false);
            dialog.Close();
        };

        var confirmBtn = CreatePrimaryButton(confirmText, isDestructive: false, "DialogConfirmButton");
        confirmBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(true);
            dialog.Close();
        };

        actions.Children.Add(cancelBtn);
        actions.Children.Add(confirmBtn);
        body.Children.Add(actions);

        dialog.Content = WrapCard(dialog, title, body, () => tcs.TrySetResult(false));
        AttachKeyboardShortcuts(
            dialog,
            onCancel: () =>
            {
                tcs.TrySetResult(false);
                dialog.Close();
            },
            onConfirm: null);
        dialog.Closed += (_, _) => tcs.TrySetResult(false);
        await ShowWithScrimAsync(owner, dialog);
        return await tcs.Task;
    }

    /// <summary>
    /// 显示自定义内容模态弹窗，支持可选尺寸调整、屏幕高度安全限制、直接托管自适应内容与异步主按钮防重复提交。
    /// </summary>
    public static async Task<bool> ShowCustomContentAsync(
        Window owner,
        string title,
        Control content,
        double width = 560,
        double height = 460,
        string? primaryLabel = null,
        Func<Task<bool>>? onPrimary = null,
        string? closeLabel = null,
        bool isPrimaryDestructive = false,
        bool canResize = false,
        bool wrapInScrollViewer = true)
    {
        var tcs = new TaskCompletionSource<bool>();
        var maxScreenHeight = ResolveMaxDialogHeight(owner);
        var maxScreenWidth = ResolveMaxDialogWidth(owner);
        var clampedWidth = Math.Min(width, maxScreenWidth);
        var clampedHeight = Math.Min(height, maxScreenHeight);

        var dialog = new Window
        {
            Title = title,
            Width = clampedWidth,
            Height = clampedHeight,
            MaxHeight = maxScreenHeight,
            MaxWidth = maxScreenWidth,
            CanResize = canResize,
            MinWidth = canResize ? Math.Min(clampedWidth, 460) : 0,
            MinHeight = canResize ? Math.Min(clampedHeight, 360) : 0,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowDecorations = WindowDecorations.None,
            ExtendClientAreaToDecorationsHint = false,
            Background = Brushes.Transparent,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
        };

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            RowSpacing = 14,
        };

        Control bodyHost = wrapInScrollViewer
            ? new ScrollViewer
            {
                Content = content,
                Padding = new Thickness(0, 0, 12, 0),
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            }
            : content;
        Grid.SetRow(bodyHost, 0);
        layout.Children.Add(bodyHost);

        var actions = CreateActionsRow();
        var closeBtn = CreateSecondaryButton(
            closeLabel ?? LocalizationService.Current.GetString(primaryLabel is null ? "ActionClose" : "ActionCancel"),
            "DialogCloseButton");
        closeBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(false);
            dialog.Close();
        };
        actions.Children.Add(closeBtn);

        if (!string.IsNullOrWhiteSpace(primaryLabel))
        {
            var isSubmitting = false;
            var primaryBtn = CreatePrimaryButton(primaryLabel, isPrimaryDestructive, "DialogPrimaryButton");
            primaryBtn.Click += async (_, _) =>
            {
                if (isSubmitting)
                {
                    return;
                }

                if (onPrimary is null)
                {
                    tcs.TrySetResult(true);
                    dialog.Close();
                    return;
                }

                isSubmitting = true;
                primaryBtn.IsEnabled = false;
                closeBtn.IsEnabled = false;
                try
                {
                    var shouldClose = await onPrimary();
                    if (shouldClose)
                    {
                        tcs.TrySetResult(true);
                        dialog.Close();
                    }
                }
                finally
                {
                    isSubmitting = false;
                    primaryBtn.IsEnabled = true;
                    closeBtn.IsEnabled = true;
                }
            };
            actions.Children.Add(primaryBtn);
        }

        Grid.SetRow(actions, 1);
        layout.Children.Add(actions);

        dialog.Content = WrapCard(dialog, title, layout, () => tcs.TrySetResult(false), stretchBody: true);
        AttachKeyboardShortcuts(
            dialog,
            onCancel: () =>
            {
                tcs.TrySetResult(false);
                dialog.Close();
            },
            onConfirm: null);
        dialog.Closed += (_, _) => tcs.TrySetResult(false);
        await ShowWithScrimAsync(owner, dialog);
        return await tcs.Task;
    }

    private static async Task ShowWithScrimAsync(Window owner, Window dialog)
    {
        if (double.IsInfinity(dialog.MaxHeight) || dialog.MaxHeight <= 0)
        {
            dialog.MaxHeight = ResolveMaxDialogHeight(owner);
        }

        using var scrim = (owner as MainWindow)?.AcquireModalScrim();
        await dialog.ShowDialog(owner);
    }

    private static double ResolveMaxDialogHeight(Window owner)
    {
        try
        {
            var screen = owner.Screens?.ScreenFromWindow(owner) ?? owner.Screens?.Primary;
            if (screen is not null && screen.Scaling > 0)
            {
                var dipHeight = screen.WorkingArea.Height / screen.Scaling;
                return Math.Max(420, dipHeight * 0.90);
            }
        }
        catch
        {
        }

        return 860;
    }

    private static double ResolveMaxDialogWidth(Window owner)
    {
        try
        {
            var screen = owner.Screens?.ScreenFromWindow(owner) ?? owner.Screens?.Primary;
            if (screen is not null && screen.Scaling > 0)
            {
                var dipWidth = screen.WorkingArea.Width / screen.Scaling;
                return Math.Max(540, dipWidth * 0.92);
            }
        }
        catch
        {
        }

        return 1280;
    }

    private static Window CreateBaseDialog(string title, double width) =>
        new()
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowDecorations = WindowDecorations.None,
            ExtendClientAreaToDecorationsHint = false,
            Background = Brushes.Transparent,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
        };

    private static Control WrapCard(Window dialog, string title, Control body, Action? onClose, bool stretchBody = false)
    {
        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            Background = Brushes.Transparent,
        };
        headerGrid.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(dialog).Properties.IsLeftButtonPressed)
            {
                dialog.BeginMoveDrag(e);
            }
        };

        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = ResolveBrush("LanStashPrimaryTextBrush"),
        };

        var closeBtn = new Button
        {
            Classes = { "mac-ghost" },
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = new PathIcon
            {
                Width = 12,
                Height = 12,
                Data = MacIcons.Parse(MacIcons.Close),
            },
        };
        ToolTip.SetTip(closeBtn, LocalizationService.Current.GetString("ActionClose"));
        AutomationProperties.SetName(closeBtn, LocalizationService.Current.GetString("ActionClose"));
        AutomationProperties.SetAutomationId(closeBtn, "DialogHeaderCloseButton");
        closeBtn.Click += (_, _) =>
        {
            onClose?.Invoke();
            dialog.Close();
        };

        Grid.SetColumn(titleText, 0);
        Grid.SetColumn(closeBtn, 1);
        headerGrid.Children.Add(titleText);
        headerGrid.Children.Add(closeBtn);

        Control container;
        if (stretchBody)
        {
            var grid = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                RowSpacing = 12,
            };
            Grid.SetRow(headerGrid, 0);
            Grid.SetRow(body, 1);
            grid.Children.Add(headerGrid);
            grid.Children.Add(body);
            container = grid;
        }
        else
        {
            var stack = new StackPanel { Spacing = 14 };
            stack.Children.Add(headerGrid);
            stack.Children.Add(body);
            container = stack;
        }

        var card = new Border
        {
            Classes = { "mac-dialog-card" },
            Margin = new Thickness(0),
            Child = container,
        };
        return card;
    }

    private static void AttachKeyboardShortcuts(Window dialog, Action onCancel, Action? onConfirm)
    {
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                onCancel();
                return;
            }

            if (e.Key == Key.Enter && onConfirm is not null)
            {
                // 若焦点位于多行输入框中，Enter 保留用于换行而非提交弹窗。
                if (e.Source is TextBox { AcceptsReturn: true })
                {
                    return;
                }

                e.Handled = true;
                onConfirm();
            }
        };
    }

    private static StackPanel CreateActionsRow() =>
        new()
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10,
        };

    private static Button CreatePrimaryButton(string text, bool isDestructive, string automationId)
    {
        var btn = new Button
        {
            Content = text,
            MinWidth = 88,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        btn.Classes.Add(isDestructive ? "mac-danger-solid" : "mac-primary");
        AutomationProperties.SetAutomationId(btn, automationId);
        return btn;
    }

    private static Button CreateSecondaryButton(string text, string automationId)
    {
        var btn = new Button
        {
            Content = text,
            MinWidth = 84,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        btn.Classes.Add("mac-secondary");
        AutomationProperties.SetAutomationId(btn, automationId);
        return btn;
    }

    private static Control BuildKeyValueLine(string label, string value)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("96,*"),
            ColumnSpacing = 8,
        };
        var k = new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = ResolveBrush("LanStashSecondaryTextBrush"),
        };
        var v = new SelectableTextBlock
        {
            Text = value,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ResolveBrush("LanStashPrimaryTextBrush"),
        };
        Grid.SetColumn(k, 0);
        Grid.SetColumn(v, 1);
        grid.Children.Add(k);
        grid.Children.Add(v);
        return grid;
    }

    private static Control BuildFingerprintBox(string header, string fingerprint)
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(new TextBlock
        {
            Text = header,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = ResolveBrush("LanStashSecondaryTextBrush"),
        });

        var box = new Border
        {
            Classes = { "mac-code-box" },
            Child = new SelectableTextBlock
            {
                Text = fingerprint,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
                FontSize = 12,
                Foreground = ResolveBrush("LanStashPrimaryTextBrush"),
            },
        };
        stack.Children.Add(box);
        return stack;
    }

    private static IBrush ResolveBrush(string key)
    {
        if (Avalonia.Application.Current is { } app &&
            app.TryFindResource(key, app.ActualThemeVariant, out var res) &&
            res is IBrush brush)
        {
            return brush;
        }

        return Brushes.Gray;
    }
}
