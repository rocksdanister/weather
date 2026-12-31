using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Drizzle.UI.Avalonia.UserControls;

/// <summary>
/// Acrylic tint and noise layer, same look as UWP CardBackgroundBrush. Draws no blur itself.<para>
/// The blur is Avalonia's backdrop effect (12.2+), set on the parent element (ContentControl.Card template in App.axaml,
/// add location overlay in MainWindow.axaml): BlurEffect Radius 33 (same as the old Skia sigma 10), BackdropEffectCache="Volatile".</para>
/// </summary>
public class AcrylicTintControl : Control
{
    public static readonly StyledProperty<ExperimentalAcrylicMaterial> MaterialProperty = AvaloniaProperty.Register<AcrylicTintControl, ExperimentalAcrylicMaterial>(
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

    static AcrylicTintControl()
    {
        AffectsRender<AcrylicTintControl>(MaterialProperty);
    }

    private static SKShader? s_acrylicNoiseShader;

    class AcrylicTintRenderOperation : ICustomDrawOperation
    {
        private readonly ImmutableExperimentalAcrylicMaterial _material;
        private readonly Rect _bounds;

        public AcrylicTintRenderOperation(ImmutableExperimentalAcrylicMaterial material, Rect bounds)
        {
            _material = material;
            _bounds = bounds;
        }

        public void Dispose()
        {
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

        public Rect Bounds => _bounds;

        public bool Equals(ICustomDrawOperation? other)
        {
            return other is AcrylicTintRenderOperation op && op._bounds == _bounds && op._material.Equals(_material);
        }
    }

    public override void Render(DrawingContext context)
    {
        var mat = Material != null
            ? (ImmutableExperimentalAcrylicMaterial)Material.ToImmutable()
            : DefaultAcrylicMaterial;
        context.Custom(new AcrylicTintRenderOperation(mat, new Rect(default, Bounds.Size)));
    }
}
