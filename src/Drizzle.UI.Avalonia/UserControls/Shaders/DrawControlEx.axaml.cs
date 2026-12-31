using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Drizzle.Models.Enums;
using Drizzle.Models.Shaders;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Drizzle.UI.Avalonia.UserControls.Shaders;

/// <summary>
/// DrawControl with shader switch transition effect.
/// </summary>
public partial class DrawControlEx : UserControl
{
    public ShaderModel? Shader
    {
        get => GetValue(ShaderProperty);
        set => SetValue(ShaderProperty, value);
    }

    public static readonly StyledProperty<ShaderModel?> ShaderProperty =
        AvaloniaProperty.Register<DrawControlEx, ShaderModel?>(nameof(Shader), null);

    public ShaderModel? Shader1
    {
        get => GetValue(Shader1Property);
        private set => SetValue(Shader1Property, value);
    }

    public static readonly StyledProperty<ShaderModel?> Shader1Property =
        AvaloniaProperty.Register<DrawControlEx, ShaderModel?>(nameof(Shader1), null);

    public ShaderModel? Shader2
    {
        get => GetValue(Shader2Property);
        private set => SetValue(Shader2Property, value);
    }

    public static readonly StyledProperty<ShaderModel?> Shader2Property =
        AvaloniaProperty.Register<DrawControlEx, ShaderModel?>(nameof(Shader2), null);

    public bool IsPaused
    {
        get => GetValue(IsPausedProperty);
        set => SetValue(IsPausedProperty, value);
    }

    public static readonly StyledProperty<bool> IsPausedProperty =
        AvaloniaProperty.Register<DrawControlEx, bool>(nameof(IsPaused), false);

    public bool IsPausedShader1
    {
        get => GetValue(IsPausedShader1Property);
        private set => SetValue(IsPausedShader1Property, value);
    }

    public static readonly StyledProperty<bool> IsPausedShader1Property =
        AvaloniaProperty.Register<DrawControlEx, bool>(nameof(IsPausedShader1), false);

    public bool IsPausedShader2
    {
        get => GetValue(IsPausedShader2Property);
        private set => SetValue(IsPausedShader2Property, value);
    }

    public static readonly StyledProperty<bool> IsPausedShader2Property =
        AvaloniaProperty.Register<DrawControlEx, bool>(nameof(IsPausedShader2), false);

    public bool IsVisibleShader1
    {
        get => GetValue(IsVisibleShader1Property);
        private set => SetValue(IsVisibleShader1Property, value);
    }

    public static readonly StyledProperty<bool> IsVisibleShader1Property =
        AvaloniaProperty.Register<DrawControlEx, bool>(nameof(IsVisibleShader1), true);

    public bool IsVisibleShader2
    {
        get => GetValue(IsVisibleShader2Property);
        private set => SetValue(IsVisibleShader2Property, value);
    }

    public static readonly StyledProperty<bool> IsVisibleShader2Property =
        AvaloniaProperty.Register<DrawControlEx, bool>(nameof(IsVisibleShader2), false);

    public ShaderQuality Quality
    {
        get => GetValue(QualityProperty);
        set => SetValue(QualityProperty, value);
    }

    public static readonly StyledProperty<ShaderQuality> QualityProperty =
        AvaloniaProperty.Register<DrawControlEx, ShaderQuality>(nameof(Quality), ShaderQuality.optimized);

    public double TargetFrameRate
    {
        get => GetValue(TargetFrameRateProperty);
        set => SetValue(TargetFrameRateProperty, value);
    }

    public static readonly StyledProperty<double> TargetFrameRateProperty =
        AvaloniaProperty.Register<DrawControlEx, double>(nameof(TargetFrameRate), 60d);

    public bool IsPerformanceMetricVisible
    {
        get => GetValue(IsPerformanceMetricVisibleProperty);
        set => SetValue(IsPerformanceMetricVisibleProperty, value);
    }

    public static readonly StyledProperty<bool> IsPerformanceMetricVisibleProperty =
        AvaloniaProperty.Register<DrawControlEx, bool>(nameof(IsPerformanceMetricVisible), false);

    public double ResolutionScale1
    {
        get => GetValue(ResolutionScale1Property);
        private set => SetValue(ResolutionScale1Property, value);
    }

    public static readonly StyledProperty<double> ResolutionScale1Property =
        AvaloniaProperty.Register<DrawControlEx, double>(nameof(ResolutionScale1), 1d);

    public double ResolutionScale2
    {
        get => GetValue(ResolutionScale2Property);
        private set => SetValue(ResolutionScale2Property, value);
    }

    public static readonly StyledProperty<double> ResolutionScale2Property =
        AvaloniaProperty.Register<DrawControlEx, double>(nameof(ResolutionScale2), 1d);

    public double MaxResolutionScale1
    {
        get => GetValue(MaxResolutionScale1Property);
        private set => SetValue(MaxResolutionScale1Property, value);
    }

    public static readonly StyledProperty<double> MaxResolutionScale1Property =
        AvaloniaProperty.Register<DrawControlEx, double>(nameof(MaxResolutionScale1), 1d);

    public double MaxResolutionScale2
    {
        get => GetValue(MaxResolutionScale2Property);
        private set => SetValue(MaxResolutionScale2Property, value);
    }

    public static readonly StyledProperty<double> MaxResolutionScale2Property =
        AvaloniaProperty.Register<DrawControlEx, double>(nameof(MaxResolutionScale2), 1d);

    public bool IsDynamicResolution
    {
        get => GetValue(IsDynamicResolutionProperty);
        private set => SetValue(IsDynamicResolutionProperty, value);
    }

    public static readonly StyledProperty<bool> IsDynamicResolutionProperty =
        AvaloniaProperty.Register<DrawControlEx, bool>(nameof(IsDynamicResolution), false);

    public double FrameRate1
    {
        get => GetValue(FrameRate1Property);
        private set => SetValue(FrameRate1Property, value);
    }

    public static readonly StyledProperty<double> FrameRate1Property =
        AvaloniaProperty.Register<DrawControlEx, double>(nameof(FrameRate1), 60d);

    public double FrameRate2
    {
        get => GetValue(FrameRate2Property);
        private set => SetValue(FrameRate2Property, value);
    }

    public static readonly StyledProperty<double> FrameRate2Property =
        AvaloniaProperty.Register<DrawControlEx, double>(nameof(FrameRate2), 60d);

    private readonly SemaphoreSlim transitionSemaphore = new(1, 1);

    // Cross-fade: the new shader fades in on top while the old one stays fully opaque underneath,
    // so the background never shows through mid-transition. The old one is removed afterwards.
    private static readonly TimeSpan FadeDuration = TimeSpan.FromSeconds(0.65);

    private static global::Avalonia.Animation.Transitions FadeInTransitions() => new()
    {
        new DoubleTransition
        {
            Property = OpacityProperty,
            Duration = FadeDuration,
            Easing = new SineEaseInOut()
        }
    };

    // Class handlers are registered once (static ctor) and dispatched to the sender.
    // Registering them in the instance ctor bound every handler to the instance that registered it,
    // so a change on one control also ran Stop()/Start() on the others (shader restarting from time 0).
    static DrawControlEx()
    {
        ShaderProperty.Changed.AddClassHandler<DrawControlEx>((s, e) => s.OnPropertyChanged(s, e));
        IsPausedProperty.Changed.AddClassHandler<DrawControlEx>((s, e) => s.OnPropertyChanged(s, e));
        QualityProperty.Changed.AddClassHandler<DrawControlEx>((s, _) => s.UpdatePerformance());
        TargetFrameRateProperty.Changed.AddClassHandler<DrawControlEx>((s, _) => s.UpdatePerformance());
    }

    public DrawControlEx()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Re-apply scale/frame rate to both shaders after a settings change.
    /// </summary>
    private void UpdatePerformance()
    {
        IsDynamicResolution = Quality == ShaderQuality.dynamic;
        if (Shader1 is not null)
        {
            ResolutionScale1 = GetResolutionScale(Shader1, ResolutionScale1);
            MaxResolutionScale1 = Shader1.MaxScaleFactor;
            FrameRate1 = GetFrameRate(Shader1);
        }
        if (Shader2 is not null)
        {
            ResolutionScale2 = GetResolutionScale(Shader2, ResolutionScale2);
            MaxResolutionScale2 = Shader2.MaxScaleFactor;
            FrameRate2 = GetFrameRate(Shader2);
        }
    }

    // Same rules as UWP D2D1AnimatedPixelShaderPanelEx. Dynamic starts at the optimized scale and is adjusted by the renderer
    // (UWP AnimatedComputeShaderPanelEx), between half of it and MaxScaleFactor.
    private double GetResolutionScale(ShaderModel model, double current) => Quality switch
    {
        ShaderQuality.optimized or ShaderQuality.dynamic => model.ScaleFactor,
        ShaderQuality.maximum => model.MaxScaleFactor,
        // Shader is turned off (fallback background is shown.)
        ShaderQuality.none => current,
        _ => throw new NotImplementedException(),
    };

    // Frame rate is capped by the shader's MaxFrameRate unless quality is maximum.
    private double GetFrameRate(ShaderModel model) => Quality == ShaderQuality.maximum ?
        TargetFrameRate :
        Math.Clamp(TargetFrameRate, 1d, model.MaxFrameRate);

    private static async Task FadeInAsync(
        DrawControl incoming,
        DrawControl outgoing,
        Action<bool> setIncomingVisible,
        Action<bool> setOutgoingVisible,
        bool hasOutgoing)
    {
        // Incoming on top, old one stays opaque underneath.
        incoming.ZIndex = 1;
        outgoing.ZIndex = 0;
        incoming.Transitions = FadeInTransitions();
        setIncomingVisible(true);

        if (hasOutgoing)
            await Task.Delay(FadeDuration);

        // Hide instantly, it is fully covered now.
        outgoing.Transitions = null;
        setOutgoingVisible(false);
    }

    private async void OnPropertyChanged(DrawControlEx sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ShaderProperty)
        {
            try
            {
                await transitionSemaphore.WaitAsync();

                var newShader = e.NewValue as ShaderModel;
                if (Shader1 is null)
                {
                    // Settings first, so the shader starts at the right scale.
                    if (newShader is not null)
                    {
                        ResolutionScale1 = GetResolutionScale(newShader, ResolutionScale1);
                        MaxResolutionScale1 = newShader.MaxScaleFactor;
                        FrameRate1 = GetFrameRate(newShader);
                    }
                    Shader1 = newShader;
                    IsPausedShader1 = false;
                    IsPausedShader1 = sender.IsPaused;

                    await FadeInAsync(ShaderControl1, ShaderControl2, v => IsVisibleShader1 = v, v => IsVisibleShader2 = v, Shader2 is not null);
                    Shader2 = null;
                }
                else
                {
                    if (newShader is not null)
                    {
                        ResolutionScale2 = GetResolutionScale(newShader, ResolutionScale2);
                        MaxResolutionScale2 = newShader.MaxScaleFactor;
                        FrameRate2 = GetFrameRate(newShader);
                    }
                    Shader2 = newShader;
                    IsPausedShader2 = false;
                    IsPausedShader2 = sender.IsPaused;

                    await FadeInAsync(ShaderControl2, ShaderControl1, v => IsVisibleShader2 = v, v => IsVisibleShader1 = v, true);
                    Shader1 = null;
                }
            }
            finally
            {
                transitionSemaphore.Release();
            }
        }
        else if (e.Property == IsPausedProperty)
        {
            var isPaused = (bool)e.NewValue!;
            IsPausedShader1 = IsPausedShader2 = isPaused;
        }
    }
}