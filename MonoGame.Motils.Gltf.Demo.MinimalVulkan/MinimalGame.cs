using System;
using System.IO;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Demo.MinimalVulkan
{
    // Smallest useful consumer of MonoGame.Motils.Gltf.Runtime. It has no Content folder, no .mgcb
    // file and no shader setup: GltfRuntime.DefaultInitialization supplies the effects,
    // renderer, environment map and camera. Mouse orbit and drag and drop are opt-in, so
    // this demo asks for them explicitly.
    public class MinimalGame : Game
    {
        private readonly GraphicsDeviceManager _graphics;
        private GltfRuntime _runtime;
        private GltfActor _model;
        private bool _applyingClientSize;

        public MinimalGame(string[] args)
        {
            _graphics = new GraphicsDeviceManager(this)
            {
                GraphicsProfile = GraphicsProfile.HiDef,
                PreferredDepthStencilFormat = DepthFormat.Depth16,
                PreferredBackBufferWidth = 1280,
                PreferredBackBufferHeight = 720
            };
            IsMouseVisible = true;
            Window.AllowUserResizing = true;
        }

        protected override void Initialize()
        {
            Window.ClientSizeChanged += OnClientSizeChanged;
            base.Initialize();
        }

        // Keeps the back buffer at the window size so the model does not stretch.
        private void OnClientSizeChanged(object sender, EventArgs e)
        {
            if (_applyingClientSize) return;

            int width = Math.Max(320, Window.ClientBounds.Width);
            int height = Math.Max(240, Window.ClientBounds.Height);
            if (width == _graphics.PreferredBackBufferWidth &&
                height == _graphics.PreferredBackBufferHeight) return;

            _applyingClientSize = true;
            try
            {
                _graphics.PreferredBackBufferWidth = width;
                _graphics.PreferredBackBufferHeight = height;
                _graphics.ApplyChanges();
            }
            finally
            {
                _applyingClientSize = false;
            }
        }

        protected override void LoadContent()
        {
            // One call sets up the effects, renderer, environment and camera. Mouse input
            // and drag and drop are off by default; this demo turns both on.
            _runtime = GltfRuntime.DefaultInitialization(GraphicsDevice, Window,
                useBasicDefaults: true, enableMouseInput: true, enableDragDrop: true);

            // The showcase model ships as the default example. Each Load keeps a new actor
            // and runtime.Draw draws all actors together. The default camera frames them.
            _model = _runtime.Load(Path.Combine(AppContext.BaseDirectory,
                "SampleModels", "ShowcaseDemo03.glb"));

            // Fit the actor to a 1.6 unit extent and center it, like the demo apps. Lights
            // and glass thickness use world units, so another scale changes the look.
            ModelBounds.Result bounds = ModelBounds.Compute(_model.Model);
            Vector3 size = bounds.Box.Max - bounds.Box.Min;
            float maxExtent = Math.Max(size.X, Math.Max(size.Y, size.Z));
            float scale = maxExtent > 1e-6f ? 1.6f / maxExtent : 1f;
            Vector3 center = (bounds.Box.Min + bounds.Box.Max) * 0.5f;
            _model.Scale(scale);
            _model.Orientation(Matrix.Identity);
            _model.Position(-center * scale);

            if (_model.HasAnimations)
            {
                _model.SelectAnimation(0);
                _model.Animate(true);
            }

            Window.Title = "MonoGame.Motils.Gltf.Demo.MinimalVulkan - drop .glb files here";
        }

        protected override void Update(GameTime gameTime)
        {
            _runtime.Update(gameTime); // default camera: drag to orbit, wheel to zoom
            foreach (GltfActor actor in _runtime.Actors) actor.Update(gameTime); // animation clocks
            base.Update(gameTime);
        }

        protected override void Draw(GameTime gameTime)
        {
            _runtime.Draw(); // all actors with the default camera
            base.Draw(gameTime);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _runtime?.Dispose();
            base.Dispose(disposing);
        }
    }
}
