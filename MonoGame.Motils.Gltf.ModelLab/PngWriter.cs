using System;
using System.IO;
using System.IO.Compression;

namespace MonoGame.Motils.Gltf.ModelLab
{
    // Minimal PNG writer for the textures that the generated models embed. It writes
    // the PNG chunks and the zlib stream itself so ModelLab stays free of image libraries.
    public static class PngWriter
    {
        // 64x64 colour checker: four bright colours in a 2x2 block, repeated once, with
        // thin white grid lines. Sampling it past UV 1 proves repeat, clamp and transform.
        public static byte[] CreateTestPattern(int size = 64)
        {
            var rgb = new byte[size * size * 3];
            byte[][] palette =
            {
                new byte[] { 40, 210, 230 },   // cyan
                new byte[] { 245, 105, 70 },   // coral
                new byte[] { 250, 200, 60 },   // amber
                new byte[] { 140, 90, 235 }    // violet
            };

            int cell = size / 4;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int cx = x / cell;
                    int cy = y / cell;
                    bool grid = x % cell == 0 || y % cell == 0;
                    byte[] color = grid ? new byte[] { 245, 245, 245 } : palette[((cx & 1) + (cy & 1) * 2)];
                    int p = (y * size + x) * 3;
                    rgb[p] = color[0];
                    rgb[p + 1] = color[1];
                    rgb[p + 2] = color[2];
                }
            }

            return EncodeRgb(size, size, rgb);
        }

        // RGBA cutout: a striped disc on a transparent field. A viewer that ignores
        // alphaMode MASK draws the whole striped square.
        public static byte[] CreateAlphaMaskPattern(int size = 64)
        {
            var rgba = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size - 0.5f;
                    float ny = (y + 0.5f) / size - 0.5f;
                    bool inside = nx * nx + ny * ny < 0.36f * 0.36f;
                    bool stripe = ((x + y) / 8) % 2 == 0;
                    int p = (y * size + x) * 4;
                    rgba[p] = stripe ? (byte)255 : (byte)80;
                    rgba[p + 1] = stripe ? (byte)215 : (byte)230;
                    rgba[p + 2] = stripe ? (byte)60 : (byte)255;
                    rgba[p + 3] = inside ? (byte)255 : (byte)0;
                }
            }

            return EncodeRgba(size, size, rgba);
        }

        // RGBA blend: a warm glowing ring with partial alpha. A viewer that ignores
        // alphaMode BLEND draws the whole square opaque.
        public static byte[] CreateAlphaBlendPattern(int size = 64)
        {
            var rgba = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size - 0.5f;
                    float ny = (y + 0.5f) / size - 0.5f;
                    float r = MathF.Sqrt(nx * nx + ny * ny);
                    bool inside = r < 0.38f && r > 0.16f;
                    int p = (y * size + x) * 4;
                    rgba[p] = 255;
                    rgba[p + 1] = (byte)(120 + 90 * (1f - r * 2f));
                    rgba[p + 2] = 45;
                    rgba[p + 3] = inside ? (byte)150 : (byte)0;
                }
            }

            return EncodeRgba(size, size, rgba);
        }

        // Tangent-space normal map of 4x4 dome bumps. A viewer that ignores normalTexture
        // draws a flat coloured panel with no dimples.
        public static byte[] CreateNormalMap(int size = 64)
        {
            var rgb = new byte[size * size * 3];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 4f;
                    float v = (y + 0.5f) / size * 4f;
                    float dx = u - MathF.Floor(u) - 0.5f;
                    float dy = v - MathF.Floor(v) - 0.5f;
                    float h = MathF.Exp(-(dx * dx + dy * dy) / 0.035f);
                    float slopeX = -h * (2f * dx / 0.035f) * 4f * 0.07f;
                    float slopeY = -h * (2f * dy / 0.035f) * 4f * 0.07f;
                    float inv = 1f / MathF.Sqrt(slopeX * slopeX + slopeY * slopeY + 1f);
                    var n = new float[] { slopeX * inv, slopeY * inv, inv };
                    int p = (y * size + x) * 3;
                    for (int c = 0; c < 3; c++)
                        rgb[p + c] = (byte)Math.Clamp(n[c] * 127.5f + 127.5f, 0f, 255f);
                }
            }

            return EncodeRgb(size, size, rgb);
        }

        // Metallic/roughness map: polished metal on the left half, matte dielectric on the
        // right half, AO white. A viewer that ignores metallicRoughnessTexture shows a
        // uniform surface instead of the split.
        public static byte[] CreateMetalRoughPattern(int size = 64)
        {
            var rgb = new byte[size * size * 3];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool metal = x < size / 2;
                    int p = (y * size + x) * 3;
                    rgb[p] = 255;                       // AO
                    rgb[p + 1] = metal ? (byte)22 : (byte)225;   // roughness
                    rgb[p + 2] = metal ? (byte)255 : (byte)0;    // metalness
                }
            }

            return EncodeRgb(size, size, rgb);
        }

        // Occlusion map: dark grid lines in the red channel. A viewer that ignores
        // occlusionTexture draws a plain white panel with no dark grid.
        public static byte[] CreateOcclusionPattern(int size = 64)
        {
            var rgb = new byte[size * size * 3];
            int cell = size / 4;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool line = x % cell < 3 || y % cell < 3;
                    byte ao = line ? (byte)30 : (byte)255;
                    int p = (y * size + x) * 3;
                    rgb[p] = ao;
                    rgb[p + 1] = 255;
                    rgb[p + 2] = 255;
                }
            }

            return EncodeRgb(size, size, rgb);
        }

        // Emissive map: a warm glowing ring and core on black. A viewer that ignores
        // emissiveTexture shows a black panel with no glow.
        public static byte[] CreateEmissivePattern(int size = 64)
        {
            var rgb = new byte[size * size * 3];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size - 0.5f;
                    float ny = (y + 0.5f) / size - 0.5f;
                    float r = MathF.Sqrt(nx * nx + ny * ny);
                    bool ring = MathF.Abs(r - 0.31f) < 0.07f;
                    bool core = r < 0.10f;
                    int p = (y * size + x) * 3;
                    if (ring)
                    {
                        rgb[p] = 255;
                        rgb[p + 1] = 150;
                        rgb[p + 2] = 35;
                    }
                    else if (core)
                    {
                        rgb[p] = 255;
                        rgb[p + 1] = 235;
                        rgb[p + 2] = 160;
                    }
                }
            }

            return EncodeRgb(size, size, rgb);
        }

        // Deep night sky for the stage porthole: a navy gradient with teal and magenta
        // nebula glow, scattered stars, a golden crescent moon and a small ringed planet.
        public static byte[] CreateStarfield(int size = 256)
        {
            var rgb = new byte[size * size * 3];
            uint seed = 0x5EED1234u;

            float NextFloat()
            {
                seed = seed * 1664525u + 1013904223u;
                return (seed >> 8) / 16777216f;
            }

            const int starCount = 200;
            var starX = new float[starCount];
            var starY = new float[starCount];
            var starR = new float[starCount];
            var starB = new float[starCount];
            var starTint = new float[starCount];
            for (int i = 0; i < starCount; i++)
            {
                starX[i] = NextFloat();
                starY[i] = NextFloat();
                float pick = NextFloat();
                starR[i] = pick > 0.94f ? 0.010f + NextFloat() * 0.006f : 0.0022f + NextFloat() * 0.0035f;
                starB[i] = 0.35f + NextFloat() * 0.65f;
                starTint[i] = NextFloat();
            }

            const float moonX = 0.73f;
            const float moonY = 0.25f;
            const float moonR = 0.135f;
            const float planetX = 0.255f;
            const float planetY = 0.68f;
            const float planetR = 0.055f;

            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float r = MathF.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f));

                    // Deep navy base with a soft central glow and a dark rim.
                    float glow = MathF.Max(0f, 1f - r * 1.35f);
                    float red = 0.010f + 0.028f * glow;
                    float green = 0.018f + 0.050f * glow;
                    float blue = 0.065f + 0.120f * glow;

                    // Teal and magenta nebula clouds.
                    float nebulaA = MathF.Exp(-((u - 0.30f) * (u - 0.30f) / 0.055f + (v - 0.62f) * (v - 0.62f) / 0.035f));
                    float nebulaB = MathF.Exp(-((u - 0.68f) * (u - 0.68f) / 0.05f + (v - 0.56f) * (v - 0.56f) / 0.045f));
                    float nebulaC = MathF.Exp(-((u - 0.48f) * (u - 0.48f) / 0.09f + (v - 0.42f) * (v - 0.42f) / 0.03f));
                    red += 0.16f * nebulaB + 0.05f * nebulaC + 0.015f * nebulaA;
                    green += 0.05f * nebulaB + 0.09f * nebulaA + 0.045f * nebulaC;
                    blue += 0.15f * nebulaB + 0.16f * nebulaA + 0.13f * nebulaC;

                    // Stars with a soft halo and a bright core.
                    for (int i = 0; i < starCount; i++)
                    {
                        float dx = u - starX[i];
                        float dy = v - starY[i];
                        float d2 = dx * dx + dy * dy;
                        if (d2 > 0.0045f) continue;
                        float rr = starR[i];
                        float halo = MathF.Exp(-d2 / (rr * rr * 9f)) * 0.55f;
                        float core = MathF.Exp(-d2 / (rr * rr * 0.9f));
                        float light = (halo + core) * starB[i];
                        float tint = starTint[i];
                        red += light * (0.82f + 0.18f * tint);
                        green += light * (0.88f + 0.05f * tint);
                        blue += light * (1.0f - 0.18f * tint);
                    }

                    // Golden crescent moon: one disc minus a second, offset disc.
                    float dxm = u - moonX;
                    float dym = v - moonY;
                    float distMoon = MathF.Sqrt(dxm * dxm + dym * dym);
                    float dxc = u - (moonX - 0.058f);
                    float dyc = v - (moonY - 0.020f);
                    float distCut = MathF.Sqrt(dxc * dxc + dyc * dyc);
                    if (distMoon < moonR && distCut > moonR * 0.88f)
                    {
                        float edge = Math.Clamp((moonR - distMoon) / 0.014f, 0f, 1f);
                        red += edge * 1.05f;
                        green += edge * 0.88f;
                        blue += edge * 0.52f;
                    }
                    else if (distMoon < moonR * 1.6f)
                    {
                        float halo = MathF.Exp(-(distMoon - moonR) * 30f) * 0.28f;
                        red += halo * 0.55f;
                        green += halo * 0.42f;
                        blue += halo * 0.22f;
                    }

                    // Small ringed planet with a tilted ring.
                    float dxp = u - planetX;
                    float dyp = v - planetY;
                    float distPlanet = MathF.Sqrt(dxp * dxp + dyp * dyp);
                    const float tilt = -0.42f;
                    float rx = dxp * MathF.Cos(tilt) - dyp * MathF.Sin(tilt);
                    float ry = dxp * MathF.Sin(tilt) + dyp * MathF.Cos(tilt);
                    float ringDist = MathF.Sqrt(rx * rx / 0.0036f + ry * ry / 0.00022f);
                    if (distPlanet < planetR)
                    {
                        float band = 0.5f + 0.5f * MathF.Sin((dxp * 0.6f + dyp * 1.1f) * 160f);
                        red += 0.96f - 0.18f * band;
                        green += 0.58f + 0.16f * band;
                        blue += 0.40f + 0.10f * band;
                    }
                    else if (ringDist < 1f && ringDist > 0.58f)
                    {
                        float alpha = Math.Clamp((1f - ringDist) * 6f, 0f, 1f) * Math.Clamp((ringDist - 0.58f) * 9f, 0f, 1f);
                        float inFront = ry > 0f ? 0.35f : 1f;
                        red += alpha * inFront * 1.05f;
                        green += alpha * inFront * 0.82f;
                        blue += alpha * inFront * 0.58f;
                    }

                    int p = (y * size + x) * 3;
                    rgb[p] = (byte)Math.Clamp(red * 255f, 0f, 255f);
                    rgb[p + 1] = (byte)Math.Clamp(green * 255f, 0f, 255f);
                    rgb[p + 2] = (byte)Math.Clamp(blue * 255f, 0f, 255f);
                }
            }

            return EncodeRgb(size, size, rgb);
        }

        // Dark art-deco stage floor: lacquer navy with a warm golden sunburst, ring lines and
        // tiny star specks. The drawing uses world metres so circles stay round on the floor.
        public static byte[] CreateStageFloor(int width = 512, int height = 256)
        {
            const float floorWidth = 11.0f;
            const float floorDepth = 5.2f;
            var rgb = new byte[width * height * 3];
            uint seed = 91u;

            float NextFloat()
            {
                seed = seed * 1664525u + 1013904223u;
                return (seed >> 8) / 16777216f;
            }

            const int speckCount = 110;
            var speckX = new float[speckCount];
            var speckZ = new float[speckCount];
            var speckB = new float[speckCount];
            for (int i = 0; i < speckCount; i++)
            {
                speckX[i] = (NextFloat() - 0.5f) * floorWidth;
                speckZ[i] = (NextFloat() - 0.5f) * floorDepth;
                speckB[i] = 0.25f + NextFloat() * 0.55f;
            }

            for (int y = 0; y < height; y++)
            {
                float v = 1f - (y + 0.5f) / height;
                float z = (v - 0.5f) * floorDepth;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    float wx = (u - 0.5f) * floorWidth;
                    float r = MathF.Sqrt(wx * wx + z * z);
                    float angle = MathF.Atan2(z, wx);

                    float glow = MathF.Exp(-r * r / 4.6f);
                    float red = 0.030f + 0.075f * glow;
                    float green = 0.045f + 0.085f * glow;
                    float blue = 0.095f + 0.13f * glow;

                    // Soft art-deco sunburst rays.
                    float rays = 0.5f + 0.5f * MathF.Cos(angle * 24f);
                    float rayFade = Math.Clamp(1.15f - r / 2.6f, 0f, 1f) * glow;
                    float ray = MathF.Pow(rays, 3f) * rayFade * 0.32f;
                    red += ray * 0.95f;
                    green += ray * 0.68f;
                    blue += ray * 0.28f;

                    // Concentric gold rings and a fine outer border line.
                    float rings = 0f;
                    float[] ringRadii = { 0.62f, 1.05f, 1.62f, 2.25f };
                    foreach (float rr in ringRadii)
                    {
                        float band = MathF.Abs(r - rr);
                        if (band < 0.035f) rings = MathF.Max(rings, 1f - band / 0.035f);
                    }
                    float border = MathF.Min(MathF.Min(wx + floorWidth * 0.5f, floorWidth * 0.5f - wx),
                                         MathF.Min(z + floorDepth * 0.5f, floorDepth * 0.5f - z));
                    float borderLine = MathF.Abs(border - 0.12f) < 0.022f ? 1f : 0f;
                    float gold = MathF.Max(rings * 0.86f, borderLine * 0.78f);
                    red += gold * 0.94f;
                    green += gold * 0.70f;
                    blue += gold * 0.34f;

                    // Small star specks scattered over the lacquer.
                    for (int i = 0; i < speckCount; i++)
                    {
                        float dx = wx - speckX[i];
                        float dz = z - speckZ[i];
                        float d2 = dx * dx + dz * dz;
                        if (d2 > 0.006f) continue;
                        float light = MathF.Exp(-d2 / 0.0009f) * speckB[i];
                        red += light * 0.9f;
                        green += light * 0.78f;
                        blue += light * 0.55f;
                    }

                    int p = (y * width + x) * 3;
                    rgb[p] = (byte)Math.Clamp(red * 255f, 0f, 255f);
                    rgb[p + 1] = (byte)Math.Clamp(green * 255f, 0f, 255f);
                    rgb[p + 2] = (byte)Math.Clamp(blue * 255f, 0f, 255f);
                }
            }

            return EncodeRgb(width, height, rgb);
        }

        // Polished mirror-ice floor: steel-blue crystal facets in a diamond lattice with bright
        // bevel seams, a silver sunburst with concentric rings, and small gem sparkles.
        // The drawing uses world metres so circles stay round on the floor.
        public static byte[] CreateCrystalFloor(int width = 512, int height = 256)
        {
            const float floorWidth = 11.0f;
            const float floorDepth = 5.2f;
            const float cell = 0.62f;
            var rgb = new byte[width * height * 3];
            uint seed = 377u;

            float NextFloat()
            {
                seed = seed * 1664525u + 1013904223u;
                return (seed >> 8) / 16777216f;
            }

            const int speckCount = 130;
            var speckX = new float[speckCount];
            var speckZ = new float[speckCount];
            var speckB = new float[speckCount];
            for (int i = 0; i < speckCount; i++)
            {
                speckX[i] = (NextFloat() - 0.5f) * floorWidth;
                speckZ[i] = (NextFloat() - 0.5f) * floorDepth;
                speckB[i] = 0.30f + NextFloat() * 0.60f;
            }

            float[] ringRadii = { 0.66f, 1.12f, 1.70f, 2.34f };
            for (int y = 0; y < height; y++)
            {
                float v = 1f - (y + 0.5f) / height;
                float z = (v - 0.5f) * floorDepth;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    float wx = (u - 0.5f) * floorWidth;
                    float r = MathF.Sqrt(wx * wx + z * z);
                    float angle = MathF.Atan2(z, wx);

                    // Mirror ice base with a soft bright heart under the glass star.
                    float glow = MathF.Exp(-r * r / 7.0f);
                    float red = 0.16f + 0.15f * glow;
                    float green = 0.22f + 0.18f * glow;
                    float blue = 0.34f + 0.24f * glow;

                    // Diamond facet lattice with beveled seams.
                    float a = (wx + z) / cell;
                    float b = (wx - z) / cell;
                    int ia = (int)MathF.Floor(a);
                    int ib = (int)MathF.Floor(b);
                    float fa = a - ia;
                    float fb = b - ib;
                    bool upper = fa + fb > 1f;
                    uint salt = unchecked((uint)(ia * 374761393 + ib * 668265263 + (upper ? 11111 : 22222)));
                    salt = unchecked((salt ^ (salt >> 13)) * 1274126177u);
                    salt ^= salt >> 16;
                    float h = (salt & 0xFFFFFF) / 16777216f;
                    float depth = upper ? (fa + fb - 1f) : (1f - fa - fb);
                    float facet = (h - 0.5f) * 0.26f * (0.40f + 0.60f * depth);
                    red += facet;
                    green += facet * 1.1f;
                    blue += facet * 1.3f;

                    float edge = MathF.Min(MathF.Min(MathF.Min(fa, 1f - fa), MathF.Min(fb, 1f - fb)),
                        MathF.Abs(fa + fb - 1f) * 0.7071f);
                    float seam = Math.Clamp(1f - edge / 0.07f, 0f, 1f);
                    float seamLine = seam * seam * 0.36f;
                    red += seamLine * 0.72f;
                    green += seamLine * 0.86f;
                    blue += seamLine;

                    // Silver sunburst rays.
                    float rays = MathF.Pow(0.5f + 0.5f * MathF.Cos(angle * 12f), 6f);
                    float rayFade = Math.Clamp(1.25f - r / 2.8f, 0f, 1f) * glow;
                    float ray = rays * rayFade * 0.40f;
                    red += ray * 0.85f;
                    green += ray * 0.93f;
                    blue += ray;

                    // Concentric silver rings and a fine border line.
                    float rings = 0f;
                    foreach (float rr in ringRadii)
                    {
                        float band = MathF.Abs(r - rr);
                        if (band < 0.04f) rings = MathF.Max(rings, 1f - band / 0.04f);
                    }
                    float border = MathF.Min(MathF.Min(wx + floorWidth * 0.5f, floorWidth * 0.5f - wx),
                                         MathF.Min(z + floorDepth * 0.5f, floorDepth * 0.5f - z));
                    float borderLine = MathF.Abs(border - 0.12f) < 0.024f ? 1f : 0f;
                    float silver = MathF.Max(rings * 0.82f, borderLine * 0.76f);
                    red += silver * 0.82f;
                    green += silver * 0.90f;
                    blue += silver * 0.98f;

                    // Small gem sparkles on the ice.
                    for (int i = 0; i < speckCount; i++)
                    {
                        float dx = wx - speckX[i];
                        float dz = z - speckZ[i];
                        float d2 = dx * dx + dz * dz;
                        if (d2 > 0.006f) continue;
                        float light = MathF.Exp(-d2 / 0.0009f) * speckB[i];
                        red += light * 0.80f;
                        green += light * 0.90f;
                        blue += light;
                    }

                    int p = (y * width + x) * 3;
                    rgb[p] = (byte)Math.Clamp(red * 255f, 0f, 255f);
                    rgb[p + 1] = (byte)Math.Clamp(green * 255f, 0f, 255f);
                    rgb[p + 2] = (byte)Math.Clamp(blue * 255f, 0f, 255f);
                }
            }

            return EncodeRgb(width, height, rgb);
        }

        // Back-wall facet texture: dark sapphire and violet crystal cells in a diamond
        // lattice with pale icy bevel seams.
        public static byte[] CreateCrystalWall(int size = 256)
        {
            const float cells = 8f;
            var rgb = new byte[size * size * 3];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float a = u * cells;
                    float b = v * cells;
                    int ia = (int)MathF.Floor(a);
                    int ib = (int)MathF.Floor(b);
                    float fa = a - ia;
                    float fb = b - ib;
                    bool upper = fa + fb > 1f;
                    uint salt = unchecked((uint)(ia * 374761393 + ib * 668265263 + (upper ? 13331 : 24442)));
                    salt = unchecked((salt ^ (salt >> 13)) * 1274126177u);
                    salt ^= salt >> 16;
                    float h = (salt & 0xFFFFFF) / 16777216f;
                    float depth = upper ? (fa + fb - 1f) : (1f - fa - fb);

                    float edge = MathF.Min(MathF.Min(MathF.Min(fa, 1f - fa), MathF.Min(fb, 1f - fb)),
                        MathF.Abs(fa + fb - 1f) * 0.7071f);
                    float seam = Math.Clamp(1f - edge / 0.05f, 0f, 1f);
                    float seamLine = seam * seam;

                    float facet = (0.35f + 0.65f * h) * (0.50f + 0.50f * depth);
                    float red = 0.030f + 0.14f * facet + 0.32f * seamLine + 0.06f * h * depth;
                    float green = 0.048f + 0.26f * facet * (0.65f + 0.55f * h) + 0.42f * seamLine;
                    float blue = 0.120f + 0.50f * facet + 0.56f * seamLine;

                    int p = (y * size + x) * 3;
                    rgb[p] = (byte)Math.Clamp(red * 255f, 0f, 255f);
                    rgb[p + 1] = (byte)Math.Clamp(green * 255f, 0f, 255f);
                    rgb[p + 2] = (byte)Math.Clamp(blue * 255f, 0f, 255f);
                }
            }

            return EncodeRgb(size, size, rgb);
        }

        public static byte[] EncodeRgb(int width, int height, byte[] rgb)
        {
            if (rgb == null || rgb.Length != width * height * 3)
                throw new ArgumentException("RGB buffer size does not match the image size.");
            return Encode(width, height, rgb, 3);
        }

        public static byte[] EncodeRgba(int width, int height, byte[] rgba)
        {
            if (rgba == null || rgba.Length != width * height * 4)
                throw new ArgumentException("RGBA buffer size does not match the image size.");
            return Encode(width, height, rgba, 4);
        }

        private static byte[] Encode(int width, int height, byte[] pixels, int channels)
        {
            using (var output = new MemoryStream())
            {
                output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

                using (var header = new MemoryStream())
                using (var w = new BinaryWriter(header))
                {
                    w.Write(ToBigEndian(width));
                    w.Write(ToBigEndian(height));
                    w.Write((byte)8);                          // bits per channel
                    w.Write((byte)(channels == 4 ? 6 : 2));    // colour type 6 RGBA / 2 RGB
                    w.Write((byte)0);                          // compression
                    w.Write((byte)0);                          // filter
                    w.Write((byte)0);                          // interlace
                    w.Flush();
                    WriteChunk(output, "IHDR", header.ToArray());
                }

                int rowBytes = width * channels;
                byte[] raw = new byte[height * (rowBytes + 1)];
                for (int y = 0; y < height; y++)
                {
                    int dst = y * (rowBytes + 1);
                    raw[dst] = 0;   // filter type 0: none
                    Buffer.BlockCopy(pixels, y * rowBytes, raw, dst + 1, rowBytes);
                }

                using (var idat = new MemoryStream())
                {
                    idat.WriteByte(0x78);
                    idat.WriteByte(0x01);
                    using (var deflate = new DeflateStream(idat, CompressionLevel.Optimal, true))
                    {
                        deflate.Write(raw, 0, raw.Length);
                    }
                    uint adler = Adler32(raw);
                    idat.WriteByte((byte)(adler >> 24));
                    idat.WriteByte((byte)(adler >> 16));
                    idat.WriteByte((byte)(adler >> 8));
                    idat.WriteByte((byte)adler);
                    WriteChunk(output, "IDAT", idat.ToArray());
                }

                WriteChunk(output, "IEND", new byte[0]);
                return output.ToArray();
            }
        }

        private static void WriteChunk(Stream output, string type, byte[] data)
        {
            byte[] typeBytes =
            {
                (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3]
            };
            output.Write(ToBigEndian(data.Length), 0, 4);
            output.Write(typeBytes, 0, 4);
            output.Write(data, 0, data.Length);

            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc(crc, typeBytes);
            crc = UpdateCrc(crc, data);
            crc ^= 0xFFFFFFFFu;
            output.Write(ToBigEndian((int)crc), 0, 4);
        }

        private static byte[] ToBigEndian(int value) =>
            new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };

        private static uint Adler32(byte[] data)
        {
            const uint mod = 65521;
            uint a = 1, b = 0;
            foreach (byte value in data)
            {
                a = (a + value) % mod;
                b = (b + a) % mod;
            }
            return (b << 16) | a;
        }

        private static uint UpdateCrc(uint crc, byte[] data)
        {
            foreach (byte value in data)
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
            return crc;
        }
    }
}
