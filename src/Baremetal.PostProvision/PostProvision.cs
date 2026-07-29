using System.Diagnostics;
using System.Text.Json;

namespace Baremetal.PostProvision;

/// <summary>Catalog definition for one selectable application.</summary>
public sealed record ApplicationDefinition(string Id, string Name, string Category, string WingetId, bool MachineScopeSupported);
public sealed record ApplicationCatalogDocument(int SchemaVersion, List<ApplicationDefinition> Applications);
/// <summary>Searches the versioned, provider-independent application catalog.</summary>
public interface IApplicationCatalog { IReadOnlyList<ApplicationDefinition> Search(string? query = null); ApplicationDefinition? Find(string id); }
/// <summary>Resolves catalog applications for a named installation provider.</summary>
public interface IApplicationProvider { string Id { get; } bool IsAvailable(); ApplicationDefinition Resolve(ApplicationDefinition application); }
/// <summary>Installs one resolved application with the configured bounded retry policy.</summary>
public interface IApplicationInstaller { Task<ApplicationInstallResult> InstallAsync(ApplicationDefinition application, int maxAttempts, CancellationToken cancellationToken = default); }
/// <summary>Coordinates durable first-sign-in execution from a PostProvision configuration file.</summary>
public interface IPostProvisionRunner { Task<PostProvisionRunResult> RunAsync(string configurationPath, CancellationToken cancellationToken = default); }
/// <summary>Removes the one-time first-sign-in task only after terminal completion has been recorded.</summary>
public interface IScheduledTaskController { void Unregister(string taskName); }
/// <summary>Runs an installation-provider process without binding the runner to a host implementation.</summary>
public interface IProcessExecutor { Task<ProcessResult> RunAsync(string fileName, string arguments, CancellationToken cancellationToken); }
public sealed record ProcessResult(int ExitCode, string Output, string Error);
public enum InstallationScope { Machine, User }
public enum ApplicationInstallStatus { Succeeded, Failed, Skipped }
/// <summary>Durable lifecycle states for a PostProvision run.</summary>
public enum PostProvisionRunState { Pending, Running, Completed, CompletedWithFailures, FatalFailure }
public sealed class PostProvisionConfiguration
{
    public int SchemaVersion { get; set; } = 1;
    public string ProviderId { get; set; } = "winget";
    public List<string> ApplicationIds { get; set; } = [];
    public int PackageRetryCount { get; set; } = 2;
    public int MaxLaunches { get; set; } = 3;
    public string StatePath { get; set; } = string.Empty;
    public string LogPath { get; set; } = string.Empty;
    public string? CompletionMarkerPath { get; set; }
    public string TaskName { get; set; } = "Baremetal Post-Provision";
}
public static class PostProvisionConfigurationWriter
{
    public static string? Write(PostProvisionConfiguration configuration, string outputDirectory)
    {
        if (configuration.ApplicationIds.Count == 0) return null;
        Directory.CreateDirectory(outputDirectory);
        var path = Path.Combine(outputDirectory, "post-provision.json");
        File.WriteAllText(path, JsonSerializer.Serialize(configuration, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }
}
public sealed class ApplicationInstallResult
{
    public required string ApplicationId { get; init; }
    public ApplicationInstallStatus Status { get; init; }
    public int Attempts { get; init; }
    public InstallationScope Scope { get; init; }
    public string? Message { get; init; }
    public DateTimeOffset CompletedUtc { get; init; } = DateTimeOffset.UtcNow;
}
public sealed class PostProvisionRunStateDocument
{
    public PostProvisionRunState State { get; set; } = PostProvisionRunState.Pending;
    public int LaunchCount { get; set; }
    public bool FinalSummaryWritten { get; set; }
    public List<ApplicationInstallResult> Applications { get; set; } = [];
}
public sealed record PostProvisionRunResult(PostProvisionRunState State, bool AlreadyRunning, IReadOnlyList<ApplicationInstallResult> Applications);

public sealed class FileApplicationCatalog(string path) : IApplicationCatalog
{
    private readonly ApplicationCatalogDocument _document = JsonSerializer.Deserialize<ApplicationCatalogDocument>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        ?? throw new InvalidOperationException("Application catalog is invalid.");
    public IReadOnlyList<ApplicationDefinition> Search(string? query = null) => _document.Applications
        .Where(a => string.IsNullOrWhiteSpace(query) || $"{a.Name} {a.Category} {a.Id}".Contains(query, StringComparison.OrdinalIgnoreCase))
        .OrderBy(a => a.Category).ThenBy(a => a.Name).ToList();
    public ApplicationDefinition? Find(string id) => _document.Applications.SingleOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
}

public sealed class WingetApplicationProvider : IApplicationProvider
{
    public string Id => "winget";
    public bool IsAvailable() => OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe"));
    public ApplicationDefinition Resolve(ApplicationDefinition application) => application;
}

/// <summary>Safe smoke-only provider. It never launches a package manager or installs software.</summary>
public sealed class MockApplicationProvider : IApplicationProvider
{
    public string Id => "mock";
    public bool IsAvailable() => true;
    public ApplicationDefinition Resolve(ApplicationDefinition application) => application;
}

public sealed class MockApplicationInstaller : IApplicationInstaller
{
    public Task<ApplicationInstallResult> InstallAsync(ApplicationDefinition application, int maxAttempts, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ApplicationInstallResult
        {
            ApplicationId = application.Id,
            Status = ApplicationInstallStatus.Succeeded,
            Attempts = 1,
            Scope = InstallationScope.User,
            Message = "mock provider: no package installation performed",
        });
}

public sealed class WingetApplicationInstaller(IProcessExecutor executor) : IApplicationInstaller
{
    public async Task<ApplicationInstallResult> InstallAsync(ApplicationDefinition application, int maxAttempts, CancellationToken cancellationToken = default)
    {
        var scope = application.MachineScopeSupported ? InstallationScope.Machine : InstallationScope.User;
        var attempts = 0;
        ProcessResult result = new(-1, string.Empty, string.Empty);
        foreach (var candidateScope in application.MachineScopeSupported ? new[] { InstallationScope.Machine, InstallationScope.User } : new[] { InstallationScope.User })
        {
            scope = candidateScope;
            var arguments = $"install --id \"{application.WingetId}\" --exact --accept-package-agreements --accept-source-agreements --silent --scope {scope.ToString().ToLowerInvariant()}";
            for (var attempt = 1; attempt <= Math.Clamp(maxAttempts, 1, 3); attempt++)
            {
                attempts++;
                result = await executor.RunAsync("winget", arguments, cancellationToken);
                if (result.ExitCode == 0)
                    return new ApplicationInstallResult { ApplicationId = application.Id, Status = ApplicationInstallStatus.Succeeded, Attempts = attempts, Scope = scope, Message = $"scope={scope}; {result.Output}" };
            }
            if (candidateScope == InstallationScope.User) break;
        }
        return new ApplicationInstallResult { ApplicationId = application.Id, Status = ApplicationInstallStatus.Failed, Attempts = attempts, Scope = scope, Message = $"scope={scope}; {result.Error}" };
    }
}

public sealed class ProcessExecutor : IProcessExecutor
{
    public async Task<ProcessResult> RunAsync(string fileName, string arguments, CancellationToken cancellationToken)
    {
        using var process = Process.Start(new ProcessStartInfo(fileName, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })
            ?? throw new InvalidOperationException($"Could not start {fileName}.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await Task.WhenAll(process.WaitForExitAsync(cancellationToken), output, error);
        return new ProcessResult(process.ExitCode, await output, await error);
    }
}

public sealed class PostProvisionRunner(IApplicationCatalog catalog, IApplicationProvider provider, IApplicationInstaller installer, IScheduledTaskController tasks) : IPostProvisionRunner
{
    public async Task<PostProvisionRunResult> RunAsync(string configurationPath, CancellationToken cancellationToken = default)
    {
        // A shared ProgramData lock file is process- and machine-wide, without the thread-affinity
        // limitation of a named Mutex across asynchronous awaits.
        var configuration = JsonSerializer.Deserialize<PostProvisionConfiguration>(await File.ReadAllTextAsync(configurationPath, cancellationToken), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidOperationException("Configuration is invalid.");
        var lockRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Baremetal", "PostProvision");
        try { Directory.CreateDirectory(lockRoot); }
        catch (UnauthorizedAccessException) { lockRoot = Path.GetDirectoryName(configuration.StatePath) ?? AppContext.BaseDirectory; Directory.CreateDirectory(lockRoot); }
        var lockPath = Path.Combine(lockRoot, "runner.lock");
        FileStream? singleInstance;
        try { singleInstance = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return new(PostProvisionRunState.Running, true, []); }
        try
        {
            var config = configuration;
            var state = ReadState(config.StatePath);
            if (state.State is PostProvisionRunState.Completed or PostProvisionRunState.CompletedWithFailures or PostProvisionRunState.FatalFailure)
                return new(state.State, false, state.Applications);
            if (state.LaunchCount >= Math.Clamp(config.MaxLaunches, 1, 3)) return Finish(config, state, PostProvisionRunState.FatalFailure);
            state.LaunchCount++; state.State = PostProvisionRunState.Running; SaveState(config.StatePath, state);
            try
            {
                if (!provider.IsAvailable()) throw new InvalidOperationException("Winget is unavailable.");
                foreach (var id in config.ApplicationIds.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (state.Applications.Any(a => a.ApplicationId.Equals(id, StringComparison.OrdinalIgnoreCase) && a.Status == ApplicationInstallStatus.Succeeded)) continue;
                    var application = catalog.Find(id) ?? throw new InvalidOperationException($"Unknown application '{id}'.");
                    var result = await installer.InstallAsync(provider.Resolve(application), config.PackageRetryCount + 1, cancellationToken);
                    state.Applications.RemoveAll(a => a.ApplicationId.Equals(id, StringComparison.OrdinalIgnoreCase)); state.Applications.Add(result); SaveState(config.StatePath, state);
                }
                return Finish(config, state, state.Applications.Any(a => a.Status == ApplicationInstallStatus.Failed) ? PostProvisionRunState.CompletedWithFailures : PostProvisionRunState.Completed);
            }
            catch
            {
                if (state.LaunchCount >= Math.Clamp(config.MaxLaunches, 1, 3))
                    return Finish(config, state, PostProvisionRunState.FatalFailure);
                state.State = PostProvisionRunState.Pending;
                SaveState(config.StatePath, state);
                throw;
            }
        }
        finally { singleInstance.Dispose(); }
    }
    private PostProvisionRunResult Finish(PostProvisionConfiguration config, PostProvisionRunStateDocument state, PostProvisionRunState terminal)
    {
        // The durable terminal state must never precede its summary. If a write fails,
        // the task stays in place and the next bounded launch can recover safely.
        Directory.CreateDirectory(Path.GetDirectoryName(config.LogPath)!); File.AppendAllText(config.LogPath, $"FinalSummary: {terminal}{Environment.NewLine}");
        if (!string.IsNullOrWhiteSpace(config.CompletionMarkerPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(config.CompletionMarkerPath)!);
            File.WriteAllText(config.CompletionMarkerPath, $"POSTPROVISION_OK {terminal}{Environment.NewLine}");
        }
        state.State = terminal; state.FinalSummaryWritten = true; SaveState(config.StatePath, state);
        tasks.Unregister(config.TaskName); return new(terminal, false, state.Applications);
    }
    private static PostProvisionRunStateDocument ReadState(string path) => File.Exists(path) ? JsonSerializer.Deserialize<PostProvisionRunStateDocument>(File.ReadAllText(path)) ?? new() : new();
    private static void SaveState(string path, PostProvisionRunStateDocument state) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true })); }
}
