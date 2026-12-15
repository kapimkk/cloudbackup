# Confere o hash do executável, remove a marca da web e confia no certificado neste usuário.
# Não pede administrador: os repositórios são Cert:\CurrentUser\Root e TrustedPublisher.
param(
    [switch]$SkipTrust
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$SumsPath = Join-Path $Root "SHA256SUMS.txt"
$Executable = Join-Path $Root "CloudBackup.UI.exe"
$Certificate = Join-Path $Root "security\CloudBackupTrustedCert.cer"

if (-not (Test-Path -LiteralPath $SumsPath)) {
    throw "SHA256SUMS.txt não está nesta pasta. A cópia está incompleta."
}

if (-not (Test-Path -LiteralPath $Executable)) {
    throw "CloudBackup.UI.exe não está nesta pasta."
}

$checkedExe = $false
foreach ($line in Get-Content -LiteralPath $SumsPath) {
    $trimmed = $line.Trim()
    if ($trimmed.Length -eq 0 -or $trimmed.StartsWith("#")) {
        continue
    }

    if ($trimmed -notmatch '^([0-9A-Fa-f]{64})\s+\*?(.+)$') {
        throw "Linha inválida em SHA256SUMS.txt: $trimmed"
    }

    $expected = $Matches[1].ToUpperInvariant()
    $relative = $Matches[2].Trim().Replace('/', '\')
    $full = Join-Path $Root $relative
    if (-not (Test-Path -LiteralPath $full)) {
        throw "O arquivo listado em SHA256SUMS.txt não existe: $relative"
    }

    $actual = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -ne $expected) {
        throw "Hash diferente para '$relative'. O arquivo foi alterado e não será liberado."
    }

    if ($relative -eq "CloudBackup.UI.exe") {
        $checkedExe = $true
    }
}

if (-not $checkedExe) {
    throw "SHA256SUMS.txt não contém CloudBackup.UI.exe."
}

Write-Host "SHA-256 conferido. Os arquivos listados batem com SHA256SUMS.txt."

Get-ChildItem -LiteralPath $Root -Recurse -File | Unblock-File
Write-Host "Marca da web removida nesta pasta."

if ($SkipTrust) {
    Write-Host "Instalação do certificado ignorada."
    exit 0
}

if (-not (Test-Path -LiteralPath $Certificate)) {
    throw "O certificado público não está em security\CloudBackupTrustedCert.cer."
}

Import-Certificate -FilePath $Certificate -CertStoreLocation Cert:\CurrentUser\Root | Out-Null
Import-Certificate -FilePath $Certificate -CertStoreLocation Cert:\CurrentUser\TrustedPublisher | Out-Null
Write-Host "Certificado instalado para o usuário atual, em Autoridades Raiz Confiáveis e Editores Confiáveis."
Write-Host "O Windows pode pedir uma confirmação visual antes de concluir a raiz do usuário."
