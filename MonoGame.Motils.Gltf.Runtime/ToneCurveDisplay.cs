using System;
using Microsoft.Xna.Framework;

namespace MonoGame.Motils.Gltf.Runtime
{
    // The display curve shared by the C# side and DisplayEffect.fx. The scene target holds
    // linear radiance; this curve runs once in the display pass before the frame is presented.
    public static class ToneCurveDisplay
    {
        // 0 Reinhard, 1 Khronos PBR Neutral. Same encoding as the ToneCurve shader uniform.
        public static int Curve = 1;

        public static float ToDisplay(float linear)
        {
            float c = Math.Max(linear, 0f);

            if (Curve == 1)
            {
                const float startCompression = 0.8f - 0.04f;
                float offset = c < 0.08f ? c - 6.25f * c * c : 0.04f;
                float color = c - offset;

                if (color >= startCompression)
                {
                    const float d = 1.0f - startCompression;
                    color = 1.0f - d * d / (color + d - startCompression);
                }

                return (float)Math.Pow(Math.Max(color, 0f), 1.0 / 2.2);
            }

            return (float)Math.Pow(Math.Abs(c / (c + 1.0f)), 1.0 / 2.2);
        }

        public static float SceneRadiance(float display)
        {
            if (display <= 0f) return 0f;
            if (display >= 0.999f) return 4096f;

            float low = 0f;
            float high = 1f;
            for (int i = 0; i < 24 && ToDisplay(high) < display; i++)
                high *= 2f;

            for (int i = 0; i < 32; i++)
            {
                float mid = 0.5f * (low + high);
                if (ToDisplay(mid) < display) low = mid;
                else high = mid;
            }

            return 0.5f * (low + high);
        }

        // A colour authored in display space, ready to clear a linear target with.
        public static Vector4 SceneClear(Color display)
        {
            return new Vector4(
                SceneRadiance(display.R / 255f),
                SceneRadiance(display.G / 255f),
                SceneRadiance(display.B / 255f),
                display.A / 255f);
        }
    }
}
