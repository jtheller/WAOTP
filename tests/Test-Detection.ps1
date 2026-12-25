#requires -Version 5.1
[CmdletBinding()]
param([string[]]$Corpus, [string[]]$Providers, [string]$Application, [switch]$RolesMatrix, [switch]$DesktopNoise, [int]$NoiseBudget = -1, [switch]$Bench, [switch]$ShowLimits, [switch]$VerboseOutput)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$exe = Join-Path ([IO.Path]::GetTempPath()) ('WAOTP-eval-' + [guid]::NewGuid().ToString('N') + '.exe')
try {
    $csc = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
    $model = Join-Path $root 'model\context.bin.gz'
    $resource = '/resource:' + $model + ',WAOTP.Language.Context'
    $readers = @('Lexicon','LexicalModel','MessageAnalysis','CodeReader') | ForEach-Object { Join-Path $root ('src\' + $_ + '.cs') }
    & $csc /nologo /codepage:65001 /optimize+ /warnaserror+ "/out:$exe" $resource @readers (Join-Path $PSScriptRoot 'DetectionEval.cs')
    if ($LASTEXITCODE) { throw 'Detection evaluation runner build failed.' }

    $evalArgs = @()
    if ($Application) { $evalArgs += @('--assembly', (Get-Item -LiteralPath $Application).FullName) }
    if ($RolesMatrix) { $evalArgs += '--roles-matrix' }
    if ($Bench) { $evalArgs += @('--bench', '--model-path', $model) }
    if ($ShowLimits) { $evalArgs += '--show-limits' }
    if ($VerboseOutput) { $evalArgs += '--verbose' }
    $evalArgs += @('--limits', (Join-Path $PSScriptRoot 'detection\known-limits.tsv'))

    if ($DesktopNoise) {
        $evalArgs += (Join-Path $PSScriptRoot 'detection\desktop-noise.tsv')
        if ($NoiseBudget -ge 0) { $evalArgs += @('--noise-budget', [string]$NoiseBudget) }
    } elseif (-not $Corpus -and -not $Providers) {
        foreach ($suite in 'core.tsv','multilingual.tsv','roles.tsv','quotes.tsv') {
            $evalArgs += (Join-Path $PSScriptRoot ('detection\' + $suite))
        }
    }
    foreach ($c in $Corpus) { $evalArgs += @('--corpus', (Get-Item -LiteralPath $c).FullName) }
    foreach ($p in $Providers) { $evalArgs += @('--providers', (Get-Item -LiteralPath $p).FullName) }

    & $exe @evalArgs
    if ($LASTEXITCODE) { throw 'Detection evaluation failed.' }
} finally {
    if (Test-Path -LiteralPath $exe -PathType Leaf) { Remove-Item -LiteralPath $exe }
}
