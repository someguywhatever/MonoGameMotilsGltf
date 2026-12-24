using System;
using System.Collections.Generic;
using MonoGame.Motils.Gltf.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Reusable MonoGame renderer for RuntimeModel. It owns the scene/display targets,
    // material parameter binding, lights, batching, instancing, blend sorting, transmission
    // backdrop and the display/bloom passes. Camera, input, window and the game loop stay
    // with the consuming application.
    public sealed class GltfRenderer : IDisposable
    {
        public const int MaxPunctualLights = 12;
        private const int BloomLevels = 4;

        private readonly GraphicsDevice _device;
        private readonly Effect _gltfEffect;
        private readonly Effect _displayEffect;
        private readonly SpriteBatch _spriteBatch;
        private readonly Texture2D _defaultWhiteTexture;

        private RenderTarget2D _sceneTarget;
        private RenderTarget2D _frameTarget;
        private RenderTarget2D _transmissionBackdrop;
        private RenderTarget2D _shadowTarget;
        private RuntimeModel _groundModel;
        private RuntimeMesh _groundMesh;
        private BoundingBox _sceneBounds = new BoundingBox(new Vector3(-1f), new Vector3(1f));
        private bool _hasSceneBounds;
        private bool _shadowActive;
        private bool _customShadow;
        private int _shadowLightIndex = -1;
        private Matrix _shadowViewProjection = Matrix.Identity;
        private readonly RenderTarget2D[] _bloomTargets = new RenderTarget2D[BloomLevels];
        private int _bloomChainWidth;
        private int _bloomChainHeight;
        private VertexPositionTexture[] _displayQuad;
        private bool _displayMissingLogged;
        private bool _bloomMissingLogged;

        private readonly List<BlendDraw> _blendDraws = new List<BlendDraw>();
        private readonly List<BlendDraw> _blendOrdered = new List<BlendDraw>();
        private readonly RuntimeMesh[] _preparedMesh = new RuntimeMesh[1];
        private readonly Matrix[] _preparedWorld = new Matrix[1];

        private struct SceneItem
        {
            public RuntimeModel Model;
            public Matrix Root;
            public bool UseTransmission;
        }

        private readonly List<SceneItem> _sceneItems = new List<SceneItem>();

        private static readonly RasterizerState WireframeRasterizer = new RasterizerState
        {
            FillMode = FillMode.WireFrame,
            CullMode = CullMode.None
        };

        // The shadow depth pass draws both faces: thin or single-sided geometry still
        // has to cast, and the shadow bias keeps back faces from shadowing themselves.
        private static readonly RasterizerState ShadowRasterizer = new RasterizerState
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None
        };

        private const string InstancedSuffix = "Inst";

        private readonly Vector3[] _lightPositions = new Vector3[MaxPunctualLights];
        private readonly Vector3[] _lightRadiance = new Vector3[MaxPunctualLights];
        private readonly float[] _lightRanges = new float[MaxPunctualLights];
        private readonly float[] _lightDirectional = new float[MaxPunctualLights];
        private readonly Vector3[] _lightAxes = new Vector3[MaxPunctualLights];
        private readonly float[] _lightSpots = new float[MaxPunctualLights];
        private readonly Vector2[] _lightCones = new Vector2[MaxPunctualLights];

        private bool _disposed;

        // ---- public rendering options ------------------------------------------------------

        public Effect ModelEffect => _gltfEffect;
        public Effect DisplayEffect => _displayEffect;

        // Display-space colour used to clear the linear scene target. It is inverted through
        // the active tone curve so the presented backdrop keeps this authored colour.
        public Color ClearColor { get; set; } = new Color(60, 60, 70);

        public bool Wireframe { get; set; }
        public bool UseGeometryBuffers { get; set; } = true;
        public bool UseInstancing { get; set; } = true;
        public bool EnableBlendSort { get; set; } = true;
        public bool EnableTransmission { get; set; } = true;
        public bool EnableTransmissionLayers { get; set; } = true;

        public bool EnableDirectionalLights { get; set; } = true;
        public bool EnablePointLights { get; set; } = true;
        public bool EnableSpotLights { get; set; } = true;
        public bool EnableDefaultLight { get; set; } = true;
        // Direction from the surface toward the default key light.
        public Vector3 DefaultLightDirection { get; set; } =
            Vector3.Normalize(new Vector3(0.45f, 0.80f, 0.55f));
        public Vector3 DefaultLightColor { get; set; } = new Vector3(1f, 0.98f, 0.95f);
        public float DefaultLightIntensity { get; set; } = 1f;

        // Directional shadow pass. Draw renders a depth map from the scene's first
        // directional light (a model light, or the default light when EnableDefaultLight is
        // set) and the sun shadow path samples it. Set EnableShadows to false to turn it off,
        // or call RenderShadowMap / UseShadowMap / ClearShadowMap yourself.
        private bool _enableShadows = true;
        public bool EnableShadows
        {
            get => _enableShadows;
            set
            {
                _enableShadows = value;
                // Turning it on again resumes the automatic pass after ClearShadowMap.
                if (value) _customShadow = false;
            }
        }
        public int ShadowMapSize { get; set; } = 2048;
        // Bias and normal offset are in shadow-map texels of the fitted ortho map. They are
        // converted to map depth units and world units each frame from the scene bounds.
        public float ShadowDepthBias { get; set; } = 1.5f;
        public float ShadowNormalOffset { get; set; } = 1.5f;

        // Default ground quad drawn under the scene. It catches the shadow and is part of
        // the scene for depth, reflections and transmission. Set ShowGround to false to draw
        // no ground; GroundHeight null puts it at the bottom of the scene bounds.
        public bool ShowGround { get; set; } = true;
        public float? GroundHeight { get; set; }
        public float GroundSize { get; set; }
        public Vector4 GroundColor { get; set; } = new Vector4(0.55f, 0.55f, 0.55f, 1f);
        public float GroundRoughness { get; set; } = 0.9f;

        // Optional image-based lighting inputs. They are not owned or disposed by the renderer.
        public Texture2D EnvironmentRadiance { get; set; }
        public Texture2D EnvironmentDiffuse { get; set; }
        public float EnvironmentIntensity { get; set; } = 1.25f;

        // AutoExposure divides by the strongest light, matching RuntimeModel.LightExposure.
        // The default keeps authored physical intensities unchanged.
        public bool AutoExposure { get; set; }
        public float ExposureScale { get; set; } = 1f;

        public bool EnableBloom { get; set; }
        public float BloomStrength { get; set; } = 1f;
        public float BloomThreshold { get; set; } = 1f;
        public int ToneCurve { get; set; } = 1;

        public RenderTarget2D SceneTarget => _sceneTarget;
        public RenderTarget2D FrameTarget => _frameTarget;
        public RenderTarget2D ShadowMap => _shadowTarget;
        public bool ShadowsActive => _enableShadows && _shadowActive;
        public int ActiveShadowLightIndex => ShadowsActive ? _shadowLightIndex : -1;
        public Matrix ShadowViewProjection => _shadowViewProjection;
        public int LastDrawCalls { get; private set; }
        public int LastBatchedMeshes { get; private set; }

        public GltfRenderer(GraphicsDevice device, Effect modelEffect, Effect displayEffect)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _gltfEffect = modelEffect ?? throw new ArgumentNullException(nameof(modelEffect));
            _displayEffect = displayEffect ?? throw new ArgumentNullException(nameof(displayEffect));

            _spriteBatch = new SpriteBatch(device);
            _defaultWhiteTexture = new Texture2D(device, 1, 1);
            _defaultWhiteTexture.SetData(new[] { Color.White });
        }

        // ---- public drawing entry points ---------------------------------------------------

        public void Draw(RuntimeModel model, Matrix view, Matrix projection, Vector3 cameraPosition)
        {
            Draw(model, view, projection, cameraPosition, Matrix.Identity);
        }

        public void Draw(RuntimeModel model, Matrix view, Matrix projection, Vector3 cameraPosition,
            Matrix rootTransform)
        {
            if (_disposed || !CanDrawModel(model)) return;

            _sceneItems.Clear();
            _sceneItems.Add(new SceneItem { Model = model, Root = rootTransform });
            DrawScene(view, projection, cameraPosition);
        }

        // Draws several actors into one scene: one clear, shared depth, blend sorting and
        // transmission backdrop, and one display pass.
        public void Draw(IReadOnlyList<GltfActor> actors, Matrix view, Matrix projection,
            Vector3 cameraPosition)
        {
            if (_disposed || actors == null) return;

            _sceneItems.Clear();
            for (int i = 0; i < actors.Count; i++)
            {
                GltfActor actor = actors[i];
                if (!CanDrawModel(actor?.Model)) continue;
                _sceneItems.Add(new SceneItem { Model = actor.Model, Root = actor.World });
            }

            if (_sceneItems.Count == 0) return;
            DrawScene(view, projection, cameraPosition);
        }

        private void DrawScene(Matrix view, Matrix projection, Vector3 cameraPosition)
        {
            int frameWidth = _device.Viewport.Width;
            int frameHeight = _device.Viewport.Height;
            if (frameWidth <= 0 || frameHeight <= 0) return;

            LastDrawCalls = 0;
            LastBatchedMeshes = 0;

            EnsureSceneTarget(frameWidth, frameHeight);
            EnsureFrameTarget(frameWidth, frameHeight);
            UpdateSceneBounds();

            ToneCurveDisplay.Curve = ToneCurve;

            _device.SetRenderTarget(_sceneTarget);
            _device.Viewport = new Viewport(0, 0, _sceneTarget.Width, _sceneTarget.Height);
            _device.ScissorRectangle = new Rectangle(0, 0, _sceneTarget.Width, _sceneTarget.Height);
            _device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer,
                ToneCurveDisplay.SceneClear(ClearColor), 1f, 0);

            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.Default;
            _device.RasterizerState = RasterizerState.CullClockwise;

            _gltfEffect.Parameters["View"]?.SetValue(view);
            _gltfEffect.Parameters["Projection"]?.SetValue(projection);
            _gltfEffect.Parameters["CameraPosition"]?.SetValue(cameraPosition);
            _gltfEffect.Parameters["World"]?.SetValue(Matrix.Identity);

            bool anyTransmission = false;
            for (int i = 0; i < _sceneItems.Count; i++)
            {
                SceneItem item = _sceneItems[i];
                item.UseTransmission = EnableTransmission && item.Model.HasTransmissiveMeshes();
                anyTransmission |= item.UseTransmission;
                _sceneItems[i] = item;
            }

            if (anyTransmission)
            {
                EnsureTransmissionBackdrop(_device, frameWidth, frameHeight);
            }
            else
            {
                _gltfEffect.Parameters["TransmissionBackdropMaxMip"]?.SetValue(0f);
            }

            for (int i = 0; i < _sceneItems.Count; i++)
            {
                SceneItem item = _sceneItems[i];
                if (UseGeometryBuffers) item.Model.EnsureGeometryBuffers(_device);
                item.Model.TransmissionEnabled = item.UseTransmission;
                item.Model.TransmissionBackdrop = item.UseTransmission ? _transmissionBackdrop : null;
            }

            // Directional shadow pass. It runs before the shaded passes and leaves the
            // shadow depth map bound on the effect for ApplyMaterialGlobals.
            if (!_customShadow)
            {
                _shadowActive = false;
                _shadowLightIndex = -1;
                if (_enableShadows && TryFindShadowLight(out int shadowLightIndex, out Vector3 shadowTowardLight))
                    RenderShadowPass(shadowLightIndex, shadowTowardLight);
            }

            // Back to the scene target (its cleared contents are preserved) and camera
            // matrices for the shaded passes.
            _device.SetRenderTarget(_sceneTarget);
            _device.Viewport = new Viewport(0, 0, _sceneTarget.Width, _sceneTarget.Height);
            _device.ScissorRectangle = new Rectangle(0, 0, _sceneTarget.Width, _sceneTarget.Height);
            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.Default;
            _device.RasterizerState = RasterizerState.CullClockwise;
            _gltfEffect.Parameters["View"]?.SetValue(view);
            _gltfEffect.Parameters["Projection"]?.SetValue(projection);
            _gltfEffect.Parameters["World"]?.SetValue(Matrix.Identity);

            // Default ground quad under the scene, drawn before the actors.
            if (ShowGround) DrawGround();

            // Opaque geometry for every actor first, so depth and the transmission backdrop
            // see the whole scene.
            for (int i = 0; i < _sceneItems.Count; i++)
            {
                SceneItem item = _sceneItems[i];
                ApplyMaterialGlobals(_gltfEffect, item.Model, item.Root);
                DrawMeshes(_device, item.Model, item.Root,
                    item.UseTransmission ? MeshPass.Opaque : MeshPass.All,
                    skipAlphaBlend: EnableBlendSort);
            }

            // Sorted alpha blends, one actor at a time.
            if (EnableBlendSort)
            {
                for (int i = 0; i < _sceneItems.Count; i++)
                {
                    SceneItem item = _sceneItems[i];
                    ApplyMaterialGlobals(_gltfEffect, item.Model, item.Root);
                    MeshPass pass = item.UseTransmission ? MeshPass.Opaque : MeshPass.All;
                    GatherBlendDraws(item.Model, item.Root, pass, view);
                    DrawBlendQueue(item.Model, pass, item.UseTransmission);
                }
            }

            if (anyTransmission)
            {
                CopySceneToTransmissionBackdrop(_device);

                _device.SetRenderTarget(_sceneTarget);
                _device.Viewport = new Viewport(0, 0, _sceneTarget.Width, _sceneTarget.Height);
                _device.ScissorRectangle = new Rectangle(0, 0, _sceneTarget.Width, _sceneTarget.Height);

                for (int i = 0; i < _sceneItems.Count; i++)
                {
                    SceneItem item = _sceneItems[i];
                    if (!item.UseTransmission) continue;

                    ApplyMaterialGlobals(_gltfEffect, item.Model, item.Root);
                    item.Model.TransmissionEnabled = true;
                    item.Model.TransmissionBackdrop = _transmissionBackdrop;

                    if (EnableTransmissionLayers)
                    {
                        DrawTransmissionLayers(item.Model, item.Root, view, true);
                    }
                    else
                    {
                        DrawMeshes(_device, item.Model, item.Root, MeshPass.Transmissive,
                            skipAlphaBlend: EnableBlendSort);

                        if (EnableBlendSort)
                        {
                            GatherBlendDraws(item.Model, item.Root, MeshPass.Transmissive, view);
                            DrawBlendQueue(item.Model, MeshPass.Transmissive, true);
                        }
                    }
                }
            }

            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.Default;
            _device.RasterizerState = RasterizerState.CullClockwise;

            DrawDisplayPass(frameWidth, frameHeight);

            _device.SetRenderTarget(null);
            _device.Viewport = new Viewport(0, 0, frameWidth, frameHeight);
            _device.ScissorRectangle = new Rectangle(0, 0, frameWidth, frameHeight);
            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;

            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            _spriteBatch.Draw(_frameTarget, new Rectangle(0, 0, frameWidth, frameHeight), Color.White);
            _spriteBatch.End();
        }

        // Draws explicit meshes and worlds with the renderer's effect and state. Used by the
        // renderer's sorted blend and transmission queues, and available to a caller that has
        // its own sorted queue.
        public void DrawPrepared(RuntimeModel model, IReadOnlyList<RuntimeMesh> meshes,
            IReadOnlyList<Matrix> worlds, MeshPass pass = MeshPass.All, string displayTechnique = null)
        {
            if (_disposed || !CanDrawModel(model) || meshes == null || worlds == null ||
                meshes.Count == 0 || worlds.Count < meshes.Count)
            {
                return;
            }

            if (UseGeometryBuffers) model.EnsureGeometryBuffers(_device);
            DrawMeshes(_device, model, Matrix.Identity, pass, false, meshes, worlds, null, displayTechnique);
        }

        // ---- global material parameters ----------------------------------------------------

        public void ApplyMaterialGlobals(Effect effect, RuntimeModel model) =>
            ApplyMaterialGlobals(effect, model, Matrix.Identity);

        public void ApplyMaterialGlobals(Effect effect, RuntimeModel model, Matrix place)
        {
            if (effect == null || !CanDrawModel(model)) return;

            ApplyPunctualLights(model, effect, place);

            effect.Parameters["MaterialColor"]?.SetValue(Vector4.One);
            effect.Parameters["DefaultAoMetalRoughness"]?.SetValue(new Vector4(1f, 0.5f, 0.1f, 0f));
            effect.Parameters["DielectricSpecular"]?.SetValue(new Vector3(0.04f));
            effect.Parameters["SpecularWeight"]?.SetValue(1f);
            effect.Parameters["EmissiveColor"]?.SetValue(Vector3.Zero);
            effect.Parameters["HasSpecular"]?.SetValue(0);

            // Sun shadow: on when the shadow pass rendered or a custom map is bound, and
            // EnableShadows is true. The point shadow paths stay off on every backend.
            bool shadows = _enableShadows && _shadowActive;
            effect.Parameters["ShadowEnabled"]?.SetValue(shadows ? 1 : 0);
            effect.Parameters["ShadowLightIndex"]?.SetValue(shadows ? _shadowLightIndex : -1);
            effect.Parameters["PointShadowEnabled"]?.SetValue(0);
            effect.Parameters["PointShadowLightIndex"]?.SetValue(-1);
            effect.Parameters["PointShadowAtlas"]?.SetValue(0);
            effect.Parameters["PointShadowDebug"]?.SetValue(0);

            Texture2D radiance = UsableTexture(EnvironmentRadiance);
            Texture2D diffuse = UsableTexture(EnvironmentDiffuse) ?? radiance;
            bool envMapReady = radiance != null && diffuse != null;

            TextureParameter(effect, "EnvRadiance")?.SetValue(radiance);
            TextureParameter(effect, "EnvDiffuse")?.SetValue(diffuse);
            effect.Parameters["EnvMapMode"]?.SetValue(envMapReady ? 1 : 0);

            if (envMapReady)
            {
                effect.Parameters["EnvRoughnessMipScale"]?.SetValue(
                    (float)Math.Max(1, radiance.LevelCount - 2));
                effect.Parameters["EnvDiffuseMip"]?.SetValue(
                    Math.Max(3f, diffuse.LevelCount - 4f));
                effect.Parameters["EnvIntensity"]?.SetValue(EnvironmentIntensity);
                // GL picks the environment level with a gradient (see ENV_RADIANCE_LOD in
                // GltfEffect.fx), so it needs the images' inverse widths to size it.
                effect.Parameters["EnvTexelWidth"]?.SetValue(new Vector2(
                    1f / Math.Max(1, radiance.Width), 1f / Math.Max(1, diffuse.Width)));
            }
        }

        public void ApplyPunctualLights(RuntimeModel model, Effect effect, Matrix place)
        {
            if (effect == null || model == null) return;

            Vector3[] positions = _lightPositions;
            Vector3[] radiance = _lightRadiance;
            float[] ranges = _lightRanges;
            float[] directional = _lightDirectional;
            Vector3[] axes = _lightAxes;
            float[] spots = _lightSpots;
            Vector2[] cones = _lightCones;

            Array.Clear(positions, 0, MaxPunctualLights);
            Array.Clear(radiance, 0, MaxPunctualLights);
            Array.Clear(ranges, 0, MaxPunctualLights);
            Array.Clear(directional, 0, MaxPunctualLights);
            Array.Clear(axes, 0, MaxPunctualLights);
            Array.Clear(spots, 0, MaxPunctualLights);
            Array.Clear(cones, 0, MaxPunctualLights);

            int count = 0;
            bool overflowReported = false;
            float placeScale = UniformScale(place);

            foreach (RuntimeLight light in model.Lights)
            {
                if (light.Node != null && !light.Node.IsEffectivelyVisible) continue;
                if (light.Type == RuntimeLightType.Directional && !EnableDirectionalLights) continue;
                if (light.Type == RuntimeLightType.Point && !EnablePointLights) continue;
                if (light.Type == RuntimeLightType.Spot && !EnableSpotLights) continue;

                if (count >= MaxPunctualLights)
                {
                    if (!overflowReported)
                    {
                        overflowReported = true;
                        Log.Line($"[lights] only {MaxPunctualLights} punctual lights fit the shader; " +
                                 $"{model.Lights.Count - MaxPunctualLights} ignored");
                    }

                    break;
                }

                radiance[count] = light.Color * light.Intensity;

                if (light.Type == RuntimeLightType.Directional)
                {
                    // The shader wants the direction toward the light; a node's -Z is the
                    // direction the light travels.
                    positions[count] = -light.WorldDirectionIn(place);
                    directional[count] = 1f;
                }
                else
                {
                    positions[count] = light.WorldPositionIn(place);
                    // Range is authored in the model's units, so it follows the actor scale.
                    ranges[count] = light.Range > 0f ? light.Range * placeScale : 0f;

                    if (light.Type == RuntimeLightType.Spot)
                    {
                        axes[count] = light.WorldDirectionIn(place);
                        spots[count] = 1f;
                        cones[count] = new Vector2(
                            (float)Math.Cos(light.OuterConeAngle),
                            (float)Math.Cos(light.InnerConeAngle));
                    }
                }

                count++;
            }

            if (count == 0 && EnableDefaultLight)
            {
                Vector3 towardLight = DefaultLightDirection;
                if (towardLight.LengthSquared() < 1e-12f)
                    towardLight = new Vector3(0.45f, 0.80f, 0.55f);

                positions[0] = Vector3.Normalize(towardLight);
                radiance[0] = DefaultLightColor * DefaultLightIntensity;
                directional[0] = 1f;
                count = 1;
            }

            effect.Parameters["Lights"]?.SetValue(positions);
            effect.Parameters["LightsRadiance"]?.SetValue(radiance);
            effect.Parameters["LightsRange"]?.SetValue(ranges);
            effect.Parameters["LightsDirectional"]?.SetValue(directional);
            effect.Parameters["LightsAxis"]?.SetValue(axes);
            effect.Parameters["LightsSpot"]?.SetValue(spots);
            effect.Parameters["LightsCone"]?.SetValue(cones);
            effect.Parameters["NumLights"]?.SetValue(count);
            effect.Parameters["Exposure"]?.SetValue(
                (AutoExposure ? model.LightExposure : 1f) * ExposureScale);
        }

        // Uniform scale of an actor placement, taken from its basis vectors.
        private static float UniformScale(Matrix place)
        {
            float sx = place.M11 * place.M11 + place.M12 * place.M12 + place.M13 * place.M13;
            float sy = place.M21 * place.M21 + place.M22 * place.M22 + place.M23 * place.M23;
            float sz = place.M31 * place.M31 + place.M32 * place.M32 + place.M33 * place.M33;
            float s = MathF.Sqrt(MathF.Max(sx, MathF.Max(sy, sz)));
            return s > 1e-6f ? s : 1f;
        }

        // ---- directional shadow pass -------------------------------------------------------

        // Renders the shadow depth map for an explicit light and binds it to the model effect.
        // towardLight is the direction from the surface toward the light (the same convention
        // as DefaultLightDirection). Draw() calls the private pass automatically with the
        // scene's first directional light when EnableShadows is true; use this overload to
        // shadow a different light or drive the pass from your own draw code.
        public bool RenderShadowMap(IReadOnlyList<GltfActor> actors, Vector3 towardLight,
            int lightIndex = 0)
        {
            if (_disposed || actors == null) return false;

            _customShadow = false;
            _sceneItems.Clear();
            for (int i = 0; i < actors.Count; i++)
            {
                GltfActor actor = actors[i];
                if (!CanDrawModel(actor?.Model)) continue;
                _sceneItems.Add(new SceneItem { Model = actor.Model, Root = actor.World });
            }

            if (_sceneItems.Count == 0) return false;
            UpdateSceneBounds();
            return RenderShadowPass(lightIndex, towardLight);
        }

        public bool RenderShadowMap(RuntimeModel model, Vector3 towardLight, int lightIndex = 0,
            Matrix? rootTransform = null)
        {
            if (_disposed || !CanDrawModel(model)) return false;

            _customShadow = false;
            _sceneItems.Clear();
            _sceneItems.Add(new SceneItem { Model = model, Root = rootTransform ?? Matrix.Identity });
            UpdateSceneBounds();
            return RenderShadowPass(lightIndex, towardLight);
        }

        // Binds a shadow map that the consumer rendered itself. Draw keeps using it until
        // ClearShadowMap or RenderShadowMap is called. depthBias is in the map's own depth
        // units and normalOffset is in world units (see ShadowFactor in GltfEffect.fx).
        public void UseShadowMap(Texture2D shadowMap, Matrix lightViewProjection, int lightIndex,
            float depthBias, float normalOffset)
        {
            if (_disposed || _gltfEffect == null) return;

            _customShadow = true;
            _shadowActive = IsTextureReady(shadowMap);
            _shadowLightIndex = lightIndex;
            _shadowViewProjection = lightViewProjection;
            if (!_shadowActive)
            {
                _shadowLightIndex = -1;
                return;
            }

            _gltfEffect.Parameters["ShadowViewProjection"]?.SetValue(lightViewProjection);
            _gltfEffect.Parameters["ShadowTexelSize"]?.SetValue(new Vector2(
                1f / Math.Max(1, shadowMap.Width), 1f / Math.Max(1, shadowMap.Height)));
            _gltfEffect.Parameters["ShadowDepthBias"]?.SetValue(depthBias);
            _gltfEffect.Parameters["ShadowNormalOffset"]?.SetValue(normalOffset);
            TextureParameter(_gltfEffect, "ShadowMap")?.SetValue(shadowMap);
        }

        // Turns shadows off until Rendering resumes: call RenderShadowMap, set EnableShadows
        // to true again, or bind a new map with UseShadowMap.
        public void ClearShadowMap()
        {
            _customShadow = true;
            _shadowActive = false;
            _shadowLightIndex = -1;
            _gltfEffect?.Parameters["ShadowEnabled"]?.SetValue(0);
            _gltfEffect?.Parameters["ShadowLightIndex"]?.SetValue(-1);
        }

        // The first directional light the scene packs. Its index matches the one
        // ApplyPunctualLights writes for that actor's model.
        private bool TryFindShadowLight(out int lightIndex, out Vector3 towardLight)
        {
            lightIndex = -1;
            towardLight = Vector3.Zero;

            for (int i = 0; i < _sceneItems.Count; i++)
            {
                SceneItem item = _sceneItems[i];
                int count = 0;

                foreach (RuntimeLight light in item.Model.Lights)
                {
                    if (light.Node != null && !light.Node.IsEffectivelyVisible) continue;
                    if (light.Type == RuntimeLightType.Directional && !EnableDirectionalLights) continue;
                    if (light.Type == RuntimeLightType.Point && !EnablePointLights) continue;
                    if (light.Type == RuntimeLightType.Spot && !EnableSpotLights) continue;
                    if (count >= MaxPunctualLights) break;

                    if (light.Type == RuntimeLightType.Directional)
                    {
                        Vector3 dir = -light.WorldDirectionIn(item.Root);
                        if (dir.LengthSquared() > 1e-10f)
                        {
                            lightIndex = count;
                            towardLight = Vector3.Normalize(dir);
                            return true;
                        }
                    }

                    count++;
                }

                if (count == 0 && EnableDefaultLight)
                {
                    Vector3 dir = DefaultLightDirection;
                    if (dir.LengthSquared() < 1e-12f) dir = new Vector3(0.45f, 0.80f, 0.55f);
                    lightIndex = 0;
                    towardLight = Vector3.Normalize(dir);
                    return true;
                }
            }

            return false;
        }

        private void UpdateSceneBounds()
        {
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);

            for (int i = 0; i < _sceneItems.Count; i++)
            {
                SceneItem item = _sceneItems[i];
                BoundingBox box = TransformBox(ModelBounds.Compute(item.Model).Box, item.Root);
                min = Vector3.Min(min, box.Min);
                max = Vector3.Max(max, box.Max);
            }

            _hasSceneBounds = min.X <= max.X && min.Y <= max.Y && min.Z <= max.Z;
            _sceneBounds = _hasSceneBounds
                ? new BoundingBox(min, max)
                : new BoundingBox(new Vector3(-1f), new Vector3(1f));
        }

        private static BoundingBox TransformBox(BoundingBox box, Matrix transform)
        {
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? box.Min.X : box.Max.X,
                    (i & 2) == 0 ? box.Min.Y : box.Max.Y,
                    (i & 4) == 0 ? box.Min.Z : box.Max.Z);
                Vector3 point = Vector3.Transform(corner, transform);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            return new BoundingBox(min, max);
        }

        // Casters plus the points their shadows land on at the ground plane, so the fitted
        // ortho box holds the whole shadow footprint and the ground pixels inside the map.
        private BoundingBox ShadowFitBox(Vector3 L)
        {
            Vector3 min = _sceneBounds.Min;
            Vector3 max = _sceneBounds.Max;
            float groundY = GroundHeight ?? _sceneBounds.Min.Y;

            if ((ShowGround || GroundHeight.HasValue) && L.Y > 0.05f)
            {
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3(
                        (i & 1) == 0 ? _sceneBounds.Min.X : _sceneBounds.Max.X,
                        (i & 2) == 0 ? _sceneBounds.Min.Y : _sceneBounds.Max.Y,
                        (i & 4) == 0 ? _sceneBounds.Min.Z : _sceneBounds.Max.Z);
                    if (corner.Y <= groundY) continue;

                    float t = (corner.Y - groundY) / L.Y;
                    Vector3 onGround = corner - L * t;
                    min = Vector3.Min(min, onGround);
                    max = Vector3.Max(max, onGround);
                }
            }

            return new BoundingBox(min, max);
        }

        private bool RenderShadowPass(int lightIndex, Vector3 towardLight)
        {
            if (_gltfEffect == null || _gltfEffect.Techniques["ShadowDepth"] == null) return false;
            if (_sceneItems.Count == 0 || !_hasSceneBounds) return false;
            if (towardLight.LengthSquared() < 1e-8f) return false;

            Vector3 L = Vector3.Normalize(towardLight);
            BoundingBox fit = ShadowFitBox(L);
            Vector3 center = (fit.Min + fit.Max) * 0.5f;
            float radius = MathF.Max((fit.Max - fit.Min).Length() * 0.5f, 1e-4f);
            Vector3 up = MathF.Abs(L.Y) > 0.99f ? Vector3.Forward : Vector3.Up;
            Matrix lightView = Matrix.CreateLookAt(center + L * (radius * 2f + 1f), center, up);

            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? fit.Min.X : fit.Max.X,
                    (i & 2) == 0 ? fit.Min.Y : fit.Max.Y,
                    (i & 4) == 0 ? fit.Min.Z : fit.Max.Z);
                Vector3 view = Vector3.Transform(corner, lightView);
                min = Vector3.Min(min, view);
                max = Vector3.Max(max, view);
            }

            float half = MathF.Max(MathF.Max(max.X - min.X, max.Y - min.Y) * 0.5f, 1e-3f) * 1.03f;
            float minDistance = -max.Z;
            float maxDistance = -min.Z;
            float margin = radius * 0.05f + 0.01f;
            float nearPlane = MathF.Max(0.01f, minDistance - margin);
            float farPlane = MathF.Max(nearPlane + 0.02f, maxDistance + margin);
            Matrix lightProjection = Matrix.CreateOrthographic(half * 2f, half * 2f,
                nearPlane, farPlane);

            int mapSize = Math.Max(64, ShadowMapSize);
            EnsureShadowTarget(mapSize);

            // View and Projection hold the light matrices for this pass; the caller restores
            // the camera matrices before the shaded passes.
            _gltfEffect.Parameters["View"]?.SetValue(lightView);
            _gltfEffect.Parameters["Projection"]?.SetValue(lightProjection);

            _device.SetRenderTarget(_shadowTarget);
            _device.Viewport = new Viewport(0, 0, mapSize, mapSize);
            _device.ScissorRectangle = new Rectangle(0, 0, mapSize, mapSize);
            // White = 1.0 = "nothing here" for the depth compare in ShadowFactor.
            _device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.White, 1f, 0);
            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.Default;
            _device.RasterizerState = ShadowRasterizer;

            DrawShadowCasters();

            Matrix lightViewProjection = lightView * lightProjection;
            float texelWorld = half * 2f / mapSize;
            float depthRange = MathF.Max(farPlane - nearPlane, 1e-4f);

            _gltfEffect.Parameters["ShadowViewProjection"]?.SetValue(lightViewProjection);
            _gltfEffect.Parameters["ShadowTexelSize"]?.SetValue(new Vector2(1f / mapSize, 1f / mapSize));
            _gltfEffect.Parameters["ShadowNormalOffset"]?.SetValue(ShadowNormalOffset * texelWorld);
            _gltfEffect.Parameters["ShadowDepthBias"]?.SetValue(ShadowDepthBias * texelWorld / depthRange);
            TextureParameter(_gltfEffect, "ShadowMap")?.SetValue(_shadowTarget);

            _shadowViewProjection = lightViewProjection;
            _shadowLightIndex = lightIndex;
            _shadowActive = true;
            return true;
        }

        private void DrawShadowCasters()
        {
            EffectTechnique shadowTechnique = _gltfEffect.Techniques["ShadowDepth"];
            if (shadowTechnique == null) return;
            EffectTechnique shadowSkinned = _gltfEffect.Techniques["ShadowDepthSkinned"] ?? shadowTechnique;

            int calls = 0;

            for (int i = 0; i < _sceneItems.Count; i++)
            {
                SceneItem item = _sceneItems[i];
                RuntimeModel model = item.Model;

                foreach (RuntimeMesh mesh in model.Meshes)
                {
                    if (!IsDrawable(mesh)) continue;
                    if (IsAlphaBlend(mesh)) continue;
                    // Transmissive surfaces do not cast: glass lets light through, and a solid
                    // shadow from it would darken everything behind it.
                    if (mesh.TransmissionFactor > 0f || mesh.DiffuseTransmissionFactor > 0f) continue;

                    bool skinned = IsSkinnedDraw(mesh);
                    EffectTechnique technique = skinned ? shadowSkinned : shadowTechnique;
                    if (technique == null) continue;

                    if (skinned)
                    {
                        bool paletteTexture = mesh.UploadBonePalette(_device);
                        _gltfEffect.Parameters["UseBonePalette"]?.SetValue(paletteTexture ? 1 : 0);
                        if (paletteTexture)
                        {
                            TextureParameter(_gltfEffect, "BonePalette")?.SetValue(mesh.BonePaletteTexture);
                            _gltfEffect.Parameters["BonePaletteWidth"]?.SetValue(
                                (float)RuntimeMesh.BonePaletteWidth);
                            _gltfEffect.Parameters["BonePaletteInverseHeight"]?.SetValue(
                                1f / mesh.BonePaletteTexture.Height);
                        }
                        else
                        {
                            _gltfEffect.Parameters["Bones"]?.SetValue(mesh.BoneMatrices);
                        }
                    }

                    _gltfEffect.CurrentTechnique = technique;

                    Matrix world = MeshWorld(mesh, item.Root);
                    int copies = MeshCopies(mesh);
                    GeometryRef? geometry = GetGeometryRef(model, mesh);
                    if (geometry.HasValue) BindSingleGeometry(_device, geometry.Value);

                    for (int copy = 0; copy < copies; copy++)
                    {
                        _gltfEffect.Parameters["World"]?.SetValue(CopyWorld(mesh, world, copy));
                        // Bindings go on before Apply: DesktopVK builds the pipeline from the
                        // bindings in place at Apply time.
                        technique.Passes[0].Apply();

                        if (geometry.HasValue)
                        {
                            _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0,
                                geometry.Value.IndexCount / 3);
                        }
                        else
                        {
                            _device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, mesh.Vertices,
                                0, mesh.Vertices.Length, mesh.Indices, 0, mesh.Indices.Length / 3,
                                VertexPositionColorNormalTextureTangentWeights.VertexDeclaration);
                        }

                        calls++;
                    }
                }
            }

            LastDrawCalls += calls;
        }

        private void EnsureShadowTarget(int size)
        {
            if (_shadowTarget != null && !_shadowTarget.IsDisposed &&
                _shadowTarget.Width == size && _shadowTarget.Height == size)
            {
                return;
            }

            _shadowTarget?.Dispose();
            _shadowTarget = new RenderTarget2D(_device, size, size, false,
                SurfaceFormat.Single, DepthFormat.Depth16);
        }

        // ---- default ground quad -----------------------------------------------------------

        private void DrawGround()
        {
            if (_gltfEffect == null || _gltfEffect.Techniques["ColorTextureLighting"] == null) return;
            if (!_hasSceneBounds || _sceneItems.Count == 0) return;

            EnsureGroundModel();
            if (_groundModel == null || _groundMesh == null) return;

            _groundMesh.BaseColorFactor = GroundColor;
            _groundMesh.RoughnessFactor = GroundRoughness;
            _groundMesh.MetallicFactor = 0f;

            Vector3 extent = _sceneBounds.Max - _sceneBounds.Min;
            float radius = MathF.Max(extent.Length() * 0.5f, 1e-4f);
            Vector3 center = (_sceneBounds.Min + _sceneBounds.Max) * 0.5f;
            float groundY = GroundHeight ?? (_sceneBounds.Min.Y - radius * 0.002f);
            float size = GroundSize > 0f ? GroundSize : MathF.Max(4f, radius * 8f);
            Matrix world = Matrix.CreateScale(size, 1f, size) *
                Matrix.CreateTranslation(center.X, groundY, center.Z);

            // The ground takes the first actor's lights (same arrays and shadow switch).
            SceneItem first = _sceneItems[0];
            ApplyMaterialGlobals(_gltfEffect, first.Model, first.Root);
            DrawMeshes(_device, _groundModel, world, MeshPass.All, skipAlphaBlend: true);
        }

        private void EnsureGroundModel()
        {
            if (_groundModel != null) return;

            var node = new RuntimeNode
            {
                Name = "Ground",
                IsVisible = true,
                HasMesh = true,
                HasAuthoredMatrix = true,
                WorldTransform = Matrix.Identity
            };

            var mesh = new RuntimeMesh
            {
                Name = "Ground",
                MeshIndex = 0,
                MeshNode = node,
                NodeWorld = Matrix.Identity,
                Vertices = new[]
                {
                    GroundVertex(-0.5f, -0.5f, 0f, 1f),
                    GroundVertex(0.5f, -0.5f, 1f, 1f),
                    GroundVertex(0.5f, 0.5f, 1f, 0f),
                    GroundVertex(-0.5f, 0.5f, 0f, 0f)
                },
                Indices = new[] { 0, 1, 2, 0, 2, 3 },
                TechniqueName = "ColorTextureLighting",
                IsDoubleSided = true,
                MetallicFactor = 0f,
                RoughnessFactor = GroundRoughness,
                BaseColorFactor = GroundColor
            };

            _groundModel = new RuntimeModel("Ground");
            _groundModel.AddNode(node);
            _groundModel.AddMesh(mesh);
            _groundModel.EnsureGeometryBuffers(_device);
            _groundMesh = mesh;
        }

        private static VertexPositionColorNormalTextureTangentWeights GroundVertex(
            float x, float z, float u, float v)
        {
            return new VertexPositionColorNormalTextureTangentWeights
            {
                Position = new Vector3(x, 0f, z),
                Color = Vector4.One,
                TextureCoordinate = new Vector2(u, v),
                TextureCoordinateB = Vector2.Zero,
                Normal = new Vector3(0f, 1f, 0f),
                Tangent = new Vector3(1f, 0f, 0f),
                BiTangent = new Vector3(0f, 0f, 1f),
                BlendIndices = Vector4.Zero,
                BlendWeights = Vector4.Zero
            };
        }

        // ---- mesh drawing and batching -----------------------------------------------------

        private struct GeometryRef
        {
            public VertexBuffer Vertices;
            public IndexBuffer Indices;
            public int IndexCount;
        }

        private GeometryRef? GetGeometryRef(RuntimeModel model, RuntimeMesh mesh)
        {
            if (!UseGeometryBuffers || mesh?.Vertices == null || mesh.Indices == null ||
                mesh.Vertices.Length == 0 || mesh.Indices.Length == 0)
            {
                return null;
            }

            if (!model.TryGetGeometryBuffers(mesh, out VertexBuffer vertices, out IndexBuffer indices))
                return null;
            if (vertices == null || vertices.IsDisposed || indices == null || indices.IsDisposed)
                return null;

            return new GeometryRef
            {
                Vertices = vertices,
                Indices = indices,
                IndexCount = mesh.Indices.Length
            };
        }

        // A model whose GPU resources are released is never drawn, so released textures
        // and geometry cannot reach the effect or a draw call.
        public static bool CanDrawModel(RuntimeModel model) =>
            model != null && !model.IsGpuReleased;

        public static bool IsTextureReady(Texture2D texture) =>
            texture != null && !texture.IsDisposed;

        private static Texture2D UsableTexture(Texture2D texture) =>
            IsTextureReady(texture) ? texture : null;

        public static bool IsDrawable(RuntimeMesh mesh) =>
            mesh != null && mesh.MeshNode != null && mesh.MeshNode.IsEffectivelyVisible &&
            mesh.Vertices != null && mesh.Indices != null &&
            mesh.Vertices.Length != 0 && mesh.Indices.Length != 0;

        public static bool InPass(RuntimeMesh mesh, MeshPass pass)
        {
            if (pass == MeshPass.All) return true;

            bool transmissive = mesh.TransmissionFactor > 0f || mesh.DiffuseTransmissionFactor > 0f;
            return pass == MeshPass.Transmissive ? transmissive : !transmissive;
        }

        public static bool IsAlphaBlend(RuntimeMesh mesh) =>
            string.Equals(mesh.AlphaMode, "BLEND", StringComparison.OrdinalIgnoreCase);

        public static Matrix MeshWorld(RuntimeMesh mesh, Matrix root) =>
            IsSkinnedDraw(mesh) ? root : (mesh.NodeWorld ?? mesh.MeshNode.WorldTransform) * root;

        public static int MeshCopies(RuntimeMesh mesh) => Math.Max(1, mesh.InstanceCount);

        public static Matrix CopyWorld(RuntimeMesh mesh, Matrix world, int copy) =>
            IsSkinnedDraw(mesh) ? mesh.InstanceOffset(copy) * world : mesh.InstanceWorld(world, copy);

        private static bool IsSkinnedDraw(RuntimeMesh mesh) => mesh != null && mesh.IsSkinned;

        private struct BatchKey : IEquatable<BatchKey>
        {
            public VertexPositionColorNormalTextureTangentWeights[] Vertices;
            public int[] Indices;
            public int Material;
            public string Technique;
            public bool Mirrored;
            public string AlphaMode;
            public bool DoubleSided;
            public Matrix[] BoneMatrices;

            public bool Equals(BatchKey other)
            {
                return ReferenceEquals(Vertices, other.Vertices) &&
                       ReferenceEquals(Indices, other.Indices) &&
                       ReferenceEquals(BoneMatrices, other.BoneMatrices) &&
                       Material == other.Material &&
                       Mirrored == other.Mirrored &&
                       DoubleSided == other.DoubleSided &&
                       string.Equals(Technique, other.Technique, StringComparison.Ordinal) &&
                       string.Equals(AlphaMode, other.AlphaMode, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is BatchKey other && Equals(other);

            public override int GetHashCode()
            {
                return HashCode.Combine(
                    System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Vertices),
                    System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Indices),
                    Material, Technique, Mirrored, AlphaMode, DoubleSided,
                    BoneMatrices == null
                        ? 0
                        : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(BoneMatrices));
            }
        }

        private sealed class BatchGroup
        {
            public BatchKey Key;
            public string TechniqueName;
            public EffectTechnique InstancedTechnique;
            public GeometryRef? Geometry;
            public readonly List<RuntimeMesh> Members = new List<RuntimeMesh>();
            public readonly List<Matrix> Worlds = new List<Matrix>();
            public bool ExplicitWorld;
        }

        private readonly Dictionary<BatchKey, VertexBuffer> _instanceBuffers =
            new Dictionary<BatchKey, VertexBuffer>();

        private readonly Stack<BatchGroup> _batchPool = new Stack<BatchGroup>();
        private InstanceTransformVertex[] _instanceRows = Array.Empty<InstanceTransformVertex>();

        private BatchGroup NewBatchGroup()
        {
            if (_batchPool.Count == 0) return new BatchGroup();

            BatchGroup group = _batchPool.Pop();
            group.Members.Clear();
            group.Worlds.Clear();
            return group;
        }

        private void ReleaseBatchGroups(List<BatchGroup> groups)
        {
            foreach (BatchGroup group in groups)
            {
                group.Members.Clear();
                group.Worlds.Clear();
                group.Key = default;
                group.TechniqueName = null;
                group.InstancedTechnique = null;
                group.Geometry = null;
                group.ExplicitWorld = false;
                _batchPool.Push(group);
            }
        }

        private List<BatchGroup> BuildBatches(RuntimeModel model, Effect effect, MeshPass pass,
            Func<string, string> techniqueNameMap, Matrix root, IReadOnlyList<RuntimeMesh> meshes,
            bool skipAlphaBlend, string displayTechnique)
        {
            var groups = new List<BatchGroup>();
            var byKey = new Dictionary<BatchKey, BatchGroup>();
            IReadOnlyList<RuntimeMesh> drawn = meshes ?? model.Meshes;

            foreach (RuntimeMesh mesh in drawn)
            {
                if (!IsDrawable(mesh)) continue;
                if (!InPass(mesh, pass)) continue;
                if (skipAlphaBlend && IsAlphaBlend(mesh)) continue;

                string techniqueName = techniqueNameMap?.Invoke(mesh.TechniqueName) ?? mesh.TechniqueName;
                if (!string.IsNullOrEmpty(displayTechnique)) techniqueName = displayTechnique;

                Matrix world = MeshWorld(mesh, root);
                int copies = MeshCopies(mesh);
                GeometryRef? geometry = GetGeometryRef(model, mesh);

                if (mesh.HasMorphTargets && mesh.MorphDirty)
                {
                    mesh.ApplyMorphWeights();
                    if (geometry.HasValue)
                        geometry.Value.Vertices.SetData(mesh.Vertices);
                }

                EffectTechnique instanced = displayTechnique == null &&
                    CanBatch(mesh, techniqueName, effect, geometry)
                    ? effect.Techniques[techniqueName + InstancedSuffix]
                    : null;

                if (instanced == null)
                {
                    var single = NewBatchGroup();
                    single.TechniqueName = techniqueName;
                    for (int copy = 0; copy < copies; copy++)
                    {
                        single.Members.Add(mesh);
                        single.Worlds.Add(CopyWorld(mesh, world, copy));
                    }
                    groups.Add(single);
                    continue;
                }

                var key = new BatchKey
                {
                    Vertices = mesh.Vertices,
                    Indices = mesh.Indices,
                    Material = mesh.MaterialIndex,
                    Technique = techniqueName,
                    Mirrored = world.Determinant() < 0f,
                    AlphaMode = mesh.AlphaMode,
                    DoubleSided = mesh.IsDoubleSided,
                    BoneMatrices = mesh.Bones.Count > 0 ? mesh.BoneMatrices : null
                };

                if (!byKey.TryGetValue(key, out BatchGroup group))
                {
                    group = NewBatchGroup();
                    group.Key = key;
                    group.TechniqueName = techniqueName;
                    group.InstancedTechnique = instanced;
                    group.Geometry = geometry;
                    byKey[key] = group;
                    groups.Add(group);
                }

                for (int copy = 0; copy < copies; copy++)
                {
                    group.Members.Add(mesh);
                    group.Worlds.Add(CopyWorld(mesh, world, copy));
                }
            }

            return groups;
        }

        private List<BatchGroup> BuildPreparedGroups(IReadOnlyList<RuntimeMesh> meshes,
            IReadOnlyList<Matrix> worlds, Func<string, string> techniqueNameMap,
            string displayTechnique)
        {
            var groups = new List<BatchGroup>(meshes.Count);

            for (int i = 0; i < meshes.Count; i++)
            {
                var group = NewBatchGroup();
                group.TechniqueName = displayTechnique ??
                    techniqueNameMap?.Invoke(meshes[i].TechniqueName) ??
                    meshes[i].TechniqueName;
                group.ExplicitWorld = true;
                group.Members.Add(meshes[i]);
                group.Worlds.Add(worlds[i]);
                groups.Add(group);
            }

            return groups;
        }

        private bool CanBatch(RuntimeMesh mesh, string techniqueName, Effect effect, GeometryRef? geometry)
        {
            if (!UseInstancing || !geometry.HasValue) return false;
            if (effect == null || effect.Techniques[techniqueName + InstancedSuffix] == null) return false;
            if (mesh.TransmissionFactor > 0f || mesh.DiffuseTransmissionFactor > 0f) return false;
            if (string.Equals(mesh.AlphaMode, "BLEND", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private void DrawMeshes(GraphicsDevice device, RuntimeModel model, Matrix root,
            MeshPass pass, bool skipAlphaBlend = false, IReadOnlyList<RuntimeMesh> meshes = null,
            IReadOnlyList<Matrix> preparedWorlds = null, Func<string, string> techniqueNameMap = null,
            string displayTechnique = null)
        {
            if (!CanDrawModel(model)) return;
            List<BatchGroup> batches = preparedWorlds != null
                ? BuildPreparedGroups(meshes, preparedWorlds, techniqueNameMap, displayTechnique)
                : BuildBatches(model, _gltfEffect, pass, techniqueNameMap, root, meshes,
                    skipAlphaBlend, displayTechnique);

            int calls = 0;
            int batched = 0;

            foreach (BatchGroup group in batches)
            {
                RuntimeMesh mesh = group.Members[0];
                if (mesh == null || group.Worlds.Count == 0) continue;

                BindGroupMaterial(device, _gltfEffect, model, group, root);

                bool instancedGroup = group.InstancedTechnique != null && group.Members.Count > 1;
                EffectTechnique technique = instancedGroup
                    ? group.InstancedTechnique
                    : _gltfEffect.Techniques[group.TechniqueName];
                if (technique == null) continue;

                _gltfEffect.CurrentTechnique = technique;

                GeometryRef? single = null;
                if (instancedGroup)
                {
                    if (!group.Geometry.HasValue) continue;
                    BindInstancedGroup(device, group);
                }
                else
                {
                    single = GetGeometryRef(model, mesh);
                    if (single.HasValue) BindSingleGeometry(device, single.Value);
                }

                // Bindings go on before Apply: DesktopVK builds the pipeline from the
                // bindings in place at Apply time.
                technique.Passes[0].Apply();

                if (instancedGroup)
                {
                    DrawInstancedGroup(device, group);
                    calls++;
                    batched += group.Members.Count;
                    continue;
                }

                for (int copy = 0; copy < group.Worlds.Count; copy++)
                {
                    if (copy > 0)
                    {
                        _gltfEffect.Parameters["World"]?.SetValue(group.Worlds[copy]);
                        technique.Passes[0].Apply();
                    }

                    if (single.HasValue)
                    {
                        device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0,
                            single.Value.IndexCount / 3);
                    }
                    else
                    {
                        device.DrawUserIndexedPrimitives(
                            PrimitiveType.TriangleList,
                            mesh.Vertices,
                            0,
                            mesh.Vertices.Length,
                            mesh.Indices,
                            0,
                            mesh.Indices.Length / 3,
                            VertexPositionColorNormalTextureTangentWeights.VertexDeclaration);
                    }

                    calls++;
                }
            }

            ReleaseBatchGroups(batches);
            LastDrawCalls += calls;
            LastBatchedMeshes += batched;
        }

        private static void BindSingleGeometry(GraphicsDevice device, GeometryRef geometry)
        {
            device.SetVertexBuffers(new VertexBufferBinding(geometry.Vertices, 0));
            device.Indices = geometry.Indices;
        }

        private void BindInstancedGroup(GraphicsDevice device, BatchGroup group)
        {
            if (!_instanceBuffers.TryGetValue(group.Key, out VertexBuffer buffer) ||
                buffer.IsDisposed || buffer.VertexCount < group.Members.Count)
            {
                buffer?.Dispose();
                buffer = new VertexBuffer(device, InstanceTransformVertex.VertexDeclaration,
                    group.Members.Count, BufferUsage.WriteOnly);
                _instanceBuffers[group.Key] = buffer;
            }

            if (_instanceRows.Length < group.Members.Count)
                _instanceRows = new InstanceTransformVertex[group.Members.Count];

            for (int i = 0; i < group.Members.Count; i++)
                _instanceRows[i] = InstanceTransformVertex.FromMatrix(group.Worlds[i]);

            buffer.SetData(_instanceRows, 0, group.Members.Count);

            device.SetVertexBuffers(
                new VertexBufferBinding(group.Geometry.Value.Vertices, 0),
                new VertexBufferBinding(buffer, 0, 1));
            device.Indices = group.Geometry.Value.Indices;
        }

        private static void DrawInstancedGroup(GraphicsDevice device, BatchGroup group)
        {
            device.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0,
                group.Geometry.Value.IndexCount / 3, group.Members.Count);
        }

        private void BindGroupMaterial(GraphicsDevice device, Effect effect, RuntimeModel model,
            BatchGroup group, Matrix root)
        {
            RuntimeMesh mesh = group.Members[0];
            RuntimeNode node = mesh.MeshNode;

            Matrix world = group.Worlds.Count > 0
                ? group.Worlds[0]
                : IsSkinnedDraw(mesh) ? root : MeshWorld(mesh, root);
            bool mirrored = world.Determinant() < 0f;
            effect.Parameters["World"]?.SetValue(world);

            bool paletteTexture = mesh.UploadBonePalette(device);
            effect.Parameters["UseBonePalette"]?.SetValue(paletteTexture ? 1 : 0);
            if (paletteTexture)
            {
                TextureParameter(effect, "BonePalette")?.SetValue(mesh.BonePaletteTexture);
                effect.Parameters["BonePaletteWidth"]?.SetValue((float)RuntimeMesh.BonePaletteWidth);
                effect.Parameters["BonePaletteInverseHeight"]?.SetValue(1f / mesh.BonePaletteTexture.Height);
            }
            else
            {
                effect.Parameters["Bones"]?.SetValue(mesh.BoneMatrices);
            }

            Texture2D normalTexture = UsableTexture(mesh.NormalTexture);
            Texture2D metalRoughTexture = UsableTexture(mesh.MetallicRoughnessTexture);
            Texture2D emissiveTexture = UsableTexture(mesh.EmissiveTexture);
            Texture2D specularTexture = UsableTexture(mesh.SpecularTexture);
            Texture2D clearcoatTexture = UsableTexture(mesh.ClearcoatTexture);
            Texture2D clearcoatNormalTexture = UsableTexture(mesh.ClearcoatNormalTexture);
            Texture2D sheenColorTexture = UsableTexture(mesh.SheenColorTexture);
            Texture2D iridescenceTexture = UsableTexture(mesh.IridescenceTexture);
            Texture2D anisotropyTexture = UsableTexture(mesh.AnisotropyTexture);
            Texture2D diffuseTransmissionTexture = UsableTexture(mesh.DiffuseTransmissionColorTexture);
            Texture2D transmissionTexture = UsableTexture(mesh.TransmissionTexture);
            Texture2D baseColorTexture = UsableTexture(mesh.BaseColorTexture);
            Texture2D diffuseTexture = baseColorTexture ?? _defaultWhiteTexture;
            TextureParameter(effect, "TextureBaseColor")?.SetValue(diffuseTexture);

            if (normalTexture != null)
                TextureParameter(effect, "TextureNormalMap")?.SetValue(normalTexture);
            if (metalRoughTexture != null)
                TextureParameter(effect, "TextureMetalRoughness")?.SetValue(metalRoughTexture);
            if (emissiveTexture != null)
                TextureParameter(effect, "TextureEmissive")?.SetValue(emissiveTexture);
            if (specularTexture != null)
                TextureParameter(effect, "TextureSpecular")?.SetValue(specularTexture);
            if (clearcoatTexture != null)
                TextureParameter(effect, "TextureClearcoat")?.SetValue(clearcoatTexture);
            if (clearcoatNormalTexture != null)
                TextureParameter(effect, "TextureClearcoatNormal")?.SetValue(clearcoatNormalTexture);
            if (sheenColorTexture != null)
                TextureParameter(effect, "TextureSheenColor")?.SetValue(sheenColorTexture);
            if (iridescenceTexture != null)
                TextureParameter(effect, "TextureIridescence")?.SetValue(iridescenceTexture);

            effect.Parameters["HasNormalMap"]?.SetValue(normalTexture != null ? 1 : 0);
            effect.Parameters["HasMetalRough"]?.SetValue(metalRoughTexture != null ? 1 : 0);
            effect.Parameters["HasEmissive"]?.SetValue(emissiveTexture != null ? 1 : 0);
            effect.Parameters["HasOcclusion"]?.SetValue(metalRoughTexture != null && mesh.HasOcclusion ? 1 : 0);
            effect.Parameters["HasSpecularColor"]?.SetValue(specularTexture != null && mesh.SpecularColorChannel ? 1 : 0);
            effect.Parameters["HasSpecularAlpha"]?.SetValue(specularTexture != null && mesh.SpecularAlphaChannel ? 1 : 0);
            effect.Parameters["HasClearcoat"]?.SetValue(
                mesh.ClearcoatFactor > 0f || clearcoatTexture != null ? 1 : 0);
            effect.Parameters["HasClearcoatTexture"]?.SetValue(clearcoatTexture != null && mesh.ClearcoatFactorChannel ? 1 : 0);
            effect.Parameters["HasClearcoatRoughnessTexture"]?.SetValue(
                clearcoatTexture != null && mesh.ClearcoatRoughnessChannel ? 1 : 0);
            effect.Parameters["HasClearcoatNormalTexture"]?.SetValue(
                clearcoatNormalTexture != null ? 1 : 0);
            effect.Parameters["ClearcoatFactor"]?.SetValue(mesh.ClearcoatFactor);
            effect.Parameters["ClearcoatRoughnessFactor"]?.SetValue(mesh.ClearcoatRoughnessFactor);
            effect.Parameters["ClearcoatUvSet"]?.SetValue(mesh.ClearcoatUvSet);
            effect.Parameters["ClearcoatNormalUvSet"]?.SetValue(mesh.ClearcoatNormalUvSet);
            effect.Parameters["HasSheen"]?.SetValue(
                mesh.SheenColor != Vector3.Zero || sheenColorTexture != null ? 1 : 0);
            effect.Parameters["HasSheenColorTexture"]?.SetValue(sheenColorTexture != null && mesh.SheenColorChannel ? 1 : 0);
            effect.Parameters["HasSheenRoughnessTexture"]?.SetValue(sheenColorTexture != null && mesh.SheenRoughnessChannel ? 1 : 0);
            effect.Parameters["SheenColorFactor"]?.SetValue(mesh.SheenColor);
            effect.Parameters["SheenRoughnessFactor"]?.SetValue(mesh.SheenRoughnessFactor);
            effect.Parameters["SheenUvSet"]?.SetValue(mesh.SheenUvSet);
            effect.Parameters["HasIridescence"]?.SetValue(mesh.IridescenceFactor > 0f ? 1 : 0);
            effect.Parameters["HasIridescenceTexture"]?.SetValue(
                iridescenceTexture != null && mesh.IridescenceTextureRoleColor ? 1 : 0);
            effect.Parameters["HasIridescenceThicknessTexture"]?.SetValue(
                iridescenceTexture != null && mesh.IridescenceTextureRoleThickness ? 1 : 0);
            effect.Parameters["IridescenceFactor"]?.SetValue(mesh.IridescenceFactor);
            effect.Parameters["IridescenceIor"]?.SetValue(mesh.IridescenceIor);
            effect.Parameters["IridescenceThicknessMinimum"]?.SetValue(mesh.IridescenceThicknessMinimum);
            effect.Parameters["IridescenceThicknessMaximum"]?.SetValue(mesh.IridescenceThicknessMaximum);
            effect.Parameters["IridescenceUvSet"]?.SetValue(mesh.IridescenceUvSet);
            effect.Parameters["SpecularUvSet"]?.SetValue(mesh.SpecularUvSet);

            bool transmissive = model.TransmissionEnabled &&
                (mesh.TransmissionFactor > 0f || mesh.DiffuseTransmissionFactor > 0f);
            effect.Parameters["TransmissionFactor"]?.SetValue(transmissive ? mesh.TransmissionFactor : 0f);
            effect.Parameters["TransmissionIor"]?.SetValue(mesh.TransmissionIor);

            Matrix thicknessWorld = node != null ? node.WorldTransform : Matrix.Identity;
            float scaleX = thicknessWorld.Right.Length();
            float scaleY = thicknessWorld.Up.Length();
            float scaleZ = thicknessWorld.Forward.Length();
            float thicknessScale = scaleX > 1e-6f && scaleY > 1e-6f && scaleZ > 1e-6f
                ? MathF.Pow(scaleX * scaleY * scaleZ, 1f / 3f)
                : 1f;

            effect.Parameters["TransmissionThickness"]?.SetValue(mesh.Thickness * thicknessScale);
            effect.Parameters["TransmissionDispersion"]?.SetValue(mesh.Dispersion);

            effect.Parameters["AnisotropyStrength"]?.SetValue(mesh.AnisotropyStrength);
            effect.Parameters["AnisotropyRotation"]?.SetValue(mesh.AnisotropyRotation);
            if (anisotropyTexture != null)
                TextureParameter(effect, "TextureAnisotropy")?.SetValue(anisotropyTexture);
            effect.Parameters["HasAnisotropyTexture"]?.SetValue(anisotropyTexture != null ? 1 : 0);
            effect.Parameters["AnisotropyUvSet"]?.SetValue(mesh.AnisotropyUvSet);

            effect.Parameters["TransmissionAttenuationColor"]?.SetValue(mesh.AttenuationColor);
            effect.Parameters["TransmissionAttenuationDistance"]?.SetValue(mesh.AttenuationDistance);
            effect.Parameters["MultiscatterColor"]?.SetValue(
                transmissive ? mesh.MultiscatterColor : Vector3.Zero);
            effect.Parameters["HasThicknessTexture"]?.SetValue(
                transmissionTexture != null && mesh.HasThicknessChannel ? 1 : 0);

            if (diffuseTransmissionTexture != null)
                TextureParameter(effect, "TextureDiffuseTransmission")?.SetValue(diffuseTransmissionTexture);
            effect.Parameters["DiffuseTransmissionFactor"]?.SetValue(
                transmissive ? mesh.DiffuseTransmissionFactor : 0f);
            effect.Parameters["DiffuseTransmissionColor"]?.SetValue(mesh.DiffuseTransmissionColor);
            effect.Parameters["HasDiffuseTransmissionColorTexture"]?.SetValue(
                transmissive && diffuseTransmissionTexture != null && mesh.DiffuseTransmissionColorChannel ? 1 : 0);
            effect.Parameters["HasDiffuseTransmissionFactorTexture"]?.SetValue(
                transmissive && diffuseTransmissionTexture != null && mesh.DiffuseTransmissionFactorChannel ? 1 : 0);
            effect.Parameters["DiffuseTransmissionUvSet"]?.SetValue(mesh.DiffuseTransmissionUvSet);
            RuntimeMesh.TextureUvTransform.Apply(effect, "DiffuseTransmission", mesh.DiffuseTransmissionUv);

            Texture2D transmissionBackdrop = UsableTexture(model.TransmissionBackdrop);
            if (transmissive && transmissionBackdrop != null)
                TextureParameter(effect, "TransmissionBackdrop")?.SetValue(transmissionBackdrop);

            if (transmissive && transmissionTexture != null)
                TextureParameter(effect, "TextureTransmission")?.SetValue(transmissionTexture);
            effect.Parameters["HasTransmissionTexture"]?.SetValue(
                transmissive && transmissionTexture != null && mesh.HasTransmissionMaskChannel ? 1 : 0);
            effect.Parameters["TransmissionUvSet"]?.SetValue(mesh.TransmissionUvSet);

            effect.Parameters["MaterialColor"]?.SetValue(mesh.BaseColorFactor);
            effect.Parameters["DefaultAoMetalRoughness"]?.SetValue(
                new Vector4(1.0f, mesh.RoughnessFactor, mesh.MetallicFactor, 0f));
            effect.Parameters["DielectricSpecular"]?.SetValue(mesh.DielectricSpecular);
            effect.Parameters["SpecularWeight"]?.SetValue(mesh.SpecularWeight);
            effect.Parameters["EmissiveColor"]?.SetValue(mesh.EmissiveColor);
            effect.Parameters["WrapS"]?.SetValue(mesh.WrapS);
            effect.Parameters["WrapT"]?.SetValue(mesh.WrapT);

            bool alphaBlend = string.Equals(mesh.AlphaMode, "BLEND", StringComparison.OrdinalIgnoreCase);
            bool alphaMask = string.Equals(mesh.AlphaMode, "MASK", StringComparison.OrdinalIgnoreCase);
            effect.Parameters["AlphaCutoff"]?.SetValue(alphaMask ? mesh.AlphaCutoff : -1.0f);

            device.RasterizerState = Wireframe
                ? WireframeRasterizer
                : mesh.IsDoubleSided
                    ? RasterizerState.CullNone
                    : (mirrored ? RasterizerState.CullCounterClockwise : RasterizerState.CullClockwise);

            if (mirrored && !mesh.MirrorLogged)
            {
                mesh.MirrorLogged = true;
                Log.Line($"  Mirrored mesh '{mesh.Name}' (det={world.Determinant():F3}) -> CullCounterClockwise");
            }

            if (alphaBlend)
            {
                device.BlendState = BlendState.NonPremultiplied;
                device.DepthStencilState = DepthStencilState.DepthRead;
            }
            else
            {
                device.BlendState = BlendState.Opaque;
                device.DepthStencilState = DepthStencilState.Default;
            }

            effect.Parameters["BaseColorUvSet"]?.SetValue(mesh.BaseColorUvSet);
            effect.Parameters["NormalUvSet"]?.SetValue(mesh.NormalUvSet);
            effect.Parameters["MetalRoughUvSet"]?.SetValue(mesh.MetalRoughUvSet);
            effect.Parameters["EmissiveUvSet"]?.SetValue(mesh.EmissiveUvSet);

            RuntimeMesh.TextureUvTransform.Apply(effect, "BaseColor", mesh.BaseColorUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "Normal", mesh.NormalUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "MetalRough", mesh.MetalRoughUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "Emissive", mesh.EmissiveUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "Specular", mesh.SpecularUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "Clearcoat", mesh.ClearcoatUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "ClearcoatNormal", mesh.ClearcoatNormalUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "Anisotropy", mesh.AnisotropyUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "Sheen", mesh.SheenUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "Iridescence", mesh.IridescenceUv);
            RuntimeMesh.TextureUvTransform.Apply(effect, "Transmission", mesh.TransmissionUv);
        }

        // ---- transparent sorting and transmission ------------------------------------------

        private struct BlendDraw
        {
            public RuntimeMesh Mesh;
            public Matrix World;
            public int GatherOrder;
            public float Depth;
        }

        private void GatherBlendDraws(RuntimeModel model, Matrix root, MeshPass pass, Matrix view)
        {
            _blendDraws.Clear();
            int order = 0;

            foreach (RuntimeMesh mesh in model.Meshes)
            {
                if (!IsDrawable(mesh)) continue;
                if (!IsAlphaBlend(mesh)) continue;
                if (!InPass(mesh, pass)) continue;

                Matrix world = MeshWorld(mesh, root);
                int copies = MeshCopies(mesh);

                for (int copy = 0; copy < copies; copy++)
                {
                    Matrix copyWorld = CopyWorld(mesh, world, copy);
                    Vector3 centre = Vector3.Transform(mesh.SortCentre(), copyWorld);

                    _blendDraws.Add(new BlendDraw
                    {
                        Mesh = mesh,
                        World = copyWorld,
                        GatherOrder = order++,
                        Depth = Vector3.Transform(centre, view).Z
                    });
                }
            }
        }

        private static int CompareBlendDraws(BlendDraw left, BlendDraw right)
        {
            int depth = left.Depth.CompareTo(right.Depth);
            return depth != 0 ? depth : left.GatherOrder.CompareTo(right.GatherOrder);
        }

        private void DrawBlendQueue(RuntimeModel model, MeshPass pass, bool useTransmission)
        {
            if (_blendDraws.Count == 0) return;

            _blendOrdered.Clear();
            _blendOrdered.AddRange(_blendDraws);
            _blendOrdered.Sort(CompareBlendDraws);

            foreach (BlendDraw item in _blendOrdered)
            {
                _preparedMesh[0] = item.Mesh;
                _preparedWorld[0] = item.World;
                model.TransmissionEnabled = useTransmission;
                model.TransmissionBackdrop = useTransmission ? _transmissionBackdrop : null;

                DrawMeshes(_device, model, Matrix.Identity, pass, false,
                    _preparedMesh, _preparedWorld, null, null);
            }
        }

        private void GatherTransmissionDraws(RuntimeModel model, Matrix root, Matrix view)
        {
            _blendDraws.Clear();
            int order = 0;

            foreach (RuntimeMesh mesh in model.Meshes)
            {
                if (!IsDrawable(mesh)) continue;
                if (!InPass(mesh, MeshPass.Transmissive)) continue;

                Matrix world = MeshWorld(mesh, root);
                int copies = MeshCopies(mesh);

                for (int copy = 0; copy < copies; copy++)
                {
                    Matrix copyWorld = CopyWorld(mesh, world, copy);
                    Vector3 centre = Vector3.Transform(mesh.SortCentre(), copyWorld);

                    _blendDraws.Add(new BlendDraw
                    {
                        Mesh = mesh,
                        World = copyWorld,
                        GatherOrder = order++,
                        Depth = Vector3.Transform(centre, view).Z
                    });
                }
            }
        }

        private void DrawTransmissionLayers(RuntimeModel model, Matrix root, Matrix view,
            bool useTransmission)
        {
            GatherTransmissionDraws(model, root, view);

            _blendOrdered.Clear();
            _blendOrdered.AddRange(_blendDraws);
            _blendOrdered.Sort(CompareBlendDraws);

            foreach (BlendDraw item in _blendOrdered)
            {
                CopySceneToTransmissionBackdrop(_device);

                _device.SetRenderTarget(_sceneTarget);
                _device.Viewport = new Viewport(0, 0, _sceneTarget.Width, _sceneTarget.Height);
                _device.ScissorRectangle = new Rectangle(0, 0, _sceneTarget.Width, _sceneTarget.Height);

                _preparedMesh[0] = item.Mesh;
                _preparedWorld[0] = item.World;
                model.TransmissionEnabled = useTransmission;
                model.TransmissionBackdrop = _transmissionBackdrop;

                DrawMeshes(_device, model, Matrix.Identity, MeshPass.Transmissive, false,
                    _preparedMesh, _preparedWorld, null, null);
            }
        }

        private void EnsureTransmissionBackdrop(GraphicsDevice device, int width, int height)
        {
            if (_transmissionBackdrop == null ||
                _transmissionBackdrop.IsDisposed ||
                _transmissionBackdrop.Width != width ||
                _transmissionBackdrop.Height != height)
            {
                _transmissionBackdrop?.Dispose();
                // No mip chain: a RenderTarget2D created with mipMap: true lost its contents on
                // DX12 as soon as the scene target was bound again, so the glass sampled a black
                // backdrop. With mipMap: false all three backends keep the copy; the shader reads
                // TransmissionBackdropMaxMip = 0 (single level, no roughness blur of the backdrop).
                _transmissionBackdrop = new RenderTarget2D(device, width, height, false,
                    SurfaceFormat.HalfVector4, DepthFormat.None);
            }

            _gltfEffect.Parameters["TransmissionBackdropMaxMip"]?.SetValue(
                (float)Math.Max(0, _transmissionBackdrop.LevelCount - 1));
        }

        private void CopySceneToTransmissionBackdrop(GraphicsDevice device)
        {
            if (_transmissionBackdrop == null) return;

            device.SetRenderTarget(_transmissionBackdrop);
            device.Viewport = new Viewport(0, 0, _transmissionBackdrop.Width, _transmissionBackdrop.Height);
            device.ScissorRectangle = new Rectangle(0, 0, _transmissionBackdrop.Width, _transmissionBackdrop.Height);
            device.Clear(ClearOptions.Target, Color.Black, 1f, 0);

            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            _spriteBatch.Draw(_sceneTarget,
                new Rectangle(0, 0, _transmissionBackdrop.Width, _transmissionBackdrop.Height), Color.White);
            _spriteBatch.End();
        }

        // ---- display pass and bloom --------------------------------------------------------

        private void EnsureSceneTarget(int width, int height)
        {
            if (_sceneTarget != null && !_sceneTarget.IsDisposed &&
                _sceneTarget.Width == width && _sceneTarget.Height == height)
            {
                return;
            }

            _sceneTarget?.Dispose();
            _sceneTarget = new RenderTarget2D(_device, width, height, false,
                SurfaceFormat.HalfVector4, DepthFormat.Depth16, 0, RenderTargetUsage.PreserveContents);
        }

        private void EnsureFrameTarget(int width, int height)
        {
            if (_frameTarget != null && !_frameTarget.IsDisposed &&
                _frameTarget.Width == width && _frameTarget.Height == height)
            {
                return;
            }

            _frameTarget?.Dispose();
            // Keep the frame pixels when the target is bound again, so a host can draw
            // debug lines on top of the finished frame and then read or save it.
            _frameTarget = new RenderTarget2D(_device, width, height, false,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }

        private void EnsureDisplayQuad()
        {
            if (_displayQuad != null) return;

            _displayQuad = new[]
            {
                new VertexPositionTexture(new Vector3(-1f, -1f, 0.5f), new Vector2(0f, 1f)),
                new VertexPositionTexture(new Vector3(1f, -1f, 0.5f), new Vector2(1f, 1f)),
                new VertexPositionTexture(new Vector3(-1f, 1f, 0.5f), new Vector2(0f, 0f)),
                new VertexPositionTexture(new Vector3(1f, 1f, 0.5f), new Vector2(1f, 0f)),
            };
        }

        // DesktopGL compiles ps_3_0 through MojoShader, which names a texture parameter
        // "SamplerName+TextureName" (for example "SceneSampler+SceneTexture"). Try the
        // plain name first, then the combined MojoShader name.
        private static EffectParameter TextureParameter(Effect effect, string name)
        {
            EffectParameter parameter = effect.Parameters[name];
            if (parameter != null) return parameter;

            string suffix = "+" + name;
            foreach (EffectParameter candidate in effect.Parameters)
            {
                if (candidate.Name != null &&
                    candidate.Name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }

            return null;
        }

        private void DrawDisplayPass(int width, int height)
        {
            if (_displayEffect == null) return;

            EnsureDisplayQuad();

            var viewport = new Viewport(0, 0, width, height);
            bool bloom = EnableBloom && BloomStrength > 0f &&
                         _displayEffect.Techniques["DisplayBloom"] != null;

            if (bloom)
                DrawBloomChain(width, height);
            else if (_bloomTargets[0] != null)
                DisposeBloomTargets();

            _device.SetRenderTarget(_frameTarget);
            _device.Viewport = viewport;
            _device.ScissorRectangle = new Rectangle(0, 0, width, height);

            EffectTechnique technique = _displayEffect.Techniques[bloom ? "DisplayBloom" : "Display"];
            if (technique == null)
            {
                if (!_displayMissingLogged)
                {
                    _displayMissingLogged = true;
                    Log.Line("[display] DisplayEffect has no Display technique - frame not presented");
                }

                return;
            }

            _displayEffect.CurrentTechnique = technique;
            TextureParameter(_displayEffect, "SceneTexture")?.SetValue(_sceneTarget);
            _displayEffect.Parameters["ToneCurve"]?.SetValue(ToneCurveDisplay.Curve);

            if (bloom)
            {
                TextureParameter(_displayEffect, "BloomTexture")?.SetValue(_bloomTargets[0]);
                _displayEffect.Parameters["BloomStrength"]?.SetValue(BloomStrength);
            }

            _device.SamplerStates[0] = SamplerState.PointClamp;
            _device.SamplerStates[1] = SamplerState.LinearClamp;
            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;

            foreach (EffectPass pass in technique.Passes)
            {
                pass.Apply();
                _device.DrawUserPrimitives(PrimitiveType.TriangleStrip, _displayQuad, 0, 2);
            }
        }

        private void DrawBloomChain(int width, int height)
        {
            EnsureBloomTargets(width, height);

            _displayEffect.Parameters["BloomThreshold"]?.SetValue(BloomThreshold);

            DrawBloomPass("BloomPrefilter", _sceneTarget, _bloomTargets[0], BlendState.Opaque,
                _sceneTarget.Width, _sceneTarget.Height);

            for (int level = 1; level < BloomLevels; level++)
            {
                DrawBloomPass("BloomDown", _bloomTargets[level - 1], _bloomTargets[level],
                    BlendState.Opaque, _bloomTargets[level - 1].Width, _bloomTargets[level - 1].Height);
            }

            for (int level = BloomLevels - 1; level > 0; level--)
            {
                DrawBloomPass("BloomUp", _bloomTargets[level], _bloomTargets[level - 1],
                    BlendState.Additive, _bloomTargets[level].Width, _bloomTargets[level].Height);
            }
        }

        private void DrawBloomPass(string techniqueName, Texture2D source, RenderTarget2D destination,
            BlendState blend, int sourceWidth, int sourceHeight)
        {
            EffectTechnique technique = _displayEffect.Techniques[techniqueName];
            if (technique == null)
            {
                if (!_bloomMissingLogged)
                {
                    _bloomMissingLogged = true;
                    Log.Line($"[bloom] DisplayEffect has no {techniqueName} technique - bloom off");
                }

                return;
            }

            _device.SetRenderTarget(destination);
            _device.Viewport = new Viewport(0, 0, destination.Width, destination.Height);
            _device.ScissorRectangle = new Rectangle(0, 0, destination.Width, destination.Height);

            _displayEffect.CurrentTechnique = technique;
            TextureParameter(_displayEffect, "SceneTexture")?.SetValue(source);
            _displayEffect.Parameters["BloomTexel"]?.SetValue(
                new Vector2(1f / Math.Max(1, sourceWidth), 1f / Math.Max(1, sourceHeight)));

            _device.BlendState = blend;
            _device.DepthStencilState = DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;
            _device.SamplerStates[0] = SamplerState.LinearClamp;
            _device.SamplerStates[1] = SamplerState.LinearClamp;

            foreach (EffectPass pass in technique.Passes)
            {
                pass.Apply();
                _device.DrawUserPrimitives(PrimitiveType.TriangleStrip, _displayQuad, 0, 2);
            }
        }

        private void EnsureBloomTargets(int width, int height)
        {
            if (_bloomTargets[0] != null && !_bloomTargets[0].IsDisposed &&
                _bloomChainWidth == width && _bloomChainHeight == height)
            {
                return;
            }

            DisposeBloomTargets();
            _bloomChainWidth = width;
            _bloomChainHeight = height;

            int w = width;
            int h = height;
            for (int level = 0; level < BloomLevels; level++)
            {
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
                _bloomTargets[level] = new RenderTarget2D(_device, w, h, false,
                    SurfaceFormat.HalfVector4, DepthFormat.None);
            }
        }

        private void DisposeBloomTargets()
        {
            for (int level = 0; level < BloomLevels; level++)
            {
                _bloomTargets[level]?.Dispose();
                _bloomTargets[level] = null;
            }

            _bloomChainWidth = 0;
            _bloomChainHeight = 0;
        }

        public void ReleaseInstanceBuffers()
        {
            foreach (VertexBuffer buffer in _instanceBuffers.Values)
                buffer?.Dispose();

            _instanceBuffers.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            DisposeBloomTargets();
            _sceneTarget?.Dispose();
            _sceneTarget = null;
            _frameTarget?.Dispose();
            _frameTarget = null;
            _transmissionBackdrop?.Dispose();
            _transmissionBackdrop = null;
            _shadowTarget?.Dispose();
            _shadowTarget = null;
            _groundModel?.ReleaseGpuResources();
            _groundModel = null;
            _groundMesh = null;
            ReleaseInstanceBuffers();
            _defaultWhiteTexture?.Dispose();
            _spriteBatch?.Dispose();
        }
    }
}
