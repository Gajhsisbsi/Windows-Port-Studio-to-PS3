namespace PS3PortStudio.Models;

/// <summary>Category of a dependency for the PC → PS3 workflow.</summary>
public enum DependencyCategory
{
    /// <summary>Core PS3 toolchain: WSL2, ps3toolchain (PPU/SPU GCC), PSL1GHT, make.</summary>
    Ps3Core,
    /// <summary>PS3 validation/packaging tools: RPCS3 emulator, pkg tools.</summary>
    Ps3Tools,
    /// <summary>Auxiliary Windows tools: Git, CMake, Python, an editor/host compiler.</summary>
    Windows
}

/// <summary>Current state of a dependency on this machine.</summary>
public enum DependencyState
{
    Unknown,
    NotInstalled,
    Installed,
    VersionMismatch,
    InstallFailed,
    Installing,
    InstalledThisSession
}

/// <summary>How the Dependency Manager is able to install a given dependency.</summary>
public enum InstallMethod
{
    /// <summary>Not installable automatically — the user must follow the official instructions.</summary>
    Manual,
    /// <summary>Installed through the Windows Package Manager (winget).</summary>
    Winget,
    /// <summary>Downloaded from the official site and run silently, or extracted as a portable archive.</summary>
    DirectDownload,
    /// <summary>Bootstrapped inside WSL (used by the PS3 toolchain).</summary>
    Wsl
}

/// <summary>A single installable dependency tracked by the Dependency Manager.</summary>
public sealed record DependencyInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required DependencyCategory Category { get; init; }
    public required string Purpose { get; init; }
    public required string OfficialUrl { get; init; }
    /// <summary>Executable names used for detection (with and without .exe).</summary>
    public required string[] Executables { get; init; }
    /// <summary>Minimum version required, or null when any version is acceptable.</summary>
    public Version? MinimumVersion { get; init; }
    /// <summary>Alternative detection that does not rely on PATH (e.g. registry / well-known dirs).</summary>
    public Func<string?>? CustomDetect { get; init; }
    /// <summary>Version argument used to query the tool's version.</summary>
    public string VersionArgument { get; init; } = "--version";

    /// <summary>How this dependency can be installed automatically.</summary>
    public InstallMethod InstallMethod { get; init; } = InstallMethod.Manual;
    /// <summary>Package identifier used with winget, when applicable.</summary>
    public string? WingetId { get; init; }
    /// <summary>Direct URL of an official installer or portable archive.</summary>
    public string? DirectDownloadUrl { get; init; }
    /// <summary>Command-line switches used when running a downloaded installer.</summary>
    public string[] InstallArguments { get; init; } = [];
    /// <summary>True when the payload is a portable archive that must be extracted instead of executed.</summary>
    public bool IsArchive { get; init; }
    /// <summary>Relative sub-folder inside the archive that holds the actual binaries.</summary>
    public string? ArchiveBinarySubPath { get; init; }
    /// <summary>Explanation shown when the dependency cannot be installed automatically.</summary>
    public string? ManualInstructions { get; init; }

    public DependencyState State { get; set; } = DependencyState.Unknown;
    public string? DetectedPath { get; set; }
    public string? DetectedVersion { get; set; }
    public string? InstallNote { get; set; }
}

/// <summary>Result of one dependency installation attempt.</summary>
public sealed record DependencyInstallResult(string Id, bool Success, string Message);
