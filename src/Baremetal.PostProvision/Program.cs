namespace Baremetal.PostProvision;
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 1) return 2;
        try
        {
            var config = System.Text.Json.JsonSerializer.Deserialize<PostProvisionConfiguration>(await File.ReadAllTextAsync(args[0]), new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidOperationException("Configuration is invalid.");
            if (!string.Equals(config.ProviderId, "winget", StringComparison.OrdinalIgnoreCase) && !string.Equals(config.ProviderId, "mock", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"Unsupported PostProvision provider '{config.ProviderId}'.");
            var catalog = new FileApplicationCatalog(Path.Combine(AppContext.BaseDirectory, "Catalog", "applications.json"));
            IApplicationProvider provider = string.Equals(config.ProviderId, "mock", StringComparison.OrdinalIgnoreCase) ? new MockApplicationProvider() : new WingetApplicationProvider();
            IApplicationInstaller installer = string.Equals(config.ProviderId, "mock", StringComparison.OrdinalIgnoreCase) ? new MockApplicationInstaller() : new WingetApplicationInstaller(new ProcessExecutor());
            var runner = new PostProvisionRunner(catalog, provider, installer, new SchtasksController());
            await runner.RunAsync(args[0]); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
internal sealed class SchtasksController : IScheduledTaskController
{
    public void Unregister(string taskName)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("schtasks.exe", $"/delete /tn \"{taskName}\" /f") { UseShellExecute = false }); process?.WaitForExit();
    }
}
