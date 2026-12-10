using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Nagi.Core
{
    // GlassTone for blurs WPF draws live, where there are no pixels to tone in advance.
    internal sealed class GlassToneEffect : ShaderEffect
    {
        private static readonly Lazy<PixelShader> Shader = new Lazy<PixelShader>(() =>
        {
            var shader = new PixelShader();
            shader.SetStreamSource(typeof(GlassToneEffect).Assembly.GetManifestResourceStream("Nagi.Core.Shaders.GlassTone.ps"));
            shader.Freeze();
            return shader;
        });

        public static readonly DependencyProperty InputProperty =
            RegisterPixelShaderSamplerProperty("Input", typeof(GlassToneEffect), 0);

        public static readonly DependencyProperty LiftProperty =
            RegisterPixelShaderSamplerProperty("Lift", typeof(GlassToneEffect), 1, SamplingMode.NearestNeighbor);

        public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register("Background", typeof(Point4D),
            typeof(GlassToneEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(0)));

        public static readonly DependencyProperty LightPaletteProperty = DependencyProperty.Register("LightPalette", typeof(double),
            typeof(GlassToneEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(1)));

        public GlassToneEffect()
        {
            PixelShader = Shader.Value;
            UpdateShaderValue(InputProperty);
            Use(GlassTone.None);
        }

        public Brush Input
        {
            get => (Brush)GetValue(InputProperty);
            set => SetValue(InputProperty, value);
        }

        public void Use(GlassTone tone)
        {
            var lift = new ImageBrush(tone.Table);
            lift.Freeze();
            SetValue(LiftProperty, lift);
            var color = tone.Background;
            SetValue(BackgroundProperty, new Point4D(color.R / 255.0, color.G / 255.0, color.B / 255.0, 1));
            SetValue(LightPaletteProperty, tone.LightPalette ? 1.0 : 0.0);
        }
    }
}
