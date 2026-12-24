using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // One world-anchored debug text label.
    public struct GltfDebugText
    {
        public Vector3 WorldPosition;
        public string Text;
        public Color Color;
    }

    // Draws debug lines with its own BasicEffect and VertexPositionColor line list, and
    // optional text labels through a caller-supplied SpriteFont. It does not touch the
    // model shaders or the normal draw path: build the lines and labels, then draw the
    // overlay after the scene with the same view and projection.
    public sealed class GltfDebugOverlay : IDisposable
    {
        private readonly GraphicsDevice _device;
        private readonly BasicEffect _effect;
        private readonly List<VertexPositionColor> _vertices = new List<VertexPositionColor>();
        private readonly List<GltfDebugText> _texts = new List<GltfDebugText>();
        private SpriteBatch _spriteBatch;

        public GltfInspectionOptions Options { get; } = new GltfInspectionOptions();
        public bool Visible { get; set; } = true;

        // True tests lines against scene depth, so hidden parts stay behind geometry.
        // False draws every line on top.
        public bool DepthTest { get; set; } = true;

        public int LineCount => _vertices.Count / 2;
        public int TextCount => _texts.Count;

        // Font for DrawText and the text part of Draw. When null, text labels are skipped
        // and the line pass still draws.
        public SpriteFont Font { get; set; }

        public GltfDebugOverlay(GraphicsDevice device)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _effect = new BasicEffect(device)
            {
                VertexColorEnabled = true,
                World = Matrix.Identity
            };
        }

        public void Clear()
        {
            _vertices.Clear();
            _texts.Clear();
        }

        // Adds a world-anchored text label. Empty text is ignored.
        public void AddText(Vector3 worldPosition, string text, Color color)
        {
            if (string.IsNullOrEmpty(text)) return;
            _texts.Add(new GltfDebugText
            {
                WorldPosition = worldPosition,
                Text = text,
                Color = color
            });
        }

        public void AddText(Vector3 worldPosition, string text)
        {
            AddText(worldPosition, text, Color.White);
        }

        // Projects one world point to a viewport pixel. False when the point is behind
        // the camera. Text drawing uses this for every label.
        public static bool TryProjectText(Vector3 worldPosition, Matrix view, Matrix projection, Viewport viewport,
            out Vector2 screen)
        {
            return GltfCameraMath.TryWorldToScreen(worldPosition, view, projection, viewport, out screen, out _);
        }

        public void AddLines(IReadOnlyList<GltfDebugLine> lines)
        {
            if (lines == null) return;

            for (int i = 0; i < lines.Count; i++)
            {
                GltfDebugLine line = lines[i];
                _vertices.Add(new VertexPositionColor(line.A, line.Color));
                _vertices.Add(new VertexPositionColor(line.B, line.Color));
            }
        }

        // Adds the layers selected in Options for a model at a world placement.
        public void Add(RuntimeModel model, Matrix world)
        {
            if (model == null) return;
            AddLines(GltfInspection.Build(model, world, Options));
        }

        public void Add(RuntimeModel model)
        {
            Add(model, Matrix.Identity);
        }

        public void Add(GltfActor actor)
        {
            if (actor?.Model == null) return;
            Add(actor.Model, actor.World);
        }

        // Adds the selection highlight for a pick hit.
        public void Add(GltfPickHit hit)
        {
            AddLines(GltfInspection.BuildSelection(hit, Options));
        }

        // Adds the highlights for every target in a selection.
        public void Add(GltfSelection selection)
        {
            if (selection == null) return;
            AddLines(GltfInspection.BuildSelection(selection, Options));
        }

        // Adds the highlight for one selection target.
        public void Add(GltfSelectionTarget target)
        {
            AddLines(GltfInspection.BuildSelection(target, Options));
        }

        // Draws the queued lines and, when a Font is set, the queued text labels. Call
        // after the scene draw with the same matrices.
        public void Draw(Matrix view, Matrix projection)
        {
            if (!Visible) return;
            bool drawLines = _vertices.Count >= 2;
            bool drawText = Font != null && _texts.Count > 0;
            if (!drawLines && !drawText) return;

            BlendState previousBlend = _device.BlendState;
            DepthStencilState previousDepth = _device.DepthStencilState;
            RasterizerState previousRaster = _device.RasterizerState;

            try
            {
                if (drawLines)
                {
                    _device.BlendState = BlendState.Opaque;
                    _device.DepthStencilState = DepthTest ? DepthStencilState.Default : DepthStencilState.None;
                    _device.RasterizerState = RasterizerState.CullNone;

                    _effect.View = view;
                    _effect.Projection = projection;

                    VertexPositionColor[] array = _vertices.ToArray();
                    foreach (EffectPass pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawUserPrimitives(PrimitiveType.LineList, array, 0, array.Length / 2);
                    }
                }

                if (drawText) DrawTexts(view, projection);
            }
            finally
            {
                _device.BlendState = previousBlend;
                _device.DepthStencilState = previousDepth;
                _device.RasterizerState = previousRaster;
            }
        }

        // Projects every queued label and draws it centred on its world anchor. Labels
        // behind the camera are skipped. Text always draws on top of the scene.
        private void DrawTexts(Matrix view, Matrix projection)
        {
            if (_spriteBatch == null) _spriteBatch = new SpriteBatch(_device);
            Viewport viewport = _device.Viewport;

            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            foreach (GltfDebugText label in _texts)
            {
                if (!TryProjectText(label.WorldPosition, view, projection, viewport, out Vector2 screen)) continue;
                Vector2 size = Font.MeasureString(label.Text);
                _spriteBatch.DrawString(Font, label.Text,
                    new Vector2(screen.X - size.X * 0.5f, screen.Y - size.Y * 0.5f), label.Color);
            }
            _spriteBatch.End();
        }

        public void Dispose()
        {
            _spriteBatch?.Dispose();
            _spriteBatch = null;
            _effect.Dispose();
        }
    }
}
