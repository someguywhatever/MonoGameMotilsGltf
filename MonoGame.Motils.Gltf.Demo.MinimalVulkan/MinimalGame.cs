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
            // One call sets up the effects, renderer, environment and camera, and keeps
            // the back buffer at the window size. Mouse input and drag and drop are off
            // by default; this demo turns both on. Basic defaults fit each model to 1.6
            // units, arrange models in a grid and start their first animation.
            _runtime = GltfRuntime.DefaultInitialization(GraphicsDevice, Window,
                useBasicDefaults: true, enableMouseInput: true, enableDragDrop: true,
                graphics: _graphics, multiActorView: false);

            _runtime.Renderer.EnableBloom = false;
            _runtime.Renderer.EnableDirectionalLights = true;
            _runtime.Renderer.EnableShadows = true;

            // The showcase model ships as the default example. Each Load adds an actor;
            // runtime.Draw draws all actors together and the camera frames them.
            _runtime.Load(Path.Combine(AppContext.BaseDirectory,
                "SampleModels", "ShowcaseDemo03.glb"));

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
