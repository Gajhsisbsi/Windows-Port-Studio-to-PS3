using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PS3PortStudio.Services;

namespace PS3PortStudio;

public partial class MainWindow : Window
{
    private readonly string _projectsRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PS3PortStudio", "Projects");
    private readonly Brush _panel = new SolidColorBrush(Color.FromRgb(25, 35, 47));
    private readonly Brush _accent = new SolidColorBrush(Color.FromRgb(57, 214, 195));
    private readonly Brush _muted = new SolidColorBrush(Color.FromRgb(154, 169, 184));

    public MainWindow()
    {
        InitializeComponent();
        AddNav("⌂", "Dashboard", ShowDashboard);
        AddNav("⚙", "Tool Manager", ShowTools);
        AddNav("▤", "Porting Academy", ShowAcademy);
        AddNav("▣", "Workspace", ShowWorkspace);
        AddNav("⇧", "Build & Export", ShowBuild);
        AddNav("◉", "PS3 HEN Support", ShowHen);
        ShowDashboard();
    }

    private void AddNav(string glyph, string label, Action action)
    {
        var button = new Button { Content = $"{glyph}    {label}", Tag = label, Height = 43, Margin = new Thickness(0, 3, 0, 3),
            HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(13, 0, 0, 0),
            Background = Brushes.Transparent, Foreground = (Brush)FindResource("TextMain"), BorderThickness = new Thickness(0), FontSize = 13, Cursor = System.Windows.Input.Cursors.Hand };
        button.Click += (_, _) => action();
        Navigation.Children.Add(button);
    }

    private void SetPage(string title, string subtitle)
    { PageTitle.Text = title; PageSubtitle.Text = subtitle; PageContent.Children.Clear(); }

    private TextBlock Txt(string text, double size = 14, bool bold = false, Brush? color = null) => new()
    { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = color ?? (Brush)FindResource("TextMain"), TextWrapping = TextWrapping.Wrap };

    private Border Card(UIElement content, Thickness? margin = null)
    { var b = new Border { Background = _panel, CornerRadius = new CornerRadius(12), Padding = new Thickness(19), Margin = margin ?? new Thickness(0, 0, 0, 14), Child = content }; return b; }

    private Button ActionButton(string text, Action action)
    { var b = new Button { Content = text, Padding = new Thickness(15, 9, 15, 9), Margin = new Thickness(0, 12, 8, 0), Background = _accent, Foreground = new SolidColorBrush(Color.FromRgb(9, 22, 27)), BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand };
      b.Click += (_, _) => action(); return b; }

    private void ShowDashboard()
    {
        SetPage("Dashboard", "Central de desenvolvimento e portabilidade para PlayStation 3.");
        var hero = new StackPanel();
        hero.Children.Add(Txt("Transforme ideias em projetos para PS3.", 23, true));
        hero.Children.Add(Txt("Organize seus fontes, verifique ferramentas e acompanhe o caminho até um build testável no console.", 14, false, _muted));
        hero.Children.Add(ActionButton("Verificar ferramentas", ShowTools));
        PageContent.Children.Add(Card(hero));
        var stats = new Grid();
        for (int i = 0; i < 3; i++) stats.ColumnDefinitions.Add(new ColumnDefinition());
        stats.Children.Add(StatCard("PROJETOS", CountProjects().ToString(), "Na pasta de trabalho"));
        Grid.SetColumn(stats.Children[^1], 0);
        stats.Children.Add(StatCard("TOOLCHAIN", "A verificar", "Use o Tool Manager")); Grid.SetColumn(stats.Children[^1], 1);
        stats.Children.Add(StatCard("CONSOLE", "Não conectado", "FTP ainda não integrado")); Grid.SetColumn(stats.Children[^1], 2);
        PageContent.Children.Add(stats);
        PageContent.Children.Add(Card(new StackPanel { Children = { Txt("Estado desta versão", 16, true), Txt("Já funciona: navegação, diagnóstico de executáveis no PATH, criação de estrutura de projeto e abertura de documentação oficial.", 13, false, _muted), Txt("Ainda em desenvolvimento: instalação automatizada da toolchain, compilação real, geração SELF/PKG e transferência FTP para o HEN.", 13, false, _muted) } }));
    }

    private UIElement StatCard(string title, string value, string hint)
    { var s = new StackPanel(); s.Children.Add(Txt(title, 10, true, _muted)); s.Children.Add(Txt(value, 21, true, _accent)); s.Children.Add(Txt(hint, 11, false, _muted)); return Card(s, new Thickness(0, 0, 10, 14)); }
    private int CountProjects() { try { return Directory.Exists(_projectsRoot) ? Directory.GetDirectories(_projectsRoot).Length : 0; } catch { return 0; } }

    private void ShowTools()
    {
        SetPage("Tool Manager", "Diagnóstico real de ferramentas disponíveis no PATH do Windows.");
        PageContent.Children.Add(Card(new StackPanel { Children = { Txt("Verificação do ambiente", 17, true), Txt("O diagnóstico procura executáveis no PATH. Ele não instala nada nem considera uma ferramenta instalada só porque existe uma pasta com nome parecido.", 13, false, _muted), ActionButton("Atualizar diagnóstico", ShowTools) } }));
        foreach (var tool in ToolDetector.Tools)
        {
            string? exe = null; foreach (var candidate in tool.Executables) { exe = ToolDetector.FindExecutable(candidate); if (exe != null) break; }
            var panel = new DockPanel();
            var info = new StackPanel(); info.Children.Add(Txt(tool.Name, 15, true)); info.Children.Add(Txt(tool.Purpose, 12, false, _muted));
            info.Children.Add(Txt(exe == null ? "Não encontrado no PATH" : ToolDetector.GetVersion(exe) ?? "Detectado", 11, false, exe == null ? Brushes.Orange : _accent));
            panel.Children.Add(info);
            var link = ActionButton("Site oficial", () => OpenUrl(tool.OfficialUrl)); DockPanel.SetDock(link, Dock.Right); panel.Children.Add(link);
            PageContent.Children.Add(Card(panel));
        }
        PageContent.Children.Add(Card(Txt("Observação: o PS3DEV/PSL1GHT pode exigir ambiente Linux/WSL e configuração específica. Encontrar um executável não garante que toda a toolchain esteja completa.", 12, false, _muted)));
    }

    private void ShowAcademy()
    {
        SetPage("Porting Academy", "Trilha inicial: entender o alvo antes de tentar compilar.");
        AddLesson("01 · Avaliar o jogo", "Descubra se você tem código-fonte, dependências, assets e licença que permita modificar/portar. Ter o jogo na Steam não significa ter o código-fonte.");
        AddLesson("02 · Entender o hardware", "O PS3 usa Cell/PPU + SPUs e RSX. Memória principal e memória gráfica são separadas e limitadas; planeje streaming, alocação e tamanho dos assets.");
        AddLesson("03 · Preparar o projeto", "Separe lógica de jogo, renderização, áudio, entrada, arquivos e plataforma. Isole chamadas específicas do Windows/DirectX para substituí-las por uma camada compatível.");
        AddLesson("04 · Compilar para PS3", "Configure uma toolchain PS3 válida (por exemplo, PS3DEV/PSL1GHT para homebrew). Um projeto Windows comum não vira um executável PS3 apenas trocando o compilador.");
        AddLesson("05 · Testar no HEN", "Gere um artefato homebrew compatível, empacote conforme o fluxo escolhido, transfira ao console e teste logs, memória, desempenho e estabilidade.");
        PageContent.Children.Add(Card(new StackPanel { Children = { Txt("Documentação para começar", 16, true), ActionButton("PS3 Toolchain (GitHub)", () => OpenUrl("https://github.com/ps3dev/ps3toolchain")), ActionButton("PSL1GHT (GitHub)", () => OpenUrl("https://github.com/ps3dev/PSL1GHT")) } }));
    }
    private void AddLesson(string title, string body) { var s = new StackPanel(); s.Children.Add(Txt(title, 15, true, _accent)); s.Children.Add(Txt(body, 13, false, _muted)); PageContent.Children.Add(Card(s)); }

    private void ShowWorkspace()
    {
        SetPage("Workspace", "Crie uma estrutura organizada para cada port.");
        Directory.CreateDirectory(_projectsRoot);
        var name = new TextBox { Text = "MeuPortPS3", Padding = new Thickness(10), FontSize = 14, Background = new SolidColorBrush(Color.FromRgb(12, 18, 25)), Foreground = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(65, 83, 99)) };
        var stack = new StackPanel(); stack.Children.Add(Txt("Novo projeto", 17, true)); stack.Children.Add(Txt("Nome do projeto (letras, números, hífen e underline).", 12, false, _muted)); stack.Children.Add(name);
        stack.Children.Add(ActionButton("Criar projeto", () => CreateProject(name.Text)));
        stack.Children.Add(Txt("Local: " + _projectsRoot, 11, false, _muted)); PageContent.Children.Add(Card(stack));
        var list = new StackPanel(); list.Children.Add(Txt("Projetos existentes", 16, true));
        foreach (var dir in Directory.GetDirectories(_projectsRoot).OrderBy(x => x))
        { var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; row.Children.Add(Txt(Path.GetFileName(dir), 13, true)); var open = ActionButton("Abrir pasta", () => Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true })); DockPanel.SetDock(open, Dock.Right); row.Children.Add(open); list.Children.Add(row); }
        PageContent.Children.Add(Card(list));
    }

    private void CreateProject(string rawName)
    {
        var name = (rawName ?? "").Trim();
        if (name.Length is < 2 or > 48 || name.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_'))) { MessageBox.Show("Use 2–48 caracteres: letras, números, hífen ou underline.", "Nome inválido", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        try
        {
            var root = Path.Combine(_projectsRoot, name); if (Directory.Exists(root)) { MessageBox.Show("Já existe um projeto com esse nome."); return; }
            Directory.CreateDirectory(Path.Combine(root, "src")); Directory.CreateDirectory(Path.Combine(root, "assets")); Directory.CreateDirectory(Path.Combine(root, "build"));
            File.WriteAllText(Path.Combine(root, "README.md"), $"# {name}\n\nProjeto de portabilidade/homebrew para PS3.\n\n## Estrutura\n- `src/`: código-fonte\n- `assets/`: recursos do projeto\n- `build/`: saídas de compilação\n\nAinda configure a toolchain PS3 antes de compilar.\n");
            File.WriteAllText(Path.Combine(root, "src", "main.c"), "// Ponto de entrada de exemplo.\n// Este arquivo ainda não é um projeto compilável sem SDK/toolchain e configuração de build.\nint main(void)\n{\n    return 0;\n}\n");
            File.WriteAllText(Path.Combine(root, ".gitignore"), "build/\n*.o\n*.elf\n*.self\n*.pkg\n");
            MessageBox.Show("Estrutura de projeto criada com sucesso. O código de exemplo ainda precisa de toolchain e configuração de build.", "Projeto criado", MessageBoxButton.OK, MessageBoxImage.Information); ShowWorkspace();
        }
        catch (Exception ex) { MessageBox.Show("Não foi possível criar o projeto: " + ex.Message); }
    }

    private void ShowBuild()
    {
        SetPage("Build & Export", "A área de build será habilitada quando a toolchain estiver configurada.");
        PageContent.Children.Add(Card(new StackPanel { Children = { Txt("Build ainda não integrado", 18, true), Txt("Esta versão não executa comandos de compilação nem gera ELF, SELF ou PKG. Não seria seguro inventar comandos: o fluxo depende do SDK, do tipo de homebrew e das ferramentas instaladas.", 13, false, _muted), Txt("Próxima implementação: perfis de build detectados a partir do projeto, execução controlada de processos, captura de stdout/stderr, cancelamento e validação dos artefatos gerados.", 13, false, _muted) } }));
    }

    private void ShowHen()
    {
        SetPage("PS3 HEN Support", "Preparação para comunicação com o console pela rede local.");
        PageContent.Children.Add(Card(new StackPanel { Children = { Txt("Conexão FTP não implementada nesta versão", 17, true), Txt("O módulo futuro permitirá informar IP e porta do servidor FTP ativo no PS3, testar conexão, listar diretórios e transferir arquivos com confirmação. Não há conexão automática nem transferência nesta versão.", 13, false, _muted), Txt("Dica: mantenha PC e PS3 na mesma rede e habilite um servidor FTP compatível no console antes de transferir arquivos.", 12, false, _muted) } }));
    }

    private static void OpenUrl(string url)
    { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show("Não foi possível abrir o link: " + ex.Message); } }
}
