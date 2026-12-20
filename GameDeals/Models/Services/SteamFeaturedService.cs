using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GameDeals.Models;

namespace GameDeals.Services;

public sealed class SteamFeaturedService
{
    private readonly HttpClient _http;

    public SteamFeaturedService(HttpClient http) => _http = http;

    public async Task<List<DealItem>> GetDealsAsync(
        RegionSettings region,
        bool forceRefresh,
        CancellationToken ct = default,
        Action<DealItem>? onDealLoaded = null)
    {
        var result = new List<DealItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        const int pageSize = 100;
        const int maxPages = 4;

        for (var page = 0; page < maxPages; page++)
        {
            ct.ThrowIfCancellationRequested();

            var start = page * pageSize;
            var url = $"https://store.steampowered.com/search/results/?query&start={start}&count={pageSize}&specials=1&infinite=1&cc={region.SteamCountryCode}&l={region.SteamLanguage}";

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/javascript, */*; q=0.01");
                req.Headers.TryAddWithoutValidation("Referer", "https://store.steampowered.com/search/?specials=1");

                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) break;

                var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json)) break;

                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("results_html", out var htmlProp)) break;

                var html = htmlProp.GetString();
                if (string.IsNullOrWhiteSpace(html)) break;

                var items = ParseSteamSearchHtml(html, region);
                if (items.Count == 0) break;

                foreach (var item in items)
                {
                    var key = item.SteamAppId ?? item.Title ?? Guid.NewGuid().ToString();
                    if (!seen.Add(key)) continue;

                    result.Add(item);
                    onDealLoaded?.Invoke(item);
                }

                if (items.Count < pageSize) break;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                break;
            }
        }

        if (result.Count == 0)
        {
            var fallback = await GetSpecialsFallbackAsync(region, ct).ConfigureAwait(false);
            foreach (var d in fallback)
            {
                var key = d.SteamAppId ?? d.Title ?? Guid.NewGuid().ToString();
                if (seen.Add(key))
                {
                    result.Add(d);
                    onDealLoaded?.Invoke(d);
                }
            }
        }

        return result;
    }

    private static List<DealItem> ParseSteamSearchHtml(string html, RegionSettings region)
    {
        var list = new List<DealItem>();

        var rowRegex = new Regex(
            @"(?<opentag><a[^>]*?data-ds-appid=""(?<appid>\d+)""[^>]*?>)(?<body>.*?)</a>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        var titleRegex = new Regex(
            @"<span[^>]*class=""[^""]*title[^""]*""[^>]*>(?<title>.*?)</span>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        var discountRegex = new Regex(
            @"-(?<pct>\d+)\s*%",
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        var finalDivRegex = new Regex(
            @"<div[^>]*class=""[^""]*discount_final_price[^""]*""[^>]*>(?<p>.*?)</div>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        var origDivRegex = new Regex(
            @"<div[^>]*class=""[^""]*discount_original_price[^""]*""[^>]*>(?<p>.*?)</div>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        var strikeRegex = new Regex(
            @"<strike[^>]*>(?<p>.*?)</strike>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        var imgRegex = new Regex(
            @"<img[^>]*src=""(?<src>[^""]+)""",
            RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        foreach (Match m in rowRegex.Matches(html))
        {
            try
            {
                var openTag = m.Groups["opentag"].Value;
                var appId = m.Groups["appid"].Value;
                var body = m.Groups["body"].Value;

                var titleMatch = titleRegex.Match(body);
                if (!titleMatch.Success) continue;
                var title = CleanHtmlText(titleMatch.Groups["title"].Value);
                if (string.IsNullOrWhiteSpace(title)) continue;

                var discountMatch = discountRegex.Match(body);
                if (!discountMatch.Success) continue;
                if (!int.TryParse(discountMatch.Groups["pct"].Value, out var discount) || discount <= 0)
                    continue;

                var origPrice = "";
                var origDivMatch = origDivRegex.Match(body);
                if (origDivMatch.Success)
                {
                    origPrice = CleanHtmlText(origDivMatch.Groups["p"].Value);
                }
                else
                {
                    var strikeMatch = strikeRegex.Match(body);
                    if (strikeMatch.Success)
                        origPrice = CleanHtmlText(strikeMatch.Groups["p"].Value);
                }

                var finalPrice = "";
                var finalDivMatch = finalDivRegex.Match(body);
                if (finalDivMatch.Success)
                    finalPrice = CleanHtmlText(finalDivMatch.Groups["p"].Value);

                if (!string.IsNullOrWhiteSpace(finalPrice) && finalPrice.Contains('%'))
                    finalPrice = "";

                if (string.IsNullOrWhiteSpace(finalPrice))
                {
                    var attrMatch = Regex.Match(openTag, @"data-price-final=""(?<cents>\d+)""", RegexOptions.IgnoreCase);
                    if (attrMatch.Success && long.TryParse(attrMatch.Groups["cents"].Value, out var cents) && cents > 0)
                    {
                        finalPrice = FormatCentsWithRegionCurrency(cents, region);
                    }
                }

                if (string.IsNullOrWhiteSpace(finalPrice))
                    continue;

                var fallbackImg = "";
                var imgMatch = imgRegex.Match(body);
                if (imgMatch.Success)
                {
                    fallbackImg = WebUtility.HtmlDecode(imgMatch.Groups["src"].Value);
                    if (!fallbackImg.StartsWith("http"))
                        fallbackImg = "";
                }

                var imgUrl = $"https://cdn.akamai.steamstatic.com/steam/apps/{appId}/capsule_616x353.jpg";

                list.Add(new DealItem
                {
                    SteamAppId = appId,
                    Title = title,
                    StoreName = "Steam",
                    PriceLabel = finalPrice,
                    NormalPriceLabel = origPrice,
                    NumericPrice = ExtractNumericPrice(finalPrice),
                    DiscountPercent = discount,
                    DealUrl = $"https://store.steampowered.com/app/{appId}/?cc={region.SteamCountryCode}",
                    ImageUrl = imgUrl,
                    FallbackImageUrl = fallbackImg
                });
            }
            catch { }
        }

        return list;
    }

    private static string FormatCentsWithRegionCurrency(long cents, RegionSettings region)
    {
        var value = cents / 100m;
        var sym = region.SteamCountryCode.ToUpperInvariant() switch
        {
            "RU" or "KZ" or "BY" => "₽",
            "US" or "CA" or "AU" or "NZ" or "SG" => "$",
            "GB" => "£",
            "JP" or "CN" => "¥",
            "BR" => "R$",
            "IN" => "₹",
            _ => "€"
        };

        return $"{value:0.00} {sym}";
    }

    private static string CleanHtmlText(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var decoded = WebUtility.HtmlDecode(html);
        var noTags = Regex.Replace(decoded, @"<[^>]+>", " ");
        noTags = Regex.Replace(noTags, @"\s+", " ");
        return noTags.Trim();
    }

    private static decimal ExtractNumericPrice(string formatted)
    {
        if (string.IsNullOrWhiteSpace(formatted)) return 0m;

        var sb = new System.Text.StringBuilder();
        foreach (var ch in formatted)
        {
            if (char.IsDigit(ch) || ch == ',' || ch == '.')
                sb.Append(ch);
            else if (sb.Length > 0)
                break;
        }

        var s = sb.ToString().Replace(',', '.');
        return decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0m;
    }

    private async Task<List<DealItem>> GetSpecialsFallbackAsync(RegionSettings region, CancellationToken ct)
    {
        var result = new List<DealItem>();

        try
        {
            var url = $"https://store.steampowered.com/api/featuredcategories?cc={region.SteamCountryCode}&l={region.SteamLanguage}";
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return result;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            if (!doc.RootElement.TryGetProperty("specials", out var specials)) return result;
            if (!specials.TryGetProperty("items", out var items)) return result;
            if (items.ValueKind != JsonValueKind.Array) return result;

            var candidates = new List<(int AppId, string Name)>();
            foreach (var el in items.EnumerateArray())
            {
                if (!el.TryGetProperty("id", out var idProp) || !idProp.TryGetInt32(out var id)) continue;
                var name = el.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(name)) continue;
                candidates.Add((id, name));
            }

            var sem = new SemaphoreSlim(6, 6);
            var tasks = candidates.Take(40).Select(async c =>
            {
                try { await sem.WaitAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return (DealItem?)null; }

                try { return await GetAppDetailsDealAsync(c.AppId, c.Name, region, ct).ConfigureAwait(false); }
                finally { sem.Release(); }
            }).ToList();

            var deals = await Task.WhenAll(tasks).ConfigureAwait(false);
            foreach (var d in deals)
                if (d is not null) result.Add(d);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
        }

        return result;
    }

    private async Task<DealItem?> GetAppDetailsDealAsync(int appId, string fallbackName, RegionSettings region, CancellationToken ct)
    {
        try
        {
            var url = $"https://store.steampowered.com/api/appdetails?appids={appId}&cc={region.SteamCountryCode}&l={region.SteamLanguage}";
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            if (!doc.RootElement.TryGetProperty(appId.ToString(), out var entry)) return null;
            if (!entry.TryGetProperty("success", out var success) || !success.GetBoolean()) return null;
            if (!entry.TryGetProperty("data", out var data)) return null;

            var title = data.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : fallbackName;
            if (string.IsNullOrWhiteSpace(title)) title = fallbackName;

            if (!data.TryGetProperty("price_overview", out var price) || price.ValueKind != JsonValueKind.Object)
                return null;

            var finalFormatted = price.TryGetProperty("final_formatted", out var ff) ? ff.GetString() : null;
            var initialFormatted = price.TryGetProperty("initial_formatted", out var inf) ? inf.GetString() : null;
            var discount = price.TryGetProperty("discount_percent", out var dp) && dp.TryGetInt32(out var dpv) ? dpv : 0;
            var finalCents = price.TryGetProperty("final", out var f) && f.TryGetInt32(out var fv) ? fv : 0;

            if (string.IsNullOrWhiteSpace(finalFormatted) || discount <= 0) return null;

            var headerImage = data.TryGetProperty("header_image", out var hi) ? hi.GetString() : null;

            return new DealItem
            {
                SteamAppId = appId.ToString(),
                Title = title!,
                StoreName = "Steam",
                PriceLabel = finalFormatted!,
                NormalPriceLabel = initialFormatted ?? "",
                NumericPrice = finalCents / 100m,
                DiscountPercent = discount,
                DealUrl = $"https://store.steampowered.com/app/{appId}/?cc={region.SteamCountryCode}",
                ImageUrl = $"https://cdn.akamai.steamstatic.com/steam/apps/{appId}/capsule_616x353.jpg",
                HeaderImageUrl = headerImage
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<bool> LoadFullDetailsAsync(DealItem deal, RegionSettings region, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(deal.SteamAppId)) return false;
        if (deal.IsDetailsLoaded) return true;

        try
        {
            var url = $"https://store.steampowered.com/api/appdetails?appids={deal.SteamAppId}&cc={region.SteamCountryCode}&l={region.SteamLanguage}";
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return false;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (!doc.RootElement.TryGetProperty(deal.SteamAppId, out var entry)) return false;
            if (!entry.TryGetProperty("success", out var success) || !success.GetBoolean()) return false;
            if (!entry.TryGetProperty("data", out var data)) return false;

            var headerImage = data.TryGetProperty("header_image", out var hi) ? hi.GetString() : null;
            if (string.IsNullOrWhiteSpace(headerImage) &&
                data.TryGetProperty("capsule_image", out var ci))
            {
                headerImage = ci.GetString();
            }
            if (!string.IsNullOrWhiteSpace(headerImage))
                deal.HeaderImageUrl = headerImage;

            var description = data.TryGetProperty("short_description", out var desc) ? desc.GetString() : "";
            deal.Description = description ?? "";

            var metacritic = 0;
            if (data.TryGetProperty("metacritic", out var meta) &&
                meta.TryGetProperty("score", out var score) &&
                score.TryGetInt32(out var scoreVal))
            {
                metacritic = scoreVal;
            }
            deal.MetacriticScore = metacritic;

            var thumbs = new List<string>();
            var fulls = new List<string>();

            if (data.TryGetProperty("screenshots", out var ss) && ss.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in ss.EnumerateArray())
                {
                    var thumb = s.TryGetProperty("path_thumbnail", out var pt) ? pt.GetString() : null;
                    var full = s.TryGetProperty("path_full", out var pf) ? pf.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(thumb)) thumbs.Add(thumb!);
                    if (!string.IsNullOrWhiteSpace(full)) fulls.Add(full!);
                }
            }

            deal.SetScreenshots(thumbs, fulls);
            deal.IsDetailsLoaded = true;

            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}