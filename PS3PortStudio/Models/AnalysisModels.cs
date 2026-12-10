namespace PS3PortStudio.Models;

/// <summary>Severity of an analyzer finding.</summary>
public enum FindingSeverity
{
    Info,
    Warning,
    Critical
}

/// <summary>Category of incompatibility found by the analyzer.</summary>
public enum FindingCategory
{
    Graphics,      // DirectX / OpenGL / Vulkan → RSX
    Audio,         // XAudio2 / WASAPI / OpenAL → cellAudio
    Input,         // XInput / DirectInput → cellPad
    Filesystem,    // Win32 file APIs / case sensitivity → sys_fs
    Threads,       // Win32/pthreads → PPU threads
    Simd,          // SSE/AVX → AltiVec/SPU
    Assembly,      // inline x86 asm
    Endianness,    // little-endian assumptions
    Memory,        // 64-bit pointers / large allocations → 32-bit PPU
    Dependencies,  // libraries not available on PS3
    Project,       // structure / toolchain findings
    Other
}

/// <summary>What the analyzer recommends doing about a finding.</summary>
public sealed record AnalyzerSuggestion(string Summary, string Detail);

/// <summary>A single incompatibility or notable pattern found in the source.</summary>
public sealed class AnalyzerFinding
{
    public required FindingCategory Category { get; init; }
    public required FindingSeverity Severity { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public required string RelativePath { get; init; }
    public int Line { get; init; }
    public required AnalyzerSuggestion Suggestion { get; init; }
}

/// <summary>Full result of analyzing a project for PC→PS3 portability.</summary>
public sealed class AnalysisReport
{
    public required string ProjectName { get; init; }
    public required string RootPath { get; init; }
    public required DateTime GeneratedAt { get; init; }
    public required IReadOnlyList<AnalyzerFinding> Findings { get; init; }

    /// <summary>Rough size of the scanned tree.</summary>
    public int FilesScanned { get; init; }
    public int LinesScanned { get; init; }

    public int CriticalCount => Findings.Count(f => f.Severity == FindingSeverity.Critical);
    public int WarningCount => Findings.Count(f => f.Severity == FindingSeverity.Warning);
    public int InfoCount => Findings.Count(f => f.Severity == FindingSeverity.Info);
}
