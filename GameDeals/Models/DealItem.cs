using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GameDeals.Models;

public partial class ScreenshotThumbItem : ObservableObject
{
    public string? Url { get; set; }
    public string? FullUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBitmap))]
    private Bitmap? _bitmap;

    [ObservableProperty]
    private bool _isSelected;

    public bool HasBitmap => Bitmap is not null;
}

public partial class DealItem : ObservableObject
{
    private static readonly IBrush MetacriticGreen = new SolidColorBrush(Color.Parse("#22C55E"));
    private static readonly IBrush MetacriticYellow = new SolidColorBrush(Color.Parse("#EAB308"));
    private static readonly IBrush MetacriticOrange = new SolidColorBrush(Color.Parse("#F97316"));
    private static readonly IBrush MetacriticRed = new SolidColorBrush(Color.Parse("#EF4444"));
    private static readonly IBrush MetacriticGray = new SolidColorBrush(Color.Parse("#374151"));

    public string? SteamAppId { get; set; }
    public string? Title { get; set; }
    public string? StoreName { get; set; }
    public string PriceLabel { get; set; } = "";
    public string NormalPriceLabel { get; set; } = "";
    public bool HasNormalPrice => !string.IsNullOrWhiteSpace(NormalPriceLabel);

    public decimal NumericPrice { get; set; }
    public int DiscountPercent { get; set; }
    public bool IsFree { get; set; }
    public string? DealUrl { get; set; }
    public string? ImageUrl { get; set; }
    public string? FallbackImageUrl { get; set; }
    public string? HeaderImageUrl { get; set; }

    /// <summary>Защита от параллельных/повторных запусков загрузки обложки.</summary>
    public bool IsCoverLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    private string? _description = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMetacritic))]
    [NotifyPropertyChangedFor(nameof(MetacriticLabel))]
    [NotifyPropertyChangedFor(nameof(MetacriticBrush))]
    private int _metacriticScore;

    public List<string> ScreenshotThumbs { get; private set; } = new();
    public List<string> ScreenshotFulls { get; private set; } = new();
    public ObservableCollection<ScreenshotThumbItem> DetailThumbnails { get; } = new();

    public bool IsDetailsLoaded { get; set; }
    public SemaphoreSlim DetailsLock { get; } = new(1, 1);

    public void SetScreenshots(List<string>? thumbs, List<string>? fulls)
    {
        ScreenshotThumbs = thumbs ?? new List<string>();
        ScreenshotFulls = fulls ?? new List<string>();

        OnPropertyChanged(nameof(HasMultipleScreenshots));
        OnPropertyChanged(nameof(HasMultipleDetailScreenshots));
        OnPropertyChanged(nameof(HasScreenshots));
        OnPropertyChanged(nameof(DetailCounterLabel));
    }

    public string DiscountLabel => DiscountPercent > 0 ? $"-{DiscountPercent}%" : "";
    public bool HasDiscount => DiscountPercent > 0;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool HasMetacritic => MetacriticScore > 0;
    public string MetacriticLabel => MetacriticScore > 0 ? MetacriticScore.ToString() : "";

    public IBrush MetacriticBrush => MetacriticScore switch
    {
        >= 90 => MetacriticGreen,
        >= 75 => MetacriticYellow,
        >= 50 => MetacriticOrange,
        > 0 => MetacriticRed,
        _ => MetacriticGray
    };

    public bool HasMultipleScreenshots => ScreenshotThumbs.Count > 1 || ScreenshotFulls.Count > 1;
    public bool HasMultipleDetailScreenshots => ScreenshotFulls.Count > 1 || ScreenshotThumbs.Count > 1;
    public bool HasScreenshots => ScreenshotFulls.Count > 0 || ScreenshotThumbs.Count > 0;

    public bool HasReviewSummary => !string.IsNullOrWhiteSpace(ReviewSummary);
    public bool HasPriceHistorySummary => !string.IsNullOrWhiteSpace(PriceHistorySummary);
    public bool HasValueVerdict => !string.IsNullOrWhiteSpace(ValueVerdict);

    [ObservableProperty]
    private int _currentScreenshotIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailCounterLabel))]
    private int _currentDetailScreenshotIndex;

    public string DetailCounterLabel =>
        ScreenshotFulls.Count > 0
            ? $"{Math.Clamp(CurrentDetailScreenshotIndex + 1, 1, ScreenshotFulls.Count)} / {ScreenshotFulls.Count}"
            : "";

    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    private Bitmap? _cover;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCover))]
    [NotifyPropertyChangedFor(nameof(HasNoCover))]
    private Bitmap? _currentCardImage;

    [ObservableProperty]
    private Bitmap? _currentDetailImage;

    [ObservableProperty]
    private Bitmap? _previousDetailImage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewSummary))]
    private string? _reviewSummary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPriceHistorySummary))]
    private string? _priceHistorySummary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValueVerdict))]
    private string? _valueVerdict;

    [ObservableProperty]
    private IBrush? _valueVerdictBrush;

    private Bitmap? _ownedDetailBitmap;
    private Bitmap? _ownedPreviousDetailBitmap;

    public bool HasCover => CurrentCardImage is not null;
    public bool HasNoCover => CurrentCardImage is null;

    public void SetCover(Bitmap? bmp)
    {
        var prevCover = Cover;
        Cover = bmp;
        if (!ReferenceEquals(prevCover, bmp))
            prevCover?.Dispose();

        var prevCard = CurrentCardImage;
        CurrentCardImage = bmp;
        if (prevCard is not null &&
            !ReferenceEquals(prevCard, bmp) &&
            !ReferenceEquals(prevCard, prevCover))
            prevCard.Dispose();
    }

    public void SetCardImage(Bitmap? bmp)
    {
        var prev = CurrentCardImage;
        CurrentCardImage = bmp;
        if (prev is not null &&
            !ReferenceEquals(prev, bmp) &&
            !ReferenceEquals(prev, Cover))
            prev.Dispose();
    }

    public void ResetCardToCover()
    {
        CurrentScreenshotIndex = 0;
        SetCardImage(Cover);
    }

    public void SetDetailImage(Bitmap? bmp, bool owned, bool keepPrevious = false)
    {
        var oldCurr = CurrentDetailImage;
        var oldOwned = _ownedDetailBitmap;

        if (keepPrevious && oldCurr is not null && !ReferenceEquals(oldCurr, bmp))
        {
            var oldPrevOwned = _ownedPreviousDetailBitmap;
            PreviousDetailImage = oldCurr;
            _ownedPreviousDetailBitmap = oldOwned;

            if (oldPrevOwned is not null &&
                !ReferenceEquals(oldPrevOwned, oldCurr) &&
                !ReferenceEquals(oldPrevOwned, oldOwned))
            {
                oldPrevOwned.Dispose();
            }
        }
        else
        {
            PreviousDetailImage = null;

            if (_ownedPreviousDetailBitmap is not null)
            {
                _ownedPreviousDetailBitmap.Dispose();
                _ownedPreviousDetailBitmap = null;
            }

            if (oldOwned is not null && !ReferenceEquals(oldOwned, bmp))
                oldOwned.Dispose();
        }

        CurrentDetailImage = bmp;
        _ownedDetailBitmap = owned ? bmp : null;

        if (!keepPrevious &&
            oldCurr is not null &&
            !ReferenceEquals(oldCurr, bmp) &&
            !ReferenceEquals(oldCurr, oldOwned))
        {
            oldCurr.Dispose();
        }
    }

    public void ClearPreviousDetailImage()
    {
        PreviousDetailImage = null;

        var prevOwned = _ownedPreviousDetailBitmap;
        _ownedPreviousDetailBitmap = null;
        prevOwned?.Dispose();
    }

    public void UpdateSelectedThumb(int index)
    {
        for (var i = 0; i < DetailThumbnails.Count; i++)
            DetailThumbnails[i].IsSelected = i == index;
    }

    public void DisposeBitmaps()
    {
        SetCardImage(null);

        var c = Cover;
        Cover = null;
        c?.Dispose();

        var d = CurrentDetailImage;
        CurrentDetailImage = null;
        _ownedDetailBitmap = null;
        if (d is not null && !ReferenceEquals(d, c))
            d.Dispose();

        var p = PreviousDetailImage;
        PreviousDetailImage = null;
        var po = _ownedPreviousDetailBitmap;
        _ownedPreviousDetailBitmap = null;
        if (po is not null && !ReferenceEquals(po, d) && !ReferenceEquals(po, c))
            po.Dispose();
        if (p is not null && !ReferenceEquals(p, d) && !ReferenceEquals(p, c) && !ReferenceEquals(p, po))
            p.Dispose();

        foreach (var t in DetailThumbnails)
        {
            var tb = t.Bitmap;
            t.Bitmap = null;
            tb?.Dispose();
        }
        DetailThumbnails.Clear();
    }
}