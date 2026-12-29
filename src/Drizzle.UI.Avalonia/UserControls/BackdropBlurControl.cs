using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Drizzle.UI.Avalonia.UserControls;

// Ref: https://gist.github.com/kekekeks/ac06098a74fe87d49a9ff9ea37fa67bc
public class BackdropBlurControl : Control
{
    public static readonly StyledProperty<ExperimentalAcrylicMaterial> MaterialProperty = AvaloniaProperty.Register<BackdropBlurControl, ExperimentalAcrylicMaterial>(
        "Material");

    public ExperimentalAcrylicMaterial Material
    {
        get => GetValue(MaterialProperty);
        set => SetValue(MaterialProperty, value);
    }

    // Same as #10ffffff for UWP CardBackgroundBrush.
    static ImmutableExperimentalAcrylicMaterial DefaultAcrylicMaterial = (ImmutableExperimentalAcrylicMaterial)new ExperimentalAcrylicMaterial()
    {
        MaterialOpacity = 0.1,
        TintColor = Colors.White,
        TintOpacity = 0.1,
        PlatformTransparencyCompensationLevel = 0
    }.ToImmutable();

    static BackdropBlurControl()
    {
        AffectsRender<BackdropBlurControl>(MaterialProperty);
    }

    private static SKShader s_acrylicNoiseShader;

    class BlurBehindRenderOperation : ICustomDrawOperation
    {
        private const float BlurSigma = 10;
        // Resolution the blur runs at, relative to the control size.
        private const float BlurResolutionScale = 0.5f;
        private static readonly SKSamplingOptions LinearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);

        // Reused while this draw operation lives (it is only recreated when the control re-renders, e.g. resize).
        private SKSurface? _blurSurface;
        private GRContext? _blurSurfaceContext;

        private SKSurface? GetBlurSurface(GRContext? grContext, int width, int height)
        {
            if (_blurSurface is null
                || _blurSurfaceContext != grContext
                || _blurSurface.Canvas.DeviceClipBounds.Width != width
                || _blurSurface.Canvas.DeviceClipBounds.Height != height)
            {
                _blurSurface?.Dispose();
                _blurSurface = SKSurface.Create(grContext, false, new SKImageInfo(width, height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
                _blurSurfaceContext = grContext;
            }
            return _blurSurface;
        }

        private readonly ImmutableExperimentalAcrylicMaterial _material;
        private readonly Rect _bounds;

        public BlurBehindRenderOperation(ImmutableExperimentalAcrylicMaterial material, Rect bounds)
        {
            _material = material;
            _bounds = bounds;
        }

        public void Dispose()
        {
            _blurSurface?.Dispose();
            _blurSurface = null;
        }

        public bool HitTest(Point p) => _bounds.Contains(p);

        static SKColorFilter CreateAlphaColorFilter(double opacity)
        {
            opacity = Math.Clamp(opacity, 0, 1);
            var c = new byte[256];
            var a = new byte[256];
            for (var i = 0; i < 256; i++)
            {
                c[i] = (byte)i;
                a[i] = (byte)(i * opacity);
            }

            return SKColorFilter.CreateTable(a, c, c, c);
        }

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature == null)
                return;
            using var lease = leaseFeature.Lease();

            var skiaContext = lease;
            if (skiaContext == null)
                return;

            if (!skiaContext.SkCanvas.TotalMatrix.TryInvert(out var currentInvertedTransform))
                return;

            // Only copy the area behind this control (plus room for the blur), not the whole window.
            // A full Snapshot() per control per frame was the main page bottleneck (11 full-window copies a frame).
            var totalMatrix = skiaContext.SkCanvas.TotalMatrix;
            var deviceBounds = totalMatrix.MapRect(SKRect.Create((float)_bounds.Width, (float)_bounds.Height));
            var deviceScale = Math.Max(Math.Abs(totalMatrix.ScaleX), Math.Abs(totalMatrix.ScaleY));
            var margin = (int)Math.Ceiling(BlurSigma * 3 * deviceScale) + 1;
            var snapshotBounds = SKRectI.Ceiling(deviceBounds);
            snapshotBounds.Inflate(margin, margin);

            // Trimmed to the surface by Skia, null if nothing is visible.
            using var backgroundSnapshot = skiaContext.SkSurface.Snapshot(snapshotBounds);
            if (backgroundSnapshot is null)
                return;

            // Snapshot origin is no longer the surface origin, offset it back to device space.
            var snapshotOrigin = new SKPoint(Math.Max(snapshotBounds.Left, 0), Math.Max(snapshotBounds.Top, 0));
            var shaderMatrix = SKMatrix.Concat(currentInvertedTransform, SKMatrix.CreateTranslation(snapshotOrigin.X, snapshotOrigin.Y));
            using var backdropShader = backgroundSnapshot.ToShader(SKShaderTileMode.Clamp,
                SKShaderTileMode.Clamp, LinearSampling, shaderMatrix);

            // Blur at reduced resolution: a sigma 10 blur has no detail left that needs full resolution,
            // so this is visually the same at a fraction of the cost. The surface is reused between frames.
            var blurWidth = Math.Max(1, (int)Math.Ceiling(_bounds.Width * BlurResolutionScale));
            var blurHeight = Math.Max(1, (int)Math.Ceiling(_bounds.Height * BlurResolutionScale));
            var blurred = GetBlurSurface(skiaContext.GrContext, blurWidth, blurHeight);
            if (blurred is null)
                return;

            var blurCanvas = blurred.Canvas;
            blurCanvas.Clear();
            blurCanvas.Save();
            // Sigma is in local units, Skia scales it with the canvas matrix.
            blurCanvas.Scale(BlurResolutionScale);
            using (var filter = SKImageFilter.CreateBlur(BlurSigma, BlurSigma, SKShaderTileMode.Clamp))
            using (var blurPaint = new SKPaint
            {
                Shader = backdropShader,
                ImageFilter = filter
            })
                blurCanvas.DrawRect(0, 0, (float)_bounds.Width, (float)_bounds.Height, blurPaint);
            blurCanvas.Restore();

            // Upscale back to the control size.
            using (var blurSnap = blurred.Snapshot())
                skiaContext.SkCanvas.DrawImage(
                    blurSnap,
                    SKRect.Create((float)_bounds.Width * BlurResolutionScale, (float)_bounds.Height * BlurResolutionScale),
                    SKRect.Create((float)_bounds.Width, (float)_bounds.Height),
                    LinearSampling);

            using var acrylicPaint = new SKPaint();
            acrylicPaint.IsAntialias = true;

            const double noiseOpacity = 0.0225;

            var tintColor = _material.TintColor;
            var tint = new SKColor(tintColor.R, tintColor.G, tintColor.B, tintColor.A);

            if (s_acrylicNoiseShader == null)
            {
                using (var stream = typeof(SkiaPlatform).Assembly.GetManifestResourceStream("Avalonia.Skia.Assets.NoiseAsset_256X256_PNG.png"))
                using (var bitmap = SKBitmap.Decode(stream))
                {
                    s_acrylicNoiseShader = SKShader.CreateBitmap(bitmap, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat)
                        .WithColorFilter(CreateAlphaColorFilter(noiseOpacity));
                }
            }

            using (var backdrop = SKShader.CreateColor(new SKColor(_material.MaterialColor.R, _material.MaterialColor.G, _material.MaterialColor.B, _material.MaterialColor.A)))
            using (var tintShader = SKShader.CreateColor(tint))
            using (var effectiveTint = SKShader.CreateCompose(backdrop, tintShader))
            using (var compose = SKShader.CreateCompose(effectiveTint, s_acrylicNoiseShader))
            {
                acrylicPaint.Shader = compose;
                acrylicPaint.IsAntialias = true;
                skiaContext.SkCanvas.DrawRect(0, 0, (float)_bounds.Width, (float)_bounds.Height, acrylicPaint);
            }
        }

        public Rect Bounds => _bounds.Inflate(4);

        public bool Equals(ICustomDrawOperation? other)
        {
            return other is BlurBehindRenderOperation op && op._bounds == _bounds && op._material.Equals(_material);
        }
    }

    public override void Render(DrawingContext context)
    {
        var mat = Material != null
            ? (ImmutableExperimentalAcrylicMaterial)Material.ToImmutable()
            : DefaultAcrylicMaterial;
        context.Custom(new BlurBehindRenderOperation(mat, new Rect(default, Bounds.Size)));
    }
}
