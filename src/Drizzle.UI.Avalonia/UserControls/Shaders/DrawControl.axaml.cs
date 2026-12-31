using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Drizzle.Models.Shaders;
using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;

namespace Drizzle.UI.Avalonia.UserControls.Shaders;

/// <summary>
/// A SKSL shader renderer that takes <see cref="ShaderModel"/> as input.<para>
/// Default uniforms:</para>
/// <list>
/// <item><c>u_Resolution</c>: The resolution of the output in pixels (width, height, depth).</item>
/// <item><c>u_Time</c>: A float representing the elapsed time since the shader started, used for animations.</item>
/// <item><c>u_Mouse</c>: A vector representing the mouse position (x, y, z, w), where x and y correspond to the screen coordinates.</item>
/// <item><c>u_Brightness</c>: A float (0 - 1) controlling the brightness of the shader output.</item>
/// <item><c>u_Saturation</c>: A float (0 - 1) controlling the saturation level of the colors in the shader output.</item>
/// </list>
/// Based on: <see href="https://github.com/wieslawsoltes/EffectsDemo"/>
/// </summary>
public partial class DrawControl : UserControl
{
    public static readonly StyledProperty<Stretch> StretchProperty =
        AvaloniaProperty.Register<DrawControl, Stretch>(nameof(Stretch), Stretch.UniformToFill);

    public Stretch Stretch
    {
        get { return GetValue(StretchProperty); }
        set { SetValue(StretchProperty, value); }
    }

    public static readonly StyledProperty<StretchDirection> StretchDirectionProperty =
    AvaloniaProperty.Register<DrawControl, StretchDirection>(
        nameof(StretchDirection),
        StretchDirection.Both);

    public StretchDirection StretchDirection
    {
        get { return GetValue(StretchDirectionProperty); }
        set { SetValue(StretchDirectionProperty, value); }
    }

    public static readonly StyledProperty<ShaderModel?> ShaderProperty =
        AvaloniaProperty.Register<DrawControl, ShaderModel?>(nameof(Shader), null);

    public ShaderModel? Shader
    {
        get { return GetValue(ShaderProperty); }
        set { SetValue(ShaderProperty, value); }
    }

    public static readonly StyledProperty<bool> IsPausedProperty =
        AvaloniaProperty.Register<DrawControl, bool>(nameof(IsPaused), false);

    public bool IsPaused
    {
        get { return GetValue(IsPausedProperty); }
        set { SetValue(IsPausedProperty, value); }
    }

    public static readonly StyledProperty<double> ResolutionScaleProperty =
        AvaloniaProperty.Register<DrawControl, double>(nameof(ResolutionScale), 1d);

    /// <summary>
    /// Render the shader at a fraction (0.1 - 1) of the control's pixel size, upscaled.
    /// </summary>
    public double ResolutionScale
    {
        get { return GetValue(ResolutionScaleProperty); }
        set { SetValue(ResolutionScaleProperty, value); }
    }

    public static readonly StyledProperty<bool> IsDynamicResolutionProperty =
        AvaloniaProperty.Register<DrawControl, bool>(nameof(IsDynamicResolution), false);

    /// <summary>
    /// Adjust the resolution scale at runtime to meet <see cref="TargetFrameRate"/>, starting from <see cref="ResolutionScale"/>.
    /// </summary>
    public bool IsDynamicResolution
    {
        get { return GetValue(IsDynamicResolutionProperty); }
        set { SetValue(IsDynamicResolutionProperty, value); }
    }

    public static readonly StyledProperty<double> MaxResolutionScaleProperty =
        AvaloniaProperty.Register<DrawControl, double>(nameof(MaxResolutionScale), 1d);

    /// <summary>
    /// Highest resolution scale dynamic resolution may use.
    /// </summary>
    public double MaxResolutionScale
    {
        get { return GetValue(MaxResolutionScaleProperty); }
        set { SetValue(MaxResolutionScaleProperty, value); }
    }

    public static readonly StyledProperty<double> TargetFrameRateProperty =
        AvaloniaProperty.Register<DrawControl, double>(nameof(TargetFrameRate), 60d);

    public double TargetFrameRate
    {
        get { return GetValue(TargetFrameRateProperty); }
        set { SetValue(TargetFrameRateProperty, value); }
    }

    public static readonly StyledProperty<bool> IsPerformanceMetricVisibleProperty =
        AvaloniaProperty.Register<DrawControl, bool>(nameof(IsPerformanceMetricVisible), false);

    /// <summary>
    /// Show fps and render scale overlay.
    /// </summary>
    public bool IsPerformanceMetricVisible
    {
        get { return GetValue(IsPerformanceMetricVisibleProperty); }
        set { SetValue(IsPerformanceMetricVisibleProperty, value); }
    }

    private CompositionCustomVisual? customVisual;
    private DrawCompositionCustomVisualHandler? compositionHandler;

    // Class handlers are registered once (static ctor) and dispatched to the sender.
    // Registering them in the instance ctor bound every handler to the instance that registered it,
    // so a change on one control also ran Stop()/Start() on the others (shader restarting from time 0).
    static DrawControl()
    {
        ShaderProperty.Changed.AddClassHandler<DrawControl>((s, e) => s.OnPropertyChanged(s, e));
        IsPausedProperty.Changed.AddClassHandler<DrawControl>((s, e) => s.OnPropertyChanged(s, e));
        OpacityProperty.Changed.AddClassHandler<DrawControl>((s, e) => s.OnPropertyChanged(s, e));
        ResolutionScaleProperty.Changed.AddClassHandler<DrawControl>((s, e) => s.OnPropertyChanged(s, e));
        IsDynamicResolutionProperty.Changed.AddClassHandler<DrawControl>((s, e) => s.OnPropertyChanged(s, e));
        MaxResolutionScaleProperty.Changed.AddClassHandler<DrawControl>((s, e) => s.OnPropertyChanged(s, e));
        TargetFrameRateProperty.Changed.AddClassHandler<DrawControl>((s, e) => s.OnPropertyChanged(s, e));
        IsPerformanceMetricVisibleProperty.Changed.AddClassHandler<DrawControl>((s, e) => s.OnPropertyChanged(s, e));
    }

    public DrawControl()
    {
        InitializeComponent();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        var elemVisual = ElementComposition.GetElementVisual(this);
        var compositor = elemVisual?.Compositor;
        if (compositor is null)
        {
            return;
        }

        compositionHandler = new DrawCompositionCustomVisualHandler();
        customVisual = compositor.CreateCustomVisual(compositionHandler);
        ElementComposition.SetElementChildVisual(this, customVisual);

        LayoutUpdated += OnLayoutUpdated;

        Configure();

        customVisual.Size = new Vector2((float)Bounds.Size.Width, (float)Bounds.Size.Height);
        customVisual.SendHandlerMessage(
            new DrawPayload(
                HandlerCommand.Update,
                null, 
                Bounds.Size,
                Stretch, 
                StretchDirection));

        Start(Shader);
    }

    private void OnPropertyChanged(DrawControl sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ShaderProperty)
        {
            Stop();
            Start(Shader);
        }
        else if (e.Property == IsPausedProperty)
        {
            if (IsPaused)
                Pause();
            else
                Resume();
        }
        else if (e.Property == OpacityProperty)
        {
            IsVisible = Opacity != 0;
        }
        else if (e.Property == ResolutionScaleProperty
            || e.Property == IsDynamicResolutionProperty
            || e.Property == MaxResolutionScaleProperty
            || e.Property == TargetFrameRateProperty
            || e.Property == IsPerformanceMetricVisibleProperty)
        {
            Configure();
        }
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);

        LayoutUpdated -= OnLayoutUpdated;

        Stop();
        DisposeImpl();
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (customVisual == null)
            return;

        customVisual.Size = new Vector2((float)Bounds.Size.Width, (float)Bounds.Size.Height);
        customVisual.SendHandlerMessage(
            new DrawPayload(
                HandlerCommand.Update, 
                null, 
                Bounds.Size,
                Stretch, 
                StretchDirection));
    }

    private void Start(ShaderModel? model)
    {
        if (model is null)
        {
            DisposeImpl(); 
            return;
        }

        customVisual?.SendHandlerMessage(
            new DrawPayload(
                HandlerCommand.Start,
                model,
                Bounds.Size,
                Stretch, 
                StretchDirection));
    }

    private void Configure()
    {
        customVisual?.SendHandlerMessage(
            new DrawPayload(
                HandlerCommand.Configure,
                ResolutionScale: (float)ResolutionScale,
                FrameRate: (float)TargetFrameRate,
                ShowMetrics: IsPerformanceMetricVisible,
                DynamicResolution: IsDynamicResolution,
                MaxResolutionScale: (float)MaxResolutionScale));
    }

    private void Stop()
    {
        customVisual?.SendHandlerMessage(new DrawPayload(HandlerCommand.Stop));
    }

    private void Pause()
    {
        customVisual?.SendHandlerMessage(new DrawPayload(HandlerCommand.Pause));
    }

    private void Resume()
    {
        customVisual?.SendHandlerMessage(new DrawPayload(HandlerCommand.Start));
    }

    private void DisposeImpl()
    {
        customVisual?.SendHandlerMessage(new DrawPayload(HandlerCommand.Dispose));
    }
}
