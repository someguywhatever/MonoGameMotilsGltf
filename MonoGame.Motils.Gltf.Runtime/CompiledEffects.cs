using System;
using System.IO;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Framework.Utilities;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Loads the shaders that ship inside this assembly as compiled effect bytes, so a consumer
    // does not need Content.mgcb entries or the MonoGame content pipeline. The bytes are
    // compiled per graphics backend: DesktopVK (Vulkan), DesktopGL (OpenGL) and WindowsDX12
    // (DirectX 12). The active backend comes from MonoGame's PlatformInfo.
    internal static class CompiledEffects
    {
        private const string ResourcePrefix = "MonoGame.Motils.Gltf.Runtime.Content.Compiled.";

        public static Effect CreateModelEffect(GraphicsDevice device) => Create(device, "GltfEffect");

        public static Effect CreateDisplayEffect(GraphicsDevice device) => Create(device, "DisplayEffect");

        private static string BackendFolder()
        {
            GraphicsBackend backend;
            try
            {
                backend = PlatformInfo.GraphicsBackend;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Could not detect the active MonoGame graphics backend.", ex);
            }

            switch (backend)
            {
                case GraphicsBackend.OpenGL: return "DesktopGL";
                case GraphicsBackend.DirectX12: return "WindowsDX12";
                case GraphicsBackend.Vulkan: return "DesktopVK";
                default:
                    throw new NotSupportedException(
                        $"The MonoGame graphics backend '{backend}' has no compiled MonoGame.Motils.Gltf.Runtime effects. " +
                        "Packed backends are DesktopVK (Vulkan), DesktopGL (OpenGL) and WindowsDX12 (DirectX 12).");
            }
        }

        private static Effect Create(GraphicsDevice device, string name)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));

            string folder = BackendFolder();
            string resourceName = ResourcePrefix + folder + "." + name + ".mgfx";
            using (Stream stream = typeof(CompiledEffects).Assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException($"Compiled effect resource '{resourceName}' is missing.");

                byte[] bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);

                try
                {
                    return new Effect(device, bytes);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"Could not create the '{name}' effect from its compiled {folder} bytes.", ex);
                }
            }
        }
    }
}
