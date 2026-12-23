using System.Globalization;

namespace MoneyManagement.Core;

internal sealed record CurrencyInfo(string Code, string Symbol, int FractionDigits, bool UsesSuffix = false)
{
    public decimal Scale => FractionDigits == 0 ? 1m : 100m;
    public string Label => Symbol == Code ? Code : $"{Symbol} · {Code}";
    public bool SupportsAmountShortcuts => Code is "VND" or "JPY" or "KRW";
}

internal enum AmountUnit { Units, Thousands = 3, Millions = 6 }

internal static class Money
{
    private const decimal MaximumAmount = 999_999_999_999m;
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static IReadOnlyList<CurrencyInfo> SupportedCurrencies { get; } =
    [
        new("VND", "₫", 0, UsesSuffix: true),
        new("USD", "$", 2),
        new("JPY", "¥", 0),
        new("KRW", "₩", 0),
        new("TWD", "NT$", 2),
        new("CNY", "CN¥", 2),
        new("AUD", "$", 2),
        new("CAD", "$", 2),
        new("SGD", "$", 2),
        new("GBP", "£", 2),
        new("EUR", "€", 2)
    ];

    public static CurrencyInfo GetCurrency(string code) =>
        SupportedCurrencies.FirstOrDefault(currency => currency.Code == code)
        ?? new CurrencyInfo(code, code, 2, UsesSuffix: true);

    public static string Format(decimal value, string currency, CultureInfo? culture = null)
    {
        var info = GetCurrency(currency);
        var formatCulture = culture ?? Vietnamese;
        var number = Math.Abs(value).ToString($"N{info.FractionDigits}", formatCulture);
        return WithCurrency(value, number, info, formatCulture);
    }

    public static string Input(decimal value, string currency, CultureInfo? culture = null) =>
        value.ToString(GetCurrency(currency).FractionDigits == 0 ? "0" : "0.##", culture ?? Vietnamese);

    public static (decimal Value, AmountUnit Unit) ShortAmount(decimal value, CurrencyInfo currency)
    {
        if (!currency.SupportsAmountShortcuts)
            return (value, AmountUnit.Units);

        var absolute = Math.Abs(value);
        if (absolute >= 1_000_000m && value % 10_000m == 0)
            return (value / 1_000_000m, AmountUnit.Millions);
        if (absolute >= 1_000m && value % 10m == 0)
            return (value / 1_000m, AmountUnit.Thousands);
        return (value, AmountUnit.Units);
    }

    public static string UnitSuffix(AmountUnit unit, CultureInfo culture) => unit switch
    {
        AmountUnit.Thousands => "k",
        AmountUnit.Millions => culture.TwoLetterISOLanguageName == "vi" ? "tr" : "m",
        _ => ""
    };

    public static string FormatShort(decimal value, string currency, CultureInfo culture)
    {
        var info = GetCurrency(currency);
        var (number, unit) = ShortAmount(value, info);
        return unit == AmountUnit.Units ? Format(value, currency, culture) : WithCurrency(value,
            Math.Abs(number).ToString("0.##", culture) + UnitSuffix(unit, culture), info, culture);
    }

    public static bool TryParse(string? input, string currency, out decimal amount, bool allowZero = false)
    {
        amount = 0;
        var value = input?.Trim() ?? "";
        var info = GetCurrency(currency);
        var (unit, suffixLength) = value switch
        {
            _ when value.EndsWith("tr", StringComparison.OrdinalIgnoreCase) => (AmountUnit.Millions, 2),
            _ when value.EndsWith("m", StringComparison.OrdinalIgnoreCase) => (AmountUnit.Millions, 1),
            _ when value.EndsWith("k", StringComparison.OrdinalIgnoreCase) => (AmountUnit.Thousands, 1),
            _ => (AmountUnit.Units, 0)
        };
        if (unit != AmountUnit.Units && !info.SupportsAmountShortcuts)
            return false;

        value = value[..(value.Length - suffixLength)].TrimEnd();
        var pieces = value.Split([',', '.']);
        // The shortcut shifts the decimal point before checking the currency's precision.
        var maxDecimals = info.FractionDigits + (int)unit;
        if (pieces.Length > 2 || pieces.Any(piece => piece.Length == 0 || !piece.All(char.IsAsciiDigit)) ||
            (pieces.Length == 2 && pieces[1].Length > maxDecimals))
            return false;

        var multiplier = unit switch
        {
            AmountUnit.Thousands => 1_000m,
            AmountUnit.Millions => 1_000_000m,
            _ => 1m
        };
        if (!decimal.TryParse(string.Join(".", pieces), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number) || number > MaximumAmount / multiplier ||
            (number == 0 && !allowZero))
            return false;

        amount = number * multiplier;
        return true;
    }

    private static string WithCurrency(decimal value, string number, CurrencyInfo currency, CultureInfo culture)
    {
        var sign = value < 0 ? culture.NumberFormat.NegativeSign : "";
        return sign + (currency.UsesSuffix ? $"{number} {currency.Symbol}" : $"{currency.Symbol}{number}");
    }
}
