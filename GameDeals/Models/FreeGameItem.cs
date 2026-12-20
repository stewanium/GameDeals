using System;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GameDeals.Models;

public partial class FreeGameItem : ObservableObject
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? ImageUrl { get; set; }
    public string? StoreUrl { get; set; }
    public DateTime? EndDate { get; set; }
    public bool IsNow { get; set; }

    public string EndLabel
    {
        get
        {
            if (EndDate is null) return "";
            var days = (int)Math.Ceiling((EndDate.Value - DateTime.UtcNow).TotalDays);
            if (days <= 0) return "скоро закончится";
            if (days == 1) return "до завтра";
            return $"ещё {days} дн.";
        }
    }

    public string StatusLabel => IsNow ? "Забрать сейчас" : "Скоро";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCover))]
    [NotifyPropertyChangedFor(nameof(HasNoCover))]
    private Bitmap? _cover;

    [ObservableProperty]
    private bool _isShown;

    public bool HasCover => Cover is not null;
    public bool HasNoCover => Cover is null;

    public void SetCover(Bitmap? bmp)
    {
        var prev = Cover;
        Cover = bmp;
        if (!ReferenceEquals(prev, bmp)) prev?.Dispose();
    }
}