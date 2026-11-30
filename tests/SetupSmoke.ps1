#requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Installer)
$ErrorActionPreference = 'Stop'
$setup = Get-Item -LiteralPath $Installer
$expectedVersion = $setup.VersionInfo.ProductVersion
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WAOTP'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function GetStartup {
    $run = Get-Item -LiteralPath $runKey -ErrorAction SilentlyContinue
    if ($run) { $run.GetValue('WAOTP') }
}
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'WAOTP.lnk'
if ((Test-Path -LiteralPath $key) -or (Test-Path -LiteralPath $shortcut) -or ($null -ne (GetStartup)) -or
    (Get-Process -Name WAOTP,CodeStrip -ErrorAction SilentlyContinue)) {
    throw 'Use a clean test account with no WAOTP installation, shortcut or running instance.'
}
$dir = Join-Path ([IO.Path]::GetTempPath()) ('WAOTP setup test ' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($dir)
$app = Join-Path $dir 'WAOTP.exe'
$loginCommand = '"' + $app + '"'
$uninstaller = Join-Path $dir 'Uninstall-WAOTP.exe'
$sentinel = Join-Path $dir 'keep-this-user-file.txt'
[IO.File]::WriteAllText($sentinel, 'This file does not belong to the installer.')
Add-Type -Namespace WAOTP.Test -Name Desktop -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
private static extern System.IntPtr FindWindow(string cls, string title);
public static bool Ready(string path) { return FindWindow(null, "WAOTP | " + path) != System.IntPtr.Zero; }
'@
function RunSetup([string]$exe, [string]$arguments) {
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw ('Setup exit code: ' + $process.ExitCode) }
}
function WaitUntil([scriptblock]$check, [string]$failure) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $check) { return }
        Start-Sleep -Milliseconds 100
    } while ($clock.Elapsed.TotalSeconds -lt 8)
    throw $failure
}
function StartTray {
    $process = Start-Process -FilePath $app -WindowStyle Hidden -PassThru
    WaitUntil { [WAOTP.Test.Desktop]::Ready($app) } 'The installed tray did not start.'
    $process.Refresh()
    if ($process.HasExited -or $process.MainWindowHandle -ne [IntPtr]::Zero) { throw 'Expected a running tray without a main window.' }
    return $process
}
try {
    # NSIS expects /D= last, without quotes, including when the directory contains spaces.
    RunSetup $setup.FullName ("/S /LANG=zh-CN /D=" + $dir)
    $entry = Get-ItemProperty -LiteralPath $key
    if ($entry.InstallLocation -ne $dir -or $entry.DisplayVersion -ne $expectedVersion -or
        $entry.InstallerLanguage -ne '2052' -or -not (Test-Path -LiteralPath $app)) { throw 'Chinese installation metadata mismatch.' }
    $shell = New-Object -ComObject WScript.Shell
    if (-not (Test-Path -LiteralPath $shortcut) -or $shell.CreateShortcut($shortcut).TargetPath -ne $app) {
        throw 'Start menu shortcut did not resolve to the installed executable.'
    }
    if ((GetStartup) -cne $loginCommand) { throw 'Silent setup did not register the quoted executable for login before first launch.' }
    $first = StartTray
    Remove-ItemProperty -LiteralPath $runKey -Name 'WAOTP'
    RunSetup $setup.FullName ("/S /LANG=en /D=" + $dir)
    if (-not $first.HasExited -or $first.ExitCode -ne 0 -or (Get-ItemProperty -LiteralPath $key).InstallerLanguage -ne '1033') {
        throw 'Upgrade did not close the running copy cleanly and apply the English selection.'
    }
    $second = StartTray
    if ($null -ne (GetStartup)) { throw 'Setup or the relaunched tray re-enabled an opted-out startup entry.' }
    $null = New-ItemProperty -LiteralPath $runKey -Name 'WAOTP' -Value $loginCommand -PropertyType String
    RunSetup $uninstaller '/S'
    WaitUntil { -not (Test-Path -LiteralPath $key) -and -not (Test-Path -LiteralPath $uninstaller) } 'Uninstaller did not finish.'
    if (-not $second.HasExited -or $second.ExitCode -ne 0 -or (Test-Path -LiteralPath $shortcut) -or
        (Test-Path -LiteralPath $app) -or ($null -ne (GetStartup)) -or -not (Test-Path -LiteralPath $sentinel)) { throw 'Uninstall left a startup entry or did not preserve the expected files.' }
    Write-Host 'Verified default login startup, opt-out across reinstall, bilingual setup and uninstall cleanup.'
} finally {
    $entry = Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue
    if ($entry -and $entry.InstallLocation -eq $dir -and (Test-Path -LiteralPath $uninstaller)) { RunSetup $uninstaller '/S' }
    if ((GetStartup) -ceq $loginCommand) { Remove-ItemProperty -LiteralPath $runKey -Name 'WAOTP' }
    if (Test-Path -LiteralPath $sentinel) { Remove-Item -LiteralPath $sentinel }
    if (-not (Get-ChildItem -LiteralPath $dir -Force)) { [IO.Directory]::Delete($dir) }
}
