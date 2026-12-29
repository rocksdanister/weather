using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace Drizzle.UI.Avalonia.UserControls;

public partial class VolumeControl : UserControl
{
    public static readonly StyledProperty<int> VolumeProperty =
        AvaloniaProperty.Register<VolumeControl, int>(nameof(Volume), 0, defaultBindingMode: BindingMode.TwoWay);

    public int Volume
    {
        get => GetValue(VolumeProperty);
        set => SetValue(VolumeProperty, value);
    }

    public VolumeControl()
    {
        InitializeComponent();
        UpdateAnimation();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == VolumeProperty)
            UpdateAnimation();
    }

    // Same as UWP: loop while playing, stopped on the first frame at 0.
    // Lottie 11.1 has no public Stop/Seek (and draws nothing with RepeatCount 0), so a single frame copy is shown instead.
    private void UpdateAnimation()
    {
        if (WaveAnimation is null || WaveStill is null)
            return;

        var isPlaying = Volume > 0;
        WaveAnimation.IsVisible = isPlaying;
        WaveStill.IsVisible = !isPlaying;
    }

    private void Wave_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Volume = 0;
    }
}
