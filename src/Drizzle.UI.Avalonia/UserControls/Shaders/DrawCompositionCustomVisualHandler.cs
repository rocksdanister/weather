using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using Drizzle.Common.Helpers;
using Drizzle.Models.Enums;
using Drizzle.Models.Shaders;
using Drizzle.Models.Shaders.Uniform;
using Drizzle.UI.Avalonia.Helpers;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;

namespace Drizzle.UI.Avalonia.UserControls.Shaders;

internal class DrawCompositionCustomVisualHandler : CompositionCustomVisualHandler
{
    private bool isRunning;
    private Stretch? stretch;
    private StretchDirection? stretchDirection;
    private Size? size;
    private readonly object sync = new();
    private SKPaint? paint;
    private SKShader? shader;
    private SKRuntimeEffectUniforms? uniforms;
    private SKRuntimeEffect? effect;
    private SKRuntimeEffectChildren? children;
    private float time;
    private bool isDisposed;
    private Vector4 mouseOffset = Vector4.Zero;
    // To track uniforms for lerp animation
    private readonly Dictionary<string, float> uniformFloats = [];
    // To keep track of texture change
    private readonly Dictionary<string, (string? assetPath, SKShader? imageShader, Vector3 dimensions)> uniformTextures = [];
    private ShaderModel? shaderModel;
    // ShaderModel defaults
    private float simulatedTime = 0;
    private float previousTime = 0;
    private float timeMultiplier = 1;

    // Performance
    private float resolutionScale = 1f;
    private float targetFrameRate = 60f;
    // Dynamic resolution: resolutionScale is adjusted at runtime, starting from requestedScale.
    private bool isDynamicResolution;
    private float requestedScale = 1f;
    private float maxResolutionScale = 1f;
    private readonly DynamicResolutionController dynamicResolution = new();
    private TimeSpan? lastFrameTime;
    private TimeSpan nextFrameTime;
    private static readonly TimeSpan FrameTolerance = TimeSpan.FromMilliseconds(1.5);
    // Offscreen (GPU) surface the shader renders into when resolutionScale < 1.
    private SKSurface? offscreen;
    private GRContext? offscreenContext;
    private SKSizeI offscreenSize;
    private static readonly SKPaint blackPaint = new() { Color = SKColors.Black };
    private static readonly SKSamplingOptions upscaleSampling = new(SKFilterMode.Linear, SKMipmapMode.None);

    // Diagnostics overlay (same as UWP)
    private bool showMetrics;
    private int metricFrames;
    private TimeSpan? metricStart;
    private float fps;
    private SKFont? metricFont;
    private SKPaint? metricTextPaint, metricBackgroundPaint;

    public override void OnMessage(object message)
    {
        if (message is not DrawPayload msg)
            return;

        // Settings can be part of any message.
        var isScaleChanged = false;
        if (msg.ResolutionScale is { } scale && scale != requestedScale)
        {
            requestedScale = scale;
            isScaleChanged = true;
        }
        if (msg.DynamicResolution is { } isDynamic && isDynamic != isDynamicResolution)
        {
            isDynamicResolution = isDynamic;
            isScaleChanged = true;
        }
        if (msg.MaxResolutionScale is { } maxScale && maxScale != maxResolutionScale)
        {
            maxResolutionScale = maxScale;
            isScaleChanged = true;
        }
        if (isScaleChanged)
        {
            resolutionScale = Math.Clamp(requestedScale, 0.1f, 1f);
            if (isDynamicResolution)
                dynamicResolution.Reset(resolutionScale, maxResolutionScale);
        }
        if (msg.FrameRate is { } frameRate)
            targetFrameRate = Math.Clamp(frameRate, 1f, 240f);
        if (msg.ShowMetrics is { } metrics && metrics != showMetrics)
        {
            showMetrics = metrics;
            metricStart = null;
            metricFrames = 0;
            fps = 0;
        }

        switch (msg)
        {
            case
            {
                HandlerCommand: HandlerCommand.Start,
                Model: { } model,
                Size: { } currentSize,
                Stretch: { } st,
                StretchDirection: { } sd
            }:
                {
                    shaderModel = model;
                    isDisposed = false;
                    CreatePaint();
                    // New shader, start over from the requested scale.
                    if (isDynamicResolution)
                    {
                        resolutionScale = Math.Clamp(requestedScale, 0.1f, 1f);
                        dynamicResolution.Reset(resolutionScale, maxResolutionScale);
                    }

                    isRunning = true;
                    lastFrameTime = null;
                    this.size = currentSize;
                    stretch = st;
                    stretchDirection = sd;
                    RegisterForNextAnimationFrameUpdate();
                    break;
                }
            case
            {
                HandlerCommand: HandlerCommand.Start
            }:
                {
                    // Resume, don't count the paused duration as elapsed time.
                    isRunning = true;
                    lastFrameTime = null;
                    dynamicResolution.Interrupt();
                    RegisterForNextAnimationFrameUpdate();
                    break;
                }
            case
            {
                HandlerCommand: HandlerCommand.Configure
            }:
                {
                    // Redraw with new settings, even if paused.
                    Invalidate();
                    break;
                }
            case
            {
                HandlerCommand: HandlerCommand.Update,
                Size: { } currentSize,
                Stretch: { } st,
                StretchDirection: { } sd
            }:
                {
                    // Sent on every layout pass, only a real resize disturbs frame timing.
                    if (this.size != currentSize)
                        dynamicResolution.Interrupt();
                    this.size = currentSize;
                    stretch = st;
                    stretchDirection = sd;
                    RegisterForNextAnimationFrameUpdate();
                    break;
                }
            case
            {
                HandlerCommand: HandlerCommand.Pause
            }:
                {
                    isRunning = false;
                    break;
                }
            case
            {
                HandlerCommand: HandlerCommand.Stop
            }:
                {
                    ResetTime();
                    isRunning = false;
                    lastFrameTime = null;
                    break;
                }
            case
            {
                HandlerCommand: HandlerCommand.Dispose
            }:
                {
                    DisposeImpl();
                    break;
                }
        }
    }

    private void ResetTime()
    {
        time = 0;
        simulatedTime = 0;
        previousTime = 0;
        timeMultiplier = 1;
    }

    public override void OnAnimationFrameUpdate()
    {
        if (!isRunning || isDisposed)
            return;

        lock (sync)
        {
            // Called every compositor frame (display refresh), only advance at the target frame rate.
            var now = CompositionNow;
            var interval = TimeSpan.FromSeconds(1.0 / targetFrameRate);
            if (lastFrameTime is not { } last)
            {
                lastFrameTime = now;
                nextFrameTime = now + interval;
                Invalidate();
            }
            else
            {
                var elapsed = now - last;
                // Fixed schedule instead of "time since last frame >= interval": the leftover is carried to the next frame,
                // so the average matches the target on any refresh rate (e.g. 60fps on 100/144Hz no longer drops to 50/48).
                // Small tolerance for vsync jitter, so 30fps on a 60Hz display lands on every 2nd frame.
                if (now >= nextFrameTime - FrameTolerance)
                {
                    lastFrameTime = now;
                    nextFrameTime += interval;
                    // Fell behind (paused, hitch, slow GPU), resync instead of rendering a burst to catch up.
                    if (now >= nextFrameTime)
                        nextFrameTime = now + interval;
                    UpdatePaint((float)Math.Min(elapsed.TotalSeconds, 0.1));
                    Invalidate();
                    CountFrame(now);
                    if (isDynamicResolution && dynamicResolution.OnFrame(now, targetFrameRate))
                        resolutionScale = dynamicResolution.Scale;
                }
            }
        }

        RegisterForNextAnimationFrameUpdate();
    }

    private void CountFrame(TimeSpan now)
    {
        if (!showMetrics)
            return;

        metricStart ??= now;
        metricFrames++;
        // Update every second.
        var elapsed = (now - metricStart.Value).TotalSeconds;
        if (elapsed >= 1)
        {
            fps = (float)(metricFrames / elapsed);
            metricFrames = 0;
            metricStart = now;
        }
    }

    /// <summary>
    /// Lerp step tuned per frame at 60fps, scaled to the real frame time so animation speed doesn't depend on fps.
    /// </summary>
    private static float FrameLerp(float speed, float dt) =>
        dt <= 0 ? 0 : 1f - MathF.Pow(1f - Math.Clamp(speed, 0f, 1f), dt * 60f);

    private void DisposeImpl()
    {
        lock (sync)
        {
            if (isDisposed)
                return;

            isRunning = false;
            isDisposed = true;
            effect?.Dispose();
            uniforms?.Reset();
            offscreen?.Dispose();
            offscreen = null;
            metricFont?.Dispose();
            metricFont = null;
            metricTextPaint?.Dispose();
            metricTextPaint = null;
            metricBackgroundPaint?.Dispose();
            metricBackgroundPaint = null;
        }
    }

    private void CreatePaint()
    {
        if (shaderModel is null)
            return;

        // Initialize uniform temp fields.
        uniformFloats.Clear();
        uniformTextures.Clear();
        foreach (var item in shaderModel.UniformMappings)
        {
            if (item.Value.UniformType == UniformType.float_ && ((FloatProperty)item.Value).LerpSpeed != 0)
                uniformFloats.Add(item.Value.UniformName, (float)item.Value.GetValue(shaderModel));
            else if (item.Value.UniformType == UniformType.textureUri)
                uniformTextures.Add(item.Value.UniformName, (null, null, Vector3.Zero));
        }

        var rb = GetRenderBounds();
        var currentSize = this.size ?? rb.Size;

        var uri = shaderModel.ShaderUri;
        using var stream = AssetLoader.Open(uri);
        using var reader = new StreamReader(stream);
        var shaderCode = reader.ReadToEnd();

        effect = SKRuntimeEffect.CreateShader(shaderCode, out var errorText);
        if (errorText != null)
            Debug.WriteLine(errorText);

        uniforms = new SKRuntimeEffectUniforms(effect)
        {
            ["u_Resolution"] = new[] { (float)currentSize.Width, (float)currentSize.Height, 0f },
            ["u_Time"] = 0f,
            ["u_Mouse"] = new[] { 0f, 0f, -1f, -1f },
            //["u_TextureResolution"] = new[] { 1620f, 1080f, 0f },
        };

        //ref: https://skia.org/docs/user/sksl/
        children = new SKRuntimeEffectChildren(effect);

        paint = new SKPaint();
        // Fill initial uniform values (textures etc.) so the first frame is complete.
        UpdatePaint(0);
        PreparePaint((float)currentSize.Width, (float)currentSize.Height);
    }

    /// <summary>
    /// Advance animation (time, mouse, lerped uniforms, textures) by dt seconds.
    /// </summary>
    private void UpdatePaint(float dt)
    {
        // Only called from the frame loop (running) and once on create (dt = 0) to fill textures etc.
        if (uniforms is { } && effect is { } && paint is { } && shaderModel is { })
        {
            // Time (delta)
            time += dt;
            timeMultiplier = MathUtil.Lerp(timeMultiplier, shaderModel.TimeMultiplier, FrameLerp(0.05f, dt));
            simulatedTime += (time - previousTime) * timeMultiplier;
            previousTime = time;
            uniforms["u_Time"] = simulatedTime;
            // Mouse
            var inertia = FrameLerp(shaderModel.MouseInertia, dt);
            mouseOffset.X += (shaderModel.MouseSpeed * shaderModel.Mouse.X - mouseOffset.X) * inertia;
            mouseOffset.Y += (shaderModel.MouseSpeed * shaderModel.Mouse.Y - mouseOffset.Y) * inertia;
            uniforms["u_Mouse"] = new[] { mouseOffset.X, mouseOffset.Y, 0f, 0f };

            // Update custom uniforms
            foreach (var item in shaderModel.UniformMappings)
            {
                switch (item.Value.UniformType)
                {
                    case UniformType.bool_:
                        {
                            uniforms[item.Value.UniformName] = (bool)(item.Value.GetValue(shaderModel)) ? 1 : 0;
                        }
                        break;
                    case UniformType.int_:
                        {
                            uniforms[item.Value.UniformName] = (int)item.Value.GetValue(shaderModel);
                        }
                        break;
                    case UniformType.float_:
                        {
                            var property = item.Value as FloatProperty;
                            if (property.LerpSpeed != 0)
                            { 
                                uniformFloats[item.Value.UniformName] = MathUtil.Lerp(uniformFloats[property.UniformName], (float)property.GetValue(shaderModel), FrameLerp(property.LerpSpeed, dt));
                                uniforms[item.Value.UniformName] = uniformFloats[item.Value.UniformName];
                            }
                            else
                            {
                                uniforms[property.UniformName] = (float)property.GetValue(shaderModel);
                            }
                        }
                        break;
                    case UniformType.color:
                        {
                            var color = (Vector3)item.Value.GetValue(shaderModel);
                            uniforms[item.Value.UniformName] = new[] { color.X, color.Y, color.Z };
                        }
                        break;
                    case UniformType.textureUri:
                        {
                            var property = item.Value as TextureProperty;
                            var assetPath = (string)item.Value.GetValue(shaderModel);
                            var currentValue = uniformTextures[item.Value.UniformName];
                            if (assetPath != currentValue.assetPath)
                            {
                                var (imageShader, dimensions) = SKShaderUtil.CreateImageShader(new Uri(assetPath), SKShaderUtil.WrapToSkTile(property.WrapMode));
                                currentValue = (assetPath, imageShader, dimensions);
                                uniformTextures[item.Value.UniformName] = currentValue;
                            }
                            uniforms[$"{item.Value.UniformName}Resolution"] = new[] { currentValue.dimensions.X, currentValue.dimensions.Y, 0 };
                            children ??= new SKRuntimeEffectChildren(effect);
                            children[item.Value.UniformName] = currentValue.imageShader;
                        }
                        break;
                    default:
                        throw new NotImplementedException();
                }
            }
        }
    }

    /// <summary>
    /// Rebuild the shader for the given output size in pixels.
    /// </summary>
    private void PreparePaint(float width, float height)
    {
        uniforms!["u_Resolution"] = new[] { width, height, 0f };
        shader?.Dispose();
        shader = effect!.ToShader(uniforms, children);
        paint!.Shader = shader;
    }

    private void Draw(SKCanvas canvas, GRContext? grContext)
    {
        if (isDisposed || effect is null)
            return;

        if (paint is null)
        {
            CreatePaint();
            if (paint is null)
                return;
        }

        var rb = GetRenderBounds();
        var currentSize = size ?? rb.Size;
        var width = (float)currentSize.Width;
        var height = (float)currentSize.Height;
        if (width <= 0 || height <= 0)
            return;

        canvas.Save();
        canvas.DrawRect(0, 0, width, height, blackPaint);

        if (resolutionScale >= 0.999f)
        {
            // Full resolution: draw directly.
            PreparePaint(width, height);
            canvas.DrawRect(0, 0, width, height, paint);
        }
        else
        {
            // Transforms don't reduce shader work (it still runs once per destination pixel),
            // so render into a smaller surface and upscale the result.

            // Physical pixels per DIP on this canvas (display scaling, stretch.)
            var m = canvas.TotalMatrix;
            var density = Math.Max(MathF.Sqrt(m.ScaleX * m.ScaleX + m.SkewY * m.SkewY), 0.01f);
            var target = new SKSizeI(
                Math.Max(1, (int)MathF.Round(width * density * resolutionScale)),
                Math.Max(1, (int)MathF.Round(height * density * resolutionScale)));

            var surface = GetOffscreen(grContext, target);
            if (surface is not null)
            {
                // Shader sees the small surface as its full output.
                PreparePaint(target.Width, target.Height);
                surface.Canvas.Clear(SKColors.Black);
                surface.Canvas.DrawRect(0, 0, target.Width, target.Height, paint);

                // Upscale to the control bounds, linear filtering hides the lower resolution.
                using var image = surface.Snapshot();
                canvas.DrawImage(image, SKRect.Create(width, height), upscaleSampling);
            }
        }

        if (showMetrics)
            DrawMetrics(canvas);

        canvas.Restore();
    }

    /// <summary>
    /// Offscreen surface on the compositor's GPU context, so the shader still runs on the GPU (raster fallback for software rendering.)
    /// </summary>
    private SKSurface? GetOffscreen(GRContext? grContext, SKSizeI target)
    {
        if (offscreen is not null && offscreenSize == target && offscreenContext == grContext)
            return offscreen;

        offscreen?.Dispose();
        var info = new SKImageInfo(target.Width, target.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        offscreen = grContext is not null ?
            SKSurface.Create(grContext, false, info) ?? SKSurface.Create(info) :
            SKSurface.Create(info);
        offscreenContext = grContext;
        offscreenSize = target;
        return offscreen;
    }

    private void DrawMetrics(SKCanvas canvas)
    {
        metricFont ??= new SKFont(SKTypeface.Default, 21);
        metricTextPaint ??= new SKPaint { Color = SKColors.White, IsAntialias = true };
        metricBackgroundPaint ??= new SKPaint { Color = new SKColor(0, 0, 0, 75) };

        var mode = isDynamicResolution ? " (dynamic)" : string.Empty;
        var text = fps > 0 ?
            $"fps: {fps:F2} ({1000f / fps:F1}ms) scale: {resolutionScale * 100:F0}%{mode}" :
            $"fps: -- scale: {resolutionScale * 100:F0}%{mode}";
        // Control has -25 margin (cropping), offset so it lines up with the UWP overlay.
        const float x = 25f + 75f, y = 25f + 57f, padding = 10f;
        var textWidth = metricFont.MeasureText(text, out var textBounds);
        canvas.DrawRect(x, y, textWidth + padding * 2, textBounds.Height + padding * 2, metricBackgroundPaint);
        canvas.DrawText(text, x + padding, y + padding - textBounds.Top, SKTextAlign.Left, metricFont, metricTextPaint);
    }

    public override void OnRender(ImmediateDrawingContext context)
    {
        lock (sync)
        {
            if (stretch is not { } st
                || stretchDirection is not { } sd)
            {
                return;
            }

            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            var rb = GetRenderBounds();

            var currentSize = this.size ?? rb.Size;

            var viewPort = new Rect(rb.Size);
            var sourceSize = new Size(currentSize.Width, currentSize.Height);
            if (sourceSize.Width <= 0 || sourceSize.Height <= 0)
                return;

            var scale = st.CalculateScaling(rb.Size, sourceSize, sd);
            var scaledSize = sourceSize * scale;
            var destRect = viewPort
                .CenterRect(new Rect(scaledSize))
                .Intersect(viewPort);
            var sourceRect = new Rect(sourceSize)
                .CenterRect(new Rect(destRect.Size / scale));

            var bounds = SKRect.Create(new SKPoint(), new SKSize((float)currentSize.Width, (float)currentSize.Height));
            var scaleMatrix = Matrix.CreateScale(
                destRect.Width / sourceRect.Width,
                destRect.Height / sourceRect.Height);
            var translateMatrix = Matrix.CreateTranslation(
                -sourceRect.X + destRect.X - bounds.Top,
                -sourceRect.Y + destRect.Y - bounds.Left);

            using (context.PushClip(destRect))
            using (context.PushPostTransform(translateMatrix * scaleMatrix))
            {
                using var lease = leaseFeature.Lease();
                var canvas = lease?.SkCanvas;
                if (canvas is null)
                {
                    return;
                }
                Draw(canvas, lease!.GrContext);
            }
        }
    }
}
