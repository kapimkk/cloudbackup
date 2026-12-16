# Decide a versão da próxima release.
#
# - A base é <Version> do Directory.Build.props.
# - Se a base ainda não tem tag e é maior que todas as tags, ela é usada (ex.: subir para 1.5.0).
# - Senão, soma 1 no último número da maior tag (v1.4.0 -> v1.4.1 -> v1.4.2...).
# - Se o commit atual já tem uma tag vX.Y.Z, não há nada a publicar.
#
# Saída: version=..., previous=..., skip=true|false (no formato do GITHUB_OUTPUT).
param(
    [string]$PropsPath = "Directory.Build.props",
    [string[]]$Tags,
    [string[]]$HeadTags
)

$ErrorActionPreference = "Stop"

function ConvertTo-Version([string]$text) {
    if ($text -match '^v?(\d+)\.(\d+)\.(\d+)$') {
        return [Version]::new([int]$Matches[1], [int]$Matches[2], [int]$Matches[3])
    }
    return $null
}

[xml]$props = Get-Content $PropsPath
$baseText = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$base = ConvertTo-Version $baseText
if ($null -eq $base) { throw "Versão inválida em ${PropsPath}: $baseText" }

if ($null -eq $Tags) { $Tags = @(git tag --list "v*") }
if ($null -eq $HeadTags) { $HeadTags = @(git tag --points-at HEAD --list "v*") }

$released = @($Tags | ForEach-Object { ConvertTo-Version $_ } | Where-Object { $_ } | Sort-Object -Descending)
$latest = $released | Select-Object -First 1
$previous = if ($latest) { "v" + $latest.ToString(3) } else { "" }

$onHead = @($HeadTags | Where-Object { ConvertTo-Version $_ })
if ($onHead.Count -gt 0) {
    "version=" + (ConvertTo-Version $onHead[0]).ToString(3)
    "previous=$previous"
    "skip=true"
    return
}

if ($null -eq $latest -or ($base -gt $latest)) {
    $next = $base
}
else {
    $next = [Version]::new($latest.Major, $latest.Minor, $latest.Build + 1)
}

"version=" + $next.ToString(3)
"previous=$previous"
"skip=false"
