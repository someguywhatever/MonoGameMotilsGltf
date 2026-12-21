using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;
using Microsoft.Xna.Framework.Input;

namespace MonoGame.Motils.Gltf.Demo.VulkanDebugging
{
    // Vulkan debugging rig. It starts with the same settings as VulkanMinimalGame: one ShowcaseDemo03
    // actor loaded through DefaultInitialization with basic defaults, bloom on, ground and
    // shadows on, and the first animation playing. Turn settings off one at a time to find
    // which one shows the black and colored squares.
    //
    // Options:
    //   --model <path>         model to draw (default SampleModels/ShowcaseDemo03.glb)
    //   --no-bloom             turn bloom off
    //   --threshold <value>    bloom threshold (default 1.0, same as VulkanMinimalGame)
    //   --strength <value>     bloom strength (default 1.0)
    //   --no-ground            do not draw the default ground
    //   --no-shadows           turn the shadow pass off
    //   --no-transmission      turn glass transmission off
    //   --no-point-lights      turn point lights off
    //   --no-default-light     turn the default key light off
    //   --no-animation         do not play the model animation
    //   --anim-time <seconds>  seek the animation to this time and hold that frame
    //   --lights <n>           show only the first n model lights (default all)
    //   --cycle-lights         change the number of lit lights every frame (0 up to all)
    //   --yaw <degrees>        camera yaw around the actor
    //   --pitch <degrees>      camera pitch around the actor
    //   --distance <value>     camera distance from the actor centre
    //   --screenshot <path>    save a PNG of the last frame and exit
    //   --frames <n>           frames to draw before the screenshot (default 12)
    //   --log <path>           file for the F12 snapshots (default VulkanDebugging.log next to the app)
    //   --replay <log>         at start, apply the last F12 block in this log file like F11
    //   --diagnose             before a screenshot exits, scan the scene and bloom targets for
    //                          NaN and Inf values and write where they first appear
    //
    // Press F12 to write a block to the log: camera angle and position, the exact view and
    // projection matrices, animation name and time, lights, mesh nodes and every render
    // flag. F12 also saves the frame as a PNG in a VulkanDebuggingShots folder next to the log.
    // Press F11 to render again with the last F12 view matrix, projection matrix and eye
    // position. The camera values are restored too, and moving the camera with the mouse
    // leaves the restored matrices.
    public class VulkanDebuggingGame : Game
    {
        private readonly GraphicsDeviceManager _graphics;
        private GltfRuntime _runtime;
        private GltfActor _actor;
        private SpriteFont _cameraFont;
        private SpriteBatch _spriteBatch;
        private readonly List<RuntimeNode> _lightNodes = new List<RuntimeNode>();
        private string _modelPath;
        private string _templatePath;
        private string _screenshotPath;
        private string _snapshotLogPath;
        private string _replayLogPath;
        private bool _diagnose;
        private int _frames = 12;
        private int _renderedFrames;
        private float _bloomThreshold = 1f;
        private float _bloomStrength = 1f;
        private bool _bloom = true;
        private bool _ground = true;
        private bool _shadows = true;
        private bool _transmission = true;
        private bool _pointLights = true;
        private bool _defaultLight = true;
        private bool _animation = true;
        private bool _cycleLights;
        private int _lightCount = -1;
        private int _activeLights;
        private float? _yawDegrees;
        private float? _pitchDegrees;
        private float? _distance;
        private float? _animTime;
        private KeyboardState _previousKeys;
        private bool _hasSnapshotCamera;
        private float _snapshotYaw;
        private float _snapshotPitch;
        private float _snapshotDistance;
        private float _snapshotFieldOfView;
        private Vector3 _snapshotTarget;
        private bool _hasSnapshotMatrices;
        private Matrix _snapshotView = Matrix.Identity;
        private Matrix _snapshotProjection = Matrix.Identity;
        private Vector3 _snapshotEye;
        private bool _useSnapshotMatrices;
        private float _restoredYaw;
        private float _restoredPitch;
        private float _restoredDistance;
        private float _restoredFieldOfView;
        private Vector3 _restoredTarget;

        public VulkanDebuggingGame(string[] args)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (arg == "--model" && i + 1 < args.Length) _modelPath = Path.GetFullPath(args[++i]);
                    else if (arg == "--screenshot" && i + 1 < args.Length) _screenshotPath = Path.GetFullPath(args[++i]);
                    else if (arg == "--frames" && i + 1 < args.Length && int.TryParse(args[++i], out int frames) && frames > 0) _frames = frames;
                    else if (arg == "--threshold" && i + 1 < args.Length && TryParseFloat(args[++i], out float threshold)) _bloomThreshold = threshold;
                    else if (arg == "--strength" && i + 1 < args.Length && TryParseFloat(args[++i], out float strength)) _bloomStrength = strength;
                    else if (arg == "--yaw" && i + 1 < args.Length && TryParseFloat(args[++i], out float yaw)) _yawDegrees = yaw;
                    else if (arg == "--pitch" && i + 1 < args.Length && TryParseFloat(args[++i], out float pitch)) _pitchDegrees = pitch;
                    else if (arg == "--distance" && i + 1 < args.Length && TryParseFloat(args[++i], out float distance)) _distance = distance;
                    else if (arg == "--lights" && i + 1 < args.Length && int.TryParse(args[++i], out int lights) && lights >= 0) _lightCount = lights;
                    else if (arg == "--no-bloom") _bloom = false;
                    else if (arg == "--no-ground") _ground = false;
                    else if (arg == "--no-shadows") _shadows = false;
                    else if (arg == "--no-transmission") _transmission = false;
                    else if (arg == "--no-point-lights") _pointLights = false;
                    else if (arg == "--no-default-light") _defaultLight = false;
                    else if (arg == "--no-animation") _animation = false;
                    else if (arg == "--anim-time" && i + 1 < args.Length && TryParseFloat(args[++i], out float animTime)) _animTime = animTime;
                    else if (arg == "--cycle-lights") _cycleLights = true;
                    else if (arg == "--log" && i + 1 < args.Length) _snapshotLogPath = Path.GetFullPath(args[++i]);
                    else if (arg == "--replay" && i + 1 < args.Length) _replayLogPath = Path.GetFullPath(args[++i]);
                    else if (arg == "--diagnose") _diagnose = true;
                }
            }

            _graphics = new GraphicsDeviceManager(this)
            {
                GraphicsProfile = GraphicsProfile.HiDef,
                PreferredDepthStencilFormat = DepthFormat.Depth16,
                PreferredBackBufferWidth = 1280,
                PreferredBackBufferHeight = 720
            };
            Content.RootDirectory = "Content";
            if (string.IsNullOrEmpty(_snapshotLogPath))
                _snapshotLogPath = Path.Combine(AppContext.BaseDirectory, "VulkanDebugging.log");
            IsMouseVisible = true;
            Window.AllowUserResizing = true;
        }

        private static bool TryParseFloat(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        protected override void LoadContent()
        {
            _cameraFont = Content.Load<SpriteFont>("CameraFont");
            _spriteBatch = new SpriteBatch(GraphicsDevice);

            // Same call and flags as VulkanMinimalGame.
            _runtime = GltfRuntime.DefaultInitialization(GraphicsDevice, Window,
                useBasicDefaults: true, enableMouseInput: true, enableDragDrop: true,
                graphics: _graphics, multiActorView: true);

            // VulkanMinimalGame sets EnableBloom and leaves the other renderer settings alone.
            // These options step the settings down from that starting point.
            GltfRenderer renderer = _runtime.Renderer;
            renderer.EnableBloom = _bloom;
            renderer.BloomThreshold = _bloomThreshold;
            renderer.BloomStrength = _bloomStrength;
            renderer.ShowGround = _ground;
            renderer.EnableShadows = _shadows;
            renderer.EnableTransmission = _transmission;
            renderer.EnablePointLights = _pointLights;
            renderer.EnableDefaultLight = _defaultLight;

            string path = string.IsNullOrEmpty(_modelPath)
                ? Path.Combine(AppContext.BaseDirectory, "SampleModels", "ShowcaseDemo03.glb")
                : _modelPath;
            _templatePath = path;

            // Load adds the actor, fits it to 1.6 units, centers it, and starts its first
            // animation when basic defaults are on. This is the VulkanMinimalGame path.
            _actor = _runtime.Load(path);
            if (_animTime.HasValue)
            {
                _actor.Model.SeekAnimation(_animTime.Value);
                _actor.Model.StopAnimation();
            }
            else if (!_animation) _actor.Model.StopAnimation();

            // Model lights are nodes. Hiding a light node removes that light from the draw.
            _lightNodes.Clear();
            foreach (RuntimeLight light in _actor.Model.Lights)
                if (light.Node != null) _lightNodes.Add(light.Node);
            _activeLights = _lightCount < 0 ? _lightNodes.Count : Math.Min(_lightCount, _lightNodes.Count);
            ApplyLightCount(_activeLights);

            _runtime.FrameCamera();
            if (_yawDegrees.HasValue) _runtime.Camera.Yaw = MathHelper.ToRadians(_yawDegrees.Value);
            if (_pitchDegrees.HasValue) _runtime.Camera.Pitch = MathHelper.ToRadians(_pitchDegrees.Value);
            if (_distance.HasValue) _runtime.Camera.Distance = _distance.Value;

            // Same effect as pressing F11: restore the last F12 block from the given log.
            if (!string.IsNullOrEmpty(_replayLogPath))
            {
                LoadSnapshotCameraFromLog(_replayLogPath);
                RestoreLastSnapshotCamera();
            }

            Window.Title = "MonoGame.Motils.Gltf.Demo.VulkanDebugging - VulkanMinimal settings";
            WriteLog("[options] model=" + Path.GetFileName(path) +
                     " log=" + _snapshotLogPath +
                     " bloom=" + OnOff(_bloom) +
                     " bloomThreshold=" + _bloomThreshold.ToString("G", CultureInfo.InvariantCulture) +
                     " bloomStrength=" + _bloomStrength.ToString("G", CultureInfo.InvariantCulture) +
                     " ground=" + OnOff(_ground) +
                     " shadows=" + OnOff(_shadows) +
                     " transmission=" + OnOff(_transmission) +
                     " pointLights=" + OnOff(_pointLights) +
                     " defaultLight=" + OnOff(_defaultLight) +
                     " animation=" + OnOff(_animation) +
                     " animTime=" + (_animTime.HasValue ? _animTime.Value.ToString("F4", CultureInfo.InvariantCulture) : "play") +
                     " lights=" + _activeLights + "/" + _lightNodes.Count +
                     " cycleLights=" + OnOff(_cycleLights));
        }

        private static string OnOff(bool value) => value ? "on" : "off";

        // Shows only the first count model lights. Zero lights leaves the default key light
        // when EnableDefaultLight is true.
        private void ApplyLightCount(int count)
        {
            for (int i = 0; i < _lightNodes.Count; i++)
                _lightNodes[i].IsVisible = i < count;

            _actor?.Model?.UpdateWorldTransforms();
        }

        protected override void Update(GameTime gameTime)
        {
            KeyboardState keys = Keyboard.GetState();
            if (keys.IsKeyDown(Keys.F12) && _previousKeys.IsKeyUp(Keys.F12))
                LogSnapshot();
            if (keys.IsKeyDown(Keys.F11) && _previousKeys.IsKeyUp(Keys.F11))
                RestoreLastSnapshotCamera();
            _previousKeys = keys;

            _runtime.Update(gameTime); // mouse orbit and wheel zoom
            foreach (GltfActor actor in _runtime.Actors)
                actor.Update(gameTime); // animation clocks
            base.Update(gameTime);
        }

        protected override void Draw(GameTime gameTime)
        {
            // Cycle the number of active lights every frame: 0 up to all lights and back.
            if (_cycleLights && _lightNodes.Count > 0)
            {
                int lights = _renderedFrames % (_lightNodes.Count + 1);
                if (lights != _activeLights)
                {
                    _activeLights = lights;
                    ApplyLightCount(_activeLights);
                }
            }

            // With an F11 restore active, draw with the exact F12 matrices. Moving the camera
            // with the mouse leaves the restore and returns to the default camera path.
            bool useSnapshot = _useSnapshotMatrices;
            if (useSnapshot)
            {
                GltfDefaultCamera camera = _runtime.Camera;
                if (camera.Yaw != _restoredYaw || camera.Pitch != _restoredPitch ||
                    camera.Distance != _restoredDistance ||
                    camera.FieldOfView != _restoredFieldOfView || camera.Target != _restoredTarget)
                {
                    _useSnapshotMatrices = false;
                    useSnapshot = false;
                }
            }

            if (useSnapshot)
            {
                _runtime.Renderer.Draw(_runtime.Actors, _snapshotView, _snapshotProjection,
                    _snapshotEye);
            }
            else
            {
                _runtime.Draw(); // all actors with the default camera
            }
            DrawCameraOverlay();

            _renderedFrames++;
            if (_screenshotPath != null && _renderedFrames >= _frames)
            {
                CaptureScreenshot();
                Exit();
            }

            base.Draw(gameTime);
        }

        // Writes the exact camera orientation and animation time on the screen, so a
        // reproduced artifact can be reported with the values that showed it.
        private void DrawCameraOverlay()
        {
            Viewport viewport = GraphicsDevice.Viewport;
            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            DrawOverlayText(BuildOverlayText(), viewport);
            _spriteBatch.End();
        }

        private string BuildOverlayText()
        {
            GltfDefaultCamera camera = _runtime.Camera;
            RuntimeModel model = _actor?.Model;
            string text =
                "camera yaw " + F(MathHelper.ToDegrees(camera.Yaw)) +
                "  pitch " + F(MathHelper.ToDegrees(camera.Pitch)) +
                "  dist " + F(camera.Distance) + "\n" +
                "eye " + F(camera.Position) + "\n" +
                "target " + F(camera.Target) + "  fov " + F(MathHelper.ToDegrees(camera.FieldOfView)) + "\n";
            if (model != null && model.Animations.Count > 0)
            {
                text += "anim " + model.AnimationName(model.CurrentAnimationIndex) +
                        "  time " + F(model.AnimationTime) +
                        "  playing " + OnOff(model.IsAnimationPlaying) + "\n";
            }
            text += "lights " + _activeLights + "/" + _lightNodes.Count +
                    "  bloom " + OnOff(_runtime.Renderer.EnableBloom) +
                    "  threshold " + F(_runtime.Renderer.BloomThreshold) +
                    "  strength " + F(_runtime.Renderer.BloomStrength) + "\n" +
                    "ground " + OnOff(_runtime.Renderer.ShowGround) +
                    "  shadows " + OnOff(_runtime.Renderer.EnableShadows) +
                    "  transmission " + OnOff(_runtime.Renderer.EnableTransmission);
            return text;
        }

        private void DrawOverlayText(string text, Viewport viewport)
        {
            float scale = viewport.Width >= 1000 ? 1f : 0.8f;
            Vector2 position = new Vector2(10f * scale, 10f * scale);
            _spriteBatch.DrawString(_cameraFont, text, position + new Vector2(scale, scale),
                Color.Black, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            _spriteBatch.DrawString(_cameraFont, text, position,
                Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        // Puts the camera back at the last F12 camera and uses the exact F12 view and
        // projection matrices. If F12 was not pressed in this run, the last F12 block in the
        // log file is used.
        private void RestoreLastSnapshotCamera()
        {
            if (!_hasSnapshotCamera && !_hasSnapshotMatrices) LoadSnapshotCameraFromLog();
            if (!_hasSnapshotCamera && !_hasSnapshotMatrices) return;

            if (_hasSnapshotCamera)
            {
                GltfDefaultCamera camera = _runtime.Camera;
                camera.Yaw = _snapshotYaw;
                camera.Pitch = _snapshotPitch;
                camera.Distance = _snapshotDistance;
                camera.FieldOfView = _snapshotFieldOfView;
                camera.Target = _snapshotTarget;
                _restoredYaw = _snapshotYaw;
                _restoredPitch = _snapshotPitch;
                _restoredDistance = _snapshotDistance;
                _restoredFieldOfView = _snapshotFieldOfView;
                _restoredTarget = _snapshotTarget;
            }

            _useSnapshotMatrices = _hasSnapshotMatrices;
        }

        private void RememberSnapshotCamera()
        {
            GltfDefaultCamera camera = _runtime.Camera;
            _snapshotYaw = camera.Yaw;
            _snapshotPitch = camera.Pitch;
            _snapshotDistance = camera.Distance;
            _snapshotFieldOfView = camera.FieldOfView;
            _snapshotTarget = camera.Target;
            _hasSnapshotCamera = true;
        }

        private void LoadSnapshotCameraFromLog(string path = null)
        {
            try
            {
                path = path ?? _snapshotLogPath;
                if (!File.Exists(path)) return;

                _hasSnapshotCamera = false;
                _hasSnapshotMatrices = false;
                string[] lines = File.ReadAllLines(path);
                int blockStart = -1;
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    if (lines[i].StartsWith("[F12 ", StringComparison.Ordinal))
                    {
                        blockStart = i;
                        break;
                    }
                }
                if (blockStart < 0) return;

                for (int i = blockStart + 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.StartsWith("[F12 ", StringComparison.Ordinal)) break;

                    if (line.StartsWith("  camera ", StringComparison.Ordinal) &&
                        TryParseCameraLine(line, out Vector3 target, out float yaw,
                            out float pitch, out float distance, out float fov))
                    {
                        _snapshotYaw = yaw;
                        _snapshotPitch = pitch;
                        _snapshotDistance = distance;
                        _snapshotFieldOfView = fov;
                        _snapshotTarget = target;
                        _hasSnapshotCamera = true;
                    }
                    else if (line.StartsWith("  eyePosition ", StringComparison.Ordinal) &&
                             TryParseVector3Line(line, out Vector3 eye))
                    {
                        _snapshotEye = eye;
                    }
                    else if (line.StartsWith("  viewMatrix ", StringComparison.Ordinal) &&
                             TryParseMatrixLine(line, out Matrix view))
                    {
                        _snapshotView = view;
                    }
                    else if (line.StartsWith("  projectionMatrix ", StringComparison.Ordinal) &&
                             TryParseMatrixLine(line, out Matrix projection))
                    {
                        _snapshotProjection = projection;
                    }
                }

                if (HasMatrixLines(lines, blockStart))
                    _hasSnapshotMatrices = true;
            }
            catch
            {
                // A missing or unreadable log leaves the camera where it is.
            }
        }

        private static bool HasMatrixLines(string[] lines, int blockStart)
        {
            bool hasView = false, hasProjection = false, hasEye = false;
            for (int i = blockStart + 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.StartsWith("[F12 ", StringComparison.Ordinal)) break;
                if (line.StartsWith("  eyePosition ", StringComparison.Ordinal)) hasEye = true;
                else if (line.StartsWith("  viewMatrix ", StringComparison.Ordinal)) hasView = true;
                else if (line.StartsWith("  projectionMatrix ", StringComparison.Ordinal)) hasProjection = true;
            }
            return hasView && hasProjection && hasEye;
        }

        private static bool TryParseVector3Line(string line, out Vector3 value)
        {
            value = Vector3.Zero;
            string[] tokens = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 4) return false;
            if (!TryParseFloat(tokens[1], out float x) ||
                !TryParseFloat(tokens[2], out float y) ||
                !TryParseFloat(tokens[3], out float z)) return false;
            value = new Vector3(x, y, z);
            return true;
        }

        private static bool TryParseMatrixLine(string line, out Matrix value)
        {
            value = Matrix.Identity;
            string[] tokens = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 17) return false;

            float[] m = new float[16];
            for (int i = 0; i < 16; i++)
                if (!TryParseFloat(tokens[1 + i], out m[i])) return false;

            value = new Matrix(m[0], m[1], m[2], m[3],
                m[4], m[5], m[6], m[7],
                m[8], m[9], m[10], m[11],
                m[12], m[13], m[14], m[15]);
            return true;
        }

        private static bool TryParseCameraLine(string line, out Vector3 target,
            out float yaw, out float pitch, out float distance, out float fov)
        {
            target = Vector3.Zero;
            yaw = 0f;
            pitch = 0f;
            distance = 0f;
            fov = MathHelper.PiOver4;
            bool hasYaw = false, hasPitch = false, hasDistance = false, hasFov = false, hasTarget = false;
            float tx = 0f, ty = 0f, tz = 0f;

            string[] tokens = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i];
                if (token.StartsWith("yaw=", StringComparison.Ordinal))
                    hasYaw = TryParseFloat(token.Substring(4), out yaw);
                else if (token.StartsWith("pitch=", StringComparison.Ordinal))
                    hasPitch = TryParseFloat(token.Substring(6), out pitch);
                else if (token.StartsWith("dist=", StringComparison.Ordinal))
                    hasDistance = TryParseFloat(token.Substring(5), out distance);
                else if (token.StartsWith("fov=", StringComparison.Ordinal))
                    hasFov = TryParseFloat(token.Substring(4), out fov);
                else if (token.StartsWith("target=", StringComparison.Ordinal) && i + 2 < tokens.Length)
                {
                    hasTarget = TryParseFloat(token.Substring(7), out tx) &&
                                TryParseFloat(tokens[i + 1], out ty) &&
                                TryParseFloat(tokens[i + 2], out tz);
                }
            }

            if (!hasYaw || !hasPitch || !hasDistance || !hasFov || !hasTarget) return false;
            yaw = MathHelper.ToRadians(yaw);
            pitch = MathHelper.ToRadians(pitch);
            fov = MathHelper.ToRadians(fov);
            target = new Vector3(tx, ty, tz);
            return true;
        }

        // Writes one fresh block with the camera, animation time, the lights, the mesh
        // nodes and every render flag. Press F12 while the artifact is on screen.
        private void LogSnapshot()
        {
            RememberSnapshotCamera();
            GltfDefaultCamera camera = _runtime.Camera;
            Viewport viewport = GraphicsDevice.Viewport;
            GltfRenderer renderer = _runtime.Renderer;
            RuntimeModel model = _actor?.Model;

            // Matrices used to draw the frame that F12 saves. With an F11 restore active,
            // these are the restored F12 matrices themselves.
            Matrix view = camera.GetView();
            Matrix projection = camera.GetProjection(viewport.AspectRatio);
            Vector3 eye = camera.Position;
            if (_useSnapshotMatrices)
            {
                view = _snapshotView;
                projection = _snapshotProjection;
                eye = _snapshotEye;
            }
            _snapshotView = view;
            _snapshotProjection = projection;
            _snapshotEye = eye;
            _hasSnapshotMatrices = true;

            DateTime now = DateTime.Now;
            string shotPath = SaveSnapshotScreenshot(now);

            var lines = new List<string>
            {
                "[F12 " + now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) +
                "] model=" + Path.GetFileName(_templatePath) +
                " viewport=" + viewport.Width + "x" + viewport.Height,
                "  camera yaw=" + F(MathHelper.ToDegrees(camera.Yaw)) +
                " pitch=" + F(MathHelper.ToDegrees(camera.Pitch)) +
                " dist=" + F(camera.Distance) +
                " fov=" + F(MathHelper.ToDegrees(camera.FieldOfView)) +
                " eye=" + F(camera.Position) + " target=" + F(camera.Target),
                "  eyePosition " + R(eye),
                "  viewMatrix " + R(view),
                "  projectionMatrix " + R(projection),
                "  screenshot " + shotPath,
                "  render bloom=" + OnOff(renderer.EnableBloom) +
                " threshold=" + F(renderer.BloomThreshold) +
                " strength=" + F(renderer.BloomStrength) +
                " ground=" + OnOff(renderer.ShowGround) +
                " shadows=" + OnOff(renderer.EnableShadows) +
                " transmission=" + OnOff(renderer.EnableTransmission) +
                " pointLights=" + OnOff(renderer.EnablePointLights) +
                " defaultLight=" + OnOff(renderer.EnableDefaultLight),
                "  test lights=" + _activeLights + "/" + _lightNodes.Count +
                " cycleLights=" + OnOff(_cycleLights) +
                " frames=" + _renderedFrames
            };

            if (_actor != null)
            {
                lines.Add("  actor pos=" + F(_actor.World.Translation));
            }

            if (model != null)
            {
                string anim = "  animation index=" + model.CurrentAnimationIndex +
                              " name=" + model.AnimationName(model.CurrentAnimationIndex) +
                              " time=" + F(model.AnimationTime) +
                              " seconds=" + model.AnimationTime.ToString("F4", CultureInfo.InvariantCulture) +
                              " playing=" + OnOff(model.IsAnimationPlaying) +
                              " speed=" + F(model.AnimationSpeed);
                lines.Add(anim);
                lines.Add("  model meshes=" + model.Meshes.Count + " lights=" + model.Lights.Count +
                          " animations=" + model.Animations.Count);

                for (int i = 0; i < model.Lights.Count; i++)
                {
                    RuntimeLight light = model.Lights[i];
                    lines.Add("  light " + i + " name=" + light.Name +
                              " type=" + light.Type +
                              " pos=" + F(light.WorldPosition) +
                              " intensity=" + F(light.Intensity) +
                              " range=" + F(light.Range) +
                              " color=" + F(light.Color) +
                              " nodeVisible=" + OnOff(light.Node == null || light.Node.IsEffectivelyVisible) +
                              " active=" + OnOff(i < _activeLights));
                }

                for (int i = 0; i < model.Nodes.Count; i++)
                {
                    RuntimeNode node = model.Nodes[i];
                    if (!node.HasMesh) continue;
                    lines.Add("  meshNode " + i + " name=" + node.Name +
                              " mesh=" + node.MeshIndex +
                              " pos=" + F(node.WorldTransform.Translation));
                }
            }

            try
            {
                string folder = Path.GetDirectoryName(_snapshotLogPath);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                File.AppendAllText(_snapshotLogPath, string.Join(Environment.NewLine, lines) + Environment.NewLine);
            }
            catch
            {
                // Logging must never stop the test frame.
            }
        }

        // Saves the current renderer frame next to the log in a VulkanDebuggingShots folder.
        private string SaveSnapshotScreenshot(DateTime now)
        {
            try
            {
                RenderTarget2D frame = _runtime?.Renderer?.FrameTarget;
                if (frame == null) return "(no frame)";

                string folder = Path.GetDirectoryName(_snapshotLogPath);
                folder = string.IsNullOrEmpty(folder)
                    ? "VulkanDebuggingShots"
                    : Path.Combine(folder, "VulkanDebuggingShots");
                Directory.CreateDirectory(folder);

                string path = Path.Combine(folder,
                    "f12_" + now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) + ".png");
                using (var stream = File.Create(path))
                    frame.SaveAsPng(stream, frame.Width, frame.Height);
                return path;
            }
            catch (Exception ex)
            {
                return "(failed: " + ex.Message + ")";
            }
        }

        private static string F(float value) => value.ToString("F3", CultureInfo.InvariantCulture);

        private static string F(Vector3 value) => F(value.X) + " " + F(value.Y) + " " + F(value.Z);

        // Round-trip float text for the matrix and eye lines.
        private static string R(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static string R(Vector3 value) => R(value.X) + " " + R(value.Y) + " " + R(value.Z);

        private static string R(Matrix m) =>
            R(m.M11) + " " + R(m.M12) + " " + R(m.M13) + " " + R(m.M14) + " " +
            R(m.M21) + " " + R(m.M22) + " " + R(m.M23) + " " + R(m.M24) + " " +
            R(m.M31) + " " + R(m.M32) + " " + R(m.M33) + " " + R(m.M34) + " " +
            R(m.M41) + " " + R(m.M42) + " " + R(m.M43) + " " + R(m.M44);

        private void CaptureScreenshot()
        {
            LogSnapshot();
            try
            {
                string folder = Path.GetDirectoryName(_screenshotPath);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

                // The screenshot is the renderer frame only. The camera text is drawn on the
                // screen and its values are written to the log line below.
                RenderTarget2D frame = _runtime.Renderer.FrameTarget;
                using (var stream = File.Create(_screenshotPath))
                    frame.SaveAsPng(stream, frame.Width, frame.Height);

                if (_diagnose) WriteDiagnostics();

                WriteLog($"[screenshot] {_screenshotPath} ({frame.Width}x{frame.Height}) " +
                         $"yaw={_runtime.Camera.Yaw.ToString("F3", CultureInfo.InvariantCulture)} " +
                         $"pitch={_runtime.Camera.Pitch.ToString("F3", CultureInfo.InvariantCulture)} " +
                         $"distance={_runtime.Camera.Distance.ToString("F3", CultureInfo.InvariantCulture)} " +
                         $"eye={F(_runtime.Camera.Position)} " +
                         $"lights={_activeLights} " +
                         $"animTime={(modelTime())}");
            }
            catch (Exception ex)
            {
                WriteLog($"[screenshot] failed: {ex.Message}");
            }
        }

        // Reads the scene target and the four bloom targets and reports NaN, Inf and the
        // brightest texels. A bad bloom texel is mapped back to the scene pixels it came from.
        private void WriteDiagnostics()
        {
            WriteLog("[diag] frame " + _renderedFrames + " bloom=" + OnOff(_runtime.Renderer.EnableBloom) +
                     " viewport=" + GraphicsDevice.Viewport.Width + "x" + GraphicsDevice.Viewport.Height);

            RenderTarget2D sceneTarget = _runtime.Renderer.SceneTarget;
            if (sceneTarget == null)
            {
                WriteLog("[diag] scene target is null");
                return;
            }

            Vector4[] scene = ReadTarget(sceneTarget, "scene", out string error);
            if (scene == null)
            {
                WriteLog("[diag] could not read scene target: " + error);
                return;
            }
            WriteLog("[diag] " + DescribeTarget("scene", sceneTarget.Width, sceneTarget.Height, scene));
            WriteLog("[diag] " + DescribeTop("scene", sceneTarget.Width, sceneTarget.Height, scene, 8));
            WriteLog("[diag] " + DescribeFrameTarget());

            RenderTarget2D[] bloomTargets = null;
            try
            {
                FieldInfo field = typeof(GltfRenderer).GetField("_bloomTargets",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                bloomTargets = field?.GetValue(_runtime.Renderer) as RenderTarget2D[];
            }
            catch (Exception ex)
            {
                WriteLog("[diag] could not reach bloom targets: " + ex.Message);
            }

            if (bloomTargets == null)
            {
                WriteLog("[diag] bloom targets are null");
                return;
            }

            Vector4[][] levels = new Vector4[bloomTargets.Length][];
            for (int level = 0; level < bloomTargets.Length; level++)
            {
                RenderTarget2D target = bloomTargets[level];
                if (target == null)
                {
                    WriteLog("[diag] bloom[" + level + "] is null");
                    continue;
                }

                levels[level] = ReadTarget(target, "bloom[" + level + "]", out error);
                if (levels[level] == null)
                {
                    WriteLog("[diag] bloom[" + level + "] " + target.Width + "x" + target.Height +
                             " could not read: " + error);
                    continue;
                }

                WriteLog("[diag] " + DescribeTarget("bloom[" + level + "]", target.Width, target.Height,
                    levels[level]));
                WriteLog("[diag] " + DescribeTop("bloom[" + level + "]", target.Width, target.Height,
                    levels[level], 4));
            }

            // Compare the display pass inputs with the saved frame at the first black block.
            WriteLog("[diag] " + DescribeBlackBlock(scene, sceneTarget.Width, sceneTarget.Height,
                levels.Length > 0 ? levels[0] : null,
                levels.Length > 0 && bloomTargets[0] != null ? bloomTargets[0].Width : 0,
                levels.Length > 0 && bloomTargets[0] != null ? bloomTargets[0].Height : 0));

            WriteLog("[diag] " + TraceGroundShading(444, 532, scene));

            // Map bad bloom texels back to the scene pixels that feed them. Level 0 is half
            // the scene size, level 1 is a quarter, and so on.
            for (int level = 0; level < levels.Length; level++)
            {
                if (levels[level] == null) continue;
                List<(int X, int Y, Vector4 Value)> bad = FindBad(levels[level], bloomTargets[level].Width);
                if (bad.Count == 0) continue;

                int scale = 1 << (level + 1);
                WriteLog("[diag] bloom[" + level + "] bad texel count=" + bad.Count +
                         " scene pixels per texel=" + scale + "x" + scale);
                for (int i = 0; i < bad.Count && i < 12; i++)
                {
                    int x0 = bad[i].X * scale;
                    int y0 = bad[i].Y * scale;
                    WriteLog("[diag]   bloom[" + level + "] texel (" + bad[i].X + "," + bad[i].Y +
                             ") value=" + V(bad[i].Value) +
                             " <- scene pixels (" + x0 + "," + y0 + ")..(" +
                             Math.Min(sceneTarget.Width - 1, x0 + scale - 1) + "," +
                             Math.Min(sceneTarget.Height - 1, y0 + scale - 1) + ")");
                    WriteLog("[diag]     " + DescribeSceneRegion(scene, sceneTarget.Width, sceneTarget.Height,
                        x0, y0, x0 + scale, y0 + scale));
                }
            }
        }

        private static Vector4[] ReadTarget(RenderTarget2D target, string name, out string error)
        {
            error = null;
            try
            {
                var raw = new HalfVector4[target.Width * target.Height];
                target.GetData(raw);
                // MonoGame's HalfVector4.ToVector4 turns half NaN and Inf into large finite
                // numbers. Reinterpret the packed 64 bits and decode the four half values
                // with the standard rules, so NaN and Inf stay NaN and Inf here.
                Span<ulong> packed = MemoryMarshal.Cast<HalfVector4, ulong>(raw);
                var result = new Vector4[raw.Length];
                for (int i = 0; i < raw.Length; i++)
                {
                    ulong p = packed[i];
                    result[i] = new Vector4(
                        DecodeHalf((ushort)(p & 0xFFFF)),
                        DecodeHalf((ushort)((p >> 16) & 0xFFFF)),
                        DecodeHalf((ushort)((p >> 32) & 0xFFFF)),
                        DecodeHalf((ushort)((p >> 48) & 0xFFFF)));
                }
                return result;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        private static float DecodeHalf(ushort bits)
        {
            int sign = (bits >> 15) & 1;
            int exponent = (bits >> 10) & 0x1F;
            int mantissa = bits & 0x3FF;
            if (exponent == 0)
            {
                if (mantissa == 0) return sign == 0 ? 0f : -0f;
                float subnormal = mantissa * (1f / 16777216f);
                return sign == 0 ? subnormal : -subnormal;
            }
            if (exponent == 31)
            {
                if (mantissa != 0) return float.NaN;
                return sign == 0 ? float.PositiveInfinity : float.NegativeInfinity;
            }
            float value = (1f + mantissa / 1024f) * MathF.Pow(2f, exponent - 15);
            return sign == 0 ? value : -value;
        }

        private static bool IsBad(Vector4 v) =>
            float.IsNaN(v.X) || float.IsNaN(v.Y) || float.IsNaN(v.Z) || float.IsNaN(v.W) ||
            float.IsInfinity(v.X) || float.IsInfinity(v.Y) || float.IsInfinity(v.Z) || float.IsInfinity(v.W) ||
            v.X < -1000f || v.Y < -1000f || v.Z < -1000f || v.X > 1000f || v.Y > 1000f || v.Z > 1000f;

        private static List<(int X, int Y, Vector4 Value)> FindBad(Vector4[] pixels, int width)
        {
            var bad = new List<(int X, int Y, Vector4 Value)>();
            for (int i = 0; i < pixels.Length; i++)
            {
                Vector4 v = pixels[i];
                if (IsBad(v)) bad.Add((i % width, i / width, v));
            }
            return bad;
        }

        private static string DescribeTarget(string name, int width, int height, Vector4[] pixels)
        {
            int nan = 0, posInf = 0, negInf = 0, bigNeg = 0;
            int firstNan = -1, firstPosInf = -1, firstNegInf = -1, firstBigNeg = -1;
            float maxFinite = float.NegativeInfinity;
            float minFinite = float.PositiveInfinity;
            int maxIndex = -1, minIndex = -1;
            for (int i = 0; i < pixels.Length; i++)
            {
                Vector4 v = pixels[i];
                bool anyNan = float.IsNaN(v.X) || float.IsNaN(v.Y) || float.IsNaN(v.Z) || float.IsNaN(v.W);
                bool anyPos = float.IsPositiveInfinity(v.X) || float.IsPositiveInfinity(v.Y) ||
                              float.IsPositiveInfinity(v.Z) || float.IsPositiveInfinity(v.W);
                bool anyNeg = float.IsNegativeInfinity(v.X) || float.IsNegativeInfinity(v.Y) ||
                              float.IsNegativeInfinity(v.Z) || float.IsNegativeInfinity(v.W);
                if (anyNan) { nan++; if (firstNan < 0) firstNan = i; }
                else if (anyPos) { posInf++; if (firstPosInf < 0) firstPosInf = i; }
                else if (anyNeg) { negInf++; if (firstNegInf < 0) firstNegInf = i; }
                else
                {
                    float m = Math.Max(v.X, Math.Max(v.Y, Math.Max(v.Z, v.W)));
                    float lo = Math.Min(v.X, Math.Min(v.Y, Math.Min(v.Z, v.W)));
                    if (m > maxFinite) { maxFinite = m; maxIndex = i; }
                    if (lo < minFinite) { minFinite = lo; minIndex = i; }
                    if (lo < -1000f) { bigNeg++; if (firstBigNeg < 0) firstBigNeg = i; }
                }
            }

            return name + " " + width + "x" + height +
                   " nan=" + nan + First(firstNan, width) +
                   " posInf=" + posInf + First(firstPosInf, width) +
                   " negInf=" + negInf + First(firstNegInf, width) +
                   " bigNeg=" + bigNeg + First(firstBigNeg, width) +
                   " maxFinite=" + F4(maxFinite) + (maxIndex >= 0 ? " at (" + (maxIndex % width) + "," + (maxIndex / width) + ")" : "") +
                   " minFinite=" + F4(minFinite) + (minIndex >= 0 ? " at (" + (minIndex % width) + "," + (minIndex / width) + ")" : "");
        }

        private static string First(int index, int width) =>
            index < 0 ? "" : " first=(" + (index % width) + "," + (index / width) + ")";

        private static string DescribeTop(string name, int width, int height, Vector4[] pixels, int count)
        {
            var top = new List<(int Index, float Value)>();
            for (int i = 0; i < pixels.Length; i++)
            {
                Vector4 v = pixels[i];
                float m = Math.Max(v.X, Math.Max(v.Y, Math.Max(v.Z, v.W)));
                if (float.IsNaN(m) || float.IsInfinity(m)) continue;
                if (top.Count < count) { top.Add((i, m)); top.Sort((a, b) => b.Value.CompareTo(a.Value)); }
                else if (m > top[top.Count - 1].Value) { top[top.Count - 1] = (i, m); top.Sort((a, b) => b.Value.CompareTo(a.Value)); }
            }

            string text = name + " top:";
            foreach (var item in top)
            {
                Vector4 v = pixels[item.Index];
                text += " (" + (item.Index % width) + "," + (item.Index / width) + ")=" + V(v);
            }
            return text;
        }

        private string DescribeFrameTarget()
        {
            try
            {
                RenderTarget2D frame = _runtime.Renderer.FrameTarget;
                var data = new Color[frame.Width * frame.Height];
                frame.GetData(data);
                int black = 0;
                int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                for (int y = 150; y < frame.Height; y++)
                {
                    for (int x = 0; x < frame.Width; x++)
                    {
                        Color c = data[y * frame.Width + x];
                        if (c.R > 2 || c.G > 2 || c.B > 2) continue;
                        black++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }

                return "frame " + frame.Width + "x" + frame.Height + " black=" + black +
                       (black > 0 ? " box=(" + minX + "," + minY + ")-(" + maxX + "," + maxY + ")" : "");
            }
            catch (Exception ex)
            {
                return "frame read failed: " + ex.Message;
            }
        }

        private string DescribeBlackBlock(Vector4[] scene, int sceneWidth, int sceneHeight,
            Vector4[] bloom0, int bloomWidth, int bloomHeight)
        {
            try
            {
                RenderTarget2D frame = _runtime.Renderer.FrameTarget;
                var data = new Color[frame.Width * frame.Height];
                frame.GetData(data);
                int cx = -1, cy = -1;
                for (int y = 150; y < frame.Height && cx < 0; y++)
                {
                    for (int x = 0; x < frame.Width; x++)
                    {
                        Color c = data[y * frame.Width + x];
                        if (c.R <= 2 && c.G <= 2 && c.B <= 2) { cx = x; cy = y; break; }
                    }
                }
                if (cx < 0) return "black block: none in frame target";

                Vector4 s = scene[cy * sceneWidth + cx];
                string text = "black block starts (" + cx + "," + cy + ") frame=" +
                              data[cy * frame.Width + cx].ToString() + " scene=" + V(s);
                if (bloom0 != null && bloomWidth > 0 && bloomHeight > 0)
                {
                    Vector4 b = SampleLinear(bloom0, bloomWidth, bloomHeight,
                        (cx + 0.5f) / frame.Width, (cy + 0.5f) / frame.Height);
                    text += " bloom0Sample=" + V(b) + " shown (pre-curve) radiance+halo=" + V(s + b);
                }
                return text;
            }
            catch (Exception ex)
            {
                return "black block read failed: " + ex.Message;
            }
        }

        private static Vector4 SampleLinear(Vector4[] pixels, int width, int height, float u, float v)
        {
            float fx = u * width - 0.5f;
            float fy = v * height - 0.5f;
            int x0 = (int)MathF.Floor(fx);
            int y0 = (int)MathF.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            Vector4 c00 = Pixel(pixels, width, height, x0, y0);
            Vector4 c10 = Pixel(pixels, width, height, x0 + 1, y0);
            Vector4 c01 = Pixel(pixels, width, height, x0, y0 + 1);
            Vector4 c11 = Pixel(pixels, width, height, x0 + 1, y0 + 1);
            return Vector4.Lerp(Vector4.Lerp(c00, c10, tx), Vector4.Lerp(c01, c11, tx), ty);
        }

        private static Vector4 Pixel(Vector4[] pixels, int width, int height, int x, int y)
        {
            x = Math.Clamp(x, 0, width - 1);
            y = Math.Clamp(y, 0, height - 1);
            return pixels[y * width + x];
        }

        private string TraceGroundShading(int pixelX, int pixelY, Vector4[] scene)
        {
            try
            {
                GltfRenderer renderer = _runtime.Renderer;
                FieldInfo boundsField = typeof(GltfRenderer).GetField("_sceneBounds",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                if (boundsField == null) return "trace: no _sceneBounds";
                BoundingBox bounds = (BoundingBox)boundsField.GetValue(renderer);
                Vector3 extent = bounds.Max - bounds.Min;
                float radius = MathF.Max(extent.Length() * 0.5f, 1e-4f);
                float groundY = renderer.GroundHeight ?? (bounds.Min.Y - radius * 0.002f);

                Matrix view = _useSnapshotMatrices ? _snapshotView : _runtime.Camera.GetView();
                Matrix projection = _useSnapshotMatrices ? _snapshotProjection :
                    _runtime.Camera.GetProjection(GraphicsDevice.Viewport.AspectRatio);
                Vector3 eye = _useSnapshotMatrices ? _snapshotEye : _runtime.Camera.Position;
                Matrix inv = Matrix.Invert(view * projection);
                Viewport viewport = GraphicsDevice.Viewport;
                float ndcX = ((pixelX + 0.5f) / viewport.Width) * 2f - 1f;
                float ndcY = 1f - ((pixelY + 0.5f) / viewport.Height) * 2f;
                Vector4 far4 = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), inv);
                Vector3 far = new Vector3(far4.X, far4.Y, far4.Z) / far4.W;
                Vector3 dir = Vector3.Normalize(far - eye);
                float t = (groundY - eye.Y) / dir.Y;
                Vector3 P = eye + dir * t;

                string text = "trace bounds min=" + F(bounds.Min) + " max=" + F(bounds.Max) +
                              " groundY=" + F4(groundY) + " pixel=(" + pixelX + "," + pixelY +
                              ") P=" + F(P) + " scene=" + V(scene[pixelY * viewport.Width + pixelX]) +
                              " pixelC=" + V(scene[(pixelY * viewport.Width) + pixelX + 1]) +
                              " pixelL=" + V(scene[pixelY * viewport.Width + pixelX - 1]) +
                              " pixelU=" + V(scene[(pixelY - 1) * viewport.Width + pixelX]) +
                              " pixelD=" + V(scene[(pixelY + 1) * viewport.Width + pixelX]);

                Vector3 viewDir = Vector3.Normalize(eye - P);
                Vector3 N = Vector3.UnitY;
                float roughness = renderer.GroundRoughness * 0.98f + 0.01f;
                float metalness = 0f * 0.96f + 0.02f;
                float NdotV = Math.Max(Vector3.Dot(N, viewDir), 0f);
                text += " rough=" + F4(roughness) + " metal=" + F4(metalness) + " V=" + F(viewDir) +
                        " NdotV=" + F4(NdotV);

                float placeScale = 1f;
                if (_actor != null)
                {
                    Vector3 sx = new Vector3(_actor.World.M11, _actor.World.M12, _actor.World.M13);
                    placeScale = MathF.Max(sx.Length(), 1e-6f);
                }

                int index = 0;
                foreach (RuntimeLight light in _actor.Model.Lights)
                {
                    if (light.Node != null && !light.Node.IsEffectivelyVisible) continue;
                    if (light.Type == RuntimeLightType.Point && !renderer.EnablePointLights) { index++; continue; }
                    Vector3 pos = light.WorldPositionIn(_actor.World);
                    Vector3 radiance = light.Color * light.Intensity;
                    if (light.Type == RuntimeLightType.Point)
                    {
                        Vector3 toLight = pos - P;
                        float dist2 = Math.Max(Vector3.Dot(toLight, toLight), 1e-8f);
                        Vector3 L = toLight / MathF.Sqrt(dist2);
                        float attenuation = 1f / dist2;
                        float range = light.Range > 0f ? light.Range * placeScale : 0f;
                        if (range > 0f)
                        {
                            float normalized = MathF.Sqrt(dist2) / range;
                            float n2 = normalized * normalized;
                            float fourth = n2 * n2;
                            float window = Math.Clamp(1f - fourth, 0f, 1f);
                            attenuation *= window * window;
                        }
                        Vector3 H = L + viewDir;
                        float hLen = H.Length();
                        Vector3 Hn = Vector3.Normalize(H);
                        float nDotH = Math.Max(Vector3.Dot(N, Hn), 0f);
                        float nDotLraw = Vector3.Dot(N, L);
                        float nDotL = Math.Max(0.0001f, nDotLraw);
                        float a = roughness * roughness;
                        float a2 = a * a;
                        float denom = nDotH * nDotH * (a2 - 1f) + 1f;
                        float NDF = a2 / (MathF.PI * denom * denom);
                        float vDotH = Math.Max(Vector3.Dot(Hn, viewDir), 0f);
                        float fresnel = MathF.Pow(1f - vDotH, 5f);
                        text += " | light" + index + " " + light.Name + " pos=" + F(pos) +
                                " range=" + F4(range) + " L=" + F(L) + " d2=" + F4(dist2) +
                                " atten=" + F4(attenuation) + " rad=" + F(radiance * attenuation) +
                                " Hlen=" + F4(hLen) + " H=" + F(Hn) + " NdotL=" + F4(nDotLraw) +
                                " NdotH=" + F4(nDotH) + " NDF=" + F4(NDF) + " vDotH=" + F4(vDotH) +
                                " fresnel=" + F4(fresnel);
                    }
                    index++;
                }
                return text;
            }
            catch (Exception ex)
            {
                return "trace failed: " + ex.Message;
            }
        }

        private static string DescribeSceneRegion(Vector4[] scene, int width, int height, int x0, int y0, int x1, int y1)
        {
            int bad = 0;
            float minFinite = float.PositiveInfinity;
            float maxFinite = float.NegativeInfinity;
            int maxX = -1, maxY = -1;
            Vector4 maxValue = Vector4.Zero;
            int firstBadX = -1, firstBadY = -1;
            Vector4 firstBadValue = Vector4.Zero;
            for (int y = Math.Max(0, y0); y < Math.Min(height, y1); y++)
            {
                for (int x = Math.Max(0, x0); x < Math.Min(width, x1); x++)
                {
                    Vector4 v = scene[y * width + x];
                    if (IsBad(v))
                    {
                        bad++;
                        if (firstBadX < 0) { firstBadX = x; firstBadY = y; firstBadValue = v; }
                    }
                    float lo = Math.Min(v.X, Math.Min(v.Y, Math.Min(v.Z, v.W)));
                    if (lo < minFinite) minFinite = lo;
                    float m = Math.Max(v.X, Math.Max(v.Y, Math.Max(v.Z, v.W)));
                    if (m > maxFinite) { maxFinite = m; maxX = x; maxY = y; maxValue = v; }
                }
            }

            return "region bad=" + bad + (firstBadX >= 0 ? " firstBad=(" + firstBadX + "," + firstBadY + ")=" + V(firstBadValue) : "") +
                   " minFinite=" + F4(minFinite) +
                   " maxFinite=" + F4(maxFinite) +
                   (maxX >= 0 ? " at (" + maxX + "," + maxY + ")=" + V(maxValue) : "");
        }

        private static string F4(float value) => value.ToString("G6", CultureInfo.InvariantCulture);

        private static string V(Vector4 value) =>
            "(" + F4(value.X) + "," + F4(value.Y) + "," + F4(value.Z) + "," + F4(value.W) + ")";

        private string modelTime() =>
            _actor?.Model != null ? _actor.Model.AnimationTime.ToString("F4", CultureInfo.InvariantCulture) : "0";

        private void WriteLog(string line)
        {
            if (_screenshotPath == null) return;

            try
            {
                File.AppendAllText(_screenshotPath + ".log", line + Environment.NewLine);
            }
            catch
            {
                // Logging must never stop the test frame.
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _lightNodes.Clear();
                _actor = null;
                _spriteBatch?.Dispose();
                _spriteBatch = null;
                _cameraFont = null;
                _runtime?.Dispose();
                _runtime = null;
            }

            base.Dispose(disposing);
        }
    }
}
