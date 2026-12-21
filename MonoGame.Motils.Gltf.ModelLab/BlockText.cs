using System;
using System.Collections.Generic;
using System.Numerics;

namespace MonoGame.Motils.Gltf.ModelLab
{
    // Builds the block-letter GLTF FOR MONOGAME marquee as one extruded mesh. Coordinates
    // come from a 4x6 grid per letter with flat strokes.
    public static class BlockText
    {
        public static MeshData Build(string text, float centerX, float baseY, float scale,
            float z, float depth, float stroke, float gap = 1.2f,
            (char Left, char Right, float Adjustment)[] kerning = null)
        {
            float pen = Measure(text, gap, kerning);
            float startX = centerX - (pen - gap) * scale * 0.5f;

            var parts = new List<MeshData>();
            pen = 0f;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (i > 0) pen += Kern(text[i - 1], c, kerning);
                foreach (var s in Strokes(c))
                {
                    var a = new Vector2(startX + (pen + s.X0) * scale, baseY + s.Y0 * scale);
                    var e = new Vector2(startX + (pen + s.X1) * scale, baseY + s.Y1 * scale);
                    parts.Add(MeshShapes.Bar(a, e, stroke * scale, depth, z));
                }
                pen += Advance(c, gap);
            }

            return MeshShapes.Merge(parts.ToArray());
        }

        private static float Measure(string text, float gap, (char Left, char Right, float Adjustment)[] kerning)
        {
            float pen = 0f;
            for (int i = 0; i < text.Length; i++)
            {
                if (i > 0) pen += Kern(text[i - 1], text[i], kerning);
                pen += Advance(text[i], gap);
            }
            return pen;
        }

        private static float Kern(char left, char right, (char Left, char Right, float Adjustment)[] kerning)
        {
            if (kerning == null) return 0f;
            foreach (var pair in kerning)
                if (pair.Left == left && pair.Right == right) return pair.Adjustment;
            return 0f;
        }

        private static float Advance(char c, float gap) => c == ' ' ? 2.6f : 4f + gap;

        private static (float X0, float Y0, float X1, float Y1)[] Strokes(char c)
        {
            switch (c)
            {
                case 'G':
                    return new[]
                    {
                        (0f, 6f, 4f, 6f), (0f, 6f, 0f, 0f), (0f, 0f, 4f, 0f), (4f, 0f, 4f, 2.6f), (4f, 2.6f, 2f, 2.6f)
                    };
                case 'L':
                    return new[] { (0f, 6f, 0f, 0f), (0f, 0f, 4f, 0f) };
                case 'T':
                    return new[] { (0f, 6f, 4f, 6f), (2f, 6f, 2f, 0f) };
                case 'F':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 4f, 6f), (0f, 3f, 3f, 3f) };
                case 'O':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 4f, 6f), (4f, 6f, 4f, 0f), (4f, 0f, 0f, 0f) };
                case 'R':
                    return new[]
                    {
                        (0f, 0f, 0f, 6f), (0f, 6f, 4f, 6f), (4f, 6f, 4f, 3f), (4f, 3f, 0f, 3f), (2f, 3f, 4f, 0f)
                    };
                case 'M':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 2f, 2.6f), (2f, 2.6f, 4f, 6f), (4f, 6f, 4f, 0f) };
                case 'N':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 4f, 0f), (4f, 0f, 4f, 6f) };
                case 'A':
                    return new[] { (0f, 0f, 2f, 6f), (2f, 6f, 4f, 0f), (0.67f, 2f, 3.33f, 2f) };
                case 'E':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 4f, 6f), (0f, 3f, 3f, 3f), (0f, 0f, 4f, 0f) };
                case 'C':
                    return new[] { (4f, 6f, 0f, 6f), (0f, 6f, 0f, 0f), (0f, 0f, 4f, 0f) };
                case 'I':
                    return new[] { (2f, 0f, 2f, 6f), (1f, 6f, 3f, 6f), (1f, 0f, 3f, 0f) };
                case 'S':
                    return new[]
                    {
                        (4f, 6f, 0f, 6f), (0f, 6f, 0f, 3f), (0f, 3f, 4f, 3f), (4f, 3f, 4f, 0f), (4f, 0f, 0f, 0f)
                    };
                case 'U':
                    return new[] { (0f, 6f, 0f, 0f), (0f, 0f, 4f, 0f), (4f, 0f, 4f, 6f) };
                case 'V':
                    return new[] { (0f, 6f, 2f, 0f), (2f, 0f, 4f, 6f) };
                case 'X':
                    return new[] { (0f, 6f, 4f, 0f), (0f, 0f, 4f, 6f) };
                case ' ':
                    return new (float, float, float, float)[0];
                default:
                    throw new NotSupportedException($"No glyph for '{c}'.");
            }
        }
    }
}
