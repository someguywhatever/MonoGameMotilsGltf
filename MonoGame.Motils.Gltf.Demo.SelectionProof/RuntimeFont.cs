using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Demo.SelectionProof
{
    // Builds a small bitmap SpriteFont at run time from a 5x7 pixel font, so the demo
    // needs no content pipeline. Lowercase maps to the same glyphs as uppercase and
    // unknown characters use '?'.
    internal static class RuntimeFont
    {
        private const int GlyphWidth = 5;
        private const int GlyphHeight = 7;
        private const int Scale = 2;
        private const int Gap = 2;

        public static SpriteFont Create(GraphicsDevice device, out Texture2D texture)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            Dictionary<char, string[]> patterns = Patterns();

            var glyphRects = new Dictionary<string, Rectangle>();
            var order = new List<string>();
            var charPatterns = new Dictionary<char, string>();
            for (char c = ' '; c <= '~'; c++)
            {
                string[] rows;
                if (!patterns.TryGetValue(c, out rows))
                {
                    char upper = char.ToUpperInvariant(c);
                    if (upper == c || !patterns.TryGetValue(upper, out rows))
                        rows = patterns['?'];
                }
                string pattern = string.Join("\n", rows);
                charPatterns[c] = pattern;
                if (!glyphRects.ContainsKey(pattern))
                {
                    int x = order.Count * (GlyphWidth * Scale + Gap);
                    glyphRects[pattern] = new Rectangle(x, 0, GlyphWidth * Scale, GlyphHeight * Scale);
                    order.Add(pattern);
                }
            }

            int textureWidth = Math.Max(1, order.Count * (GlyphWidth * Scale + Gap));
            int textureHeight = GlyphHeight * Scale + Gap;
            var pixels = new Color[textureWidth * textureHeight];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.Transparent;

            for (int g = 0; g < order.Count; g++)
            {
                string[] rows = order[g].Split('\n');
                Rectangle rect = glyphRects[order[g]];
                for (int row = 0; row < GlyphHeight && row < rows.Length; row++)
                {
                    string line = rows[row];
                    for (int col = 0; col < GlyphWidth && col < line.Length; col++)
                    {
                        if (line[col] != '#') continue;
                        for (int sy = 0; sy < Scale; sy++)
                        {
                            for (int sx = 0; sx < Scale; sx++)
                            {
                                int px = rect.X + col * Scale + sx;
                                int py = rect.Y + row * Scale + sy;
                                pixels[py * textureWidth + px] = Color.White;
                            }
                        }
                    }
                }
            }

            texture = new Texture2D(device, textureWidth, textureHeight, false, SurfaceFormat.Color);
            texture.SetData(pixels);

            var characters = new List<char>();
            var glyphBounds = new List<Rectangle>();
            var cropping = new List<Rectangle>();
            var kerning = new List<Vector3>();
            for (char c = ' '; c <= '~'; c++)
            {
                Rectangle rect = glyphRects[charPatterns[c]];
                characters.Add(c);
                glyphBounds.Add(rect);
                cropping.Add(new Rectangle(0, 0, rect.Width, rect.Height));
                float advance = c == ' ' ? 8f : rect.Width + Gap;
                kerning.Add(new Vector3(0f, 0f, advance));
            }

            return new SpriteFont(texture, glyphBounds, cropping, characters, textureHeight, 1f, kerning, '?');
        }

        private static Dictionary<char, string[]> Patterns()
        {
            var p = new Dictionary<char, string[]>();
            void Add(char c, params string[] rows) => p[c] = rows;

            Add(' ', ".....", ".....", ".....", ".....", ".....", ".....", ".....");
            Add('A', ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
            Add('B', "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####.");
            Add('C', ".###.", "#...#", "#....", "#....", "#....", "#...#", ".###.");
            Add('D', "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####.");
            Add('E', "#####", "#....", "#....", "####.", "#....", "#....", "#####");
            Add('F', "#####", "#....", "#....", "####.", "#....", "#....", "#....");
            Add('G', ".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".###.");
            Add('H', "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
            Add('I', ".###.", "..#..", "..#..", "..#..", "..#..", "..#..", ".###.");
            Add('J', "..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##..");
            Add('K', "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#");
            Add('L', "#....", "#....", "#....", "#....", "#....", "#....", "#####");
            Add('M', "#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#", "#...#");
            Add('N', "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#");
            Add('O', ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
            Add('P', "####.", "#...#", "#...#", "####.", "#....", "#....", "#....");
            Add('Q', ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#");
            Add('R', "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#");
            Add('S', ".####", "#....", "#....", ".###.", "....#", "....#", "####.");
            Add('T', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
            Add('U', "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
            Add('V', "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#..");
            Add('W', "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#");
            Add('X', "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#");
            Add('Y', "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#..");
            Add('Z', "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####");
            Add('0', ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###.");
            Add('1', "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###.");
            Add('2', ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####");
            Add('3', "####.", "....#", "....#", ".###.", "....#", "....#", "####.");
            Add('4', "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#.");
            Add('5', "#####", "#....", "#....", "####.", "....#", "....#", "####.");
            Add('6', ".###.", "#....", "#....", "####.", "#...#", "#...#", ".###.");
            Add('7', "#####", "....#", "...#.", "..#..", "..#..", "..#..", "..#..");
            Add('8', ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###.");
            Add('9', ".###.", "#...#", "#...#", ".####", "....#", "....#", ".###.");
            Add(':', ".....", "..#..", ".....", ".....", ".....", "..#..", ".....");
            Add('/', "....#", "....#", "...#.", "..#..", ".#...", "#....", "#....");
            Add('-', ".....", ".....", ".....", "#####", ".....", ".....", ".....");
            Add('_', ".....", ".....", ".....", ".....", ".....", ".....", "#####");
            Add('.', ".....", ".....", ".....", ".....", ".....", "..#..", "..#..");
            Add('?', ".###.", "#...#", "....#", "...#.", "..#..", ".....", "..#..");
            Add('(', "...#.", "..#..", "..#..", "..#..", "..#..", "..#..", "...#.");
            Add(')', ".#...", "..#..", "..#..", "..#..", "..#..", "..#..", ".#...");
            Add(',', ".....", ".....", ".....", ".....", "..#..", "..#..", ".#...");
            Add('\'', "..#..", "..#..", ".....", ".....", ".....", ".....", ".....");
            Add('=', ".....", ".....", "#####", ".....", "#####", ".....", ".....");
            Add('+', ".....", "..#..", "..#..", "#####", "..#..", "..#..", ".....");
            Add('#', ".#.#.", ".#.#.", "#####", ".#.#.", "#####", ".#.#.", ".#.#.");
            return p;
        }
    }
}
