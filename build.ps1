#requires -Version 5.1
[CmdletBinding()]
param([switch]$Test, [switch]$DesktopSmoke, [switch]$NotificationSmoke, [switch]$BrowserSmoke, [switch]$MotionProbe, [switch]$ClipboardHistorySmoke, [string]$OutputExe)
$ErrorActionPreference = 'Stop'
$fw = [Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$compiler = Join-Path $fw 'csc.exe'
$metadata = Join-Path $env:SystemRoot 'System32\WinMetadata'
if ([Environment]::Is64BitOperatingSystem -and -not [Environment]::Is64BitProcess) {
    $metadata = Join-Path $env:SystemRoot 'Sysnative\WinMetadata'
}
$app = Join-Path $PSScriptRoot 'app'
$assets = Join-Path $app 'Assets'
[void][IO.Directory]::CreateDirectory($assets)

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('WAOTP-build-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($scratch)
try {
    $icon = Join-Path $assets 'WAOTP.ico'
    $render = Join-Path $scratch 'MakeAssets.exe'
    $wpf = Join-Path $fw 'WPF'
    & $compiler /nologo /warnaserror+ /codepage:65001 /r:System.Xml.Linq.dll /r:System.Xaml.dll "/r:$wpf\WindowsBase.dll" "/r:$wpf\PresentationCore.dll" "/out:$render" (Join-Path $PSScriptRoot 'tools\MakeAssets.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Icon tool build failed.' }
    & $render (Join-Path $PSScriptRoot 'artwork') $assets $scratch
    if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed.' }
    $options = @('/nologo','/platform:anycpu','/optimize+','/codepage:65001','/warnaserror+')
    foreach ($name in 'WindowsBase','UIAutomationClient','UIAutomationTypes') {
        $options += '/r:' + (Join-Path $wpf ($name + '.dll'))
    }
    $options += '/resource:' + (Join-Path $PSScriptRoot 'ota\public-key.xml') + ',WAOTP.Update.PublicKey'
    $options += '/resource:' + (Join-Path $PSScriptRoot 'model\context.bin.gz') + ',WAOTP.Language.Context'
    $options += '/resource:' + (Join-Path $PSScriptRoot 'model\THIRD-PARTY-NOTICE.txt') + ',WAOTP.Language.License.txt'
    $options += '/resource:' + (Join-Path $scratch 'tray-black.ico') + ',WAOTP.Tray.Black'
    $options += '/resource:' + (Join-Path $scratch 'tray-white.ico') + ',WAOTP.Tray.White'
    foreach ($name in 'System.Runtime','System.Runtime.InteropServices.WindowsRuntime','System.Runtime.WindowsRuntime','System.ObjectModel','System.Drawing','System.Windows.Forms','System.Net.Http','Accessibility') {
        $options += '/r:' + (Join-Path $fw ($name + '.dll'))
    }
    foreach ($name in 'Windows.Foundation','Windows.UI','Windows.Data','Windows.ApplicationModel') {
        $options += '/r:' + (Join-Path $metadata ($name + '.winmd'))
    }
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
    $exe = if ($OutputExe) { [IO.Path]::GetFullPath($OutputExe) } else { Join-Path $app 'WAOTP.exe' }
    $manifest = Join-Path $PSScriptRoot 'src\application.manifest'
    & $compiler @options /target:winexe "/win32icon:$icon" "/win32manifest:$manifest" "/out:$exe" @sources
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    Write-Host "Built $exe"
    if ($Test) {
        $runner = Join-Path $scratch 'Checks.exe'
        $checks = Join-Path $PSScriptRoot 'tests\Checks.cs'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.Checks "/out:$runner" @sources $checks (Join-Path $PSScriptRoot 'tests\LoginStartupChecks.cs') (Join-Path $PSScriptRoot 'tests\ListenerLifetimeChecks.cs')
        if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
        & $runner
        if ($LASTEXITCODE -ne 0) { throw 'Checks failed.' }
        $runner = Join-Path $scratch 'MailReadingChecks.exe'
        & $compiler /nologo /codepage:65001 /warnaserror+ "/out:$runner" (Join-Path $PSScriptRoot 'tests\MailReadingChecks.cs')
        if ($LASTEXITCODE) { throw 'Mail role checks build failed.' }
        & $runner $exe
        if ($LASTEXITCODE) { throw 'Mail role checks failed.' }
        & $runner $exe (Join-Path $PSScriptRoot 'tests\semantic\notices.tsv') --verbose
        if ($LASTEXITCODE) { throw 'Announcement/credential contrast checks failed.' }
        & $runner $exe (Join-Path $PSScriptRoot 'tests\semantic\delivery-regressions.tsv') --verbose
        if ($LASTEXITCODE) { throw 'Delivery/reference regression checks failed.' }
        & $runner $exe (Join-Path $PSScriptRoot 'tests\semantic\audit-regressions.tsv') --verbose
        if ($LASTEXITCODE) { throw 'Audited notification regression checks failed.' }
        $runner = Join-Path $scratch 'ClipboardChecks.exe'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.ClipboardChecks "/out:$runner" (Join-Path $PSScriptRoot 'src\CodeClipboard.cs') (Join-Path $PSScriptRoot 'tests\ClipboardChecks.cs')
        if ($LASTEXITCODE -ne 0) { throw 'Clipboard checks build failed.' }
        & $runner
        if ($LASTEXITCODE -ne 0) { throw 'Isolated clipboard checks failed.' }
        & (Join-Path $PSScriptRoot 'tests\Test-Corpus.ps1')
        $runner = Join-Path $scratch 'ContextChecks.exe'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.ContextChecks "/out:$runner" @sources (Join-Path $PSScriptRoot 'tests\ContextChecks.cs')
        if ($LASTEXITCODE -ne 0) { throw 'Context test build failed.' }
        $evaluation = @('abstentions.tsv','holdout.tsv','reserved.tsv','scripts.tsv') | ForEach-Object { Join-Path $PSScriptRoot ('tests\semantic\'+$_) }
        & $runner @evaluation
        if ($LASTEXITCODE -ne 0) { throw 'Context checks failed.' }
        $runner = Join-Path $scratch 'OtaChecks.exe'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.OtaChecks "/out:$runner" @sources (Join-Path $PSScriptRoot 'tests\OtaChecks.cs')
        if ($LASTEXITCODE -ne 0) { throw 'OTA test build failed.' }
        & $runner
        if ($LASTEXITCODE -ne 0) { throw 'OTA checks failed.' }
    }
    if ($ClipboardHistorySmoke) {
        $runner = Join-Path $scratch 'ClipboardHistorySmoke.exe'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.ClipboardHistorySmoke "/out:$runner" (Join-Path $PSScriptRoot 'src\CodeClipboard.cs') (Join-Path $PSScriptRoot 'tests\ClipboardHistorySmoke.cs')
        if ($LASTEXITCODE -ne 0) { throw 'History smoke build failed.' }
        & $runner
        if ($LASTEXITCODE -ne 0) { throw 'Live clipboard history smoke did not run to completion.' }
    }
    if ($NotificationSmoke) {
        $runner = Join-Path $scratch 'NotificationUpdateSmoke.exe'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.NotificationUpdateSmoke "/win32manifest:$manifest" "/out:$runner" @sources (Join-Path $PSScriptRoot 'tests\NotificationUpdateSmoke.cs')
        if ($LASTEXITCODE) { throw 'Notification update test build failed.' }
        & $runner
        if ($LASTEXITCODE) { throw 'Live notification update check failed.' }
    }
    if ($DesktopSmoke) {
        $runner = Join-Path $scratch 'DesktopSmoke.exe'
        $smoke = Join-Path $PSScriptRoot 'tests\DesktopSmoke.cs'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.DesktopSmoke "/win32manifest:$manifest" "/out:$runner" @sources $smoke
        if ($LASTEXITCODE -ne 0) { throw 'Desktop test build failed.' }
        & $runner
        if ($LASTEXITCODE -ne 0) { throw 'Desktop notification check failed.' }
        $runner = Join-Path $scratch 'FocusedInputSmoke.exe'
        $ui = @('/r:System.Xaml.dll', "/r:$wpf\PresentationCore.dll", "/r:$wpf\PresentationFramework.dll", "/r:$wpf\WindowsFormsIntegration.dll")
        & $compiler @options @ui /target:exe /main:JTWorks.CodeStrip.FocusedInputSmoke "/win32manifest:$manifest" "/out:$runner" @sources (Join-Path $PSScriptRoot 'tests\FocusedInputSmoke.cs') (Join-Path $PSScriptRoot 'tests\BannerPointer.cs')
        if ($LASTEXITCODE -ne 0) { throw 'Focused field test build failed.' }
        & $runner
        if ($LASTEXITCODE -ne 0) { throw 'Focused field checks failed.' }
    }
    if ($BrowserSmoke) {
        $edge = @(${env:ProgramFiles(x86)}, $env:ProgramFiles, $env:LOCALAPPDATA) | Where-Object { $_ } |
            ForEach-Object { Join-Path $_ 'Microsoft\Edge\Application\msedge.exe' } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
        if (-not $edge) { throw 'BrowserSmoke requires Microsoft Edge.' }
        $runner = Join-Path $scratch 'BrowserInputSmoke.exe'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.BrowserInputSmoke "/win32manifest:$manifest" "/out:$runner" @sources (Join-Path $PSScriptRoot 'tests\BrowserInputSmoke.cs') (Join-Path $PSScriptRoot 'tests\BannerPointer.cs')
        if ($LASTEXITCODE -ne 0) { throw 'Browser test build failed.' }
        $profile = [IO.Directory]::CreateDirectory((Join-Path $scratch 'edge-profile')).FullName
        try {
            & $runner $edge (Join-Path $PSScriptRoot 'tests\browser-fields.html') $profile
            if ($LASTEXITCODE -ne 0) { throw 'Browser field checks failed.' }
        } finally {
            $profileDir = Get-Item -LiteralPath $profile
            if ($profileDir.FullName -ne (Join-Path $scratch 'edge-profile') -or $profileDir.Parent.FullName -ne $scratch -or
                ($profileDir.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected browser profile path.' }
            $dirs = New-Object 'System.Collections.Generic.Stack[System.IO.DirectoryInfo]'
            $dirs.Push($profileDir)
            while ($dirs.Count) {
                foreach ($entry in $dirs.Pop().GetFileSystemInfos()) {
                    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link in browser fixture profile.' }
                    if ($entry -is [IO.DirectoryInfo]) { $dirs.Push($entry) }
                }
            }
            for ($attempt = 0; $attempt -lt 8; $attempt++) {
                try { Remove-Item -LiteralPath $profileDir.FullName -Recurse -Force -ErrorAction Stop; break }
                catch [IO.IOException] { if ($attempt -eq 7) { throw }; Start-Sleep -Milliseconds 300 }
            }
        }
    }
    if ($MotionProbe) {
        $runner = Join-Path $scratch 'MotionProbe.exe'
        $probe = Join-Path $PSScriptRoot 'tests\MotionProbe.cs'
        & $compiler @options /target:exe /main:JTWorks.CodeStrip.MotionProbe "/win32manifest:$manifest" "/out:$runner" @sources $probe
        if ($LASTEXITCODE -ne 0) { throw 'Motion probe build failed.' }
        & $runner
        if ($LASTEXITCODE -ne 0) { throw 'Compositor frame check failed.' }
    }
} finally {
    # Only remove the known compiler outputs in the temporary directory we created.
    foreach ($leaf in 'tray-black.ico','tray-white.ico','MakeAssets.exe','Checks.exe','MailReadingChecks.exe','ClipboardChecks.exe','ClipboardHistorySmoke.exe','ContextChecks.exe','OtaChecks.exe','DesktopSmoke.exe','NotificationUpdateSmoke.exe','FocusedInputSmoke.exe','BrowserInputSmoke.exe','MotionProbe.exe') {
        $path = Join-Path $scratch $leaf
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    [IO.Directory]::Delete($scratch)
}
