# Publica as pastas portáteis de Windows e Linux ao lado deste script.
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Sdk = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
if (Test-Path $Sdk) {
    $env:PATH = (Join-Path $env:LOCALAPPDATA "Microsoft\dotnet") + ";" + $env:PATH
    $env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
}

function Publish-Portable {
    param(
        [Parameter(Mandatory = $true)][string]$Runtime
    )

    $Output = Join-Path $Root ("dist\CloudBackupPortable-" + $Runtime)
    if (Test-Path $Output) {
        Remove-Item $Output -Recurse -Force
    }

    dotnet publish (Join-Path $Root "src\CloudBackup.UI\CloudBackup.UI.csproj") `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $Output

    if ($LASTEXITCODE -ne 0) {
        throw "A publicação $Runtime falhou."
    }

    Get-ChildItem $Output -Filter *.pdb -Recurse -File | Remove-Item -Force
    Copy-Item (Join-Path $Root "samples\db_commands.example.json") (Join-Path $Output "db_commands.json") -Force
    Copy-Item (Join-Path $Root "packaging\README-PORTABLE.txt") (Join-Path $Output "README-PORTABLE.txt") -Force
}

Publish-Portable "win-x64"
Publish-Portable "linux-x64"
Write-Host "Pastas prontas em $(Join-Path $Root 'dist')"
