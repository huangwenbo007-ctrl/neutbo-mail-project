# Read-only release check. Run from any directory with PowerShell 7 and curl.
# No GitHub credentials, installers or client data are needed.
#Requires -Version 7.0
[CmdletBinding()]
param(
    [string] $WindowsFile,
    [string] $AndroidFile
)
$ErrorActionPreference = 'Stop'
$repo = 'huangwenbo007-ctrl/neutbo-mail-project'
$prefix = "https://github.com/$repo/releases/download/"
$curl = (Get-Command curl -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$root = Split-Path -Parent $PSScriptRoot

function Get-PublicText([string] $Url) {
    $file = New-TemporaryFile
    try {
        $status = & $curl -q --silent --show-error --fail --proto '=https' --connect-timeout 10 --max-time 30 --retry 2 --retry-all-errors --output $file.FullName --write-out '%{http_code}' $Url
        if ($LASTEXITCODE -ne 0 -or $status -ne '200') { throw "Expected a direct HTTP 200 for $Url (received $status)." }
        return [IO.File]::ReadAllText($file.FullName)
    } finally {
        Remove-Item -LiteralPath $file.FullName
    }
}

function Get-Links([string] $Text, [string] $Source, [bool] $Html) {
    $pattern = if ($Html) { '(?i)\bhref\s*=\s*["'']([^"'']+\.(?:apk|exe))["'']' }
               else { '(?i)\]\(([^)\s]+\.(?:apk|exe))\)' }
    $links = @{}
    foreach ($hit in [regex]::Matches($Text, $pattern)) {
        $url = $hit.Groups[1].Value
        if (!$url.StartsWith($prefix, [StringComparison]::Ordinal) -or
            $url.Substring($prefix.Length) -cnotmatch '^([a-zA-Z0-9][a-zA-Z0-9._-]*)/(Neutbo_Mail_[a-zA-Z0-9._-]+\.(exe|apk))$') {
            throw "$Source contains an unexpected download target."
        }
        $kind = $Matches[3]
        if ($links.ContainsKey($kind)) { throw "$Source contains multiple $kind links." }
        $links[$kind] = @{ Url = $url; Tag = $Matches[1]; Name = $Matches[2] }
    }
    if ($links.Count -ne 2) { throw "$Source needs one EXE and one APK link." }
    return $links
}

function Compare-Links($Reference, $Actual, [string] $Source) {
    foreach ($kind in 'exe', 'apk') {
        if ($Reference[$kind].Url -cne $Actual[$kind].Url) { throw "The $kind link in $Source differs from README.md." }
    }
}

$reference = Get-Links ([IO.File]::ReadAllText((Join-Path $root 'README.md'))) 'README.md' $false
$english = Get-Links ([IO.File]::ReadAllText((Join-Path $root 'README-en.md'))) 'README-en.md' $false
Compare-Links $reference $english 'README-en.md'
foreach ($url in 'https://mail.neutbo.com/', 'https://mail.neutbo.com/about') {
    Compare-Links $reference (Get-Links (Get-PublicText $url) $url $true) $url
}

$files = @{ exe = $WindowsFile; apk = $AndroidFile }
foreach ($kind in 'exe', 'apk') {
    $target = $reference[$kind]
    $release = Get-PublicText "https://api.github.com/repos/$repo/releases/tags/$($target.Tag)" | ConvertFrom-Json
    if ($release.draft -or $release.prerelease -or $release.tag_name -cne $target.Tag) {
        throw "Unexpected release for $($target.Tag)."
    }
    $assets = @($release.assets | Where-Object { $_.name -ceq $target.Name })
    if ($assets.Count -ne 1) { throw "Expected exactly one GitHub asset for $($target.Name)." }
    $asset = $assets[0]
    if ($asset.state -ne 'uploaded' -or $asset.browser_download_url -cne $target.Url -or
        $asset.size -le 0 -or $asset.digest -notmatch '^sha256:[a-f0-9]{64}$') {
        throw "Missing or inconsistent metadata for $($target.Name)."
    }
    $checked = $false
    if ($files[$kind]) {
        $file = Get-Item -LiteralPath $files[$kind]
        if ($file.Length -ne $asset.size -or "sha256:$((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash)" -ne $asset.digest) {
            throw "Size or SHA-256 differs from GitHub for $($target.Name)."
        }
        $checked = $true
    }
    [pscustomobject]@{ Asset = $asset.name; Bytes = $asset.size; Digest = $asset.digest; LocalFileVerified = $checked }
}
