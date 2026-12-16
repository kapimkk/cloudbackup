# Publica as pastas portáteis. No Windows, assina o executável e grava SHA256SUMS.txt.
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Sdk = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
if (Test-Path $Sdk) {
    $env:PATH = (Join-Path $env:LOCALAPPDATA "Microsoft\dotnet") + ";" + $env:PATH
    $env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
}

# Arquivos e pastas criados pelo uso. Ficam fora do SHA256SUMS e sobrevivem à republicação.
$UserDataNames = @("config.json", "db_commands.json", "credentials", "tokens", "backup", "logs", "staging", "temp")

function Publish-Portable {
    param(
        [Parameter(Mandatory = $true)][string]$Runtime
    )

    $Output = Join-Path $Root ("dist\CloudBackupPortable-" + $Runtime)

    # Os dados do usuário (configuração, credenciais, token, backups e logs) sobrevivem à republicação.
    $Preserved = Join-Path ([System.IO.Path]::GetTempPath()) ("cloudbackup-preserve-" + [Guid]::NewGuid().ToString("N"))
    $UserItems = $UserDataNames | Where-Object { $_ -ne "temp" }
    if (Test-Path $Output) {
        New-Item -ItemType Directory -Force -Path $Preserved | Out-Null
        foreach ($item in $UserItems) {
            $source = Join-Path $Output $item
            if (Test-Path -LiteralPath $source) {
                Copy-Item -LiteralPath $source -Destination (Join-Path $Preserved $item) -Recurse -Force
            }
        }
        Get-ChildItem -LiteralPath $Output -Filter "client_secret*.json" -File | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $Preserved $_.Name) -Force
        }
        Remove-Item $Output -Recurse -Force
    }

    try {
        Invoke-PortablePublish -Runtime $Runtime -Output $Output
    }
    finally {
        if (Test-Path -LiteralPath $Preserved) {
            New-Item -ItemType Directory -Force -Path $Output | Out-Null
            Get-ChildItem -LiteralPath $Preserved | ForEach-Object {
                Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $Output $_.Name) -Recurse -Force
            }
            Remove-Item -LiteralPath $Preserved -Recurse -Force
            Write-Host "Dados do usuário preservados em $Output"
        }
    }
}

function Invoke-PortablePublish {
    param(
        [Parameter(Mandatory = $true)][string]$Runtime,
        [Parameter(Mandatory = $true)][string]$Output
    )

    dotnet publish (Join-Path $Root "src\CloudBackup.UI\CloudBackup.UI.csproj") `
        -c Release `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=false `
        -p:EnableCompressionInSingleFile=false `
        -p:IncludeAllContentForSelfExtract=false `
        -p:Deterministic=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $Output

    if ($LASTEXITCODE -ne 0) {
        throw "A publicação $Runtime falhou."
    }

    Get-ChildItem $Output -Filter *.pdb -Recurse -File -ErrorAction SilentlyContinue | Remove-Item -Force
    Copy-Item (Join-Path $Root "samples\db_commands.example.json") (Join-Path $Output "db_commands.json") -Force
    Copy-Item (Join-Path $Root "packaging\README-PORTABLE.txt") (Join-Path $Output "README-PORTABLE.txt") -Force
    Copy-Item (Join-Path $Root "docs\chaves-json.md") (Join-Path $Output "chaves-json.md") -Force
    Copy-Item (Join-Path $Root "docs\conta-google.md") (Join-Path $Output "conta-google.md") -Force
}

function Get-OrCreateCodeSigningCertificate {
    $CertDir = Join-Path $Root "certs"
    $Pfx = Join-Path $CertDir "CloudBackupCodeSign.pfx"
    $PasswordFile = Join-Path $CertDir "CloudBackupCodeSign.password.txt"
    New-Item -ItemType Directory -Force -Path $CertDir | Out-Null

    if ((Test-Path -LiteralPath $Pfx) -and (Test-Path -LiteralPath $PasswordFile)) {
        $plain = (Get-Content -LiteralPath $PasswordFile -Raw).Trim()
        $secure = ConvertTo-SecureString $plain -AsPlainText -Force
        return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(
            $Pfx,
            $secure,
            [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable)
    }

    if (Test-Path -LiteralPath $Pfx) {
        throw "O certificado $Pfx existe, mas a senha em certs\CloudBackupCodeSign.password.txt não foi encontrada."
    }

    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $bytes = New-Object byte[] 32
    $rng.GetBytes($bytes)
    $plain = [Convert]::ToBase64String($bytes)
    Set-Content -LiteralPath $PasswordFile -Value $plain -Encoding ascii -NoNewline
    $secure = ConvertTo-SecureString $plain -AsPlainText -Force
    $created = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject "CN=CloudBackupPortable Trusted Publisher" `
        -CertStoreLocation Cert:\CurrentUser\My `
        -KeyAlgorithm RSA `
        -KeyLength 4096 `
        -HashAlgorithm SHA256 `
        -KeyExportPolicy Exportable `
        -NotAfter (Get-Date).AddYears(5)

    Export-PfxCertificate -Cert $created -FilePath $Pfx -Password $secure | Out-Null
    return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(
        $Pfx,
        $secure,
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable)
}

function Sign-PortableExecutable {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)]$Certificate
    )

    $signed = $null
    try {
        $signed = Set-AuthenticodeSignature -FilePath $Path -Certificate $Certificate -HashAlgorithm SHA256 -TimestampServer "http://timestamp.digicert.com"
    }
    catch {
        Write-Warning "Carimbo de tempo indisponível. A assinatura segue sem ele. $($_.Exception.Message)"
    }

    if ($null -eq $signed -or $null -eq $signed.SignerCertificate) {
        $signed = Set-AuthenticodeSignature -FilePath $Path -Certificate $Certificate -HashAlgorithm SHA256
    }

    if ($null -eq $signed.SignerCertificate) {
        throw "A assinatura não foi gravada em $Path. $($signed.StatusMessage)"
    }

    return $signed
}

function Write-Sha256Sums {
    param([Parameter(Mandatory = $true)][string]$Output)

    $sums = Join-Path $Output "SHA256SUMS.txt"
    $lines = New-Object System.Collections.Generic.List[string]
    $files = Get-ChildItem -LiteralPath $Output -Recurse -File | Sort-Object FullName
    foreach ($file in $files) {
        if ($file.Name -eq "SHA256SUMS.txt") {
            continue
        }

        $relative = $file.FullName.Substring($Output.Length).TrimStart('\', '/')
        $relative = $relative.Replace('\', '/')
        $first = $relative.Split('/')[0]
        if ($UserDataNames -contains $first -or $first -like "client_secret*.json") {
            continue
        }
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $lines.Add("$hash  $relative")
    }

    Set-Content -LiteralPath $sums -Value $lines -Encoding utf8
}

Publish-Portable "win-x64"
Publish-Portable "linux-x64"

$WindowsOutput = Join-Path $Root "dist\CloudBackupPortable-win-x64"
$Executable = Join-Path $WindowsOutput "CloudBackup.exe"
if (-not (Test-Path -LiteralPath $Executable)) {
    throw "A publicação do Windows não gerou CloudBackup.exe."
}

Copy-Item (Join-Path $Root "packaging\verify-and-trust.ps1") (Join-Path $WindowsOutput "verify-and-trust.ps1") -Force
Copy-Item (Join-Path $Root "packaging\trust-this-pc.bat") (Join-Path $WindowsOutput "trust-this-pc.bat") -Force

$Certificate = Get-OrCreateCodeSigningCertificate
$Security = Join-Path $WindowsOutput "security"
New-Item -ItemType Directory -Force -Path $Security | Out-Null
Export-Certificate -Cert $Certificate -FilePath (Join-Path $Security "CloudBackupTrustedCert.cer") -Type CERT | Out-Null
$signature = Sign-PortableExecutable -Path $Executable -Certificate $Certificate
Write-Sha256Sums -Output $WindowsOutput

Write-Host "Assinatura: $($signature.Status)"
Write-Host $signature.StatusMessage
Write-Host "Pastas prontas em $(Join-Path $Root 'dist')"
