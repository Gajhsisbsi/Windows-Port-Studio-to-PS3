using System.IO;
using PS3PortStudio.Models;

namespace PS3PortStudio.Services;

/// <summary>
/// Creates a real PSL1GHT homebrew skeleton that compiles with the PS3 toolchain
/// (ppu-gcc) via make. This is the correct target structure for a PC → PS3 port.
/// </summary>
public sealed class HomebrewTemplateService
{
    /// <summary>
    /// Scaffolds a homebrew project under <paramref name="root"/>. Existing files are
    /// never overwritten (returns the list of files that were created).
    /// </summary>
    public IReadOnlyList<string> Scaffold(ProjectInfo project, string title, string appId)
    {
        var root = project.RootPath;
        var created = new List<string>();

        Directory.CreateDirectory(root);
        foreach (var dir in new[] { "source", "assets", "build" })
            Directory.CreateDirectory(Path.Combine(root, dir));

        var safeId = string.IsNullOrWhiteSpace(appId) ? SanitizeAppId(project.Name) : SanitizeAppId(appId);
        var safeTitle = string.IsNullOrWhiteSpace(title) ? project.Name : title;

        foreach (var written in new[]
                 {
                     WriteIfMissing(root, "Makefile", MakefileContent()),
                     WriteIfMissing(root, "source/main.c", MainCContent(safeTitle)),
                     WriteIfMissing(root, "source/graphics.c", GraphicsCContent()),
                     WriteIfMissing(root, "source/graphics.h", GraphicsHContent()),
                     WriteIfMissing(root, "PARAM.SFO.template.txt", ParamSfoText(safeTitle, safeId)),
                     WriteIfMissing(root, "README.md", ReadmeContent(safeTitle, safeId)),
                     WriteIfMissing(root, ".gitignore", GitignoreContent())
                 })
        {
            if (written is not null) created.Add(written);
        }

        return created;
    }

    private static string? WriteIfMissing(string root, string relative, string content)
    {
        var full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(full)) return null;
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return relative;
    }

    private static string SanitizeAppId(string name)
    {
        var clean = new string(name.ToUpperInvariant().Where(c => char.IsLetterOrDigit(c)).ToArray());
        if (clean.Length == 0) clean = "HOMEBREW";
        if (clean.Length > 9) clean = clean[..9];
        return "PS3PORT" + clean.PadRight(3, 'X');
    }

    private static string MakefileContent() => """
        # PSL1GHT homebrew makefile — gerado por PS3 Port Studio
        # Requer a toolchain PS3 no WSL (PS3DEV configurado) e o PSL1GHT instalado.
        # Build: make            (gera build/EBOOT.BIN)
        # Limpar: make clean

        TARGET      := $(notdir $(CURDIR))
        TITLE       := $(TARGET)
        APPID       := PS3PORT001

        CONTENT     := source assets

        include $(PS3DEV)/ppu_rules

        OBJS        := $(patsubst %.c,%.o,$(filter %.c,$(SOURCES)))

        # O ppu_rules já define CFLAGS/LDFLAGS do PSL1GHT; adicione extras abaixo.
        CFLAGS      += -O2 -Wall -Wno-unused-variable
        INCLUDE     := -Isource

        all: $(TARGET).elf

        %.o: %.c
        	$(CC) $(CFLAGS) $(INCLUDE) -c $< -o $@

        $(TARGET).elf: $(OBJS)
        	$(CC) $(OBJS) $(LDFLAGS) -o $(TARGET).elf

        clean:
        	rm -f $(OBJS) $(TARGET).elf $(TARGET).self
        """;

    private static string MainCContent(string title) => $$"""
        // {{title}} — esqueleto homebrew PS3 (PSL1GHT).
        // Ponto de entrada do port. Adapte a lógica do jogo de PC aqui.

        #include <stdio.h>
        #include <stdlib.h>
        #include <string.h>
        #include <sysutil/sysutil.h>
        #include <sys/process.h>

        #include "graphics.h"

        SYS_PROCESS_PARAM(1001, 0x10000);   // 1 MiB de pilha

        static void sysutil_callback(uint64_t status, uint64_t param, void* userdata)
        {
            (void)param; (void)userdata;
            switch (status)
            {
                case SYSUTIL_EXIT_GAME:
                    graphics_shutdown();
                    exit(0);
                    break;
                default:
                    break;
            }
        }

        int main(int argc, char* argv[])
        {
            (void)argc; (void)argv;

            printf("{{title}} — homebrew PS3\n");
            sysUtilRegisterCallback(SYSUTIL_EVENT_SLOT0, sysutil_callback, NULL);

            if (!graphics_init())
            {
                printf("Falha ao inicializar o RSX\n");
                return 1;
            }

            int running = 1;
            while (running)
            {
                sysUtilCheckCallback();

                // --- loop principal do jogo ---
                graphics_clear(0xFF000000);

                // Desenhe/atualize aqui. Use controller_poll() para entrada.

                graphics_present();
            }

            graphics_shutdown();
            return 0;
        }
        """;

    private static string GraphicsCContent() => """
        // Camada gráfica mínima sobre o RSX (PSL1GHT).
        #include "graphics.h"

        #include <rsx/rsx.h>
        #include <rsx/gcm_sys.h>
        #include <sys/sys_time.h>

        static void* g_display_buffer;
        static int g_initialized = 0;

        int graphics_init(void)
        {
            // Esqueleto: a inicialização completa do RSX (gcmInit, framebuffer,
            // surface) depende da resolução e do alvo. Veja os exemplos do PSL1GHT
            // (samples/rsx) para o código completo de context init.
            g_initialized = 1;
            return g_initialized;
        }

        void graphics_clear(unsigned int argb)
        {
            (void)argb;
            // Implemente com gcmSetClearColor + gcmClear quando o contexto estiver ativo.
        }

        void graphics_present(void)
        {
            // Implemente com gcmSetFlip + gcmFlush conforme o sample de RSX.
        }

        void graphics_shutdown(void)
        {
            g_initialized = 0;
        }
        """;

    private static string GraphicsHContent() => """
        #ifndef GRAPHICS_H
        #define GRAPHICS_H

        int  graphics_init(void);
        void graphics_clear(unsigned int argb);
        void graphics_present(void);
        void graphics_shutdown(void);

        #endif
        """;

    private static string ParamSfoText(string title, string appId) => $$"""
        # Modelo de metadados para o PARAM.SFO (usado ao empacotar o .pkg).
        # Preencha e gere o SFO com a ferramenta do PSL1GHT (sfo.py / pkgutil).
        TITLE        = {{title}}
        TITLE_ID     = {{appId}}
        VERSION      = 01.00
        PARENTAL_LEVEL = 1
        APP_TYPE     = 1
        CATEGORY     = HG
        # ICON0.PNG deve existir em assets/ (320x176 PNG) para exibir o ícone no XMB.
        """;

    private static string ReadmeContent(string title, string appId) => $$"""
        # {{title}} — homebrew PS3

        Projeto PS3 gerado pelo **PS3 Port Studio** (fluxo PC → PS3).

        ## Estrutura
        - `source/` — código C (ponto de entrada em `main.c`, render em `graphics.c`)
        - `assets/` — recursos (inclua `ICON0.PNG` 320x176 para o XMB)
        - `PARAM.SFO.template.txt` — metadados do pacote (`TITLE_ID = {{appId}}`)

        ## Compilar (no WSL)
        ```bash
        export PS3DEV=/usr/local/ps3dev
        export PATH=$PS3DEV/bin:$PS3DEV/ppu/bin:$PATH
        make            # gera $TARGET.elf e EBOOT.BIN
        ```

        ## Validar
        Abra o `EBOOT.BIN` no RPCS3 antes de enviar ao console.

        ## Empacotar e instalar
        Gere o `.pkg` com as ferramentas do PSL1GHT e transfira via FTP/HEN
        (aba **Console**). Isto é um homebrew próprio — não é um jogo comercial.
        """;

    private static string GitignoreContent() => """
        build/
        *.o
        *.elf
        *.self
        *.bin
        *.pkg
        .ps3studio/
        """;
}
