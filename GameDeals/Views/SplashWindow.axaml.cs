using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Transformation;

namespace GameDeals.Views;

public partial class SplashWindow : Window
{
    private bool _completed;

    public event Action? Completed;

    public SplashWindow()
    {
        InitializeComponent();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _ = RunSplashAsync();
    }

    private async Task RunSplashAsync()
    {
        await Task.Delay(100);

        Fog1.Opacity = 1;
        Fog2.Opacity = 1;
        Fog3.Opacity = 1;
        LogoGlow.Opacity = 1;

        SplashLogo.Opacity = 1;
        SplashLogo.RenderTransform = TransformOperations.Parse("scale(1) translateY(0px)");

        await Task.Delay(550);
        LogoTitle.Opacity = 1;

        await Task.Delay(550);
        SplashShine.RenderTransform = TransformOperations.Parse("translateX(180px) rotate(25deg)");

        await Task.Delay(550);
        SplashDevText.Opacity = 1;
        SplashDevText.RenderTransform = TransformOperations.Parse("translateY(0px)");

        await Task.Delay(1150);
        SplashRoot.Opacity = 0;

        await Task.Delay(460);
        Complete();
    }

    private void Complete()
    {
        if (_completed) return;
        _completed = true;
        Completed?.Invoke();
    }
}