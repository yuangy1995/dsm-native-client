using LanStash.Domain;
using Xunit;

namespace LanStash.Tests;

public sealed class BaselineSmokeTests
{
    [Theory]
    [InlineData(AppLanguageSelection.System, "zh-CN", "zh-CN")]
    [InlineData(AppLanguageSelection.System, "zh-Hans-SG", "zh-CN")]
    [InlineData(AppLanguageSelection.System, "zh-TW", "en-US")]
    [InlineData(AppLanguageSelection.System, "ja-JP", "en-US")]
    [InlineData(AppLanguageSelection.System, null, "en-US")]
    [InlineData(AppLanguageSelection.English, "zh-CN", "en-US")]
    [InlineData(AppLanguageSelection.SimplifiedChinese, "en-US", "zh-CN")]
    public void ResolveLanguageFollowsLocalizationContract(
        AppLanguageSelection selection,
        string? systemLanguage,
        string expected)
    {
        Assert.Equal(expected, AppLanguageResolver.Resolve(selection, systemLanguage));
    }
}
