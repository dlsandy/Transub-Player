namespace TransubPlayer.Engine.Runtime;

internal static class EnginePaths
{
    public static string DefaultDataRoot()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
            return Path.Combine(home, "Library", "Application Support", "TransubPlayer");
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TransubPlayer");
    }

    public static string ModelsRoot(string dataRoot)
        => Path.Combine(dataRoot, "models");

    public static string TurboModelPath(string dataRoot)
        => Path.Combine(ModelsRoot(dataRoot), "asr", "ggml-large-v3-turbo.bin");
}
