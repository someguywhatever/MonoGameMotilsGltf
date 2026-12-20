# Motils.MonoGame.Gltf.Runtime

The NuGet package ID is `Motils.MonoGame.Gltf.Runtime`. The assembly and namespace keep
the name `MonoGame.Motils.Gltf.Runtime`.

MonoGame model runtime for `Motils.MonoGame.Gltf.Core`. It loads GLB files into GPU
resources, sets up PBR materials, plays animations and draws models with image-based
lighting, tone mapping, an optional bloom pass, a directional shadow pass and a default
ground quad. Effects for Vulkan, DirectX 12 and OpenGL are embedded in the assembly, so
a first app needs no content pipeline setup.

Requires .NET 9 and MonoGame 3.8.5.1. This project is not affiliated with the MonoGame
Foundation.

## Install

Package page: [`Motils.MonoGame.Gltf.Runtime` 1.0.0 on nuget.org](https://www.nuget.org/packages/Motils.MonoGame.Gltf.Runtime).

```sh
dotnet add package Motils.MonoGame.Gltf.Runtime --version 1.0.0
```

This also installs [`Motils.MonoGame.Gltf.Core`](https://www.nuget.org/packages/Motils.MonoGame.Gltf.Core) 1.0.0, because Runtime depends on it. Then add the MonoGame packages for your backend from the table below.

## Package references

[`Motils.MonoGame.Gltf.Runtime`](https://www.nuget.org/packages/Motils.MonoGame.Gltf.Runtime) depends only on [`Motils.MonoGame.Gltf.Core`](https://www.nuget.org/packages/Motils.MonoGame.Gltf.Core). It does not
bring a MonoGame framework package, because each backend uses its own
`MonoGame.Framework.dll`. Add the MonoGame packages of your backend next to
`Motils.MonoGame.Gltf.Runtime`:

| Backend | Package references | Project settings |
| --- | --- | --- |
| Vulkan | `MonoGame.Framework.Native` 3.8.5.1, `MonoGame.Runtime.Windows.Vulkan` 3.8.5.1, `MonoGame.Runtime.Mac.Vulkan` 3.8.5.1, `MonoGame.Runtime.Linux.Vulkan` 3.8.5.1 | `<MonoGamePlatform>DesktopVK</MonoGamePlatform>` |
| DirectX 12 | `MonoGame.Framework.Native` 3.8.5.1, `MonoGame.Runtime.Windows.DX12` 3.8.5.1 | `net9.0-windows`; `<MonoGamePlatform>WindowsDX12</MonoGamePlatform>` |
| OpenGL | `MonoGame.Framework.DesktopGL` 3.8.5.1 | `<MonoGamePlatform>DesktopGL</MonoGamePlatform>` |

## Quick start (embedded effects)

`GltfRuntime.DefaultInitialization` creates the effects from the bytes embedded in
`MonoGame.Motils.Gltf.Runtime.dll` for the active backend. With basic defaults it also
loads the embedded default environment image, sets the reference look and makes a framed
orbit camera. Basic defaults fit each model to a 1.6 unit extent, arrange several models
in a grid and start their first animation. Pass your `GraphicsDeviceManager` as
`graphics:` and the runtime keeps the back buffer at the window size. Pass
`multiActorView: false` to act like a web viewer: each new model replaces the previous
one, so only the newest model is shown. Mouse input and drag and drop are opt-in, and the
package adds no keyboard handling. No need to add a Content folder, a `.mgcb` file or
shader copies for this route. This is just out of the box a viewer drag and drop can be
enabled for viewing .glb files.

### 1. Project file

Create a .NET 9 project and add `Motils.MonoGame.Gltf.Runtime` 1.0.0 and the MonoGame
packages for your backend from the table above. Example for Vulkan:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net9.0</TargetFramework>
    <MonoGamePlatform>DesktopVK</MonoGamePlatform>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MonoGame.Framework.Native" Version="3.8.5.1" />
    <PackageReference Include="MonoGame.Runtime.Windows.Vulkan" Version="3.8.5.1" />
    <PackageReference Include="MonoGame.Runtime.Mac.Vulkan" Version="3.8.5.1" />
    <PackageReference Include="MonoGame.Runtime.Linux.Vulkan" Version="3.8.5.1" />
    <PackageReference Include="Motils.MonoGame.Gltf.Runtime" Version="1.0.0" />
  </ItemGroup>
</Project>
```

For DirectX 12, use `<TargetFramework>net9.0-windows</TargetFramework>`,
`<MonoGamePlatform>WindowsDX12</MonoGamePlatform>`, `MonoGame.Framework.Native` and
`MonoGame.Runtime.Windows.DX12`. For OpenGL, use
`<MonoGamePlatform>DesktopGL</MonoGamePlatform>` and `MonoGame.Framework.DesktopGL`.

### 2. Model file

The Runtime package includes one example model, `ShowcaseDemo03.glb`. NuGet links it into
your project as `SampleModels/ShowcaseDemo03.glb` and copies it next to the built app, so
it needs no project file edit. It is the only model in the package.

The `MyGame.cs` example below loads `SampleModels/ShowcaseDemo03.glb`, so the first app
runs with no extra setup.

To use your own model, put a `.glb` file at `SampleModels/myModel.glb` in the project
folder and copy it next to the built app. Add this item to the project file:

```xml
  <ItemGroup>
    <None Include="SampleModels/myModel.glb" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
```

`Load` takes any file path the running app can open. `AppContext.BaseDirectory` is the
folder of the built app, where the project file copies the model. Change the file name in
the `Load` call to load your model.

### 3. Program.cs

```csharp
using var game = new MyGame();
game.Run();
```

### 4. MyGame.cs

```csharp
using System;
using System.IO;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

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
        // opt-in; this sample turns both on. graphics: _graphics lets the runtime keep the
        // back buffer at the window size. multiActorView: false acts like a web viewer:
        // only the newest model is shown.
        _runtime = GltfRuntime.DefaultInitialization(GraphicsDevice, Window,
            enableMouseInput: true, enableDragDrop: true,
            graphics: _graphics, multiActorView: true);

        // Each Load adds an actor. Basic defaults fit it, place it in the grid and start
        // its first animation. Draw() draws all actors together with the default camera.
        _model = _runtime.Load(Path.Combine(AppContext.BaseDirectory, "SampleModels", "ShowcaseDemo03.glb"));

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
```

Default behavior:

- Shadows and the ground quad are on. Turn them off with `runtime.Renderer.EnableShadows = false`
  or `runtime.Renderer.ShowGround = false`. `GroundHeight`, `GroundSize`, `GroundColor`
  and `GroundRoughness` change the quad. `ShadowMapSize`, `ShadowDepthBias` and
  `ShadowNormalOffset` tune the shadow map.
- With basic defaults, the default sun follows `EnableShadows` when the runtime is
  created (`EnableDefaultLight = EnableShadows`). If you turn shadows off later, set
  `runtime.Renderer.EnableDefaultLight = false` as well to keep environment light only.
  Pass `useBasicDefaults: false` to
  `DefaultInitialization(GraphicsDevice, Window, useBasicDefaults: false)` to keep plain
  renderer defaults and skip the look, environment and camera input setup. Pass
  `environmentPath:` to use your own panorama image.
- Mouse input and drag and drop are off by default. `enableMouseInput: true` makes
  `runtime.Update(gameTime)` orbit the camera with a left-drag and zoom with the wheel.
  `enableDragDrop: true` subscribes to `Window.FileDrop`. To drive the camera yourself,
  leave mouse input off and set yaw, pitch, distance and target on `runtime.Camera`.
  The package reads no keys.
- With basic defaults, each loaded or dropped model is fitted to a 1.6 unit extent,
  centered and placed in a grid that grows outward as models are added. Existing models
  keep their cell. `runtime.MultiActorView` is on by default: all models
  stay in the scene. Set it to `false` (or pass `multiActorView: false`) to act like a
  web viewer: each new model removes the previous one, so only the newest model is shown.
- Dropped `.glb` files (when drag and drop is on) add actors and start their first
  animation. `runtime.Add(actor)` adds an actor from `runtime.Loader`,
  `runtime.Remove(actor)` removes it and `runtime.FrameCamera()` frames the actors again.
  `runtime.FitActor(actor)`, `runtime.ArrangeGrid()` and `runtime.ResizeToWindow()` are
  public, so an app can reuse the fit, the grid and the resize itself.
- Bloom is a separate display technique (`DisplayBloom`) with its own chain
  (`BloomPrefilter`, `BloomDown`, `BloomUp`). It is off in the basic defaults. Turn it on
  with `runtime.Renderer.EnableBloom = true`. `BloomThreshold` is linear radiance
  (1.0 is white, so only emissive and specular light feeds the halo; lower it, for
  example to 0.2, to see a halo on dimmer models) and `BloomStrength` scales the halo.
- All parts stay reachable: `runtime.Renderer` is the `GltfRenderer`, and
  `runtime.ModelEffect` / `runtime.DisplayEffect` are the `Effect` objects.

## Embedded effects versus shader source route

| | Embedded effects (default) | Shader source route |
| --- | --- | --- |
| Setup | Call `DefaultInitialization` | Add the two `.fx` entries to `Content.mgcb`, build, load with `Content.Load<Effect>` |
| Content pipeline | Not needed | Needed (`MonoGame.Content.Builder.Task` and the `dotnet-mgcb` tool) |
| Shader files | Inside `MonoGame.Motils.Gltf.Runtime.dll` | Copied once by the package into `Content/MonoGame.Motils.Gltf/` |
| Change shaders | Rebuild the package | Edit your copies in `Content/MonoGame.Motils.Gltf/` and rebuild |
| Backends | Vulkan, DirectX 12, OpenGL | The platform of your `Content.mgcb` |

### Shader source route

1. Add `MonoGame.Content.Builder.Task` 3.8.5.1 to the project, and a
   `.config/dotnet-tools.json` with the `dotnet-mgcb` tool (same as a MonoGame
   template):

   ```json
   {
     "version": 1,
     "isRoot": true,
     "tools": {
       "dotnet-mgcb": { "version": "3.8.5.1", "commands": [ "mgcb" ] }
     }
   }
   ```

2. The package copies `GltfEffect.fx` and `DisplayEffect.fx` into
   `Content/MonoGame.Motils.Gltf/` before the content builder runs. It copies a file only
   when that file is missing, so edits to your copies stay across rebuilds. Delete a
   file to get the package copy again. Add these entries to `Content/Content.mgcb`:

   ```mgcb
   #begin MonoGame.Motils.Gltf/GltfEffect.fx
   /importer:EffectImporter
   /processor:EffectProcessor
   /processorParam:DebugMode=Auto
   /processorParam:Defines=
   /processorParam:Version=3.8.5.1
   /build:MonoGame.Motils.Gltf/GltfEffect.fx

   #begin MonoGame.Motils.Gltf/DisplayEffect.fx
   /importer:EffectImporter
   /processor:EffectProcessor
   /processorParam:DebugMode=Auto
   /processorParam:Defines=
   /processorParam:Version=3.8.5.1
   /build:MonoGame.Motils.Gltf/DisplayEffect.fx
   ```

   For `DesktopGL`, set `/processorParam:DebugMode=Debug` on both entries.

3. Load the built effects and pass them to `GltfRenderer` yourself:

   ```csharp
   Effect modelEffect = Content.Load<Effect>("MonoGame.Motils.Gltf/GltfEffect");
   Effect displayEffect = Content.Load<Effect>("MonoGame.Motils.Gltf/DisplayEffect");
   var renderer = new GltfRenderer(GraphicsDevice, modelEffect, displayEffect)
   {
       ClearColor = new Color(40, 40, 50),
       ToneCurve = 1,
       ExposureScale = 1f,
       EnvironmentIntensity = 1.25f,
       EnableShadows = true,
       ShowGround = true
   };
   Texture2D environment = EnvironmentMap.LoadDefaultEquirect(GraphicsDevice);
   renderer.EnvironmentRadiance = environment;
   renderer.EnvironmentDiffuse = environment;
   renderer.EnableDefaultLight = true;

   var loader = new GLTFLoader(GraphicsDevice, modelEffect);
   GltfActor model = loader.Load(Path.Combine(AppContext.BaseDirectory, "SampleModels", "ShowcaseDemo03.glb"));
   ModelBounds.Result bounds = ModelBounds.Compute(model.Model);
   Vector3 size = bounds.Box.Max - bounds.Box.Min;
   float scale = 1.6f / MathF.Max(1e-6f, Math.Max(size.X, Math.Max(size.Y, size.Z)));
   Vector3 center = (bounds.Box.Min + bounds.Box.Max) * 0.5f;
   model.Scale(scale).Orientation(Matrix.Identity).Position(-center * scale);
   ```

   `SampleModels/ShowcaseDemo03.glb` is the same model file next to the app as in the
   quick start. Draw with `renderer.Draw(actors, view, projection, cameraPosition)` and
   read the final frame from `renderer.FrameTarget`.

## Package contents

- `lib/net9.0/MonoGame.Motils.Gltf.Runtime.dll` — runtime, embedded effects for
  `DesktopVK`, `WindowsDX12` and `DesktopGL`, and the default environment image.
- `contentFiles/any/any/Content/MonoGame.Motils.Gltf/GltfEffect.fx`, `DisplayEffect.fx` —
  shader sources for the source route.
- `contentFiles/any/any/SampleModels/ShowcaseDemo03.glb` — the example model shipped with
  the package (the only model in it). NuGet links it into the consumer project as
  `SampleModels/ShowcaseDemo03.glb` and copies it next to the built app.
- `buildTransitive/Motils.MonoGame.Gltf.Runtime.targets` — copies each `.fx` file into
  the consuming project's `Content/MonoGame.Motils.Gltf/` when it is missing.
- `README.md`, `SHADERS.md` — this guide and the shader reference (techniques,
  parameters, backend limits and rebuild steps).

## Backend notes

- Vulkan and DirectX 12 have the full feature set: instancing, all light types, the
  `BonePalette` texture skinning path and the sun shadow pass.
- OpenGL is reduced: no instancing, no `BonePalette` texture path, no point shadows,
  environment roughness blur is sharper, and skeletons are limited to 256 joints.
  `SHADERS.md` lists the full limits.

## License

MIT.
