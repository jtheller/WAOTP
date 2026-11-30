#requires -Version 5.1
[CmdletBinding()]
param([string]$MakeNsis, [switch]$DesktopSmoke, [switch]$MotionProbe)
$ErrorActionPreference = 'Stop'

if (-not $MakeNsis) {
    $found = Get-Command makensis.exe -ErrorAction SilentlyContinue
    if ($found) { $MakeNsis = $found.Source }
    else {
        foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
            if (-not $base) { continue }
            $candidate = Join-Path $base 'NSIS\makensis.exe'
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { $MakeNsis = $candidate; break }
        }
    }
}
if (-not $MakeNsis) { throw 'Install Unicode NSIS 3 (3.12 tested), or pass -MakeNsis with the path to makensis.exe.' }
$compiler = (Get-Item -LiteralPath $MakeNsis -ErrorAction Stop).FullName
$dist = Join-Path $PSScriptRoot 'dist'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('WAOTP-package-' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($scratch)
try {
    $appExe = Join-Path $scratch 'WAOTP.exe'
    & (Join-Path $PSScriptRoot 'build.ps1') -Test -DesktopSmoke:$DesktopSmoke -MotionProbe:$MotionProbe -OutputExe $appExe
    $version = [Reflection.AssemblyName]::GetAssemblyName($appExe).Version.ToString(3)
    $null = [IO.Directory]::CreateDirectory($dist)
    $setup = Join-Path $dist ("WAOTP-$version-Setup.exe")
    $zip = Join-Path $dist ("WAOTP-$version-portable.zip")
    $hashes = Join-Path $dist 'SHA256SUMS.txt'
    & $compiler /INPUTCHARSET UTF8 /WX /V2 "/DVERSION=$version" "/DAPP_EXE=$appExe" "/DOUTPUT=$setup" (Join-Path $PSScriptRoot 'installer\WAOTP.nsi')
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }

    Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
    $zipTemp = Join-Path $scratch 'portable.zip'
    $archive = [IO.Compression.ZipFile]::Open($zipTemp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $app = Join-Path $PSScriptRoot 'app'
        foreach ($name in 'WAOTP.exe','AppxManifest.xml','Assets/Small.png','Assets/Store.png','Assets/Tile.png') {
            $file = if ($name -eq 'WAOTP.exe') { $appExe } else { Join-Path $app $name }
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file, $name)
        }
    } finally { $archive.Dispose() }
    [IO.File]::Copy($zipTemp, $zip, $true)
    $lines = foreach ($file in $setup, $zip) {
        (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($file)
    }
    [IO.File]::WriteAllLines($hashes, [string[]]$lines, [Text.Encoding]::ASCII)
    Write-Host ("Created installer, portable ZIP and SHA256SUMS.txt for WAOTP " + $version)
} finally {
    foreach ($name in 'WAOTP.exe','portable.zip') {
        $file = Join-Path $scratch $name
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($scratch)
}
