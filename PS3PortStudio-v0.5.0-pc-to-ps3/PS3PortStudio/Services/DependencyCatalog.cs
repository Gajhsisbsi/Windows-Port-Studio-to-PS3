using System.IO;
using PS3PortStudio.Models;

namespace PS3PortStudio.Services;

/// <summary>
/// Catalogue of tools for porting PC games to PlayStation 3. PS3 toolchain first
/// (WSL2 + ps3toolchain + PSL1GHT), then PS3 validation/packaging, then auxiliary
/// Windows tools.
/// </summary>
public static class DependencyCatalog
{
    public static IReadOnlyList<DependencyInfo> Create() =>
    [
        // ============================================================
        //  PS3 CORE TOOLCHAIN — the ones that actually matter here
        // ============================================================
        new DependencyInfo
        {
            Id = "wsl",
            Name = "WSL2 (Ubuntu)",
            Category = DependencyCategory.Ps3Core,
            Purpose = "Camada Linux no Windows. É o único caminho suportado para compilar a toolchain PS3 e seus homebrews.",
            OfficialUrl = "https://learn.microsoft.com/windows/wsl/install",
            Executables = ["wsl.exe"],
            CustomDetect = DetectWsl,
            InstallMethod = InstallMethod.Manual,
            ManualInstructions = "Abra o PowerShell como ADMINISTRADOR e rode:  wsl --install -d Ubuntu\nDepois reinicie o Windows e conclua a criação do usuário Linux."
        },
        new DependencyInfo
        {
            Id = "ppu_gcc",
            Name = "PS3 PPU GCC (PowerPC)",
            Category = DependencyCategory.Ps3Core,
            Purpose = "Cross-compiler que gera código PowerPC/PPU para a CPU principal do PS3.",
            OfficialUrl = "https://github.com/ps3dev/ps3toolchain",
            Executables = ["ppu-gcc", "ppu-lv2-gcc", "ppu-elf-gcc"],
            CustomDetect = () => DetectInWsl("ppu-gcc"),
            InstallMethod = InstallMethod.Wsl,
            ManualInstructions = "Dentro do WSL/Ubuntu:\n  sudo apt update && sudo apt install -y build-essential flex bison texinfo libgmp3-dev libmpfr-dev libmpc-dev libncurses-dev\n  git clone --depth 1 https://github.com/ps3dev/ps3toolchain.git\n  cd ps3toolchain && ./scripts/build-all.sh\n  export PS3DEV=/usr/local/ps3dev && export PATH=$PS3DEV/bin:$PS3DEV/ppu/bin:$PATH\nO script leva ~30-60 min na primeira vez."
        },
        new DependencyInfo
        {
            Id = "spu_gcc",
            Name = "PS3 SPU GCC (Cell SPE)",
            Category = DependencyCategory.Ps3Core,
            Purpose = "Cross-compiler para as unidades SPU do Cell (processadores vetoriais com 256 KB de memória local).",
            OfficialUrl = "https://github.com/ps3dev/ps3toolchain",
            Executables = ["spu-gcc", "spu-lv2-gcc", "spu-elf-gcc"],
            CustomDetect = () => DetectInWsl("spu-gcc"),
            InstallMethod = InstallMethod.Wsl,
            ManualInstructions = "Compilado pelo mesmo ./scripts/build-all.sh do ps3toolchain (junto com o PPU)."
        },
        new DependencyInfo
        {
            Id = "psl1ght",
            Name = "PSL1GHT SDK",
            Category = DependencyCategory.Ps3Core,
            Purpose = "SDK open-source que expõe libc, RSX (graphics), cellAudio, cellPad, sysutil etc. Base para homebrew de PS3.",
            OfficialUrl = "https://github.com/ps3dev/PSL1GHT",
            Executables = [],
            CustomDetect = DetectPsl1ght,
            InstallMethod = InstallMethod.Wsl,
            ManualInstructions = "Dentro do WSL, com a toolchain já compilada:\n  git clone --depth 1 https://github.com/ps3dev/PSL1GHT.git\n  cd PSL1GHT && make install\nInstala headers e libs em $PS3DEV."
        },
        new DependencyInfo
        {
            Id = "ps3_make",
            Name = "GNU make (no WSL)",
            Category = DependencyCategory.Ps3Core,
            Purpose = "Executa os Makefiles de homebrew PS3/PSL1GHT dentro do WSL.",
            OfficialUrl = "https://www.gnu.org/software/make/",
            Executables = ["make"],
            CustomDetect = () => DetectInWsl("make"),
            VersionArgument = "--version",
            InstallMethod = InstallMethod.Wsl,
            ManualInstructions = "Dentro do WSL:  sudo apt install -y make"
        },

        // ============================================================
        //  PS3 VALIDATION / PACKAGING
        // ============================================================
        new DependencyInfo
        {
            Id = "rpcs3",
            Name = "RPCS3 (emulador de PS3)",
            Category = DependencyCategory.Ps3Tools,
            Purpose = "Valida o build antes de ir para o console. Roda o homebrew emulado no PC.",
            OfficialUrl = "https://github.com/RPCS3/rpcs3/releases",
            Executables = ["rpcs3.exe"],
            CustomDetect = DetectRpcs3,
            InstallMethod = InstallMethod.Winget,
            WingetId = "RPCS3.RPCS3"
        },
        new DependencyInfo
        {
            Id = "pkg_tools",
            Name = "PS3 PKG tools (PSL1GHT)",
            Category = DependencyCategory.Ps3Tools,
            Purpose = "Ferramentas para empacotar o build num .pkg instalável (pkgutil) a partir de um diretório estruturado.",
            OfficialUrl = "https://github.com/ps3dev/PSL1GHT",
            Executables = [],
            CustomDetect = () => DetectInWsl("pkgutil"),
            InstallMethod = InstallMethod.Wsl,
            ManualInstructions = "Vem com o PSL1GHT (make install). Confirme com:  pkgutil --help  dentro do WSL."
        },

        // ============================================================
        //  AUXILIARY WINDOWS TOOLS
        // ============================================================
        new DependencyInfo
        {
            Id = "git",
            Name = "Git",
            Category = DependencyCategory.Windows,
            Purpose = "Clonar repositórios de código-fonte e manter histórico do port.",
            OfficialUrl = "https://git-scm.com/download/win",
            Executables = ["git.exe", "git"],
            MinimumVersion = new Version(2, 30),
            InstallMethod = InstallMethod.Winget,
            WingetId = "Git.Git"
        },
        new DependencyInfo
        {
            Id = "python",
            Name = "Python 3",
            Category = DependencyCategory.Ps3Tools,
            Purpose = "Scripts de empacotamento, processamento de assets e ferramentas auxiliares de build.",
            OfficialUrl = "https://www.python.org/downloads/windows/",
            Executables = ["python.exe", "python"],
            MinimumVersion = new Version(3, 8),
            InstallMethod = InstallMethod.Winget,
            WingetId = "Python.Python.3.12"
        },
        new DependencyInfo
        {
            Id = "cmake",
            Name = "CMake (auxiliar)",
            Category = DependencyCategory.Windows,
            Purpose = "Auxiliar quando o projeto original usa CMake — útil para inspecionar e adaptar a árvore antes de gerar o Makefile PS3.",
            OfficialUrl = "https://cmake.org/download/",
            Executables = ["cmake.exe", "cmake"],
            MinimumVersion = new Version(3, 20),
            VersionArgument = "--version",
            InstallMethod = InstallMethod.Winget,
            WingetId = "Kitware.CMake"
        },
        new DependencyInfo
        {
            Id = "dotnet",
            Name = ".NET SDK",
            Category = DependencyCategory.Windows,
            Purpose = "Necessário para recompilar o próprio PS3 Port Studio.",
            OfficialUrl = "https://dotnet.microsoft.com/download",
            Executables = ["dotnet.exe"],
            MinimumVersion = new Version(8, 0),
            VersionArgument = "--version",
            InstallMethod = InstallMethod.Winget,
            WingetId = "Microsoft.DotNet.SDK.8"
        }
    ];

    // ------------------------------------------------------------------
    // Detectors
    // ------------------------------------------------------------------

    /// <summary>Runs "wsl.exe which &lt;command&gt;" to detect a Linux tool inside WSL.</summary>
    private static string? DetectInWsl(string command)
    {
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("wsl.exe")
            {
                Arguments = $"which {command}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd().Trim();
            if (!process.WaitForExit(5000)) { try { process.Kill(true); } catch { } return null; }
            if (process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
                return "WSL:" + output.Split('\n')[0].Trim();
        }
        catch { /* wsl absent or not configured */ }
        return null;
    }

    private static string? DetectPsl1ght()
    {
        // Look inside WSL for the PSL1GHT header install.
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("wsl.exe")
            {
                Arguments = "sh -lc \"ls /usr/local/ps3dev/portlibs/ppu/include/rsx/gcm_sys.h 2>/dev/null || ls $PS3DEV/portlibs/ppu/include/rsx/gcm_sys.h 2>/dev/null\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd().Trim();
            if (!process.WaitForExit(6000)) { try { process.Kill(true); } catch { } return null; }
            if (process.ExitCode == 0 && output.Contains("gcm_sys.h"))
                return "WSL:" + output.Split('\n')[0].Trim();
        }
        catch { /* ignore */ }
        return null;
    }

    private static string? DetectRpcs3()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidate = Path.Combine(appData, "RPCS3", "rpcs3.exe");
        if (File.Exists(candidate)) return candidate;
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        candidate = Path.Combine(programFiles, "RPCS3", "rpcs3.exe");
        return File.Exists(candidate) ? candidate : null;
    }

    private static string? DetectWsl()
    {
        var system32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe");
        if (!File.Exists(system32)) return null;
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(system32)
            {
                Arguments = "--list --quiet",
                UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
            });
            var output = process?.StandardOutput.ReadToEnd();
            return string.IsNullOrWhiteSpace(output) ? null : system32;
        }
        catch { return null; }
    }
}
