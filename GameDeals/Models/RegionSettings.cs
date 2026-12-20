namespace GameDeals.Models;

public class RegionSettings
{
    public string Code { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string SteamCountryCode { get; set; } = "";
    public string SteamLanguage { get; set; } = "english";
    public string EpicCountry { get; set; } = "";
    public string EpicLocale { get; set; } = "en-US";

    public override string ToString() => DisplayName;
}