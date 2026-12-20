using System;
using System.Globalization;

namespace MonoGame.Motils.Gltf.Core
{
    // One place for the loader's console lines. Nothing is written unless the host sets Sink.
    public static class Log
    {
        // Receives every log line. Null by default so a library does not write to the console on its own.
        public static Action<string> Sink { get; set; }

        public static bool Enabled { get; set; } = true;

        public static void Line() => Write(Environment.NewLine);

        public static void Line(object value) => Write((value?.ToString() ?? string.Empty) + Environment.NewLine);

        public static void Line(string message) => Write((message ?? string.Empty) + Environment.NewLine);

        public static void Line(string format, params object[] args) =>
            Line(string.Format(CultureInfo.InvariantCulture, format, args));

        public static void Write(string text)
        {
            if (!Enabled || Sink == null || string.IsNullOrEmpty(text)) return;

            Sink(text);
        }
    }
}
