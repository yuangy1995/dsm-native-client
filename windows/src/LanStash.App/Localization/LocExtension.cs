using System.Collections.Concurrent;
using System.ComponentModel;
using Avalonia.Data;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace LanStash.App.Localization;

/// <summary>
/// Avalonia XAML 本地化标记扩展：使用 {l10n:Loc Key} 安全绑定任意双语资源键（兼容含点号与方括号的 .resw 键名）。
/// 每个唯一资源键仅驻留一个共享绑定源（内存上限严格受资源键总数约束，零泄漏且不会被 GC 提前回收），
/// 切换语言时即时刷新全部已渲染界面控件。
/// </summary>
public sealed class LocExtension : MarkupExtension
{
    public LocExtension()
    {
    }

    public LocExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding(nameof(LocalizedStringSource.Value))
        {
            Source = LocalizedStringSource.GetOrCreate(Key),
            Mode = BindingMode.OneWay,
        };

    private sealed class LocalizedStringSource : INotifyPropertyChanged
    {
        private static readonly PropertyChangedEventArgs ValueChangedArgs = new(nameof(Value));
        private static readonly ConcurrentDictionary<string, LocalizedStringSource> Cache = new(StringComparer.Ordinal);

        private readonly string _key;

        static LocalizedStringSource()
        {
            LocalizationService.Current.LanguageChanged += OnLanguageChanged;
        }

        private LocalizedStringSource(string key)
        {
            _key = key;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Value => LocalizationService.Current.GetString(_key);

        public static LocalizedStringSource GetOrCreate(string key) =>
            Cache.GetOrAdd(key ?? string.Empty, static k => new LocalizedStringSource(k));

        private void NotifyLanguageChanged() =>
            PropertyChanged?.Invoke(this, ValueChangedArgs);

        private static void OnLanguageChanged(object? sender, EventArgs e)
        {
            void Broadcast()
            {
                foreach (var source in Cache.Values)
                {
                    source.NotifyLanguageChanged();
                }
            }

            if (Dispatcher.UIThread.CheckAccess())
            {
                Broadcast();
            }
            else
            {
                Dispatcher.UIThread.Post(Broadcast);
            }
        }
    }
}
