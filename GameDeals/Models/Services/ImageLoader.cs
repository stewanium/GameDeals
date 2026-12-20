using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace GameDeals.Services;

public sealed class ImageLoader : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _cacheDir;
    private readonly SemaphoreSlim _netGate = new(6, 6);
    private readonly SemaphoreSlim _decodeGate = new(4, 4);

    public ImageLoader(HttpClient http, string cacheDir)
    {
        _http = http;
        _cacheDir = cacheDir;
        Directory.CreateDirectory(_cacheDir);
    }

    /// <summary>Скачивает байты (с лимитом параллельных сетевых запросов). Безопасно для фоновых потоков.</summary>
    public async Task<byte[]?> LoadBytesAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        var path = CachePath(url);
        if (File.Exists(path))
        {
            try { return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false); }
            catch { }
        }

        try
        {
            await _netGate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }

        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length == 0) return null;

            try { await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false); } catch { }
            return bytes;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
        finally
        {
            _netGate.Release();
        }
    }

    /// <summary>
    /// Декодирует картинку в фоновом потоке (с лимитом параллельных декодирований)
    /// и уменьшает её до decodeWidth по ширине — экономит и CPU, и память.
    /// </summary>
    public async Task<Bitmap?> DecodeBitmapAsync(byte[] bytes, int decodeWidth, CancellationToken ct = default)
    {
        if (bytes is null || bytes.Length == 0) return null;

        await _decodeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            try
            {
                return await Task.Run(() =>
                {
                    using var ms = new MemoryStream(bytes, writable: false);
                    return decodeWidth > 0
                        ? Bitmap.DecodeToWidth(ms, decodeWidth)
                        : new Bitmap(ms);
                }, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Fallback: если по какой-то причине фоновое декодирование не сработало — декодируем в UI-потоке
                try
                {
                    return await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        using var ms = new MemoryStream(bytes, writable: false);
                        return decodeWidth > 0
                            ? Bitmap.DecodeToWidth(ms, decodeWidth)
                            : new Bitmap(ms);
                    });
                }
                catch
                {
                    return null;
                }
            }
        }
        finally
        {
            _decodeGate.Release();
        }
    }

    private string CachePath(string url)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        return Path.Combine(_cacheDir, Convert.ToHexString(hash).ToLowerInvariant() + ".bin");
    }

    public void Dispose()
    {
        _netGate.Dispose();
        _decodeGate.Dispose();
    }
}