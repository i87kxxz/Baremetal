namespace Baremetal.Shared.Imaging;

/// <summary>
/// Resolves a user-picked ISO / WIM / ESD / JSON fixture to a real install payload path.
/// For ISO sources the mount stays alive until the returned session is disposed
/// (after the caller finishes copying the payload to staging).
/// </summary>
public interface IWindowsImageResolver
{
    /// <summary>
    /// Open a resolve session. Caller must dispose the session (typically after staging copy).
    /// </summary>
    WindowsImageResolveResult Resolve(string path);
}
