$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'PS3PortStudio\PS3PortStudio.csproj'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host '.NET SDK não encontrado. Instale o .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0' -ForegroundColor Yellow
    exit 1
}
$version = dotnet --list-sdks
if (-not ($version -match '^8\.')) {
    Write-Host 'Atenção: instale o SDK .NET 8 para compilar este projeto.' -ForegroundColor Yellow
}
dotnet restore $project
if ($LASTEXITCODE -ne 0) { throw 'Falha no restore.' }
dotnet publish $project -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true
if ($LASTEXITCODE -ne 0) { throw 'Falha na publicação.' }
Write-Host 'Publicação concluída. Procure o executável em:' -ForegroundColor Green
Write-Host (Join-Path (Split-Path $project) 'bin\Release\net8.0-windows\win-x64\publish')
