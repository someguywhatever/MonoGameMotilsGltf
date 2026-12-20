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
    private GltfActor _model;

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
        // Effects, renderer, environment map and camera. Mouse orbit and drag and drop are
        // opt-in; this sample turns both on.
        _runtime = GltfRuntime.DefaultInitialization(GraphicsDevice, Window,
            enableMouseInput: true, enableDragDrop: true);

        // Each Load adds an actor. Draw() draws all actors together with the default camera.
        _model = _runtime.Load(Path.Combine(AppContext.BaseDirectory, "SampleModels", "ShowcaseDemo03.glb"));
        _model.Position(0f, 0f, 0f);
        _model.Orientation(Matrix.Identity);
        _model.Scale(1f);
        if (_model.HasAnimations)
        {
            _model.SelectAnimation(0);
            _model.Animate(true);
        }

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
