using System;

namespace Drizzle.UI.Avalonia.UserControls.Shaders;

/// <summary>
/// Dynamic resolution (ShaderQuality.dynamic): adjusts the shader render scale so the achieved frame rate meets the target.<para>
/// UWP used ComputeSharp's DynamicResolutionManager, which timed frames in its own render loop. Here the compositor drives frames
/// at the display refresh rate and Skia queues GPU work, so the only reliable signal is the achieved frame rate (whole app: shader, cards, blur.)</para>
/// <list type="bullet">
/// <item>Down: proportional. Cost follows pixel count (scale²), so scale × √(achieved / target).</item>
/// <item>Up: vsync hides headroom, so after a stable period a small step up is tried, reverted if it drops frames,
/// and the wait before the next try is doubled (quick to back off, slow to push.)</item>
/// <item>If lowering the scale doesn't improve the frame rate, the shader is not the bottleneck (UI, compositor or display refresh):
/// the change is reverted and that frame rate becomes the target for a while, instead of sinking to the lowest quality for nothing.</item>
/// </list>
/// Called on the render thread only.
/// </summary>
internal sealed class DynamicResolutionController
{
    // Frame rate is measured over this window.
    private static readonly TimeSpan WindowLength = TimeSpan.FromSeconds(1);
    // A longer gap between frames (hitch, window hidden or minimized) discards the current window.
    private static readonly TimeSpan MaxFrameGap = TimeSpan.FromMilliseconds(250);
    // Below this fraction of the target counts as missing it (vsync jitter, scheduler tolerance.)
    private const float MissRatio = 0.93f;
    // A scale decrease must improve the frame rate at least this much, otherwise the shader is not the bottleneck.
    private const float ImprovementRatio = 1.03f;
    // Aim slightly under the computed scale so a decrease lands at the target in one step.
    private const float DecreaseMargin = 0.97f;
    private const float ProbeStep = 0.05f;
    private const float MinScaleChange = 0.005f;
    private static readonly TimeSpan InitialProbeDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MaxProbeDelay = TimeSpan.FromSeconds(60);
    // How long a detected non-shader frame rate limit is used as the target before trying the full target again.
    private static readonly TimeSpan CeilingLifetime = TimeSpan.FromSeconds(30);
    // Windows ignored after start (shader compile, transition) and after each scale change (offscreen surface resize.)
    private const int WarmupWindows = 2;

    private enum ScaleAction { None, Decrease, Probe }

    private float minScale = 0.1f, maxScale = 1f;
    private TimeSpan? windowStart, lastFrame;
    private int windowFrames, skipWindows;
    private ScaleAction lastAction;
    private float scaleBeforeAction, fpsBeforeAction;
    private TimeSpan stableTime, probeDelay = InitialProbeDelay;
    private float? ceiling;
    private TimeSpan ceilingSetAt;

    public float Scale { get; private set; } = 1f;

    /// <summary>
    /// Start over from <paramref name="scale"/> (the shader's optimized scale), allowed range is half of it (min 0.1) up to <paramref name="max"/>.
    /// </summary>
    public void Reset(float scale, float max)
    {
        maxScale = Math.Clamp(max, 0.1f, 1f);
        Scale = Math.Clamp(scale, 0.1f, maxScale);
        minScale = Math.Min(Scale, Math.Max(0.1f, Scale * 0.5f));
        windowStart = lastFrame = null;
        windowFrames = 0;
        skipWindows = WarmupWindows;
        lastAction = ScaleAction.None;
        stableTime = TimeSpan.Zero;
        probeDelay = InitialProbeDelay;
        ceiling = null;
    }

    /// <summary>
    /// Frame timing was disturbed (resize, resume after pause), discard the current window.
    /// </summary>
    public void Interrupt()
    {
        windowStart = lastFrame = null;
        skipWindows = Math.Max(skipWindows, 1);
    }

    /// <summary>
    /// Call for every rendered shader frame.
    /// </summary>
    /// <returns>True when <see cref="Scale"/> changed.</returns>
    public bool OnFrame(TimeSpan now, float targetFrameRate)
    {
        if (lastFrame is { } last && now - last > MaxFrameGap)
            windowStart = null;
        lastFrame = now;

        if (windowStart is not { } start)
        {
            windowStart = now;
            windowFrames = 0;
            return false;
        }

        windowFrames++;
        var elapsed = now - start;
        if (elapsed < WindowLength)
            return false;

        var fps = (float)(windowFrames / elapsed.TotalSeconds);
        windowStart = now;
        windowFrames = 0;

        if (skipWindows > 0)
        {
            skipWindows--;
            return false;
        }
        return Evaluate(fps, targetFrameRate, now, elapsed);
    }

    private bool Evaluate(float fps, float targetFrameRate, TimeSpan now, TimeSpan elapsed)
    {
        if (ceiling is not null && now - ceilingSetAt > CeilingLifetime)
            ceiling = null;

        var target = ceiling is { } c ? Math.Min(targetFrameRate, c) : targetFrameRate;
        var isMissing = fps < target * MissRatio;

        switch (lastAction)
        {
            case ScaleAction.Probe:
                lastAction = ScaleAction.None;
                stableTime = TimeSpan.Zero;
                if (isMissing)
                {
                    // Not enough headroom, go back and wait longer before the next try.
                    probeDelay = TimeSpan.FromTicks(Math.Min(probeDelay.Ticks * 2, MaxProbeDelay.Ticks));
                    return SetScale(scaleBeforeAction);
                }
                probeDelay = InitialProbeDelay;
                return false;
            case ScaleAction.Decrease:
                lastAction = ScaleAction.None;
                if (isMissing && fps < fpsBeforeAction * ImprovementRatio)
                {
                    // Lower resolution didn't help, something else limits the frame rate.
                    ceiling = Math.Max(fps, fpsBeforeAction);
                    ceilingSetAt = now;
                    stableTime = TimeSpan.Zero;
                    return SetScale(scaleBeforeAction);
                }
                break;
        }

        if (isMissing)
        {
            stableTime = TimeSpan.Zero;
            if (Scale <= minScale)
                return false;

            lastAction = ScaleAction.Decrease;
            scaleBeforeAction = Scale;
            fpsBeforeAction = fps;
            return SetScale(Scale * MathF.Sqrt(fps / target) * DecreaseMargin);
        }

        stableTime += elapsed;
        if (Scale < maxScale && stableTime >= probeDelay)
        {
            lastAction = ScaleAction.Probe;
            scaleBeforeAction = Scale;
            stableTime = TimeSpan.Zero;
            return SetScale(Scale + ProbeStep);
        }
        return false;
    }

    private bool SetScale(float scale)
    {
        scale = Math.Clamp(scale, minScale, maxScale);
        if (Math.Abs(scale - Scale) < MinScaleChange)
        {
            lastAction = ScaleAction.None;
            return false;
        }

        Scale = scale;
        skipWindows = Math.Max(skipWindows, 1);
        return true;
    }
}
