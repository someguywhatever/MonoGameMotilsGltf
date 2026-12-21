# Shader content

## Default route: no content pipeline setup

`GltfRuntime.DefaultInitialization` loads precompiled effect bytes from inside
`MonoGame.Motils.Gltf.Runtime.dll` with `new Effect(GraphicsDevice, bytes)`. No `.mgcb` entries, no
shader copy step and no Content folder are needed. The compiled effects cover three
backends:

| Backend | Folder | Build platform | Compiled from |
| --- | --- | --- | --- |
| Vulkan | `Content/Compiled/DesktopVK/` | `/platform:DesktopVK` | `vs_6_0` / `ps_6_0` (SPIR-V) |
| DirectX 12 | `Content/Compiled/WindowsDX12/` | `/platform:WindowsDX12` | `vs_6_0` / `ps_6_0` (DXBC) |
| OpenGL | `Content/Compiled/DesktopGL/` | `/platform:DesktopGL` | `vs_3_0` / `ps_3_0` through MojoShader |

`CompiledEffects` picks the folder from MonoGame's `PlatformInfo.GraphicsBackend` and
loads the embedded `GltfEffect.mgfx` and `DisplayEffect.mgfx` for that backend. The
default environment image is embedded too.

The package depends on `Motils.MonoGame.Gltf.Core` only. It does not flow a MonoGame framework
package to the consumer, because each backend uses its own `MonoGame.Framework.dll`
(flowing `MonoGame.Framework.Native` would replace the OpenGL DLL). Add the MonoGame
packages of your backend next to `Motils.MonoGame.Gltf.Runtime` 1.1.1:

| Backend | Consumer package references and settings |
| --- | --- |
| Vulkan | `MonoGame.Framework.Native` 3.8.5.1, `MonoGame.Runtime.Windows.Vulkan` 3.8.5.1, `MonoGame.Runtime.Mac.Vulkan` 3.8.5.1, `MonoGame.Runtime.Linux.Vulkan` 3.8.5.1; `<MonoGamePlatform>DesktopVK</MonoGamePlatform>` |
| DirectX 12 | `MonoGame.Framework.Native` 3.8.5.1, `MonoGame.Runtime.Windows.DX12` 3.8.5.1; `net9.0-windows`; `<MonoGamePlatform>WindowsDX12</MonoGamePlatform>` |
| OpenGL | `MonoGame.Framework.DesktopGL` 3.8.5.1; `<MonoGamePlatform>DesktopGL</MonoGamePlatform>` |

The default setup matches the demo apps: with `useBasicDefaults` the default sun follows
`EnableShadows` at creation, so the default ground quad gets a cast shadow. Mouse input
and drag and drop default to `false`; turn them on when you want them. The package
adds no keyboard handling.

```csharp
var runtime = GltfRuntime.DefaultInitialization(GraphicsDevice, Window,
    useBasicDefaults: true, enableMouseInput: true, enableDragDrop: true);
// Each Load adds an actor to runtime.Actors. runtime.Draw() draws all actors together.
var model = runtime.Load("model.glb");
model.Position(0, 0, 0).Scale(1f).SelectAnimation(0).Animate(true);
var copy = runtime.Load("model.glb");
copy.Position(2.5f, 0, 0).Rotation(0.6f, 0, 0).Scale(0.8f).Animate(true);

// Update: runtime.Update(gameTime); foreach (var a in runtime.Actors) a.Update(gameTime);
// Draw:   runtime.Draw();  or  runtime.Renderer.Draw(runtime.Actors, view, projection, eye);
// Dropped files add actors and start their first animation.
```

## Rebuilding the compiled effects

The files in `Content/Compiled/<folder>/` are the raw effect bytes inside the `.xnb`
files that the MonoGame content builder (`dotnet-mgcb` 3.8.5.1) builds from
`Content/GltfEffect.fx` and `Content/DisplayEffect.fx`. The payload starts at the
`MGFX` header and runs to the end of the `.xnb`.

Use one `.mgcb` per backend (or switch `/platform:`), with these processor values:

```mgcb
/platform:DesktopVK        # or WindowsDX12, or DesktopGL
/processor:EffectProcessor
/processorParam:DebugMode=Auto    # DesktopGL: use DebugMode=Debug
/processorParam:Defines=
/processorParam:Version=3.8.5.1
```

- DesktopVK and WindowsDX12 build with `DebugMode=Auto`.
- DesktopGL must build with `DebugMode=Debug`. With 3.8.5.1 and 3.8.6.1, `DebugMode=Auto`
  fails with `error X4505: maximum temp register index exceeded` (or hangs) for the
  `DesktopGL` profile.
- After the build, copy the `.mgfx` bytes (from `MGFX` to the end of the `.xnb`) into
  `Content/Compiled/<folder>/GltfEffect.mgfx` and `DisplayEffect.mgfx`.
- Copies of the two `.fx` sources also live in
  `MonoGame.Motils.Gltf.Demo.Vulkan/Content/MonoGame.Motils.Gltf/`,
  `MonoGame.Motils.Gltf.Demo.DX12/Content/MonoGame.Motils.Gltf/` and
  `MonoGame.Motils.Gltf.Demo.OpenGL/Content/MonoGame.Motils.Gltf/`. Keep them equal to
  `MonoGame.Motils.Gltf.Runtime/Content/`.

The DesktopGL shader source contains two `#if OPENGL` blocks in `GltfEffect.fx`
(`TransmissionBackdropUv` and the diffuse-transmission path) that read `clip.z`. They
keep fxc from leaving a constant register unreferenced (register `ps_c90`); without
them, MojoShader packs the GL uniform arrays without that slot while MonoGame's
constant-buffer offsets still count it, so every later GL offset is 16 bytes too high.
See `MonoGame.Motils.Gltf.Demo.OpenGL/GL_CONSTANT_OFFSET_BUG.txt` for the full bug description and
the compiler fixes. Vulkan and DX12 do not see these blocks (`#if OPENGL` is false), so
their compiled effects are unchanged.

Two more `#if OPENGL` blocks in `GltfEffect.fx` work around MojoShader behaviour that
Vulkan and DX12 do not have:

- Environment mip levels. The GL profile drops the explicit level: `SampleLevel` becomes a
  plain `texture2D`, so every environment tap reads level 0 and roughness stops blurring
  the reflection. `ENV_RADIANCE_LOD` / `ENV_DIFFUSE_LOD` use `SampleGrad` on the GL build
  instead: the fixed gradient has 2^lod texels, so `texture2DGrad` picks the same level.
  The renderer sets `EnvTexelWidth` (1/width of the radiance and diffuse images) for it.
  Keep the `.SampleGrad(...)` form: writing `tex2Dgrad(EnvRadianceSampler, ...)` directly
  makes the GL effect processor renumber the samplers and lose the texture parameter.
- Transmission normal flip. In `TransmissionBackdropColor`, the GL build writes the
  `dot(N, V) < 0` flip as an `if` branch. The ternary form compiles to in-place component
  moves that MojoShader resequences wrongly; the normal is then corrupted, Fresnel is 1
  on part of the surface and nothing is transmitted there.

## Manual route: build the effect sources

`Motils.MonoGame.Gltf.Runtime` also ships two MonoGame effect sources:

- `Content/GltfEffect.fx` — the model shader. It contains the PBR, skinned, instanced,
  unlit and development techniques the renderer expects.
- `Content/DisplayEffect.fx` — the display pass that tone-maps the linear scene target,
  plus the optional bloom techniques.

The sources are in the NuGet package under
`contentFiles/any/any/Content/MonoGame.Motils.Gltf/`. A `buildTransitive` target copies
both files into `Content/MonoGame.Motils.Gltf/` in the consuming
project before the MonoGame content builder runs. It copies a file only when that file
is missing, so edits to the copies stay across rebuilds; delete a file to get the
package copy again.

Add these entries to the consuming project's `Content/Content.mgcb` (use the platform
of the consuming project):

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

The consuming project also needs the `MonoGame.Content.Builder.Task` package and a
`.config/dotnet-tools.json` with the `dotnet-mgcb` tool (as in a MonoGame template),
so the build can run mgcb.

The entries build `MonoGame.Motils.Gltf/GltfEffect.xnb` and
`MonoGame.Motils.Gltf/DisplayEffect.xnb`. Load
them and pass them to the renderer:

```csharp
var modelEffect = Content.Load<Effect>("MonoGame.Motils.Gltf/GltfEffect");
var displayEffect = Content.Load<Effect>("MonoGame.Motils.Gltf/DisplayEffect");
var renderer = new GltfRenderer(GraphicsDevice, modelEffect, displayEffect);
```

The renderer accepts the two `Effect` objects directly. A consumer that wants different
shader code can pass its own effects compiled from these sources or compatible ones.

The renderer uses these `GltfEffect.fx` techniques: `SkinnedColorBaseMetalRoughEmissiveNormalMap`,
`SkinnedColorBaseNormEmissive`, `NormalMap`, `ColorTextureLighting`, `ColorTextureDraw`,
`TextureDraw`, `VertexColorDraw`, `ShadowDepth`, `ShadowDepthSkinned`, their `Inst` twins,
`Skybox`, and the three `Dev*` display passes. `DisplayEffect.fx` techniques are `Display`
and `DisplayBloom` (with `BloomPrefilter`, `BloomDown` and `BloomUp` for the bloom chain).

## Shadows and the default ground quad

`GltfRenderer` renders one directional shadow depth map each frame into a 2048x2048
`SurfaceFormat.Single` target (`ShadowMap`) when `EnableShadows` is true (the default):

- The light is the scene's first directional punctual light, or the default light when
  `EnableDefaultLight` is true. Its index is written to `ShadowLightIndex`.
- An orthographic light view is fitted to the casters plus the points their shadows reach
  on the ground plane, so the ground pixels that can be shadowed are inside the map.
- Casters are visible opaque meshes drawn with `ShadowDepth` (skinned meshes with
  `ShadowDepthSkinned`). Alpha-blend and transmissive meshes do not cast. The pixel shader
  writes light-space clip depth `z/w`; `ShadowFactor` compares against it.
- `ShadowDepthBias` and `ShadowNormalOffset` are in shadow-map texels and are converted to
  map depth units and world units from the scene bounds each frame.
- `RenderShadowMap(actors/model, towardLight, lightIndex)` renders the pass for an explicit
  light. `UseShadowMap(map, lightViewProjection, lightIndex, depthBias, normalOffset)` binds
  a consumer-rendered map, and `ClearShadowMap()` turns shadows off. `ShadowsActive` reports
  whether shadows are on. The point shadow paths stay off on every backend.

The default ground quad is on by default (`ShowGround = true`). It is drawn with
`ColorTextureLighting`, takes the first actor's lights, catches the shadow and sits in the
scene for depth, reflections and transmission. `GroundHeight` (null = bottom of the scene
bounds), `GroundSize` (0 = 8x the scene radius), `GroundColor` and `GroundRoughness`
control it. The three demo apps expose both features with `--no-shadows` and `--no-ground`,
and with the `H` and `G` keys at runtime; the startup state is logged as
`[options] shadows=... ground=...`. They also accept `--bloom` (with optional
`--bloom-threshold <value>`) to turn bloom on at startup; there is no bloom key.

DX12 note: the shadow depth vertex shaders reference every vertex input on purpose
(`float keep = ...; if (keep < -65536.0f) ...`). The DX12 shader compiler strips unused
inputs from the shader signature, and MonoGame's DX12 pipeline then fails to build the
input layout for the full vertex declaration (`E_INVALIDARG` on the first shadow draw).
Keep those inputs referenced when changing the shadow depth shaders.

## Backend capabilities and known limits

### DesktopVK (Vulkan) — full capability

- 145 model parameters and 20 model techniques, including all `Inst` twins, the sun
  shadow pass, shadows, the `BonePalette` texture path and `PointFaceViewProjection`.
- 6 display parameters; 5 display techniques.

### WindowsDX12 (DirectX 12) — full capability

- 144 model parameters, 20 model techniques; same techniques as Vulkan.
- `Bones[256]` (a 16 KiB matrix array) must stay the last global in `GltfEffect.fx`
  (marked `// DX12 REFLECTION`). MonoGame's DX12 effect compiler keeps only `$Globals`
  entries whose reflection offset is below 10000 bytes, so any parameter placed after
  the array is dropped from the effect. With `Bones` last, all other globals are kept.
- One parameter Vulkan has is absent on DX12: `PointFaceViewProjection` (point shadow
  bench path only; not used by normal rendering).
- 6 display parameters; 5 display techniques.

### DesktopGL (OpenGL) — reduced feature set

`GltfEffect.fx` compiles as `vs_3_0` / `ps_3_0` through MojoShader. The shader source
guards unsupported features with `#if !OPENGL` / `#if OPENGL`:

- The sun shadow path works on GL: `ShadowFactor`, the `ShadowMap` texture and the
  `ShadowDepth` / `ShadowDepthSkinned` passes compile as `vs_3_0` / `ps_3_0` (checked with
  the gap check below: `PsColorTextureNorm` uses 16 textures and 191 uniform vec4s). The
  point shadow paths (one-face and the 6-face atlas) stay out with `#if !OPENGL`; the 6-face
  atlas fails to compile on `ps_3_0` (`X4507: maximum constant register index exceeded`).
- The `BonePalette` texture path is off. Skinning uses only the `Bones[256]` constant
  array, so rigs with more than 256 joints cannot use the palette path on GL.
- Instancing is off: the `Inst` vertex inputs and techniques are not compiled. The
  renderer has no `Inst` techniques to select and falls back to one draw per mesh.
- `SREG(sN)` expands to nothing on GL. The `ps_3_0` profile caps explicit sampler
  registers at 8 pairs, so DesktopGL leaves samplers unregistered and assigns their
  slots in declaration order.
- 122 model parameters, 13 model techniques (the shading and shadow depth passes plus
  `Skybox` and the three `Dev*` passes; no `Inst` twins); 6 display parameters and 5 display
  techniques.
- `SampleLevel` LOD is lost in MojoShader's GLSL translation: it emits plain `texture2D`
  (and ignores the level in the `texture2DLod` fallback). Environment roughness blur
  (prefiltered mips) and the transmission backdrop mip therefore render sharper than
  on Vulkan/DX12, and the default look differs (for example brown env-reflective
  panels where Vulkan shows grey). Not fixed.
- Texture parameters are named `SamplerName+TextureName` by MojoShader (for example
  `TextureSamplerBaseColor+TextureBaseColor`, `SceneSampler+SceneTexture`).
  `GltfRenderer.TextureParameter` first tries the plain name and then a `+<name>`
  suffix match; it works on all three backends. Direct consumer code that sets texture
  parameters itself must do the same lookup on DesktopGL.
- The constant-register workaround described above must stay in the GL compile. If a
  new uniform or matrix causes another skipped register, the GL offsets shift by 16
  bytes again; check that GLSL `#define ps_cN ps_uniforms_vec4[M]` has `M == N` for
  every register and that the array length equals the cbuffer size / 16.

Only these three backends are packed. Other backends (for example DirectX 11 or
mobile profiles) throw `NotSupportedException` in `CompiledEffects`.
