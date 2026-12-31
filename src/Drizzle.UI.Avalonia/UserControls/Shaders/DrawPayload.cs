using Avalonia;
using Avalonia.Media;
using Drizzle.Models.Shaders;

namespace Drizzle.UI.Avalonia.UserControls.Shaders;

/// <param name="ResolutionScale">Render scale (0.1 - 1) of the control's pixel size, null keeps current.</param>
/// <param name="FrameRate">Target frame rate, null keeps current.</param>
/// <param name="ShowMetrics">Draw fps/scale overlay, null keeps current.</param>
/// <param name="DynamicResolution">Adjust the scale to meet the frame rate (ResolutionScale is the start value), null keeps current.</param>
/// <param name="MaxResolutionScale">Highest scale dynamic resolution may use, null keeps current.</param>
internal record struct DrawPayload(
    HandlerCommand HandlerCommand,
    ShaderModel? Model = null,
    Size? Size = default,
    Stretch? Stretch = null,
    StretchDirection? StretchDirection = null,
    float? ResolutionScale = null,
    float? FrameRate = null,
    bool? ShowMetrics = null,
    bool? DynamicResolution = null,
    float? MaxResolutionScale = null);
