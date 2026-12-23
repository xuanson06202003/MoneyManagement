using System.Globalization;
using System.Resources;

namespace MoneyManagement.Core;

internal enum AppLanguage { Vietnamese = 0, English = 1, Korean = 2, Japanese = 3, ChineseSimplified = 4 }

internal sealed class LocalizedText(string cultureName)
{
    private static readonly ResourceManager Strings =
        new("MoneyManagement.Resources.Strings.AppStrings", typeof(LocalizedText).Assembly);
    private static readonly LocalizedText Vietnamese = new("vi-VN");
    private static readonly LocalizedText English = new("en-AU");
    private static readonly LocalizedText Korean = new("ko-KR");
    private static readonly LocalizedText Japanese = new("ja-JP");
    private static readonly LocalizedText ChineseSimplified = new("zh-CN");

    public static LocalizedText For(AppLanguage language) => language switch
    {
        AppLanguage.English => English,
        AppLanguage.Korean => Korean,
        AppLanguage.Japanese => Japanese,
        AppLanguage.ChineseSimplified => ChineseSimplified,
        _ => Vietnamese
    };

    public CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(cultureName);
    public string DatePattern => Culture.Name is "vi-VN" or "en-AU" ? "dd/MM/yyyy" : Culture.DateTimeFormat.ShortDatePattern;

    public string this[string key] => Strings.GetString(key, Culture)
        ?? throw new InvalidOperationException($"Missing localization resource: {key}");

    public string Format(string key, params object[] values) => string.Format(Culture, this[key], values);
    public string Upper(string key) => this[key].ToUpper(Culture);
    public string Date(DateOnly value) => value.ToString(DatePattern, Culture);
}
