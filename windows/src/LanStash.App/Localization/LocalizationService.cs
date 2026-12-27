using System.ComponentModel;
using System.Globalization;
using System.Xml.Linq;
using LanStash.Domain;
using LanStash.Domain.Common;
using LanStash.Domain.Storage;

namespace LanStash.App.Localization;

/// <summary>
/// Windows 应用语言初始化、持久化与双语资源读取入口（直接读取 .resw，支持运行期实时切换语言与 --data-dir 隔离）。
/// </summary>
public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Current { get; } = new();

    private Dictionary<string, string> _englishStrings = new(StringComparer.Ordinal);
    private Dictionary<string, string> _chineseStrings = new(StringComparer.Ordinal);
    private Dictionary<string, string> _activeStrings = new(StringComparer.Ordinal);

    public event EventHandler? LanguageChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    public AppLanguageSelection Selection { get; private set; } = AppLanguageSelection.System;
    public string ResolvedLanguage { get; private set; } = AppLanguageResolver.EnglishLanguageTag;

    public string this[string key] => GetString(key);

    private static string PreferenceFilePath => AppPaths.LanguagePreferencePath;

    private LocalizationService()
    {
    }

    public void Initialize()
    {
        LoadAllResources();
        Selection = LoadSelection();
        ApplySelectionInternal(Selection, raiseEvent: false);
    }

    public void SetSelection(AppLanguageSelection selection)
    {
        Selection = selection;
        SaveSelection(selection);
        ApplySelectionInternal(selection, raiseEvent: true);
    }

    public bool HasKey(string key) =>
        !string.IsNullOrEmpty(key) &&
        (_activeStrings.ContainsKey(key) || _englishStrings.ContainsKey(key));

    public string GetString(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        if (_activeStrings.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (_englishStrings.TryGetValue(key, out var fallback) && !string.IsNullOrEmpty(fallback))
        {
            return fallback;
        }

        return key;
    }

    public string Format(string key, params object[] args)
    {
        var template = GetString(key);
        return string.Format(CultureInfo.CurrentUICulture, template, args);
    }

    public string GetErrorMessage(Exception exception) =>
        exception is AppErrorException appError
            ? GetString(appError.SafeMessageKey)
            : GetString("ErrorUnknown");

    private void LoadAllResources()
    {
        var baseDir = AppContext.BaseDirectory;
        _englishStrings = ReadResw(Path.Combine(baseDir, "Strings", "en-US", "Resources.resw"));
        _chineseStrings = ReadResw(Path.Combine(baseDir, "Strings", "zh-CN", "Resources.resw"));
    }

    private static Dictionary<string, string> ReadResw(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return result;
        }

        try
        {
            var doc = XDocument.Load(path);
            if (doc.Root is null)
            {
                return result;
            }

            foreach (var data in doc.Root.Elements("data"))
            {
                var name = data.Attribute("name")?.Value;
                var value = data.Element("value")?.Value;
                if (!string.IsNullOrEmpty(name) && value is not null)
                {
                    result[name] = value;
                }
            }
        }
        catch
        {
            // 忽略异常，回退到默认空字典。
        }

        return result;
    }

    private void ApplySelectionInternal(AppLanguageSelection selection, bool raiseEvent)
    {
        var systemLanguage = CultureInfo.InstalledUICulture.Name;
        ResolvedLanguage = AppLanguageResolver.Resolve(selection, systemLanguage);
        _activeStrings = ResolvedLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? _chineseStrings
            : _englishStrings;

        try
        {
            var culture = new CultureInfo(ResolvedLanguage);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
        catch
        {
            // 忽略无效区域设置。
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        if (raiseEvent)
        {
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static AppLanguageSelection LoadSelection()
    {
        try
        {
            var path = PreferenceFilePath;
            if (File.Exists(path) &&
                Enum.TryParse<AppLanguageSelection>(File.ReadAllText(path).Trim(), ignoreCase: true, out var saved) &&
                Enum.IsDefined(saved))
            {
                return saved;
            }
        }
        catch
        {
            // 读取偏好失败时回退系统语言。
        }

        return AppLanguageSelection.System;
    }

    private static void SaveSelection(AppLanguageSelection selection)
    {
        try
        {
            AtomicTextFile.WriteAllText(PreferenceFilePath, selection.ToString());
        }
        catch
        {
            // 存储异常不阻断界面切换。
        }
    }
}
