using System;
using System.Collections.Generic;

namespace MonoGame.Motils.Gltf.Tests
{
    internal sealed class AssertFailed : Exception
    {
        public AssertFailed(string message) : base(message) { }
    }

    internal static class Assert
    {
        public static void True(bool condition, string message)
        {
            if (!condition) throw new AssertFailed(message);
        }

        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new AssertFailed($"{message}: expected {expected}, got {actual}");
        }

        public static void Close(float expected, float actual, float tolerance, string message)
        {
            if (Math.Abs(expected - actual) > tolerance)
                throw new AssertFailed($"{message}: expected {expected}, got {actual}");
        }

        public static void NotNull(object value, string message)
        {
            if (value == null) throw new AssertFailed(message);
        }
    }

    // Tiny test runner. No test package: the project has zero NuGet dependencies.
    internal static class Harness
    {
        public static int PassCount;
        public static int FailCount;
        public static int GapCount;

        public static void Run(string name, Action body)
        {
            try
            {
                body();
                PassCount++;
                Console.WriteLine($"PASS  {name}");
            }
            catch (AssertFailed ex)
            {
                FailCount++;
                Console.WriteLine($"FAIL  {name}: {ex.Message}");
            }
            catch (Exception ex)
            {
                FailCount++;
                Console.WriteLine($"FAIL  {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // A known gap records behaviour the redesign must add but the current code lacks.
        // It does not fail the run. When its assertion starts to pass, it prints FIXED so
        // the test can be moved into Run in the phase that fixed it.
        public static void KnownGap(string name, Action body)
        {
            try
            {
                body();
                Console.WriteLine($"FIXED {name}  (known gap now passes - move it into Run)");
            }
            catch (AssertFailed ex)
            {
                GapCount++;
                Console.WriteLine($"GAP   {name}: {ex.Message}");
            }
            catch (Exception ex)
            {
                GapCount++;
                Console.WriteLine($"GAP   {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        public static int Summary()
        {
            Console.WriteLine();
            Console.WriteLine($"Result: {PassCount} passed, {FailCount} failed, {GapCount} known gaps");
            return FailCount == 0 ? 0 : 1;
        }
    }
}
