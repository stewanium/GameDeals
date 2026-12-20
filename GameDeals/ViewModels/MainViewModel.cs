using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameDeals.Models;
using GameDeals.Services;

namespace GameDeals.ViewModels;

public partial class MainViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;
    private readonly ImageLoader _images;
    private readonly SteamFeaturedService _steam;
    private readonly EpicFreeGamesService _epic;
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _autoRefreshTimer;
    private readonly SemaphoreSlim _detailsGate = new(3, 3);

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _searchDebounceCts;
    private CancellationTokenSource? _goodGameCts;
    private bool _disposed;
    private bool _isSuppressing;

    public LocalizationService Loc => LocalizationService.Instance;

    public ObservableCollection<DealItem> Deals { get; } = new();
    public ObservableCollection<DealItem> FilteredDeals { get; } = new();
    public ObservableCollection<FreeGameItem> FreeGames { get; } = new();
    public ObservableCollection<RegionSettings> Regions { get; } = new();
    public ObservableCollection<StoreFilterOption> StoreFilters { get; } = new();
    public ObservableCollection<LanguageOption> Languages { get; } = new();
    public ObservableCollection<ThemeOption> Themes { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDealsTab))]
    [NotifyPropertyChangedFor(nameof(IsFreeTab))]
    [NotifyPropertyChangedFor(nameof(IsSettingsTab))]
    private string _currentTab = "deals";

    public bool IsDealsTab => CurrentTab == "deals";
    public bool IsFreeTab => CurrentTab == "free";
    public bool IsSettingsTab => CurrentTab == "settings";

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private RegionSettings? _selectedRegion;

    [ObservableProperty]
    private StoreFilterOption? _selectedStoreFilter;

    [ObservableProperty]
    private LanguageOption? _selectedLanguage;

    [ObservableProperty]
    private ThemeOption? _selectedTheme;

    [ObservableProperty]
    private bool _isLoadingDeals;

    [ObservableProperty]
    private bool _isLoadingFree;

    [ObservableProperty]
    private bool _hasNoDeals;

    [ObservableProperty]
    private bool _hasNoFreeGames;

    [ObservableProperty]
    private bool _isEpicModalOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    [ObservableProperty]
    private DealItem? _selectedDeal;

    [ObservableProperty]
    private bool _isDetailsOpen;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string DealsCountLabel =>
        Deals.Count > 0 ? string.Format(Loc["DealsCountFormat"], Deals.Count) : "";

    public MainViewModel()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 GameDeals/1.0");

        var cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GameDeals", "cache", "images");

        _images = new ImageLoader(_http, cacheDir);
        _steam = new SteamFeaturedService(_http);
        _epic = new EpicFreeGamesService(_http);
        _settings = new SettingsService();

        Loc.Language = _settings.Language == "en" ? "en" : "ru";

        Languages.Add(new LanguageOption { Code = "ru", DisplayName = "Русский" });
        Languages.Add(new LanguageOption { Code = "en", DisplayName = "English" });

        RebuildThemeOptions();

        _isSuppressing = true;
        RebuildLocalizedLists();
        SelectedLanguage = Languages.FirstOrDefault(l => l.Code == Loc.Language) ?? Languages[0];

        var themeCode = _settings.Theme == "light" ? "light" : "dark";
        SelectedTheme = Themes.FirstOrDefault(t => t.Code == themeCode) ?? Themes[0];
        ApplyTheme(themeCode);
        _isSuppressing = false;

        _autoRefreshTimer = new DispatcherTimer { Interval = AutoRefreshInterval };
        _autoRefreshTimer.Tick += OnAutoRefreshTick;
        _autoRefreshTimer.Start();

        _ = StartAsync();
    }

    private void RebuildThemeOptions()
    {
        Themes.Clear();
        Themes.Add(new ThemeOption { Code = "dark", DisplayName = Loc["Theme_Dark"] });
        Themes.Add(new ThemeOption { Code = "light", DisplayName = Loc["Theme_Light"] });
    }

    private static void ApplyTheme(string code)
    {
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant = code == "light" ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    private static RegionSettings CreateRegion(string code, string displayName)
    {
        return code switch
        {
            "RU" => new RegionSettings { Code = "RU", DisplayName = displayName, SteamCountryCode = "RU", SteamLanguage = "russian", EpicCountry = "RU", EpicLocale = "ru-RU" },
            "KZ" => new RegionSettings { Code = "KZ", DisplayName = displayName, SteamCountryCode = "KZ", SteamLanguage = "russian", EpicCountry = "KZ", EpicLocale = "ru-KZ" },
            "US" => new RegionSettings { Code = "US", DisplayName = displayName, SteamCountryCode = "US", SteamLanguage = "english", EpicCountry = "US", EpicLocale = "en-US" },
            "CA" => new RegionSettings { Code = "CA", DisplayName = displayName, SteamCountryCode = "CA", SteamLanguage = "english", EpicCountry = "CA", EpicLocale = "en-CA" },
            "DE" => new RegionSettings { Code = "DE", DisplayName = displayName, SteamCountryCode = "DE", SteamLanguage = "english", EpicCountry = "DE", EpicLocale = "de-DE" },
            "FR" => new RegionSettings { Code = "FR", DisplayName = displayName, SteamCountryCode = "FR", SteamLanguage = "english", EpicCountry = "FR", EpicLocale = "fr-FR" },
            "BR" => new RegionSettings { Code = "BR", DisplayName = displayName, SteamCountryCode = "BR", SteamLanguage = "english", EpicCountry = "BR", EpicLocale = "pt-BR" },
            "IN" => new RegionSettings { Code = "IN", DisplayName = displayName, SteamCountryCode = "IN", SteamLanguage = "english", EpicCountry = "IN", EpicLocale = "en-IN" },
            "CN" => new RegionSettings { Code = "CN", DisplayName = displayName, SteamCountryCode = "CN", SteamLanguage = "english", EpicCountry = "CN", EpicLocale = "zh-CN" },
            "JP" => new RegionSettings { Code = "JP", DisplayName = displayName, SteamCountryCode = "JP", SteamLanguage = "english", EpicCountry = "JP", EpicLocale = "ja-JP" },
            _ => new RegionSettings { Code = "RU", DisplayName = displayName, SteamCountryCode = "RU", SteamLanguage = "russian", EpicCountry = "RU", EpicLocale = "ru-RU" }
        };
    }

    private void RebuildLocalizedLists()
    {
        var regionCode = SelectedRegion?.Code ?? _settings.RegionCode;
        var filterId = SelectedStoreFilter?.Id ?? _settings.StoreFilterId;
        var themeCode = SelectedTheme?.Code ?? _settings.Theme;

        var wasSuppressing = _isSuppressing;
        _isSuppressing = true;
        try
        {
            Regions.Clear();
            foreach (var code in new[] { "RU", "KZ", "US", "CA", "DE", "FR", "BR", "IN", "CN", "JP" })
                Regions.Add(CreateRegion(code, Loc[$"Region_{code}"]));

            StoreFilters.Clear();
            StoreFilters.Add(new StoreFilterOption("all", Loc["AllStores"]));
            StoreFilters.Add(new StoreFilterOption("steam", Loc["Steam"]));
            StoreFilters.Add(new StoreFilterOption("epic", Loc["EpicGamesStore"]));

            RebuildThemeOptions();

            SelectedRegion = Regions.FirstOrDefault(r => r.Code == regionCode) ?? Regions[0];
            SelectedStoreFilter = StoreFilters.FirstOrDefault(f => f.Id == filterId) ?? StoreFilters[0];
            SelectedTheme = Themes.FirstOrDefault(t => t.Code == themeCode) ?? Themes[0];
        }
        finally
        {
            _isSuppressing = wasSuppressing;
        }
    }

    private async Task StartAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _isSuppressing = true;
            try
            {
                SelectedRegion = Regions.FirstOrDefault(r => r.Code == _settings.RegionCode) ?? Regions[0];
                var fid = _settings.StoreFilterId == "epic" ? "all" : _settings.StoreFilterId;
                SelectedStoreFilter = StoreFilters.FirstOrDefault(f => f.Id == fid) ?? StoreFilters[0];
            }
            finally { _isSuppressing = false; }
        });

        RestartAutoRefreshTimer();

        if (CurrentTab == "deals") _ = LoadDealsAsync();
    }

    public async Task PrepareInitialContentAsync(int targetCovers, TimeSpan timeout, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            while (!ct.IsCancellationRequested && sw.Elapsed < timeout)
            {
                if (!IsLoadingDeals && (Deals.Count > 0 || HasError || HasNoDeals))
                    break;
                if (Deals.Count >= targetCovers && !IsLoadingDeals)
                    break;
                await Task.Delay(50, ct);
            }

            var items = (FilteredDeals.Count > 0 ? FilteredDeals : Deals)
                .Take(targetCovers)
                .ToList();

            if (items.Count == 0) return;

            foreach (var d in items)
                EnsureDealCoverLoaded(d);

            await Task.Delay(30, ct);

            while (!ct.IsCancellationRequested && sw.Elapsed < timeout)
            {
                if (items.All(d => !d.IsCoverLoading))
                    break;
                await Task.Delay(40, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private void OnAutoRefreshTick(object? sender, EventArgs e)
    {
        if (_disposed) return;
        if (IsLoadingDeals || IsLoadingFree) return;
        if (CurrentTab == "deals") _ = LoadDealsAsync(true);
    }

    private void RestartAutoRefreshTimer()
    {
        if (_disposed) return;
        _autoRefreshTimer.Stop();
        _autoRefreshTimer.Start();
    }

    partial void OnCurrentTabChanged(string value)
    {
        if (_disposed || _isSuppressing) return;
        RestartAutoRefreshTimer();
        if (value == "deals") _ = LoadDealsAsync();
    }

    partial void OnSearchQueryChanged(string value)
    {
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;
        _ = DebouncedFilterAsync(cts);
    }

    private async Task DebouncedFilterAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(200, cts.Token);
            if (cts.IsCancellationRequested || _disposed) return;
            await Dispatcher.UIThread.InvokeAsync(ApplyDealFilter);
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    partial void OnSelectedStoreFilterChanged(StoreFilterOption? value)
    {
        if (_disposed || _isSuppressing || value is null) return;

        if (value.Id == "epic")
        {
            _isSuppressing = true;
            try
            {
                SelectedStoreFilter = StoreFilters.FirstOrDefault(f => f.Id == "all") ?? StoreFilters[0];
            }
            finally { _isSuppressing = false; }

            IsEpicModalOpen = true;
            return;
        }

        _settings.StoreFilterId = value.Id;
        if (CurrentTab == "deals")
        {
            RestartAutoRefreshTimer();
            _ = LoadDealsAsync();
        }
    }

    partial void OnSelectedRegionChanged(RegionSettings? value)
    {
        if (_disposed || _isSuppressing || value is null) return;
        _settings.RegionCode = value.Code;
        RestartAutoRefreshTimer();
        if (CurrentTab == "deals") _ = LoadDealsAsync();
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (_disposed || _isSuppressing || value is null) return;
        if (Loc.Language == value.Code) return;

        Loc.Language = value.Code;
        _settings.Language = value.Code;

        RebuildLocalizedLists();
        OnPropertyChanged(nameof(DealsCountLabel));
    }

    partial void OnSelectedThemeChanged(ThemeOption? value)
    {
        if (_disposed || _isSuppressing || value is null) return;
        if (_settings.Theme == value.Code) return;

        _settings.Theme = value.Code;
        ApplyTheme(value.Code);
    }

    private async Task LoadDealsAsync(bool forceRefresh = false)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;

        IsLoadingDeals = true;
        HasNoDeals = false;
        ErrorMessage = null;
        OnPropertyChanged(nameof(DealsCountLabel));

        try
        {
            var region = SelectedRegion;
            var filter = SelectedStoreFilter?.Id ?? "all";
            if (region is null) return;

            if (filter == "epic")
                return;

            ClearDealsWithCovers();

            void HandleLoadedDeal(DealItem d)
            {
                if (_disposed || ct.IsCancellationRequested) return;

                Dispatcher.UIThread.Post(() =>
                {
                    if (_disposed || ct.IsCancellationRequested) return;

                    Deals.Add(d);

                    var q = SearchQuery?.Trim() ?? "";
                    if (string.IsNullOrEmpty(q) ||
                        (d.Title?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
                    {
                        FilteredDeals.Add(d);
                    }

                    HasNoDeals = false;
                    OnPropertyChanged(nameof(DealsCountLabel));
                });
            }

            try
            {
                await _steam.GetDealsAsync(region, forceRefresh, ct, HandleLoadedDeal);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { ErrorMessage = $"Steam: {ex.Message}"; }

            ct.ThrowIfCancellationRequested();

            await Dispatcher.UIThread.InvokeAsync(ApplyDealFilter);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ErrorMessage = $"Steam: {ex.Message}"; }
        finally
        {
            IsLoadingDeals = false;
            HasNoDeals = !HasError && FilteredDeals.Count == 0;
            OnPropertyChanged(nameof(DealsCountLabel));
        }
    }

    public void EnsureDealCoverLoaded(DealItem deal)
    {
        if (_disposed || deal is null) return;
        if (deal.Cover is not null || deal.IsCoverLoading) return;
        _ = LoadDealCoverAsync(deal, CancellationToken.None);
    }

    private async Task LoadDealCoverAsync(DealItem deal, CancellationToken ct)
    {
        if (deal.IsCoverLoading || deal.Cover is not null) return;
        if (string.IsNullOrWhiteSpace(deal.ImageUrl)) return;

        deal.IsCoverLoading = true;
        try
        {
            if (_disposed || ct.IsCancellationRequested) return;

            var candidates = new List<string>();

            void Add(string? u)
            {
                if (!string.IsNullOrWhiteSpace(u) && !candidates.Contains(u!))
                    candidates.Add(u!);
            }

            Add(deal.ImageUrl);
            if (!string.IsNullOrWhiteSpace(deal.SteamAppId))
            {
                Add(deal.HeaderImageUrl);
                Add($"https://cdn.akamai.steamstatic.com/steam/apps/{deal.SteamAppId}/capsule_616x353.jpg");
                Add($"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{deal.SteamAppId}/header.jpg");
                Add($"https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{deal.SteamAppId}/capsule_616x353.jpg");
                Add($"https://cdn.akamai.steamstatic.com/steam/apps/{deal.SteamAppId}/header.jpg");
                Add($"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{deal.SteamAppId}/header.jpg");
                Add($"https://cdn.cloudflare.steamstatic.com/steam/apps/{deal.SteamAppId}/capsule_616x353.jpg");
            }

            if (!string.IsNullOrWhiteSpace(deal.FallbackImageUrl))
            {
                Add(deal.FallbackImageUrl);
                Add(deal.FallbackImageUrl!.Replace("capsule_sm_120.jpg", "header.jpg"));
                Add(deal.FallbackImageUrl!.Replace("capsule_sm_120.jpg", "capsule_616x353.jpg"));
            }

            byte[]? bytes = null;
            foreach (var url in candidates)
            {
                if (ct.IsCancellationRequested || _disposed) return;
                bytes = await _images.LoadBytesAsync(url, ct);
                if (bytes is not null && bytes.Length > 0)
                    break;
            }

            if (bytes is null) return;

            var bmp = await _images.DecodeBitmapAsync(bytes, 600, ct);
            if (bmp is null) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || _disposed)
                {
                    bmp.Dispose();
                    return;
                }

                deal.SetCover(bmp);
            }, DispatcherPriority.Background);
        }
        catch (OperationCanceledException) { }
        catch { }
        finally
        {
            deal.IsCoverLoading = false;
        }
    }

    public void EnsureDealDetailsInBackground(DealItem deal)
    {
        if (_disposed || deal.IsDetailsLoaded) return;
        _ = LoadDealDetailsInBackgroundAsync(deal);
    }

    private async Task LoadDealDetailsInBackgroundAsync(DealItem deal)
    {
        try
        {
            await _detailsGate.WaitAsync();
        }
        catch
        {
            return;
        }

        try
        {
            if (_disposed || deal.IsDetailsLoaded) return;
            var region = SelectedRegion;
            if (region is null) return;

            await _steam.LoadFullDetailsAsync(deal, region, CancellationToken.None);
        }
        catch { }
        finally
        {
            _detailsGate.Release();
        }
    }

    [RelayCommand]
    public async Task NextScreenshotAsync(DealItem? deal)
    {
        if (deal is null) return;
        var list = deal.ScreenshotThumbs.Count > 0 ? deal.ScreenshotThumbs : deal.ScreenshotFulls;
        if (list.Count <= 1) return;

        deal.CurrentScreenshotIndex = (deal.CurrentScreenshotIndex + 1) % list.Count;
        var url = list[deal.CurrentScreenshotIndex];

        try
        {
            var bytes = await _images.LoadBytesAsync(url);
            if (bytes is null || _disposed) return;

            var bmp = await _images.DecodeBitmapAsync(bytes, 600);
            if (bmp is null) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_disposed) { bmp.Dispose(); return; }
                deal.SetCardImage(bmp);
            });
        }
        catch { }
    }

    [RelayCommand]
    public async Task PrevScreenshotAsync(DealItem? deal)
    {
        if (deal is null) return;
        var list = deal.ScreenshotThumbs.Count > 0 ? deal.ScreenshotThumbs : deal.ScreenshotFulls;
        if (list.Count <= 1) return;

        deal.CurrentScreenshotIndex = (deal.CurrentScreenshotIndex - 1 + list.Count) % list.Count;
        var url = list[deal.CurrentScreenshotIndex];

        try
        {
            var bytes = await _images.LoadBytesAsync(url);
            if (bytes is null || _disposed) return;

            var bmp = await _images.DecodeBitmapAsync(bytes, 600);
            if (bmp is null) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_disposed) { bmp.Dispose(); return; }
                deal.SetCardImage(bmp);
            });
        }
        catch { }
    }

    public void ResetDealPreview(DealItem? deal)
    {
        deal?.ResetCardToCover();
    }

    private void ClearDealsWithCovers()
    {
        foreach (var d in Deals)
            d.DisposeBitmaps();

        Deals.Clear();
        FilteredDeals.Clear();
    }

    private void ApplyDealFilter()
    {
        if (_disposed) return;

        var q = SearchQuery?.Trim() ?? "";

        List<DealItem> target;
        if (string.IsNullOrEmpty(q))
            target = Deals.ToList();
        else
            target = Deals.Where(d => d.Title?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false).ToList();

        for (var i = FilteredDeals.Count - 1; i >= 0; i--)
        {
            if (!target.Contains(FilteredDeals[i]))
                FilteredDeals.RemoveAt(i);
        }

        for (var i = 0; i < target.Count; i++)
        {
            var item = target[i];
            var cur = FilteredDeals.IndexOf(item);
            if (cur == -1)
                FilteredDeals.Insert(i, item);
            else if (cur != i)
                FilteredDeals.Move(cur, i);
        }

        HasNoDeals = !IsLoadingDeals && !HasError && FilteredDeals.Count == 0;
    }

    [RelayCommand]
    public void SelectDeals() => CurrentTab = "deals";

    [RelayCommand]
    public void SelectFree()
    {
        IsEpicModalOpen = true;
    }

    [RelayCommand]
    public void SelectSettings()
    {
        CurrentTab = "settings";
        IsDetailsOpen = false;
    }

    [RelayCommand]
    public void CloseEpicModal() => IsEpicModalOpen = false;

    [RelayCommand]
    public void Refresh()
    {
        RestartAutoRefreshTimer();
        if (CurrentTab == "deals") _ = LoadDealsAsync(true);
    }

    [RelayCommand]
    public void OpenDetails(DealItem? deal)
    {
        if (deal is null) return;

        _goodGameCts?.Cancel();
        _goodGameCts?.Dispose();
        var cts = new CancellationTokenSource();
        _goodGameCts = cts;

        SelectedDeal = deal;
        IsDetailsOpen = true;

        OpenUrl(deal.DealUrl);

        _ = CloseGoodGameOverlayAsync(cts.Token);
    }

    private async Task CloseGoodGameOverlayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(3000, ct);
            if (ct.IsCancellationRequested || _disposed) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                IsDetailsOpen = false;
                SelectedDeal = null;
            });
        }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    public void CloseDetails()
    {
        _goodGameCts?.Cancel();
        _goodGameCts?.Dispose();
        _goodGameCts = null;

        IsDetailsOpen = false;
        SelectedDeal = null;
    }

    public void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = $"/c start \"\" \"{url}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                }
                else if (OperatingSystem.IsLinux())
                {
                    Process.Start("xdg-open", url);
                }
                else if (OperatingSystem.IsMacOS())
                {
                    Process.Start("open", url);
                }
            }
            catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _autoRefreshTimer.Stop();
        _autoRefreshTimer.Tick -= OnAutoRefreshTick;

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        _goodGameCts?.Cancel();
        _goodGameCts?.Dispose();

        ClearDealsWithCovers();

        _detailsGate.Dispose();
        _images.Dispose();
        _http.Dispose();
    }
}

public class StoreFilterOption
{
    public string Id { get; }
    public string Name { get; }

    public StoreFilterOption(string id, string name)
    {
        Id = id;
        Name = name;
    }

    public override string ToString() => Name;
}

public class LanguageOption
{
    public string Code { get; set; } = "";
    public string DisplayName { get; set; } = "";

    public override string ToString() => DisplayName;
}

public class ThemeOption
{
    public string Code { get; set; } = "";
    public string DisplayName { get; set; } = "";

    public override string ToString() => DisplayName;
}