using System;
using System.IO;
using System.Threading.Tasks;
using MonoGame.Motils.Gltf.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Turns an equirectangular (lat-long) LDR image into a mip-mapped Texture2D the model
    // shader looks up by direction. Level 0 is the mirror image. Every level above it is
    // convolved with GGX at that level's roughness, stored as gamma bytes because the
    // shader decodes them with gammaToLinear.
    public static class EnvironmentMap
    {
        private const string DefaultResourceName = "MonoGame.Motils.Gltf.Runtime.Assets.DefaultEnvironment.png";

        // Loads an equirectangular PNG/JPEG and builds the full GGX prefiltered mip chain.
        // Returns null when the file is missing or unreadable, so callers fall back to the
        // untextured lighting path instead of throwing.
        public static Texture2D LoadEquirect(GraphicsDevice graphicsDevice, string path)
        {
            if (graphicsDevice == null || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            try
            {
                using (var stream = File.OpenRead(path))
                    return LoadEquirect(graphicsDevice, stream, Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                Log.Line($"[EnvMap] Could not load {path}: {ex.Message}");
                return null;
            }
        }

        // Loads the default environment image packed inside this assembly.
        public static Texture2D LoadDefaultEquirect(GraphicsDevice graphicsDevice)
        {
            if (graphicsDevice == null) return null;

            try
            {
                using (Stream stream = typeof(EnvironmentMap).Assembly
                           .GetManifestResourceStream(DefaultResourceName))
                {
                    if (stream == null)
                    {
                        Log.Line("[EnvMap] default environment resource is missing");
                        return null;
                    }

                    return LoadEquirect(graphicsDevice, stream, "DefaultEnvironment.png");
                }
            }
            catch (Exception ex)
            {
                Log.Line($"[EnvMap] Could not load the default environment: {ex.Message}");
                return null;
            }
        }

        // Builds the prefiltered mip chain from an equirectangular image stream.
        public static Texture2D LoadEquirect(GraphicsDevice graphicsDevice, Stream stream, string name = null)
        {
            Color[] baseLevel = ReadLdrSamples(graphicsDevice, stream, out int width, out int height);
            if (baseLevel == null) return null;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = new Texture2D(graphicsDevice, width, height, true, SurfaceFormat.Color);
            result.SetData(0, null, baseLevel, 0, baseLevel.Length);
            BuildMips(result, baseLevel, width, height);

            Log.Line($"[EnvMap] {name ?? "stream"}: {width}x{height}, {result.LevelCount} mips, " +
                     $"GGX prefilter {watch.ElapsedMilliseconds} ms");
            return result;
        }

        // Reads a PNG or JPEG equirectangular image into raw samples. Needs a GraphicsDevice,
        // so a worker thread cannot call it.
        public static Color[] ReadLdrSamples(GraphicsDevice graphicsDevice, string path,
            out int width, out int height)
        {
            width = 0;
            height = 0;

            if (graphicsDevice == null || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            try
            {
                using (var stream = File.OpenRead(path))
                    return ReadLdrSamples(graphicsDevice, stream, out width, out height);
            }
            catch (Exception ex)
            {
                Log.Line($"[EnvMap] Could not load {path}: {ex.Message}");
                return null;
            }
        }

        private static Color[] ReadLdrSamples(GraphicsDevice graphicsDevice, Stream stream,
            out int width, out int height)
        {
            width = 0;
            height = 0;

            if (graphicsDevice == null || stream == null) return null;

            using (var source = Texture2D.FromStream(graphicsDevice, stream))
            {
                width = source.Width;
                height = source.Height;
                var samples = new Color[width * height];
                source.GetData(samples);
                return samples;
            }
        }

        // Builds the roughness chain the shader indexes. Level 0 is the mirror image the
        // caller wrote; every level above it is convolved with GGX at that level's
        // roughness. Roughness for a level is level / (LevelCount - 2), which is exactly
        // the scale the renderer hands the sampler as EnvRoughnessMipScale.
        private static void BuildMips(Texture2D texture, Color[] baseLevel, int width, int height)
        {
            int levels = texture.LevelCount;
            int roughnessLevels = Math.Max(1, levels - 2);

            // Decode the base level to linear once: every gather reads it.
            var source = new float[baseLevel.Length * 3];
            for (int i = 0; i < baseLevel.Length; i++)
            {
                Color texel = baseLevel[i];
                source[i * 3] = GammaByteToLinear(texel.R);
                source[i * 3 + 1] = GammaByteToLinear(texel.G);
                source[i * 3 + 2] = GammaByteToLinear(texel.B);
            }

            int previousWidth = width;
            int previousHeight = height;

            for (int level = 1; level < levels; level++)
            {
                int levelWidth = Math.Max(1, previousWidth / 2);
                int levelHeight = Math.Max(1, previousHeight / 2);
                float roughness = Math.Min(1f, level / (float)roughnessLevels);

                // Narrow lobes converge with fewer samples than wide ones.
                int samples = roughness < 0.2f ? 16 : roughness < 0.5f ? 32 : 64;
                var next = new Color[levelWidth * levelHeight];

                Parallel.For(0, levelHeight, y =>
                {
                    for (int x = 0; x < levelWidth; x++)
                    {
                        Vector3 direction = DirectionFromEquirectUv(
                            (x + 0.5f) / levelWidth, (y + 0.5f) / levelHeight);
                        Vector3 radiance = PrefilterDirection(source, width, height,
                            direction, roughness, samples);
                        next[y * levelWidth + x] = new Color(
                            LinearToGammaByte(radiance.X),
                            LinearToGammaByte(radiance.Y),
                            LinearToGammaByte(radiance.Z));
                    }
                });

                texture.SetData(level, null, next, 0, next.Length);
                previousWidth = levelWidth;
                previousHeight = levelHeight;
            }
        }

        // Inverse of the shader's Function3dCubeMapNormalTo2dSphericalUvCoordinates:
        // u = atan2(z, x)/2pi + 0.5 and v = -asin(y)/pi + 0.5, so v = 0 is straight up.
        private static Vector3 DirectionFromEquirectUv(float u, float v)
        {
            float latitude = (0.5f - v) * MathF.PI;
            float longitude = (u - 0.5f) * 2f * MathF.PI;
            float cosLatitude = MathF.Cos(latitude);

            return new Vector3(
                cosLatitude * MathF.Cos(longitude),
                MathF.Sin(latitude),
                cosLatitude * MathF.Sin(longitude));
        }

        // GGX convolved radiance around one direction, importance sampled with a Hammersley
        // set. The split-sum approximation assumes view equals normal, as the shader does.
        private static Vector3 PrefilterDirection(float[] source, int width, int height,
            Vector3 normal, float roughness, int samples)
        {
            if (roughness <= 0.001f)
                return SampleLinear(source, width, height, normal);

            float alpha = roughness * roughness;
            float alphaSquared = alpha * alpha;

            Vector3 up = MathF.Abs(normal.Y) < 0.999f ? Vector3.UnitY : Vector3.UnitX;
            Vector3 tangent = Vector3.Normalize(Vector3.Cross(up, normal));
            Vector3 bitangent = Vector3.Cross(normal, tangent);

            float red = 0f;
            float green = 0f;
            float blue = 0f;
            float totalWeight = 0f;

            for (int i = 0; i < samples; i++)
            {
                float xi1 = RadicalInverse(i, 2);
                float xi2 = RadicalInverse(i, 3);

                float phi = 2f * MathF.PI * xi1;
                float cosTheta = MathF.Sqrt((1f - xi2) / (1f + (alphaSquared - 1f) * xi2));
                float sinTheta = MathF.Sqrt(MathF.Max(0f, 1f - cosTheta * cosTheta));

                Vector3 halfway = tangent * (sinTheta * MathF.Cos(phi)) +
                                  bitangent * (sinTheta * MathF.Sin(phi)) +
                                  normal * cosTheta;

                Vector3 light = 2f * Vector3.Dot(normal, halfway) * halfway - normal;
                float nDotL = MathF.Max(0f, Vector3.Dot(normal, light));
                if (nDotL <= 0f) continue;

                Vector3 radiance = SampleLinear(source, width, height, light);
                red += radiance.X * nDotL;
                green += radiance.Y * nDotL;
                blue += radiance.Z * nDotL;
                totalWeight += nDotL;
            }

            if (totalWeight <= 0f)
                return SampleLinear(source, width, height, normal);

            float inverse = 1f / totalWeight;
            return new Vector3(red * inverse, green * inverse, blue * inverse);
        }

        // Bilinear read of the decoded base level in linear light; longitude wraps and
        // latitude clamps, at the direction's equirect coordinate.
        private static Vector3 SampleLinear(float[] source, int width, int height, Vector3 direction)
        {
            float u = MathF.Atan2(direction.Z, direction.X) * 0.15915494f + 0.5f;
            u -= MathF.Floor(u);
            float v = -MathF.Asin(MathHelper.Clamp(direction.Y, -1f, 1f)) * 0.31830989f + 0.5f;

            float fx = u * width - 0.5f;
            float fy = MathHelper.Clamp(v, 0f, 1f) * height - 0.5f;

            int x0 = (int)MathF.Floor(fx);
            int y0 = (int)MathF.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            int i00 = LinearIndex(x0, y0, width, height);
            int i10 = LinearIndex(x0 + 1, y0, width, height);
            int i01 = LinearIndex(x0, y0 + 1, width, height);
            int i11 = LinearIndex(x0 + 1, y0 + 1, width, height);

            float red = Blend(source[i00 * 3], source[i10 * 3], source[i01 * 3], source[i11 * 3], tx, ty);
            float green = Blend(source[i00 * 3 + 1], source[i10 * 3 + 1], source[i01 * 3 + 1], source[i11 * 3 + 1], tx, ty);
            float blue = Blend(source[i00 * 3 + 2], source[i10 * 3 + 2], source[i01 * 3 + 2], source[i11 * 3 + 2], tx, ty);

            return new Vector3(red, green, blue);
        }

        private static int LinearIndex(int x, int y, int width, int height)
        {
            if (y < 0) y = 0;
            else if (y >= height) y = height - 1;

            x %= width;
            if (x < 0) x += width;

            return y * width + x;
        }

        private static float Blend(float a, float b, float c, float d, float fx, float fy)
        {
            float top = a + (b - a) * fx;
            float bottom = c + (d - c) * fx;
            return top + (bottom - top) * fy;
        }

        // Van der Corput: the base-b radical inverse the Hammersley set is built from.
        private static float RadicalInverse(int index, int baseValue)
        {
            float result = 0f;
            float fraction = 1f / baseValue;

            while (index > 0)
            {
                result += (index % baseValue) * fraction;
                index /= baseValue;
                fraction /= baseValue;
            }

            return result;
        }

        // The shader samples these bytes and calls gammaToLinear on them, so the stored
        // value is gamma-encoded light; the filter undoes that before averaging and puts
        // it back afterwards.
        private static float GammaByteToLinear(byte value)
        {
            float gamma = value / 255f;
            return gamma <= 0f ? 0f : MathF.Pow(gamma, 2.2f);
        }

        private static byte LinearToGammaByte(float linear)
        {
            if (linear <= 0f) return 0;

            float gamma = MathF.Pow(linear, 1f / 2.2f);
            int value = (int)(gamma * 255f + 0.5f);
            return (byte)(value > 255 ? 255 : value);
        }
    }
}
