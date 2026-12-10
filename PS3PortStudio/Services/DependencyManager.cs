using System.IO;
using System.Text;
using PS3PortStudio.Models;

namespace PS3PortStudio.Services;

/// <summary>
/// Detects installed tools and orchestrates installation of the missing ones.
///
/// Rules:
///  * Never reinstall or replace a tool that is already installed.
///  * Download only from official sources.
///  * Every action appears in a log shown to the user.
/// </summary>
public sealed class DependencyManager
{
    private readonly List<DependencyInfo> _dependencies = DependencyCatalog.Create().ToList();
    private readonly DependencyInstaller _installer = new();
    private readonly StringBuilder _log = new();

    public IReadOnlyList<DependencyInfo> Dependencies => _dependencies;

    public string LastLog => _log.ToString();

    public string DependencyDir => Path.Combine(Path.GetTempPath(), "PS3PortStudio", "downloads");

    /// <summary>Re-detects every dependency in the catalogue.</summary>
    public async Task<IReadOnlyList<DependencyInfo>> DetectAllAsync(Action<string>? log = null)
    {
        foreach (var dependency in _dependencies)
        {
            var (path, version) = await DetectOneAsync(dependency);
            dependency.DetectedPath = path;
            dependency.DetectedVersion = version;

            if (path is null)
            {
                dependency.State = DependencyState.NotInstalled;
                dependency.InstallNote = null;
            }
            else if (dependency.MinimumVersion is not null && version is not null)
            {
                var parsed = ProcessRunner.ParseVersion(version);
                if (parsed is not null && parsed < dependency.MinimumVersion)
                {
                    dependency.State = DependencyState.VersionMismatch;
                    dependency.InstallNote = $"Versão {parsed} abaixo do mínimo {dependency.MinimumVersion}.";
                }
                else
                {
                    dependency.State = DependencyState.Installed;
                    dependency.InstallNote = null;
                }
            }
            else
            {
                dependency.State = DependencyState.Installed;
                dependency.InstallNote = null;
            }

            var line = $"[{DateTime.Now:HH:mm:ss}] [{dependency.Name}] " +
                       (dependency.State == DependencyState.Installed ? "OK"
                        : dependency.State == DependencyState.VersionMismatch ? "versão incompatível"
                        : "não encontrado")
                       + (path is not null ? $" — {path}" : "");
            _log.AppendLine(line);
            log?.Invoke(line);
        }
        return _dependencies;
    }

    /// <summary>Installs a dependency via the installer, then re-detects it.</summary>
    public async Task<bool> InstallAsync(DependencyInfo dependency, CancellationToken cancellationToken)
    {
        void handler(string line) => _log.AppendLine(line);
        _installer.Log += handler;
        try
        {
            var ok = await _installer.InstallAsync(dependency, cancellationToken);
            dependency.State = ok ? DependencyState.InstalledThisSession : DependencyState.InstallFailed;

            var (path, version) = await DetectOneAsync(dependency);
            dependency.DetectedPath = path;
            dependency.DetectedVersion = version;
            if (path is not null) dependency.State = DependencyState.Installed;

            return ok;
        }
        finally
        {
            _installer.Log -= handler;
        }
    }

    private static async Task<(string? path, string? version)> DetectOneAsync(DependencyInfo dependency)
    {
        if (dependency.CustomDetect is not null)
        {
            var custom = SafeCustomDetect(dependency);
            if (custom is not null)
            {
                var version = await ProcessRunner.TryQueryVersionAsync(custom, dependency.VersionArgument);
                return (custom, version);
            }
        }

        foreach (var executable in dependency.Executables)
        {
            var path = FindExecutable(executable);
            if (path is null) continue;
            var version = await ProcessRunner.TryQueryVersionAsync(path, dependency.VersionArgument);
            return (path, version);
        }

        return (null, null);
    }

    public static Task<(string? path, string? version)> DetectOnePublic(DependencyInfo dependency)
        => DetectOneAsync(dependency);

    public static string? FindExecutable(string executable)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), executable);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    public IReadOnlyList<DependencyInfo> GetOutdated()
    {
        return _dependencies
            .Where(d => d.State is DependencyState.NotInstalled or DependencyState.VersionMismatch)
            .ToList();
    }

    private static string? SafeCustomDetect(DependencyInfo dependency)
    {
        try { return dependency.CustomDetect!(); }
        catch { return null; }
    }
}
