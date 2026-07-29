using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Baremetal.Shared.Disks;

namespace Baremetal.Shared.Media;

/// <summary>
/// Host writer that shells out to <c>scripts/invoke-usb-media.ps1</c> (elevated for Apply).
/// Unit tests should use <see cref="MockUsbMediaWriter"/> instead.
/// </summary>
public sealed class ProcessUsbMediaWriter : IUsbMediaWriter
{
    private readonly string _repositoryRoot;
    private readonly Func<string?> _resolvePowerShellPath;

    public ProcessUsbMediaWriter(string repositoryRoot, Func<string?>? resolvePowerShellPath = null)
    {
        if (string.IsNullOrWhiteSpace(repositoryRoot))
        {
            throw new ArgumentException("Repository root is required.", nameof(repositoryRoot));
        }

        _repositoryRoot = Path.GetFullPath(repositoryRoot);
        _resolvePowerShellPath = resolvePowerShellPath ?? ResolveDefaultPowerShellPath;
    }

    public UsbMediaWriteResult Write(UsbMediaWriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.TargetDisk);

        if (!UsbTargetSelector.IsCandidate(request.TargetDisk))
        {
            return UsbMediaWriteResult.Fail(
                "Target disk is not an allowed USB/removable candidate (or is System/Boot/WinPE).");
        }

        if (!UsbTargetSelector.MatchesConfirmPhrase(request.TargetDisk, request.ConfirmPhrase))
        {
            return UsbMediaWriteResult.Fail(
                $"Confirm phrase mismatch. Type {UsbTargetSelector.BuildConfirmPhrase(request.TargetDisk)} exactly.");
        }

        var preflight = UsbMediaPreflight.Evaluate(
            request.TargetDisk,
            request.SourcePath ?? string.Empty,
            request.RequiredBytes,
            request.SourcePathToDiskNumber);
        if (!preflight.Succeeded)
        {
            return UsbMediaWriteResult.Fail(preflight.Error ?? "Preflight failed.", request.WhatIf, preflight.Warnings);
        }

        var script = Path.Combine(_repositoryRoot, "scripts", "invoke-usb-media.ps1");
        if (!File.Exists(script))
        {
            return UsbMediaWriteResult.Fail($"USB media script not found: {script}");
        }

        var shell = _resolvePowerShellPath();
        if (string.IsNullOrWhiteSpace(shell) || !File.Exists(shell))
        {
            return UsbMediaWriteResult.Fail("PowerShell is unavailable for USB media writer.");
        }

        // Always pass the confirm-phrase serial (sanitized / fallback), never raw control chars.
        var confirmSerial = UsbTargetSelector.ResolveConfirmSerial(request.TargetDisk);
        var needsElevation = !request.WhatIf && !IsCurrentProcessElevated();
        string? resultJsonPath = null;

        var args = new StringBuilder();
        args.Append("-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ");
        args.Append('"').Append(script).Append('"');
        args.Append(" -StagingRoot ").Append('"').Append(request.StagingRoot).Append('"');
        args.Append(" -DiskNumber ").Append(request.TargetDisk.Number);
        args.Append(" -DiskSerial ").Append('"').Append(confirmSerial).Append('"');
        args.Append(" -ConfirmPhrase ").Append('"').Append(request.ConfirmPhrase).Append('"');
        if (!string.IsNullOrWhiteSpace(request.SourcePath))
        {
            args.Append(" -SourcePath ").Append('"').Append(request.SourcePath).Append('"');
        }

        if (request.RequiredBytes > 0)
        {
            args.Append(" -RequiredBytes ").Append(request.RequiredBytes);
        }

        if (request.WhatIf)
        {
            args.Append(" -WhatIf");
        }

        if (needsElevation)
        {
            resultJsonPath = Path.Combine(
                Path.GetTempPath(),
                "baremetal-usb-" + Guid.NewGuid().ToString("N") + ".json");
            args.Append(" -ResultJsonPath ").Append('"').Append(resultJsonPath).Append('"');
        }

        try
        {
            ProcessStartInfo psi;
            if (needsElevation)
            {
                // UAC elevation cannot redirect stdout; script writes JSON to ResultJsonPath.
                psi = new ProcessStartInfo
                {
                    FileName = shell,
                    Arguments = args.ToString(),
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = _repositoryRoot,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
            }
            else
            {
                psi = new ProcessStartInfo
                {
                    FileName = shell,
                    Arguments = args.ToString(),
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = _repositoryRoot,
                };
            }

            using var process = Process.Start(psi);
            if (process is null)
            {
                return UsbMediaWriteResult.Fail("Failed to start PowerShell for USB media writer.");
            }

            string stdout = string.Empty;
            string stderr = string.Empty;
            if (!needsElevation)
            {
                stdout = process.StandardOutput.ReadToEnd();
                stderr = process.StandardError.ReadToEnd();
            }

            process.WaitForExit();

            if (needsElevation && !string.IsNullOrWhiteSpace(resultJsonPath) && File.Exists(resultJsonPath))
            {
                try
                {
                    stdout = File.ReadAllText(resultJsonPath);
                }
                finally
                {
                    try { File.Delete(resultJsonPath); } catch { /* ignore */ }
                }
            }

            var parsed = TryParseResult(stdout);
            if (parsed is not null)
            {
                return parsed;
            }

            if (process.ExitCode != 0)
            {
                if (needsElevation && process.ExitCode == -1073741510)
                {
                    // STATUS_CONTROL_C_EXIT / UAC cancel often surfaces as non-zero without JSON.
                    return UsbMediaWriteResult.Fail(
                        "USB media Apply requires elevation. UAC was cancelled or elevation failed.",
                        request.WhatIf,
                        preflight.Warnings);
                }

                var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                if (string.IsNullOrWhiteSpace(detail) && needsElevation)
                {
                    detail = "Elevated USB writer exited without a result JSON (UAC cancelled or script crash).";
                }

                return UsbMediaWriteResult.Fail(
                    $"USB media writer failed (exit {process.ExitCode}): {TrimOneLine(detail)}",
                    request.WhatIf,
                    preflight.Warnings);
            }

            return UsbMediaWriteResult.Ok(
                request.WhatIf,
                new[] { "invoke-usb-media.ps1 completed" },
                preflight.Warnings);
        }
        catch (System.ComponentModel.Win32Exception ex) when (needsElevation)
        {
            // User cancelled the UAC consent dialog (typically error 1223).
            return UsbMediaWriteResult.Fail(
                $"USB media Apply requires elevation. UAC was cancelled or denied ({ex.Message}).",
                request.WhatIf,
                preflight.Warnings);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return UsbMediaWriteResult.Fail(ex.Message, request.WhatIf, preflight.Warnings);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(resultJsonPath))
            {
                try { File.Delete(resultJsonPath); } catch { /* ignore */ }
            }
        }
    }

    private static bool IsCurrentProcessElevated()
    {
        try
        {
#pragma warning disable CA1416 // Windows-only elevation check; USB writer is a Windows host path.
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
#pragma warning restore CA1416
        }
        catch
        {
            return false;
        }
    }

    private static UsbMediaWriteResult? TryParseResult(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return null;
        }

        var line = stdout.Trim();
        // Strip UTF-8 BOM if present from Set-Content
        if (line.Length > 0 && line[0] == '\uFEFF')
        {
            line = line[1..];
        }

        var start = line.LastIndexOf('{');
        if (start < 0)
        {
            return null;
        }

        line = line[start..];
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var succeeded = root.TryGetProperty("succeeded", out var s) && s.GetBoolean();
            var whatIf = root.TryGetProperty("whatIf", out var w) && w.GetBoolean();
            var error = root.TryGetProperty("error", out var e) ? e.GetString() : null;
            var ops = ReadStringArray(root, "operations");
            var warnings = ReadStringArray(root, "warnings");
            var verified = ReadStringArray(root, "verifiedFiles");
            if (!succeeded)
            {
                return UsbMediaWriteResult.Fail(error ?? "USB write failed.", whatIf, warnings);
            }

            return UsbMediaWriteResult.Ok(whatIf, ops, warnings, verified);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        foreach (var item in el.EnumerateArray())
        {
            var v = item.GetString();
            if (!string.IsNullOrWhiteSpace(v))
            {
                list.Add(v);
            }
        }

        return list;
    }

    private static string TrimOneLine(string text)
    {
        var t = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return t.Length <= 400 ? t : t[..400] + "…";
    }

    private static string? ResolveDefaultPowerShellPath()
    {
        var system = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell",
            "v1.0",
            "powershell.exe");
        if (File.Exists(system))
        {
            return system;
        }

        return null;
    }
}
