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
        private string _modelPath;
        private GltfRuntime _runtime;
        private GltfActor _model;
        private GltfActor _secondModel;
        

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

        protected override void LoadContent()
        {
            // One call sets up the effects, renderer, environment and camera. Mouse input
            // and drag and drop are off by default; this demo turns both on.
            _runtime = GltfRuntime.DefaultInitialization(GraphicsDevice, Window,
                useBasicDefaults: true, enableMouseInput: true, enableDragDrop: true);

            _modelPath = Path.Combine(AppContext.BaseDirectory, "SampleModels", "SkinnedMetalRoughTest.glb");

            // Load, place and play. Each Load keeps a new actor and runtime.Draw draws all
            // actors together. The default camera frames all actors on first draw.
            _model = _runtime.Load(_modelPath);
            
            _model.Position(-1f, 0f, 0f);
            _model.Orientation(Matrix.Identity);
            _model.Scale(1f);
            _model.SelectAnimation(0);
            _model.Animate(true);

            // A second actor from the same model: place it, turn it and resize it.
            _secondModel = _runtime.Load(_modelPath);
            _secondModel.Position(1f, 0f, 0f);
            _secondModel.Rotation(0.6f, 0f, 0f);
            _secondModel.Scale(0.7f);
            _secondModel.SelectAnimation(0);
            _secondModel.Animate(true);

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
