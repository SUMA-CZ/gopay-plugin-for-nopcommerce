namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// Finds the source files of the plugin project from the folder the tests run in
/// </summary>
public static class PluginSource
{
    private const string PROJECT_NAME = "Nop.Plugin.Payments.GoPay";

    /// <summary>
    /// Gets the folder of the plugin project: next to the test project (repository layout) or among nopCommerce's plugins
    /// (the layout the tests run in: src/Tests/{test project} and src/Plugins/{plugin project})
    /// </summary>
    public static string Directory
    {
        get
        {
            //the tests run in {test project}/bin/{configuration}/{framework}
            var testProjectDirectory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
            var candidates = new[]
            {
                Path.Combine(testProjectDirectory, "..", PROJECT_NAME),
                Path.Combine(testProjectDirectory, "..", "..", "Plugins", PROJECT_NAME)
            };

            return candidates.Select(Path.GetFullPath).FirstOrDefault(candidate => File.Exists(Path.Combine(candidate, $"{PROJECT_NAME}.csproj")))
                ?? throw new DirectoryNotFoundException($"The project {PROJECT_NAME} was not found from {testProjectDirectory}");
        }
    }

    /// <summary>
    /// Get the source files of the plugin with the passed extensions (for example ".cs", ".cshtml"), without build output
    /// </summary>
    public static IList<string> GetFiles(params string[] extensions)
    {
        var directory = Directory;

        return System.IO.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(file => extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .Where(file =>
            {
                var parts = Path.GetRelativePath(directory, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return !parts.Contains("bin") && !parts.Contains("obj");
            })
            .OrderBy(file => file)
            .ToList();
    }
}
