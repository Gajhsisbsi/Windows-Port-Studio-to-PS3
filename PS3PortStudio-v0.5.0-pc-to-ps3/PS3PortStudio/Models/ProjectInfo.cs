using System.IO;

namespace PS3PortStudio.Models;

/// <summary>
/// Whether a project ships source code (portable with engineering) or only binaries
/// (requires reverse engineering, which this studio does not automate).
/// </summary>
public enum ProjectSourceKind
{
    Unknown,
    HasSource,
    BinariesOnly
}

/// <summary>A project imported into the studio, targeted at the PlayStation 3.</summary>
public sealed class ProjectInfo
{
    public string Name { get; }
    public string RootPath { get; }
    public ProjectSourceKind SourceKind { get; set; } = ProjectSourceKind.Unknown;

    public ProjectInfo(string name, string rootPath)
    {
        Name = name;
        RootPath = rootPath;
    }

    /// <summary>Checks the source-kind classification.</summary>
    public bool HasSourceKind(ProjectSourceKind kind) => SourceKind == kind;

    public string CMakeFile => Path.Combine(RootPath, "CMakeLists.txt");
    public bool HasCMake => File.Exists(CMakeFile);

    public string Makefile => Path.Combine(RootPath, "Makefile");
    public bool HasMakefile => File.Exists(Makefile);

    /// <summary>Folder where the studio keeps its own metadata (plan, reports).</summary>
    public string StudioDir => Path.Combine(RootPath, ".ps3studio");

    public string PlanFile => Path.Combine(StudioDir, "portplan.json");
    public string ReportFile => Path.Combine(StudioDir, "analysis.json");

    /// <summary>True when the project looks like a PSL1GHT homebrew (has a PS3 Makefile).</summary>
    public bool IsPs3Homebrew
    {
        get
        {
            if (!File.Exists(Makefile)) return false;
            try
            {
                var text = File.ReadAllText(Makefile);
                return text.Contains("psl1ght", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("ppu-", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("PS3DEV", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }
}