namespace MoneyManagement.Core;

internal sealed record SpendingProfile(string? AgeBand, string? Province)
{
    public static SpendingProfile Empty { get; } = new(null, null);

    public bool IsValid() => (AgeBand is null || SpendingProfileChoices.AgeBands.Contains(AgeBand)) &&
        (Province is null || SpendingProfileChoices.Provinces.Contains(Province));
}

internal static class SpendingProfileChoices
{
    public static IReadOnlyList<string> AgeBands { get; } =
        ["under_18", "18_24", "25_34", "35_44", "45_54", "55_64", "65_plus"];

    public static IReadOnlyList<string> Provinces { get; } =
    [
        "An Giang", "Bắc Ninh", "Cà Mau", "Cần Thơ", "Cao Bằng", "Đà Nẵng", "Đắk Lắk", "Điện Biên",
        "Đồng Nai", "Đồng Tháp", "Gia Lai", "Hà Nội", "Hà Tĩnh", "Hải Phòng", "Hồ Chí Minh", "Huế",
        "Hưng Yên", "Khánh Hòa", "Lai Châu", "Lâm Đồng", "Lạng Sơn", "Lào Cai", "Nghệ An", "Ninh Bình",
        "Phú Thọ", "Quảng Ngãi", "Quảng Ninh", "Quảng Trị", "Sơn La", "Tây Ninh", "Thái Nguyên", "Thanh Hóa",
        "Tuyên Quang", "Vĩnh Long"
    ];
}
