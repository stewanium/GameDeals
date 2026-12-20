using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using GameDeals.Models;
using GameDeals.ViewModels;

namespace GameDeals.Views;

public partial class MainWindow : Window
{
    private CancellationTokenSource? _introCts;
    private CancellationTokenSource? _circleLoopCts;
    private CancellationTokenSource? _lineLoopCts;

    private readonly List<TextBlock> _loadingLetters = new();
    private bool _loadingWaveActive;
    private bool _allowCoverLoading;

    public MainWindow()
    {
        InitializeComponent();

        DealsRepeater.ElementPrepared += OnDealsRepeaterElementPrepared;
        // Убрана подписка на ElementClearing, чтобы не сбрасывать IsShown у видимых карточек
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _ = RunIntroAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        _introCts?.Cancel();
        _circleLoopCts?.Cancel();
        _lineLoopCts?.Cancel();
        base.OnClosed(e);
    }

    private void BuildBackgroundDots()
    {
        IntroDotsCanvas.Children.Clear();

        var width = IntroOverlay.Bounds.Width > 100 ? IntroOverlay.Bounds.Width : 1360;
        var height = IntroOverlay.Bounds.Height > 100 ? IntroOverlay.Bounds.Height : 880;

        const double stepX = 44.0;
        const double stepY = 32.0;

        var cols = (int)Math.Ceiling((width + 140.0) / stepX) + 2;
        var rows = (int)Math.Ceiling((height + 60.0) / stepY) + 1;

        for (var row = 0; row < rows; row++)
        {
            for (var col = -2; col < cols; col++)
            {
                var isEven = ((col + row) & 1) == 0;
                var size = isEven ? 2.2 : 1.5;
                var alpha = isEven ? (byte)0x26 : (byte)0x14;

                var dot = new Border
                {
                    Width = size,
                    Height = size,
                    CornerRadius = new CornerRadius(size / 2.0),
                    Background = new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255)),
                    IsHitTestVisible = false
                };

                Canvas.SetLeft(dot, col * stepX);
                Canvas.SetTop(dot, row * stepY);
                IntroDotsCanvas.Children.Add(dot);
            }
        }
    }

    private async Task RunIntroAsync()
    {
        _introCts?.Cancel();
        _introCts?.Dispose();
        var cts = new CancellationTokenSource();
        _introCts = cts;
        var ct = cts.Token;

        var vm = DataContext as MainViewModel;

        _allowCoverLoading = false;

        BuildBackgroundDots();
        _ = RunBackgroundDotsLoopAsync(ct);

        var loadingText = (vm?.Loc["Loading"] ?? "Загрузка") + "...";
        BuildLoadingLetters(loadingText);

        _circleLoopCts?.Cancel();
        _circleLoopCts?.Dispose();
        var circleCts = new CancellationTokenSource();
        _circleLoopCts = circleCts;
        _ = RunCircleCharacterLoopAsync(circleCts.Token);

        try
        {
            IntroOverlay.Opacity = 1;
            IntroOverlay.IsHitTestVisible = true;
            IntroOverlay.IsVisible = true;
            IntroOverlay.RenderTransform = TransformOperations.Parse("scale(1)");

            IntroStage1.Opacity = 1;
            IntroLoadingBlock.Opacity = 0;

            MainContent.Opacity = 0;
            MainContent.IsHitTestVisible = false;
            MainContent.RenderTransform = TransformOperations.Parse("scale(0.97) translateY(18px)");

            IntroFog1.Opacity = 0;
            IntroFog2.Opacity = 0;

            IntroLogoFadeHost.Opacity = 0;
            IntroHalo.Opacity = 0;
            IntroShine.Opacity = 0;

            IntroDivider.Width = 0;
            IntroDevText.Opacity = 0;
            IntroDevText.RenderTransform = TransformOperations.Parse("translateY(10px)");

            // Начальная пауза сокращена на 130 мс (150 -> 20)
            await Task.Delay(20, ct);

            IntroFog1.Opacity = 1;
            IntroFog2.Opacity = 0.92;

            IntroLogoFadeHost.Opacity = 1;
            IntroHalo.Opacity = 1;

            IntroLogoScaleHost.RenderTransform = TransformOperations.Parse("scale(1) translateY(0px)");

            // Пауза перед бликом сокращена на 870 мс (2900 -> 2030).
            await Task.Delay(2030, ct);

            await Task.Delay(180, ct);
            if (ct.IsCancellationRequested) return;

            IntroShine.Opacity = 1;
            IntroShine.RenderTransform = TransformOperations.Parse("translateX(-240px) rotate(22deg)");

            await AnimateShineAsync(ct);

            IntroShine.Opacity = 0;

            await Task.Delay(160, ct);
            if (ct.IsCancellationRequested) return;

            IntroDivider.Width = 170;
            IntroDevText.Opacity = 1;
            IntroDevText.RenderTransform = TransformOperations.Parse("translateY(0px)");

            // Экран с подписью разработчика держится 1.5 секунды
            await Task.Delay(1500, ct);

            IntroStage1.Opacity = 0;
            await Task.Delay(400, ct);

            _circleLoopCts?.Cancel();

            IntroLoadingBlock.Opacity = 1;
            _allowCoverLoading = true;

            _lineLoopCts?.Cancel();
            _lineLoopCts?.Dispose();
            var lineCts = new CancellationTokenSource();
            _lineLoopCts = lineCts;
            _ = RunLineCharacterLoopAsync(lineCts.Token);
            StartLoadingWave();

            Task preloadTask = vm is not null
                ? vm.PrepareInitialContentAsync(12, TimeSpan.FromSeconds(12), ct)
                : Task.CompletedTask;

            var minShow = Task.Delay(900, ct);
            await Task.WhenAll(preloadTask, minShow);

            MainContent.IsHitTestVisible = true;
            MainContent.Opacity = 1;
            MainContent.RenderTransform = TransformOperations.Parse("scale(1) translateY(0px)");

            IntroOverlay.Opacity = 0;
            IntroOverlay.RenderTransform = TransformOperations.Parse("scale(1.03)");

            await Task.Delay(850, ct);

            IntroOverlay.IsVisible = false;
            IntroOverlay.IsHitTestVisible = false;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cts.Cancel();
        }
    }

    private void BuildLoadingLetters(string text)
    {
        IntroLoadingLetters.Children.Clear();
        _loadingLetters.Clear();

        foreach (var ch in text)
        {
            if (ch == ' ')
            {
                IntroLoadingLetters.Children.Add(new Border { Width = 8, Height = 1, Background = Brushes.Transparent });
                continue;
            }

            var tb = new TextBlock
            {
                Text = ch.ToString(),
                FontSize = 20,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.Parse("#94A3B8")),
                Opacity = 0.55,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = TransformOperations.Parse("translateY(0px)")
            };

            _loadingLetters.Add(tb);
            IntroLoadingLetters.Children.Add(tb);
        }
    }

    private void StartLoadingWave()
    {
        if (_loadingWaveActive) return;
        _loadingWaveActive = true;
        _ = RunLoadingWaveLoopAsync();
    }

    private async Task RunBackgroundDotsLoopAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var t = sw.Elapsed.TotalSeconds;
                var shift = -((t * 14.0) % 88.0);
                IntroDotsCanvas.RenderTransform = TransformOperations.Parse(
                    $"translateX({shift.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px)");

                await Task.Delay(16, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunLoadingWaveLoopAsync()
    {
        var ct = _introCts?.Token ?? CancellationToken.None;
        var sw = Stopwatch.StartNew();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var t = sw.Elapsed.TotalSeconds;
                var count = _loadingLetters.Count;

                for (var i = 0; i < count; i++)
                {
                    var phase = t * 2.6 - i * 0.32;
                    var wave = Math.Max(0.0, Math.Sin(phase));
                    var intense = wave * wave;

                    var tb = _loadingLetters[i];
                    var gray = Color.Parse("#94A3B8");
                    var white = Color.Parse("#FFFFFF");
                    var k = (float)Math.Clamp(intense * 1.35, 0.0, 1.0);
                    var col = Color.FromRgb(
                        (byte)(gray.R + (white.R - gray.R) * k),
                        (byte)(gray.G + (white.G - gray.G) * k),
                        (byte)(gray.B + (white.B - gray.B) * k));

                    tb.Foreground = new SolidColorBrush(col);
                    tb.Opacity = 0.55 + 0.45 * intense;
                    var y = -5.0 * intense;
                    tb.RenderTransform = TransformOperations.Parse(
                        $"translateY({y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px)");
                }

                await Task.Delay(16, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Этап 1: едва заметное дыхание и лёгкое покачивание табличкой
    private async Task RunCircleCharacterLoopAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var t = sw.Elapsed.TotalSeconds;

                var breathe = Math.Sin(t * 1.5) * 0.25;
                IntroCharacter.RenderTransform = TransformOperations.Parse(
                    $"translateY({breathe.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px)");

                var armAngle = Math.Sin(t * 2.0) * 2.5;
                IntroSignArm.RenderTransform = TransformOperations.Parse(
                    $"rotate({armAngle.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}deg)");

                await Task.Delay(16, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Этап 2: едва заметный бег по линии и бегущая полосатая полоса
    private async Task RunLineCharacterLoopAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var t = sw.Elapsed.TotalSeconds;

                var bobY = -Math.Abs(Math.Sin(t * 6.0)) * 0.4;
                var lean = 2.5 + Math.Sin(t * 6.0) * 0.25;
                IntroRunCharacter.RenderTransform = TransformOperations.Parse(
                    $"translateY({bobY.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px) rotate({lean.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}deg)");

                var armAngle = -1.0 + 1.8 * Math.Sin(t * 4.0);
                IntroRunSignArm.RenderTransform = TransformOperations.Parse(
                    $"rotate({armAngle.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}deg)");

                // Шаг штрихов = 20 px, бесшовный бег по модулю 20
                var dashShift = -((t * 20.0) % 20.0);
                IntroRunLineDashes.RenderTransform = TransformOperations.Parse(
                    $"translateX({dashShift.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px)");

                await Task.Delay(16, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Блик стал медленнее (900 мс вместо 540)
    private async Task AnimateShineAsync(CancellationToken ct)
    {
        const int durationMs = 900;
        var sw = Stopwatch.StartNew();

        while (sw.ElapsedMilliseconds < durationMs && !ct.IsCancellationRequested)
        {
            var t = Math.Clamp((double)sw.ElapsedMilliseconds / durationMs, 0.0, 1.0);
            var eased = t * t * (3.0 - 2.0 * t);
            var x = -240.0 + 480.0 * eased;
            IntroShine.RenderTransform = TransformOperations.Parse(
                $"translateX({x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px) rotate(22deg)");
            await Task.Delay(16, ct);
        }

        if (!ct.IsCancellationRequested)
            IntroShine.RenderTransform = TransformOperations.Parse("translateX(240px) rotate(22deg)");
    }

    private void OnDealsRepeaterElementPrepared(object? sender, ItemsRepeaterElementPreparedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        if (e.Element?.DataContext is not DealItem deal) return;

        if (_allowCoverLoading)
        {
            vm.EnsureDealCoverLoaded(deal);
        }

        deal.IsShown = true;
    }

    // Убран OnDealsRepeaterElementClearing, чтобы не сбрасывать IsShown у карточек,
    // которые всё ещё могут быть видны (это приводило к пропаданию первой карточки).

    // Убран hover-запрос полных деталей — страница деталей удалена,
    // а appdetails-запрос на каждое наведение был лишним шумом.
    private void DealCardRoot_PointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is not Control root || root.DataContext is not DealItem deal)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (!root.IsPointerOver && DataContext is MainViewModel vm)
                vm.ResetDealPreview(deal);
        }, DispatcherPriority.Background);
    }

    private void GoodGameOverlay_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        vm.CloseDetails();
        e.Handled = true;
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        if (e.Key == Key.Escape)
        {
            if (vm.IsEpicModalOpen)
            {
                vm.CloseEpicModalCommand.Execute(null);
                e.Handled = true;
            }
            else if (vm.IsDetailsOpen)
            {
                vm.CloseDetails();
                e.Handled = true;
            }
        }
    }
}