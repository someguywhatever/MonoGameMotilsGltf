using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Draws debug lines with its own BasicEffect and VertexPositionColor line list. It
    // does not touch the model shaders or the normal draw path: build the lines, then
    // draw the overlay after the scene with the same view and projection.
    public sealed class GltfDebugOverlay : IDisposable
    {
        private readonly GraphicsDevice _device;
        private readonly BasicEffect _effect;
        private readonly List<VertexPositionColor> _vertices = new List<VertexPositionColor>();

        public GltfInspectionOptions Options { get; } = new GltfInspectionOptions();
        public bool Visible { get; set; } = true;

        // True tests lines against scene depth, so hidden parts stay behind geometry.
        // False draws every line on top.
        public bool DepthTest { get; set; } = true;

        public int LineCount => _vertices.Count / 2;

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

        // Draws the queued lines. Call after the scene draw with the same matrices.
        public void Draw(Matrix view, Matrix projection)
        {
            if (!Visible || _vertices.Count < 2) return;

            BlendState previousBlend = _device.BlendState;
            DepthStencilState previousDepth = _device.DepthStencilState;
            RasterizerState previousRaster = _device.RasterizerState;

            try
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
            finally
            {
                _device.BlendState = previousBlend;
                _device.DepthStencilState = previousDepth;
                _device.RasterizerState = previousRaster;
            }
        }

        public void Dispose()
        {
            _effect.Dispose();
        }
    }
}
