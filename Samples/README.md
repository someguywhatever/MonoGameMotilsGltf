# Samples

Small runnable apps that mirror the two consumer routes in
`MonoGame.Motils.Gltf.Runtime/README.md`. Each folder is self-contained and copies into
your own project.

| Folder | Route | Content pipeline |
| --- | --- | --- |
| `QuickStart/` | Embedded effects (`GltfRuntime.DefaultInitialization`) | Not needed |
| `ShaderSource/` | Shader source route (`Content.Load<Effect>` + `GltfRenderer`) | `Content.mgcb` + `dotnet-mgcb` |

Both samples target Vulkan (`DesktopVK`) and load the showcase model
`SampleModels/ShowcaseDemo03.glb`.

## Run from the repo

```sh
dotnet run --project Samples/QuickStart
```

```sh
cd Samples/ShaderSource
dotnet tool restore
dotnet run
```

`QuickStart` opens a window with the model, mouse orbit/zoom and drag and drop.
`ShaderSource` opens a window with a fixed framed camera and no input. Both build the
local `MonoGame.Motils.Gltf.Runtime` project through a `ProjectReference`.

## Copy a sample into your own app

1. Copy the sample folder.
2. In the `.csproj`, remove the `ProjectReference` to
   `../../MonoGame.Motils.Gltf.Runtime/...` and add the package references from the
   backend table in `MonoGame.Motils.Gltf.Runtime/README.md`, including
   `<PackageReference Include="Motils.MonoGame.Gltf.Runtime" Version="1.1.0" />`.
   Remove the `SampleModels/ShowcaseDemo03.glb` item too: the package copies that model
   next to the built app on its own.
3. To use another backend, change `MonoGamePlatform` and the MonoGame packages for that
   backend, and for `ShaderSource` change the `/platform:` line in `Content.mgcb`:
   - DirectX 12: `net9.0-windows`, `WindowsDX12`, `/platform:Windows`
     (`MonoGame.Framework.Native`, `MonoGame.Runtime.Windows.DX12`).
   - OpenGL: `DesktopGL`, `/platform:DesktopGL` (`MonoGame.Framework.DesktopGL`), and
     set `/processorParam:DebugMode=Debug` on both `.fx` entries in `Content.mgcb`.

`ShaderSource` keeps its own copies of `Content/MonoGame.Motils.Gltf/GltfEffect.fx` and
`DisplayEffect.fx` in the folder. The package does not copy files into this project, so
you can edit these shader files directly.
