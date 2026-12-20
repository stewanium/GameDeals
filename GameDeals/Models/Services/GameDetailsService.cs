using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;

namespace GameDeals.Services;

public sealed class GameDetailsService
{
    private readonly HttpClient _http;

    private static readonly Color GreenColor = Color.Parse("#22C55E");
    private static readonly Color YellowColor = Color.Parse("#EAB308");
    private static readonly Color OrangeColor = Color.Parse("#F97316");
    private static readonly Color RedColor = Color.Parse("#EF4444");
    private static readonly Color GrayColor = Color.Parse("#8A919E");

    public GameDetailsService(HttpClient http) => _http = http;

    public async Task<string> GetReviewSummaryAsync(string appId, CancellationToken ct = default)
    {
        var urls = new[]
        {
            $"https://store.steampowered.com/appreviews/{appId}?json=1&cursor=*&language=all&filter=all&review_type=all&purchase_type=all&num_per_page=0",
            $"https://store.steampowered.com/appreviews/{appId}?json=1&cursor=*&language=english&filter=all&review_type=all&purchase_type=all&num_per_page=0"
        };

        foreach (var url in urls)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("Accept", "application/json");
                req.Headers.TryAddWithoutValidation("Referer", "https://store.steampowered.com/");

                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode) continue;

                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

                if (!doc.RootElement.TryGetProperty("query_summary", out var summary))
                    continue;

                var desc = summary.TryGetProperty("review_score_desc", out var d) ? d.GetString() : "";
                var positive = summary.TryGetProperty("total_positive", out var p) && p.TryGetInt32(out var pv) ? pv : 0;
                var negative = summary.TryGetProperty("total_negative", out var n) && n.TryGetInt32(out var nv) ? nv : 0;
                var total = positive + negative;

                if (total == 0) return "Отзывов пока нет";

                var percent = (int)Math.Round(100.0 * positive / total);
                var descRu = string.IsNullOrWhiteSpace(desc) ? "Обзоры Steam" : desc;
                return $"{descRu} — {percent}% положительных ({total:N0} отзывов)";
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
        }

        return "Не удалось получить отзывы Steam";
    }

    public async Task<(string Summary, string Verdict, Color Color)> GetPriceHistoryAsync(
        string appId,
        decimal currentPrice,
        int discountPercent,
        bool isFree,
        CancellationToken ct = default)
    {
        decimal? historicalMinUsd = null;
        DateTime? historicalDate = null;

        try
        {
            var lookupUrl = $"https://www.cheapshark.com/api/1.0/games?steamAppID={appId}";
            using var lookupResp = await _http.GetAsync(lookupUrl, ct);

            string? cheapSharkGameId = null;

            if (lookupResp.IsSuccessStatusCode)
            {
                await using var lookupStream = await lookupResp.Content.ReadAsStreamAsync(ct);
                using var lookupDoc = await JsonDocument.ParseAsync(lookupStream, cancellationToken: ct);

                if (lookupDoc.RootElement.ValueKind == JsonValueKind.Array &&
                    lookupDoc.RootElement.GetArrayLength() > 0)
                {
                    var first = lookupDoc.RootElement[0];
                    if (first.TryGetProperty("gameID", out var gidProp))
                        cheapSharkGameId = gidProp.GetString();
                }
            }

            if (!string.IsNullOrWhiteSpace(cheapSharkGameId))
            {
                var detailsUrl = $"https://www.cheapshark.com/api/1.0/games?id={cheapSharkGameId}";
                using var detailsResp = await _http.GetAsync(detailsUrl, ct);

                if (detailsResp.IsSuccessStatusCode)
                {
                    await using var detailsStream = await detailsResp.Content.ReadAsStreamAsync(ct);
                    using var detailsDoc = await JsonDocument.ParseAsync(detailsStream, cancellationToken: ct);

                    if (detailsDoc.RootElement.TryGetProperty("cheapestPriceEver", out var cheap) &&
                        cheap.TryGetProperty("price", out var priceProp))
                    {
                        var priceStr = priceProp.ValueKind == JsonValueKind.String
                            ? priceProp.GetString()
                            : priceProp.GetRawText();

                        if (decimal.TryParse(priceStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                            historicalMinUsd = val;

                        if (cheap.TryGetProperty("date", out var dateProp) &&
                            dateProp.TryGetInt64(out var unix) &&
                            unix > 0)
                        {
                            historicalDate = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
        }

        string summary;
        if (historicalMinUsd is not null)
        {
            var dateStr = historicalDate is not null ? historicalDate.Value.ToString("dd.MM.yyyy") : "";
            summary = $"Исторический минимум по данным CheapShark: ${historicalMinUsd.Value:0.00} {(dateStr.Length > 0 ? $"({dateStr})" : "")}. Текущая цена в Steam указана в валюте выбранного региона.";
        }
        else
        {
            summary = "Публичная история цен для этой игры недоступна. Оценка выгоды основана на текущей скидке и статусе бесплатной раздачи.";
        }

        string verdict;
        Color color;

        if (isFree || currentPrice <= 0m)
        {
            verdict = "Бесплатно — забирайте сейчас!";
            color = GreenColor;
        }
        else if (historicalMinUsd is <= 0m)
        {
            verdict = "Игра уже была бесплатной ранее — есть шанс снова получить её даром.";
            color = GreenColor;
        }
        else if (discountPercent >= 75)
        {
            verdict = $"Отличная цена — скидка {discountPercent}%. Вряд ли будет существенно дешевле.";
            color = GreenColor;
        }
        else if (discountPercent >= 50)
        {
            verdict = $"Хорошая цена — скидка {discountPercent}%. Ниже может быть только на крупной распродаже.";
            color = YellowColor;
        }
        else if (discountPercent >= 25)
        {
            verdict = $"Средняя скидка ({discountPercent}%). Возможно, стоит подождать распродажи.";
            color = OrangeColor;
        }
        else if (discountPercent > 0)
        {
            verdict = $"Небольшая скидка ({discountPercent}%). Выгоднее подождать снижения.";
            color = RedColor;
        }
        else
        {
            verdict = "Полная цена — покупать сейчас невыгодно.";
            color = GrayColor;
        }

        return (summary, verdict, color);
    }
}