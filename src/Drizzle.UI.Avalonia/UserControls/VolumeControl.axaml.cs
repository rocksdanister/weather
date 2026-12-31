using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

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

    private bool? isAnimationPlaying;

    public VolumeControl()
    {
        InitializeComponent();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        // Lottie (re)loads the file and auto starts in its own OnLoaded, apply our state after that.
        isAnimationPlaying = null;
        Dispatcher.UIThread.Post(UpdateAnimation);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == VolumeProperty)
            UpdateAnimation();
    }

    // Same as UWP: loop while playing, stopped at 0.
    private void UpdateAnimation()
    {
        if (!IsLoaded)
            return;

        var isPlaying = Volume > 0;
        // Only on change, Start() restarts from the beginning (slider drag would keep restarting it).
        if (isAnimationPlaying == isPlaying)
            return;
        isAnimationPlaying = isPlaying;

        if (isPlaying)
        {
            WaveAnimation.Start();
        }
        else
        {
            // Stopped Lottie shows the last frame, for Waves.json that is the same as the first (all bars at rest).
            // Stop() alone does not redraw, the seek forces one.
            WaveAnimation.Stop();
            WaveAnimation.SeekToProgress(0);
        }
    }

    private void Wave_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Volume = 0;
    }
}
