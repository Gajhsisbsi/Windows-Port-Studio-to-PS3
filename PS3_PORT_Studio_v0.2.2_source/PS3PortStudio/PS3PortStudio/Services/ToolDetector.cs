using System.IO;
using System.Diagnostics;
using PS3PortStudio.Models;
namespace PS3PortStudio.Services;
public static class ToolDetector
{
    public static readonly ToolInfo[] Tools =
    [
        new("Git", ["git.exe", "git"], "Controle de versão e download de código-fonte.", "https://git-scm.com/downloads"),
        new("CMake", ["cmake.exe", "cmake"], "Geração de projetos de compilação.", "https://cmake.org/download/"),
        new("Make", ["make.exe", "make", "mingw32-make.exe"], "Execução de regras de build.", "https://www.gnu.org/software/make/"),
        new("PPU GCC", ["ppu-gcc.exe", "ppu-gcc"], "Compilador para a CPU principal Cell/PPU.", "https://github.com/ps3dev/ps3toolchain"),
        new("SPU GCC", ["spu-gcc.exe", "spu-gcc", "spu-lv2-gcc.exe"], "Compilador para unidades SPU.", "https://github.com/ps3dev/ps3toolchain"),
        new("PS3DEV", ["ppu-elf-gcc.exe", "ppu-elf-gcc", "ppu-lv2-gcc.exe", "ppu-lv2-gcc"], "Toolchain e ambiente de desenvolvimento PS3.", "https://github.com/ps3dev/ps3toolchain"),
    ];

    public static string? FindExecutable(string executable)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), executable);
                if (File.Exists(candidate)) return candidate;
            }
            catch { /* Ignora entradas inválidas do PATH. */ }
        }
        return null;
    }

    public static string? GetVersion(string path)
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo(path, "--version")
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
            if (p is null) return null;
            var output = p.StandardOutput.ReadLine();
            if (string.IsNullOrWhiteSpace(output)) output = p.StandardError.ReadLine();
            if (!p.WaitForExit(1800)) { p.Kill(true); return "Detectado (versão não consultada)"; }
            return string.IsNullOrWhiteSpace(output) ? "Detectado" : output.Trim();
        }
        catch { return "Detectado (versão indisponível)"; }
    }
}
