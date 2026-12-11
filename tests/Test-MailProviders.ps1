#requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Application)
$ErrorActionPreference='Stop'
$app=(Get-Item -LiteralPath $Application).FullName
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$scratch=Join-Path $base ('WAOTP-mail-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($scratch)
try {
    $cache=Join-Path $scratch 'source'
    $runner=Join-Path $scratch 'Checks.exe'
    $csc=Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
    & $csc /nologo /codepage:65001 /warnaserror+ "/out:$runner" (Join-Path $PSScriptRoot 'MailReadingChecks.cs')
    if ($LASTEXITCODE) { throw 'Failed to build the mail checker.' }
    $suites=@(
        @{ Name='first'; Args=@(); Digest='5c185d1002e0e45594c26a9ab0ebaafaf94eaa6f4a1b9161e10be2672336bda0' },
        @{ Name='second'; Args=@('--second'); Digest='a9a7e802745eccee160e026b06db344ffb4e4fbae602e2b55debcf8c2ac3c32e' },
        @{ Name='final'; Args=@('--final'); Digest='d2f0de927ac1d2183c6bc09b713a854786afaeeb4e0bcda6ba33617d9bb9ffb3' },
        @{ Name='references'; Args=@(); Render='render-references.py'; Digest='fb0b7dfc323491667ddcc869acbdc16ae749a4568594a85a0090ba10cc2756e4' }
    )
    $all=Join-Path $scratch 'all.tsv'
    foreach ($suite in $suites) {
        $file=Join-Path $scratch ($suite.Name+'.tsv')
        $flags=$suite.Args
        $render = if ($suite.Render) { $suite.Render } else { 'render.py' }
        & python -B (Join-Path $PSScriptRoot ('mail-holdout\'+$render)) --cache $cache --output $file @flags
        if ($LASTEXITCODE -or (Get-FileHash -LiteralPath $file).Hash -ne $suite.Digest) {
            throw ('Could not reproduce the pinned mail inputs: '+$suite.Name)
        }
        [IO.File]::AppendAllText($all,[IO.File]::ReadAllText($file),[Text.UTF8Encoding]::new($false))
    }
    & $runner $app $all
    if ($LASTEXITCODE) { throw 'Provider email regression: a code was missed, misidentified, or shown when no code was present.' }
} finally {
    $item=Get-Item -LiteralPath $scratch
    if ($item.Parent.FullName -ne $base -or $item.Name -notmatch '^WAOTP-mail-[0-9a-f]{32}$' -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected mail fixture directory.' }
    Remove-Item -LiteralPath $item.FullName -Recurse -Force
}
