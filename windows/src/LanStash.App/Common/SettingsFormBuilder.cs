using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace LanStash.App.Common;

/// <summary>
/// 统一的分组设置表单构建器（对齐 macOS 系统设置与 DSM 控制面板视觉规范）：
/// - 全宽拉伸的 <c>mac-settings-card</c> 卡片容器 + 1px <c>LanStashSeparatorBrush</c> 行分隔线；
/// - 左列自适应标题与辅助说明，右列紧凑对齐 <c>ToggleSwitch.mac-toggle</c>、<c>NumericUpDown.mac-number</c>、
///   <c>ComboBox.mac-combo</c> 或 <c>TextBox.mac-input</c>；
/// - 全部视觉配色均通过 <c>MacAppearanceStyles.axaml</c> 中的 <c>DynamicResource</c> 样式类驱动，零冻结画刷。
/// </summary>
public static class SettingsFormBuilder
{
    /// <summary>
    /// 创建带标题栏的分组设置卡片，返回外层卡片 <c>Border</c> 与行容器 <c>StackPanel</c>。
    /// </summary>
    public static (Border Card, StackPanel RowsHost) CreateSectionCard(
        string title,
        string? subtitle = null,
        Control? headerAccessory = null)
    {
        var rowsHost = new StackPanel
        {
            Spacing = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var cardLayout = new StackPanel
        {
            Spacing = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var hasTitle = !string.IsNullOrWhiteSpace(title);
        var hasSubtitle = !string.IsNullOrWhiteSpace(subtitle);
        if (hasTitle || hasSubtitle || headerAccessory is not null)
        {
            var titleStack = new StackPanel
            {
                Spacing = 3,
                VerticalAlignment = VerticalAlignment.Center,
            };

            if (hasTitle)
            {
                var titleBlock = new TextBlock { Text = title };
                titleBlock.Classes.Add("mac-settings-card-title");
                titleStack.Children.Add(titleBlock);
            }

            if (hasSubtitle)
            {
                var subtitleBlock = new TextBlock { Text = subtitle };
                subtitleBlock.Classes.Add("mac-settings-card-subtitle");
                titleStack.Children.Add(subtitleBlock);
            }

            Control headerChild;
            if (headerAccessory is not null)
            {
                var headerGrid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    ColumnSpacing = 12,
                };
                headerAccessory.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(titleStack, 0);
                Grid.SetColumn(headerAccessory, 1);
                headerGrid.Children.Add(titleStack);
                headerGrid.Children.Add(headerAccessory);
                headerChild = headerGrid;
            }
            else
            {
                headerChild = titleStack;
            }

            var headerBorder = new Border { Child = headerChild };
            headerBorder.Classes.Add("mac-settings-header");
            cardLayout.Children.Add(headerBorder);
        }

        cardLayout.Children.Add(rowsHost);

        var card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = cardLayout,
        };
        card.Classes.Add("mac-settings-card");
        return (card, rowsHost);
    }

    /// <summary>
    /// 添加水平开关设置行（左侧标题与可选说明，右侧无冗余文字的 <c>ToggleSwitch.mac-toggle</c>）。
    /// </summary>
    public static ToggleSwitch AddToggleRow(
        StackPanel host,
        string title,
        bool isChecked,
        string? description = null,
        bool isEnabled = true)
    {
        ArgumentNullException.ThrowIfNull(host);

        var toggle = new ToggleSwitch
        {
            IsChecked = isChecked,
            IsEnabled = isEnabled,
            OnContent = null,
            OffContent = null,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        toggle.Classes.Add("mac-toggle");

        AddSettingRow(host, title, toggle, description);
        return toggle;
    }

    /// <summary>
    /// 添加水平数字输入设置行（右侧紧凑 <c>NumericUpDown.mac-number</c>，可选单位后缀文本）。
    /// </summary>
    public static NumericUpDown AddNumberRow(
        StackPanel host,
        string title,
        decimal value,
        decimal min,
        decimal max,
        decimal increment = 1m,
        string? unitText = null,
        string? description = null,
        bool isEnabled = true)
    {
        ArgumentNullException.ThrowIfNull(host);

        var effectiveMin = Math.Min(min, max);
        var effectiveMax = Math.Max(min, max);
        var effectiveIncrement = increment > 0m ? increment : 1m;
        var clampedValue = Math.Clamp(value, effectiveMin, effectiveMax);

        var numeric = new NumericUpDown
        {
            Minimum = effectiveMin,
            Maximum = effectiveMax,
            Increment = effectiveIncrement,
            Value = clampedValue,
            IsEnabled = isEnabled,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        if (effectiveIncrement == Math.Truncate(effectiveIncrement))
        {
            numeric.FormatString = "0";
        }

        numeric.Classes.Add("mac-number");

        Control trailingControl;
        if (!string.IsNullOrWhiteSpace(unitText))
        {
            var unitLabel = new TextBlock { Text = unitText };
            unitLabel.Classes.Add("mac-settings-unit");

            var container = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            container.Children.Add(numeric);
            container.Children.Add(unitLabel);
            trailingControl = container;
        }
        else
        {
            trailingControl = numeric;
        }

        AddSettingRow(host, title, trailingControl, description);
        return numeric;
    }

    /// <summary>
    /// 添加水平下拉选择设置行（自动为 <paramref name="combo"/> 应用 <c>mac-combo</c> 样式类）。
    /// </summary>
    public static void AddComboRow(
        StackPanel host,
        string title,
        ComboBox combo,
        string? description = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(combo);

        if (!combo.Classes.Contains("mac-combo"))
        {
            combo.Classes.Add("mac-combo");
        }

        combo.VerticalAlignment = VerticalAlignment.Center;
        combo.HorizontalAlignment = HorizontalAlignment.Right;
        AddSettingRow(host, title, combo, description);
    }

    /// <summary>
    /// 添加水平文本输入设置行（自动应用 <c>mac-input</c> 样式类并按 <paramref name="inputWidth"/> 控制输入框宽度）。
    /// </summary>
    public static void AddTextRow(
        StackPanel host,
        string title,
        TextBox input,
        string? description = null,
        double inputWidth = 260)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(input);

        if (!input.Classes.Contains("mac-input"))
        {
            input.Classes.Add("mac-input");
        }

        if (inputWidth > 0 && !double.IsNaN(inputWidth) && !double.IsInfinity(inputWidth))
        {
            input.Width = inputWidth;
        }

        input.VerticalAlignment = VerticalAlignment.Center;
        input.HorizontalAlignment = HorizontalAlignment.Right;
        AddSettingRow(host, title, input, description);
    }

    /// <summary>
    /// 添加只读键值对信息行（<c>mac-kv-row</c>），值文本支持选择复制并可附加尾部操作控件。
    /// </summary>
    public static TextBlock AddKvRow(
        StackPanel host,
        string label,
        string value,
        Control? trailingAccessory = null)
    {
        ArgumentNullException.ThrowIfNull(host);

        var labelBlock = new TextBlock
        {
            Text = label,
            MinWidth = 140,
            VerticalAlignment = VerticalAlignment.Center,
        };
        labelBlock.Classes.Add("mac-kv-label");

        var valueBlock = new SelectableTextBlock
        {
            Text = value,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        valueBlock.Classes.Add("mac-kv-value");

        var grid = new Grid
        {
            ColumnDefinitions = trailingAccessory is not null
                ? new ColumnDefinitions("Auto,*,Auto")
                : new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        Grid.SetColumn(labelBlock, 0);
        Grid.SetColumn(valueBlock, 1);
        grid.Children.Add(labelBlock);
        grid.Children.Add(valueBlock);

        if (trailingAccessory is not null)
        {
            trailingAccessory.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(trailingAccessory, 2);
            grid.Children.Add(trailingAccessory);
        }

        var row = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = grid,
        };
        row.Classes.Add("mac-kv-row");
        host.Children.Add(row);
        return valueBlock;
    }

    /// <summary>
    /// 添加水平自定义控件设置行（左侧标题与可选说明，右侧放置自定义控件）。
    /// </summary>
    public static void AddCustomRow(
        StackPanel host,
        string title,
        Control control,
        string? description = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(control);

        control.VerticalAlignment = VerticalAlignment.Center;
        AddSettingRow(host, title, control, description);
    }

    /// <summary>
    /// 结束卡片行装配：清除旧的 <c>.last</c> 标记，并为 <c>host</c> 中最后一个可见 <c>Border</c> 添加 <c>.last</c> 以隐藏多余底边框。
    /// </summary>
    public static void FinalizeRows(StackPanel host)
    {
        ArgumentNullException.ThrowIfNull(host);

        Border? lastVisibleBorder = null;
        foreach (var child in host.Children)
        {
            if (child is Border border)
            {
                border.Classes.Remove("last");
                if (border.IsVisible)
                {
                    lastVisibleBorder = border;
                }
            }
        }

        lastVisibleBorder?.Classes.Add("last");
    }

    /// <summary>
    /// 创建位于表单底部的全宽操作栏（<c>mac-settings-footer</c>），将操作按钮右对齐排列。
    /// </summary>
    public static Border CreateActionBar(params Control[] buttons)
    {
        var actionsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 10,
        };

        if (buttons is not null)
        {
            foreach (var button in buttons)
            {
                if (button is not null)
                {
                    actionsPanel.Children.Add(button);
                }
            }
        }

        var bar = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = actionsPanel,
        };
        bar.Classes.Add("mac-settings-footer");
        return bar;
    }

    private static void AddSettingRow(StackPanel host, string title, Control trailingControl, string? description)
    {
        var leftStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var titleBlock = new TextBlock { Text = title };
        titleBlock.Classes.Add("mac-settings-row-title");
        leftStack.Children.Add(titleBlock);

        if (!string.IsNullOrWhiteSpace(description))
        {
            var descBlock = new TextBlock { Text = description };
            descBlock.Classes.Add("mac-settings-row-desc");
            leftStack.Children.Add(descBlock);
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 16,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        Grid.SetColumn(leftStack, 0);
        Grid.SetColumn(trailingControl, 1);
        grid.Children.Add(leftStack);
        grid.Children.Add(trailingControl);

        var row = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = grid,
        };
        row.Classes.Add("mac-settings-row");
        host.Children.Add(row);
    }
}
