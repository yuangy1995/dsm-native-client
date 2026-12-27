using System.Text.Json;
using LanStash.Domain.Storage;

namespace LanStash.Application.Appearance;

public enum MacAppearanceMode
{
    System,
    Fog,
    Ink,
}

public sealed record AppearancePreferences(
    MacAppearanceMode Mode,
    double FogTransparency,
    double InkTransparency)
{
    public const double DefaultFogTransparency = 0.72;
    public const double DefaultInkTransparency = 0.60;

    public static AppearancePreferences Default { get; } = new(
        MacAppearanceMode.System,
        DefaultFogTransparency,
        DefaultInkTransparency);

    public double GetTransparency(bool isDark) => isDark ? InkTransparency : FogTransparency;

    /// <summary>
    /// 与 macOS MacAppearanceStore.glassOverlayOpacity 完全一致的遮罩浓度公式：
    /// 降低透明度时强制 1.0；否则 0.96 - transparency * 0.80。
    /// </summary>
    public double ComputeGlassOverlayOpacity(bool isDark, bool reducesTransparency)
    {
        if (reducesTransparency)
        {
            return 1.0;
        }

        var t = Math.Clamp(GetTransparency(isDark), 0.0, 1.0);
        return 0.96 - t * 0.80;
    }
}

/// <summary>
/// 本机外观偏好持久化存储，不与 NAS 配置或账号绑定。
/// </summary>
public sealed class AppearancePreferencesStore
{
    private readonly string _filePath;
    private AppearancePreferences _current;

    public event EventHandler<AppearancePreferences>? Changed;

    public AppearancePreferences Current => _current;

    public AppearancePreferencesStore(string filePath)
    {
        _filePath = filePath;
        _current = LoadFromDisk(filePath);
    }

    public void SetMode(MacAppearanceMode mode)
    {
        if (_current.Mode == mode)
        {
            return;
        }

        _current = _current with { Mode = mode };
        SaveAndNotify();
    }

    public void SetTransparency(double value, bool isDark)
    {
        var clamped = Math.Clamp(value, 0.0, 1.0);
        _current = isDark
            ? _current with { InkTransparency = clamped }
            : _current with { FogTransparency = clamped };
        SaveAndNotify();
    }

    public void Reset()
    {
        _current = AppearancePreferences.Default;
        if (File.Exists(_filePath))
        {
            File.Delete(_filePath);
        }

        Changed?.Invoke(this, _current);
    }

    private void SaveAndNotify()
    {
        var json = JsonSerializer.Serialize(_current, new JsonSerializerOptions { WriteIndented = true });
        AtomicTextFile.WriteAllText(_filePath, json);
        Changed?.Invoke(this, _current);
    }

    private static AppearancePreferences LoadFromDisk(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return AppearancePreferences.Default;
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<AppearancePreferences>(File.ReadAllText(filePath));
            if (loaded is null)
            {
                return AppearancePreferences.Default;
            }

            return new AppearancePreferences(
                Enum.IsDefined(loaded.Mode) ? loaded.Mode : MacAppearanceMode.System,
                Math.Clamp(loaded.FogTransparency, 0.0, 1.0),
                Math.Clamp(loaded.InkTransparency, 0.0, 1.0));
        }
        catch
        {
            return AppearancePreferences.Default;
        }
    }
}
