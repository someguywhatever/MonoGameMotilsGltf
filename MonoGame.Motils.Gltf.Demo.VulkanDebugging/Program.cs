using MonoGame.Motils.Gltf.Demo.VulkanDebugging;

internal static class Program
{
    [System.STAThread]
    private static void Main(string[] args)
    {
        using var game = new VulkanDebuggingGame(args);
        game.Run();
    }
}
