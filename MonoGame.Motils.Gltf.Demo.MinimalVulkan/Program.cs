using MonoGame.Motils.Gltf.Demo.MinimalVulkan;

internal static class Program
{
    [System.STAThread]
    private static void Main(string[] args)
    {
        using var game = new MinimalGame(args);
        game.Run();
    }
}
