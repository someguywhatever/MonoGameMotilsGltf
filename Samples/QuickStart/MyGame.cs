using System;
using System.IO;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// Quick start sample for the embedded-effects route. It mirrors the quick start in
// MonoGame.Motils.Gltf.Runtime/README.md: no Content folder, no .mgcb file and no shader copies.
public class MyGame : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private GltfRuntime _runtime;

    public MyGame()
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
        // Effects, renderer, environment map and camera. Passing _graphics lets the
        // runtime keep the back buffer at the window size. Basic defaults fit each model
        // to 1.6 units, arrange models in a grid and start their first animation.
        // multiActorView: false acts like a web viewer: only the newest model is shown.
        _runtime = GltfRuntime.DefaultInitialization(GraphicsDevice, Window,
            useBasicDefaults: true, enableMouseInput: true, enableDragDrop: true,
            graphics: _graphics, multiActorView: true);

        // Each Load adds an actor. Draw() draws all actors together with the default camera.
        _runtime.Load(Path.Combine(AppContext.BaseDirectory, "SampleModels", "ShowcaseDemo03.glb"));

        // Optional renderer options (values shown are the defaults):
        // _runtime.Renderer.EnableShadows = true;
        // _runtime.Renderer.ShowGround = true;
        // _runtime.Renderer.EnableBloom = false;   // set true to turn bloom on
        // _runtime.Renderer.BloomStrength = 1f;
        // _runtime.Renderer.BloomThreshold = 1f;
    }

    protected override void Update(GameTime gameTime)
    {
        _runtime.Update(gameTime); // with enableMouseInput: drag to orbit, wheel to zoom
        foreach (GltfActor actor in _runtime.Actors) actor.Update(gameTime);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        _runtime.Draw();
        base.Draw(gameTime);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _runtime?.Dispose();
        base.Dispose(disposing);
    }
}
