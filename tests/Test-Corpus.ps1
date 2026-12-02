#requires -Version 5.1
[CmdletBinding()]
param([string[]]$Corpus, [switch]$ShowFailures, [switch]$PublicBenchmark)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if (-not $Corpus) { $Corpus=@((Join-Path $PSScriptRoot 'corpus\formats.tsv')) }
$files=@(foreach ($f in $Corpus) { (Get-Item -LiteralPath $f).FullName })
$exe=Join-Path ([IO.Path]::GetTempPath()) ('WAOTP-corpus-test-'+[guid]::NewGuid().ToString('N')+'.exe')
try {
    $csc=Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
    $resource='/resource:'+(Join-Path $root 'model\context.bin.gz')+',WAOTP.Language.Context'
    & $csc /nologo /codepage:65001 /optimize+ /warnaserror+ "/out:$exe" $resource (Join-Path $root 'src\CodeReader.cs') (Join-Path $root 'src\MessageContext.cs') (Join-Path $root 'src\SemanticReader.cs') (Join-Path $root 'src\ContextModel.cs') (Join-Path $PSScriptRoot 'CorpusChecks.cs')
    if ($LASTEXITCODE) { throw 'Corpus runner build failed.' }
    if ($ShowFailures) { $files+='--verbose' }
    if ($PublicBenchmark) { $files+='--known-misses='+(Join-Path $PSScriptRoot 'corpus\known-abstentions.tsv') }
    & $exe @files
    if ($LASTEXITCODE) { throw 'The extraction corpus did not pass.' }
} finally {
    if (Test-Path -LiteralPath $exe -PathType Leaf) { Remove-Item -LiteralPath $exe }
}
