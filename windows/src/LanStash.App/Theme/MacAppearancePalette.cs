using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using LanStash.Application.Appearance;
using Microsoft.Win32;

namespace LanStash.App.Theme;

/// <summary>
/// 与 macOS 1.0.20（雾白 / 深墨 / 高对比度 WCAG AA）完整对齐的分层语义色板。
/// </summary>
public sealed record MacAppearanceColors(
    Color Content,
    Color GlassTint,
    Color Edge,
    Color Separator,
    Color InputSurface,
    Color Card,
    Color CardSurface,
    Color CardBorder,
    Color PreviewCanvas,
    Color Selection,
    Color FileSelection,
    Color SelectionBorder,
    Color Hover,
    Color FolderIcon,
    Color Accent,
    Color AccentText,
    Color AccentFill,
    Color AccentSoft,
    Color AccentHover,
    Color PrimaryText,
    Color SecondaryText,
    Color MutedText,
    Color Success,
    Color SuccessSoft,
    Color Warning,
    Color WarningSoft,
    Color Danger,
    Color DangerFill,
    Color DangerSoft,
    Color DangerBorder,
    Color ZebraAlt,
    Color ModalScrim)
{
    public static MacAppearanceColors Resolve(bool isDark, bool increasedContrast)
    {
        if (isDark)
        {
            return new MacAppearanceColors(
                Content: Color.FromArgb(0xFF, 0x16, 0x1A, 0x22),
                GlassTint: Color.FromArgb(0xFF, 0x12, 0x16, 0x1E),
                Edge: increasedContrast ? Color.FromArgb(0xFF, 0x7A, 0x8B, 0xA3) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF),
                Separator: increasedContrast ? Color.FromArgb(0xFF, 0x56, 0x62, 0x75) : Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF),
                InputSurface: Color.FromArgb(0xFF, 0x13, 0x17, 0x1E),
                Card: Color.FromArgb(0xFF, 0x25, 0x2B, 0x37),
                CardSurface: Color.FromArgb(0xFF, 0x1E, 0x23, 0x2E),
                CardBorder: increasedContrast ? Color.FromArgb(0xFF, 0x69, 0x77, 0x8C) : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF),
                PreviewCanvas: Color.FromArgb(0xFF, 0x10, 0x14, 0x1B),
                Selection: increasedContrast ? Color.FromArgb(0xFF, 0x3E, 0x48, 0x5C) : Color.FromArgb(0xFF, 0x2C, 0x34, 0x45),
                FileSelection: Color.FromArgb(increasedContrast ? (byte)0x5C : (byte)0x42, 0x5C, 0x82, 0xFA),
                SelectionBorder: Color.FromArgb(increasedContrast ? (byte)0xE6 : (byte)0x94, 0x6B, 0x91, 0xFF),
                Hover: Color.FromArgb(increasedContrast ? (byte)0x22 : (byte)0x14, 0xFF, 0xFF, 0xFF),
                FolderIcon: Color.FromArgb(0xFF, 0x5C, 0xA3, 0xFA),
                Accent: Color.FromArgb(0xFF, 0x5C, 0x82, 0xFA),
                AccentText: increasedContrast ? Color.FromArgb(0xFF, 0xA8, 0xC5, 0xFF) : Color.FromArgb(0xFF, 0x82, 0xA8, 0xFF),
                AccentFill: increasedContrast ? Color.FromArgb(0xFF, 0x4C, 0x74, 0xFF) : Color.FromArgb(0xFF, 0x3B, 0x66, 0xF5),
                AccentSoft: Color.FromArgb(increasedContrast ? (byte)0x42 : (byte)0x2A, 0x5C, 0x82, 0xFA),
                AccentHover: Color.FromArgb(0xFF, 0x52, 0x7A, 0xFF),
                PrimaryText: Color.FromArgb(0xFF, 0xF4, 0xF6, 0xFA),
                SecondaryText: increasedContrast ? Color.FromArgb(0xFF, 0xC2, 0xCA, 0xDA) : Color.FromArgb(0xFF, 0x9D, 0xA7, 0xBA),
                MutedText: increasedContrast ? Color.FromArgb(0xFF, 0xA8, 0xB2, 0xC4) : Color.FromArgb(0xFF, 0x7B, 0x85, 0x9A),
                Success: Color.FromArgb(0xFF, 0x34, 0xC7, 0x69),
                SuccessSoft: Color.FromArgb(0x28, 0x34, 0xC7, 0x69),
                Warning: Color.FromArgb(0xFF, 0xF5, 0xA6, 0x3B),
                WarningSoft: Color.FromArgb(0x28, 0xF5, 0xA6, 0x3B),
                Danger: Color.FromArgb(0xFF, 0xF8, 0x6D, 0x70),
                DangerFill: Color.FromArgb(0xFF, 0xD9, 0x38, 0x3E),
                DangerSoft: Color.FromArgb(0x2A, 0xF8, 0x6D, 0x70),
                DangerBorder: Color.FromArgb(0x66, 0xF8, 0x6D, 0x70),
                ZebraAlt: Color.FromArgb(0xFF, 0x1B, 0x20, 0x2A),
                ModalScrim: Color.FromArgb(0x9E, 0x09, 0x0C, 0x12));
        }

        return new MacAppearanceColors(
            Content: Color.FromArgb(0xFF, 0xF4, 0xF7, 0xFC),
            GlassTint: Color.FromArgb(0xFF, 0xE2, 0xEC, 0xFA),
            Edge: increasedContrast ? Color.FromArgb(0xFF, 0x95, 0xA3, 0xB8) : Color.FromArgb(0xFF, 0xD3, 0xDC, 0xEA),
            Separator: increasedContrast ? Color.FromArgb(0xFF, 0xA4, 0xB1, 0xC4) : Color.FromArgb(0x16, 0x0F, 0x17, 0x2A),
            InputSurface: Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
            Card: Color.FromArgb(0xFF, 0xEC, 0xF1, 0xF8),
            CardSurface: Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
            CardBorder: increasedContrast ? Color.FromArgb(0xFF, 0x96, 0xA3, 0xB8) : Color.FromArgb(0x1C, 0x0F, 0x17, 0x2A),
            PreviewCanvas: Color.FromArgb(0xFF, 0xEA, 0xEF, 0xF7),
            Selection: increasedContrast ? Color.FromArgb(0xFF, 0xC8, 0xD3, 0xE8) : Color.FromArgb(0xFF, 0xDF, 0xE8, 0xF8),
            FileSelection: Color.FromArgb(increasedContrast ? (byte)0x40 : (byte)0x28, 0x25, 0x63, 0xEB),
            SelectionBorder: Color.FromArgb(increasedContrast ? (byte)0xE6 : (byte)0x94, 0x25, 0x63, 0xEB),
            Hover: Color.FromArgb(increasedContrast ? (byte)0x1A : (byte)0x0C, 0x0F, 0x17, 0x2A),
            FolderIcon: Color.FromArgb(0xFF, 0x4F, 0x93, 0xF2),
            Accent: Color.FromArgb(0xFF, 0x25, 0x63, 0xEB),
            AccentText: increasedContrast ? Color.FromArgb(0xFF, 0x1E, 0x3A, 0x8A) : Color.FromArgb(0xFF, 0x1D, 0x4E, 0xD8),
            AccentFill: increasedContrast ? Color.FromArgb(0xFF, 0x1D, 0x4E, 0xD8) : Color.FromArgb(0xFF, 0x25, 0x63, 0xEB),
            AccentSoft: Color.FromArgb(increasedContrast ? (byte)0x30 : (byte)0x1A, 0x25, 0x63, 0xEB),
            AccentHover: Color.FromArgb(0xFF, 0x1D, 0x4E, 0xD8),
            PrimaryText: Color.FromArgb(0xFF, 0x11, 0x18, 0x27),
            SecondaryText: increasedContrast ? Color.FromArgb(0xFF, 0x3C, 0x45, 0x57) : Color.FromArgb(0xFF, 0x52, 0x60, 0x75),
            MutedText: increasedContrast ? Color.FromArgb(0xFF, 0x4D, 0x56, 0x68) : Color.FromArgb(0xFF, 0x6B, 0x78, 0x8C),
            Success: Color.FromArgb(0xFF, 0x16, 0x9C, 0x4B),
            SuccessSoft: Color.FromArgb(0x1E, 0x16, 0x9C, 0x4B),
            Warning: Color.FromArgb(0xFF, 0xC7, 0x72, 0x0E),
            WarningSoft: Color.FromArgb(0x1E, 0xD9, 0x77, 0x06),
            Danger: Color.FromArgb(0xFF, 0xCF, 0x2E, 0x33),
            DangerFill: Color.FromArgb(0xFF, 0xD3, 0x2F, 0x36),
            DangerSoft: Color.FromArgb(0x1C, 0xDC, 0x26, 0x26),
            DangerBorder: Color.FromArgb(0x4D, 0xDC, 0x26, 0x26),
            ZebraAlt: Color.FromArgb(0xFF, 0xF0, 0xF4, 0xFA),
            ModalScrim: Color.FromArgb(0x72, 0x0F, 0x17, 0x2A));
    }

    /// <summary>
    /// 检测 Windows 系统是否关闭了透明效果（即开启了降低透明度）。
    /// </summary>
    public static bool IsSystemReducedTransparency()
    {
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency",
                1);
            return value is int intVal && intVal == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void ApplyToResources(
        IResourceDictionary resources,
        AppearancePreferences preferences,
        ThemeVariant effectiveVariant) =>
        ApplyToResources(
            resources,
            preferences,
            effectiveVariant,
            increasedContrast: false,
            reducesTransparency: IsSystemReducedTransparency());

    public static void ApplyToResources(
        IResourceDictionary resources,
        AppearancePreferences preferences,
        ThemeVariant effectiveVariant,
        bool increasedContrast,
        bool reducesTransparency)
    {
        var isDark = effectiveVariant == ThemeVariant.Dark;
        var effectiveReduceTransparency = reducesTransparency || increasedContrast;
        var transparency = Math.Clamp(preferences.GetTransparency(isDark), 0.0, 1.0);

        // Windows DWM/Acrylic 在深色桌面背景下会透出暗底：
        // 雾白模式将透明滑块映射到 0.86..0.99 亮雾白区间（默认 72% -> ~90% 不透明），确保深色文字对比度始终高于 WCAG AA/AAA；
        // 墨黑模式映射到 0.76..0.98 深墨区间（默认 60% -> ~85% 不透明），在浅色壁纸下依然保持沉稳清晰。
        double overlayOpacity;
        if (effectiveReduceTransparency)
        {
            overlayOpacity = 1.0;
        }
        else if (isDark)
        {
            overlayOpacity = 0.98 - transparency * 0.22;
        }
        else
        {
            overlayOpacity = 0.99 - transparency * 0.13;
        }

        var overlayAlpha = (byte)Math.Clamp(Math.Round(overlayOpacity * 255.0), 0, 255);
        var palette = Resolve(isDark, increasedContrast);

        var glassWithOpacity = Color.FromArgb(overlayAlpha, palette.GlassTint.R, palette.GlassTint.G, palette.GlassTint.B);
        var contentWithOpacity = Color.FromArgb(0xFF, palette.Content.R, palette.Content.G, palette.Content.B);

        SetBrush(resources, "LanStashContentBrush", contentWithOpacity);
        SetBrush(resources, "LanStashGlassTintBrush", glassWithOpacity);
        SetBrush(resources, "LanStashEdgeBrush", palette.Edge);
        SetBrush(resources, "LanStashSeparatorBrush", palette.Separator);
        SetBrush(resources, "LanStashSearchFieldBrush", palette.InputSurface);
        SetBrush(resources, "LanStashCardBrush", palette.Card);
        SetBrush(resources, "LanStashCardSurfaceBrush", palette.CardSurface);
        SetBrush(resources, "LanStashCardBorderBrush", palette.CardBorder);
        SetBrush(resources, "LanStashPreviewCanvasBrush", palette.PreviewCanvas);
        SetBrush(resources, "LanStashSelectionBrush", palette.Selection);
        SetBrush(resources, "LanStashFileSelectionBrush", palette.FileSelection);
        SetBrush(resources, "LanStashSelectionBorderBrush", palette.SelectionBorder);
        SetBrush(resources, "LanStashHoverBrush", palette.Hover);
        SetBrush(resources, "LanStashFolderIconBrush", palette.FolderIcon);
        SetBrush(resources, "LanStashAccentBrush", palette.Accent);
        SetBrush(resources, "LanStashAccentTextBrush", palette.AccentText);
        SetBrush(resources, "LanStashAccentFillBrush", palette.AccentFill);
        SetBrush(resources, "LanStashAccentSoftBrush", palette.AccentSoft);
        SetBrush(resources, "LanStashAccentHoverBrush", palette.AccentHover);
        SetBrush(resources, "LanStashPrimaryTextBrush", palette.PrimaryText);
        SetBrush(resources, "LanStashSecondaryTextBrush", palette.SecondaryText);
        SetBrush(resources, "LanStashMutedTextBrush", palette.MutedText);
        SetBrush(resources, "LanStashSuccessBrush", palette.Success);
        SetBrush(resources, "LanStashSuccessSoftBrush", palette.SuccessSoft);
        SetBrush(resources, "LanStashWarningBrush", palette.Warning);
        SetBrush(resources, "LanStashWarningSoftBrush", palette.WarningSoft);
        SetBrush(resources, "LanStashDangerBrush", palette.Danger);
        SetBrush(resources, "LanStashDangerFillBrush", palette.DangerFill);
        SetBrush(resources, "LanStashDangerSoftBrush", palette.DangerSoft);
        SetBrush(resources, "LanStashDangerBorderBrush", palette.DangerBorder);
        SetBrush(resources, "LanStashZebraAltBrush", palette.ZebraAlt);
        SetBrush(resources, "LanStashModalScrimBrush", palette.ModalScrim);
    }

    private static void SetBrush(IResourceDictionary resources, string key, Color color)
    {
        if (resources.TryGetResource(key, null, out var existing) && existing is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            resources[key] = new SolidColorBrush(color);
        }
    }
}
