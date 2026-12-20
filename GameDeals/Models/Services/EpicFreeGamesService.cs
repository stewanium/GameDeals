using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameDeals.Models;

namespace GameDeals.Services;

public sealed class EpicFreeGamesService
{
    private readonly HttpClient _http;

    public EpicFreeGamesService(HttpClient http) => _http = http;

    public async Task<List<DealItem>> GetDealsAsync(RegionSettings region, CancellationToken ct = default)
    {
        var result = new List<DealItem>();

        var query = """
        query searchStoreQuery(
          $allowCountries: String,
          $category: String,
          $count: Int,
          $country: String!,
          $locale: String,
          $onSale: Boolean
        ) {
          Catalog {
            searchStore(
              allowCountries: $allowCountries,
              category: $category,
              count: $count,
              country: $country,
              locale: $locale,
              onSale: $onSale
            ) {
              elements {
                title
                productSlug
                urlSlug
                keyImages {
                  type
                  url
                }
                price {
                  totalPrice {
                    discountPrice
                    originalPrice
                    currencyCode
                    fmtPrice(locale: $locale) {
                      originalPrice
                      discountPrice
                    }
                  }
                }
              }
            }
          }
        }
        """;

        var payload = JsonSerializer.Serialize(new
        {
            query,
            variables = new
            {
                allowCountries = region.EpicCountry,
                category = "games",
                count = 40,
                country = region.EpicCountry,
                locale = region.EpicLocale,
                onSale = true
            }
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://store.epicgames.com/graphql");
        req.Headers.TryAddWithoutValidation("Origin", "https://store.epicgames.com");
        req.Headers.TryAddWithoutValidation("Referer", "https://store.epicgames.com/");
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (doc.RootElement.TryGetProperty("errors", out var errors) &&
            errors.ValueKind == JsonValueKind.Array &&
            errors.GetArrayLength() > 0)
        {
            var msg = errors[0].TryGetProperty("message", out var m) ? m.GetString() : "GraphQL error";
            throw new InvalidOperationException($"Epic GraphQL: {msg}");
        }

        if (!doc.RootElement.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("Catalog", out var catalog) ||
            !catalog.TryGetProperty("searchStore", out var searchStore) ||
            !searchStore.TryGetProperty("elements", out var elements) ||
            elements.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var el in elements.EnumerateArray())
        {
            try
            {
                var title = el.TryGetProperty("title", out var t) ? t.GetString() : null;
                if (string.IsNullOrWhiteSpace(title)) continue;

                if (!el.TryGetProperty("price", out var price) || price.ValueKind != JsonValueKind.Object)
                    continue;

                JsonElement total;
                if (price.TryGetProperty("totalPrice", out var tp) && tp.ValueKind == JsonValueKind.Object)
                    total = tp;
                else
                    total = price;

                decimal discountPrice = 0, originalPrice = 0;
                bool hasDiscountNum = TryGetDecimal(total, "discountPrice", out discountPrice);
                bool hasOriginalNum = TryGetDecimal(total, "originalPrice", out originalPrice);

                string? fmtDiscount = null;
                string? fmtOriginal = null;
                if (total.TryGetProperty("fmtPrice", out var fmt) && fmt.ValueKind == JsonValueKind.Object)
                {
                    if (fmt.TryGetProperty("discountPrice", out var fd) && fd.ValueKind == JsonValueKind.String)
                        fmtDiscount = fd.GetString();
                    if (fmt.TryGetProperty("originalPrice", out var fo) && fo.ValueKind == JsonValueKind.String)
                        fmtOriginal = fo.GetString();
                }

                if (hasOriginalNum && hasDiscountNum)
                {
                    if (originalPrice <= 0m || discountPrice >= originalPrice)
                        continue;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(fmtDiscount) ||
                        string.Equals(fmtDiscount, fmtOriginal, StringComparison.Ordinal))
                        continue;
                }

                int discountPercent;
                if (hasOriginalNum && hasDiscountNum && originalPrice > 0m)
                    discountPercent = (int)Math.Round((1.0 - (double)(discountPrice / originalPrice)) * 100.0);
                else
                    discountPercent = EstimateDiscountFromStrings(fmtDiscount, fmtOriginal);

                if (discountPercent <= 0) discountPercent = 1;

                string? priceLabel = !string.IsNullOrWhiteSpace(fmtDiscount) ? fmtDiscount : null;
                string? normalLabel = !string.IsNullOrWhiteSpace(fmtOriginal) ? fmtOriginal : null;

                var currencyCode = total.TryGetProperty("currencyCode", out var cc) ? cc.GetString() : null;

                if (string.IsNullOrWhiteSpace(priceLabel) && hasDiscountNum)
                    priceLabel = FormatMoney(discountPrice, currencyCode);

                if (string.IsNullOrWhiteSpace(normalLabel) && hasOriginalNum)
                    normalLabel = FormatMoney(originalPrice, currencyCode);

                if (string.IsNullOrWhiteSpace(priceLabel))
                    continue;

                var imageUrl = FindImage(el);

                var slug = el.TryGetProperty("productSlug", out var ps) ? ps.GetString() : null;
                if (string.IsNullOrWhiteSpace(slug) && el.TryGetProperty("urlSlug", out var us))
                    slug = us.GetString();

                string storeUrl = "";
                if (!string.IsNullOrWhiteSpace(slug))
                {
                    var clean = slug.Split('/')[0];
                    storeUrl = $"https://store.epicgames.com/{region.EpicLocale}/p/{clean}";
                }

                result.Add(new DealItem
                {
                    Title = title,
                    StoreName = "Epic Games Store",
                    PriceLabel = priceLabel!,
                    NormalPriceLabel = normalLabel ?? "",
                    DiscountPercent = discountPercent,
                    DealUrl = storeUrl,
                    ImageUrl = imageUrl
                });
            }
            catch { }
        }

        return result;
    }

    public async Task<List<FreeGameItem>> GetCurrentFreeAsync(RegionSettings region, CancellationToken ct = default)
    {
        var url = $"https://store-site-backend-static.ak.epicgames.com/freeGamesPromotions?locale={region.EpicLocale}&country={region.EpicCountry}&allowCountries={region.EpicCountry}";

        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        var result = new List<FreeGameItem>();

        if (!doc.RootElement.TryGetProperty("data", out var data)) return result;
        if (!data.TryGetProperty("Catalog", out var catalog)) return result;
        if (!catalog.TryGetProperty("searchStore", out var searchStore)) return result;
        if (!searchStore.TryGetProperty("elements", out var elements)) return result;

        foreach (var el in elements.EnumerateArray())
        {
            try
            {
                var title = el.TryGetProperty("title", out var t) ? t.GetString() : null;
                if (string.IsNullOrWhiteSpace(title)) continue;

                var description = el.TryGetProperty("description", out var d) ? d.GetString() : "";

                decimal discountPrice = -1;
                if (el.TryGetProperty("price", out var price) &&
                    price.ValueKind == JsonValueKind.Object &&
                    price.TryGetProperty("totalPrice", out var total) &&
                    total.ValueKind == JsonValueKind.Object)
                {
                    if (TryGetDecimal(total, "discountPrice", out var dp))
                        discountPrice = dp;
                }

                DateTime? endDate = null;
                var isNow = false;

                if (el.TryGetProperty("promotions", out var promos) && promos.ValueKind == JsonValueKind.Object)
                {
                    if (TryGetOfferDate(promos, "promotionalOffers", out var end))
                    {
                        isNow = true;
                        endDate = end;
                    }
                }

                if (!isNow) continue;
                if (discountPrice > 0) continue;

                var imageUrl = FindImage(el);
                if (string.IsNullOrWhiteSpace(imageUrl)) continue;

                var slug = el.TryGetProperty("productSlug", out var ps) ? ps.GetString() : null;
                if (string.IsNullOrWhiteSpace(slug) && el.TryGetProperty("urlSlug", out var us))
                    slug = us.GetString();

                string storeUrl = "";
                if (!string.IsNullOrWhiteSpace(slug))
                {
                    var clean = slug.Split('/')[0];
                    storeUrl = $"https://store.epicgames.com/{region.EpicLocale}/p/{clean}";
                }

                result.Add(new FreeGameItem
                {
                    Title = title,
                    Description = description ?? "",
                    ImageUrl = imageUrl,
                    StoreUrl = storeUrl,
                    EndDate = endDate,
                    IsNow = true
                });
            }
            catch { }
        }

        return result;
    }

    private static bool TryGetDecimal(JsonElement obj, string prop, out decimal value)
    {
        value = 0m;
        if (!obj.TryGetProperty(prop, out var el)) return false;

        switch (el.ValueKind)
        {
            case JsonValueKind.Number:
                if (el.TryGetDecimal(out value)) return true;
                if (el.TryGetDouble(out var d)) { value = (decimal)d; return true; }
                return false;
            case JsonValueKind.String:
                var s = el.GetString();
                if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out value))
                    return true;
                return false;
            default:
                return false;
        }
    }

    private static int EstimateDiscountFromStrings(string? discount, string? original)
    {
        if (string.IsNullOrWhiteSpace(discount) || string.IsNullOrWhiteSpace(original))
            return 0;

        var d = ExtractFirstNumber(discount);
        var o = ExtractFirstNumber(original);
        if (d <= 0m || o <= 0m || d >= o) return 0;

        return (int)Math.Round((1.0 - (double)(d / o)) * 100.0);
    }

    private static decimal ExtractFirstNumber(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (char.IsDigit(ch) || ch == ',' || ch == '.')
                sb.Append(ch);
            else if (sb.Length > 0)
                break;
        }
        var str = sb.ToString().Replace(',', '.');
        return decimal.TryParse(str, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0m;
    }

    private static string FormatMoney(decimal value, string? currencyCode)
    {
        var code = currencyCode?.ToUpperInvariant() ?? "";
        var sym = code switch
        {
            "RUB" => "₽",
            "USD" => "$",
            "EUR" => "€",
            "GBP" => "£",
            "JPY" => "¥",
            "CNY" => "¥",
            "BRL" => "R$",
            "INR" => "₹",
            "KZT" => "₸",
            _ => ""
        };

        if (code is not ("JPY" or "KRW"))
            value /= 100m;

        return $"{value:0.00} {sym}".Trim();
    }

    private static bool TryGetOfferDate(JsonElement promotions, string key, out DateTime? endDate)
    {
        endDate = null;
        if (!promotions.TryGetProperty(key, out var arr)) return false;
        if (arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0) return false;

        var outer = arr[0];
        if (!outer.TryGetProperty("promotionalOffers", out var inner)) return false;
        if (inner.ValueKind != JsonValueKind.Array || inner.GetArrayLength() == 0) return false;

        var offer = inner[0];
        if (offer.TryGetProperty("endDate", out var ed) && ed.GetString() is { Length: > 0 } s &&
            DateTime.TryParse(s, null, DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            endDate = parsed;
        }

        return true;
    }

    private static string? FindImage(JsonElement el)
    {
        if (!el.TryGetProperty("keyImages", out var imgs)) return null;
        if (imgs.ValueKind != JsonValueKind.Array) return null;

        string? fallback = null;
        foreach (var img in imgs.EnumerateArray())
        {
            var type = img.TryGetProperty("type", out var t) ? t.GetString() : null;
            var url = img.TryGetProperty("url", out var u) ? u.GetString() : null;
            if (string.IsNullOrWhiteSpace(url)) continue;

            if (type is "OfferImageWide" or "Thumbnail" or "DieselStoreFrontWide") return url;
            fallback ??= url;
        }

        return fallback;
    }
}