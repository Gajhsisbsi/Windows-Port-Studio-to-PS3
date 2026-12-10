# PS3 PORT Studio — versão 0.2.0 (base funcional)

Aplicativo Windows em C# / WPF / .NET 8.

## O que funciona nesta versão
- Interface desktop escura com navegação entre módulos.
- Tool Manager: procura executáveis no PATH e tenta consultar `--version`.
- Porting Academy: trilha introdutória e links oficiais do PS3DEV/PSL1GHT.
- Workspace: cria pastas de projeto, README, `src/main.c` e `.gitignore` em `Documentos/PS3PortStudio/Projects`.
- Dashboard: contagem de projetos existentes.

## O que ainda NÃO funciona / não está implementado
- Instalação automatizada de SDK/toolchain.
- Build real para PS3; geração de ELF/SELF/PKG.
- FTP para PS3 HEN.
- Editor de código integrado.

O `main.c` criado é apenas um ponto de partida e não compila sozinho para PS3.

## Requisitos para compilar no Windows
- Windows 10/11
- .NET 8 SDK com workload/targeting pack de WPF

Abra `PS3PortStudio.sln` no Visual Studio 2022 ou execute na pasta do `.csproj`:

```powershell
dotnet restore
dotnet build -c Release
```

Para publicar um executável self-contained x64:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true
```

Saída esperada em `bin/Release/net8.0-windows/win-x64/publish/`.

## Limitação do ambiente de criação
Este pacote contém o projeto-fonte. O ambiente em que foi montado não possui o SDK .NET/compilador Windows, portanto o EXE não foi compilado nem testado em execução aqui.

Também há um script `Build-Windows.ps1`: no Windows com .NET 8 SDK instalado, execute no PowerShell:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\Build-Windows.ps1
```

## Depuração pelo Visual Studio Code

1. Instale o **.NET 8 SDK** e a extensão **C#** (Microsoft).
2. No VS Code, use **Arquivo > Abrir Pasta** e selecione a pasta `PS3PortStudio` que contém este README.
3. Abra **Executar e Depurar** e selecione `PS3 PORT Studio (.NET 8 WPF)`.
4. Pressione F5. A tarefa de pré-lançamento compila o projeto antes de iniciar a depuração.

O alvo de depuração é o assembly `.dll` gerado pelo build, não um `.exe` pré-existente. O executável Windows é gerado por `dotnet publish` usando o script `Build-Windows.ps1`.
