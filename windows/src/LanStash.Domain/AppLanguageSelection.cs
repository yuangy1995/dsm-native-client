namespace LanStash.Domain;

/// <summary>
/// 应用界面语言选项。
/// </summary>
public enum AppLanguageSelection
{
    System,
    English,
    SimplifiedChinese,
}

/// <summary>
/// 按语言契约解析最终生效的 BCP-47 语言标识，不支持的语言一律回退至 en-US。
/// </summary>
public static class AppLanguageResolver
{
    public const string EnglishLanguageTag = "en-US";
    public const string SimplifiedChineseLanguageTag = "zh-CN";

    public static string Resolve(AppLanguageSelection selection, string? systemLanguage) =>
        selection switch
        {
            AppLanguageSelection.English => EnglishLanguageTag,
            AppLanguageSelection.SimplifiedChinese => SimplifiedChineseLanguageTag,
            _ => ResolveSystemLanguage(systemLanguage),
        };

    private static string ResolveSystemLanguage(string? systemLanguage)
    {
        if (string.IsNullOrWhiteSpace(systemLanguage))
        {
            return EnglishLanguageTag;
        }

        var normalized = systemLanguage.Trim();
        if (normalized.StartsWith("zh", StringComparison.OrdinalIgnoreCase) &&
            !normalized.Contains("Hant", StringComparison.OrdinalIgnoreCase) &&
            !normalized.EndsWith("-TW", StringComparison.OrdinalIgnoreCase) &&
            !normalized.EndsWith("-HK", StringComparison.OrdinalIgnoreCase) &&
            !normalized.EndsWith("-MO", StringComparison.OrdinalIgnoreCase))
        {
            return SimplifiedChineseLanguageTag;
        }

        return EnglishLanguageTag;
    }
}
