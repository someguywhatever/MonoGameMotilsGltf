using System;
using System.Collections.Generic;
using System.IO;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// Shader source route sample. The two effect sources in Content/MonoGame.Motils.Gltf/ are part of
// this folder; the package does not copy them here. Content.mgcb builds them to .xnb
// files, and this app loads those effects with Content.Load<Effect> and passes them to
// GltfRenderer. It mirrors the source route in MonoGame.Motils.Gltf.Runtime/README.md.
public class ShaderSourceGame : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private readonly List<GltfActor> _actors = new List<GltfActor>();
    private GltfRenderer _renderer;
    private Texture2D _environment;
    private GltfActor _model;
    private GltfDefaultCamera _camera;

    public ShaderSourceGame()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            GraphicsProfile = GraphicsProfile.HiDef,
            PreferredDepthStencilFormat = DepthFormat.Depth16,
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
    }

    protected override void LoadContent()
    {
        // Built by Content.mgcb from Content/MonoGame.Motils.Gltf/GltfEffect.fx and DisplayEffect.fx.
        Effect modelEffect = Content.Load<Effect>("MonoGame.Motils.Gltf/GltfEffect");
        Effect displayEffect = Content.Load<Effect>("MonoGame.Motils.Gltf/DisplayEffect");

        _renderer = new GltfRenderer(GraphicsDevice, modelEffect, displayEffect)
        {
            ClearColor = new Color(40, 40, 50),
            ToneCurve = 1,
            ExposureScale = 1f,
            EnvironmentIntensity = 1.25f,
            EnableShadows = true,
            ShowGround = true
        };
        _environment = EnvironmentMap.LoadDefaultEquirect(GraphicsDevice);
        _renderer.EnvironmentRadiance = _environment;
        _renderer.EnvironmentDiffuse = _environment;
        _renderer.EnableDefaultLight = true;

        var loader = new GLTFLoader(GraphicsDevice, modelEffect);
        _model = loader.Load(Path.Combine(AppContext.BaseDirectory, "SampleModels", "ShowcaseDemo03.glb"));

        // Fit the actor to a 1.6 unit extent and center it, like the demo apps. Lights and
        // glass thickness use world units, so another scale changes the look.
        ModelBounds.Result bounds = ModelBounds.Compute(_model.Model);
        Vector3 size = bounds.Box.Max - bounds.Box.Min;
        float maxExtent = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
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
        _actors.Add(_model);

        // Fixed framed camera: the sample does not read mouse or keys.
        BoundingBox box = new BoundingBox(
            (bounds.Box.Min - center) * scale,
            (bounds.Box.Max - center) * scale);
        float radius = Vector3.Distance(box.Min, box.Max) * 0.5f;
        _camera = new GltfDefaultCamera { EnableInput = false };
        _camera.Frame(box, radius, GraphicsDevice.Viewport.AspectRatio);
    }

    protected override void Update(GameTime gameTime)
    {
        foreach (GltfActor actor in _actors) actor.Update(gameTime);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        float aspect = GraphicsDevice.Viewport.AspectRatio;
        _renderer.Draw(_actors, _camera.GetView(), _camera.GetProjection(aspect), _camera.Position);
        base.Draw(gameTime);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (GltfActor actor in _actors) actor.Dispose();
            _actors.Clear();
            _renderer?.Dispose();
            _environment?.Dispose();
        }
        base.Dispose(disposing);
    }
}
