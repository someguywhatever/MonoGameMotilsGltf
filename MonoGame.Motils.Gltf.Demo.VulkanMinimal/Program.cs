using MonoGame.Motils.Gltf.Demo.VulkanMinimal;

internal static class Program
{
    [System.STAThread]
    private static void Main(string[] args)
    {
        using var game = new VulkanMinimalGame(args);
        game.Run();
    }
}
