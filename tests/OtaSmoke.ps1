#requires -Version 5.1
[CmdletBinding()]
param([string]$ReleaseDir, [switch]$Online, [switch]$Standalone)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not $ReleaseDir) { $ReleaseDir = Join-Path $root 'dist' }
$dist = (Get-Item -LiteralPath $ReleaseDir).FullName
$manifest = [IO.File]::ReadAllText((Join-Path $dist 'update.manifest'))
if ($manifest -notmatch '(?m)^version=(\d+\.\d+\.\d+)$') { throw 'Build a signed release first.' }
$version = $Matches[1]
$arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WAOTP'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'WAOTP.lnk'
function Registration {
    $entry = Get-ItemProperty -LiteralPath $arp -ErrorAction SilentlyContinue
    $lnk = Get-Item -LiteralPath $link -ErrorAction SilentlyContinue
    $run = Get-Item -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue
    $login = if ($run) { $run.GetValue('WAOTP') }
    return ($entry | Select-Object DisplayVersion,InstallLocation,InstallerLanguage,StartupInitialized | ConvertTo-Json -Compress) + '|' + $lnk.LastWriteTimeUtc + '|' + $login
}
$before = Registration
$existing = @(Get-Process -Name WAOTP,CodeStrip -ErrorAction SilentlyContinue).Count
$dir = Join-Path ([IO.Path]::GetTempPath()) ('WAOTP OTA test ' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($dir)
$app = Join-Path $dir 'WAOTP.exe'
$keep = Join-Path $dir 'unrelated.txt'
$bundle = Join-Path $dir 'Assets'
$cache = Join-Path $dir 'cache'
$stdOut = Join-Path $dir 'stdout.txt'; $stdErr = Join-Path $dir 'stderr.txt'
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
Add-Type -Namespace WAOTP.OtaSmoke -Name Windows -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
private static extern System.IntPtr FindWindow(string cls,string title);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool PostMessage(System.IntPtr h,int m,System.IntPtr w,System.IntPtr l);
public static bool Running(string path) { return FindWindow(null,"WAOTP | "+path)!=System.IntPtr.Zero; }
public static void Close(string path) { var h=FindWindow(null,"WAOTP | "+path); if(h!=System.IntPtr.Zero) PostMessage(h,16,System.IntPtr.Zero,System.IntPtr.Zero); }
'@
function WaitUntil([scriptblock]$check, [string]$failure) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do { if (& $check) { return }; Start-Sleep -Milliseconds 100 } while ($clock.Elapsed.TotalSeconds -lt 12)
    throw $failure
}
try {
    [IO.File]::WriteAllText($keep,'keep')
    $fw = [Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
    $opts = @('/nologo','/target:exe','/codepage:65001','/optimize+','/warnaserror+',
        '/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Net.Http.dll','/r:Accessibility.dll',
        ('/win32manifest:'+(Join-Path $root 'src\application.manifest')),('/out:'+$app),
        ('/resource:'+(Join-Path $root 'ota\public-key.xml')+',WAOTP.Update.PublicKey'))
    $sources = foreach ($name in 'OtaFeed','OtaInstall','TrayUpdates','Language','CopyStrip','BannerMotion','BannerPalette','BannerShortcut') { Join-Path $root ('src\'+$name+'.cs') }
    & (Join-Path $fw 'csc.exe') @opts @sources (Join-Path $PSScriptRoot 'OtaClientSmoke.cs')
    if ($LASTEXITCODE) { throw 'Test client compile failed.' }
    if (-not $Standalone) {
        $null = [IO.Directory]::CreateDirectory($bundle)
        foreach ($leaf in 'Small.png','Store.png','Tile.png') { [IO.File]::WriteAllText((Join-Path $bundle $leaf),'old test asset') }
        [xml]$xml = [IO.File]::ReadAllText((Join-Path $root 'app\AppxManifest.xml'))
        $xml.Package.Identity.Version = '0.1.0.0'; $xml.Save((Join-Path $dir 'AppxManifest.xml'))
    }
    $mode = if ($Online) { 'online' } else { 'offline' }
    $p = Start-Process -FilePath $app -ArgumentList ($mode+' "'+$dist+'"') -WindowStyle Hidden -RedirectStandardOutput $stdOut -RedirectStandardError $stdErr -PassThru
    $null = $p.Handle # retain a waitable handle after this particular process exits
    while (-not $p.WaitForExit(500)) { if (((Get-Date)-$p.StartTime).TotalSeconds -gt 145) { throw 'Test client timed out.' } }
    $p.WaitForExit()
    Get-Content -LiteralPath $stdOut
    if ($p.ExitCode -ne 0) { throw ('Test client exit code [' + $p.ExitCode + ']: ' + [IO.File]::ReadAllText($stdErr)) }
    WaitUntil { try { return [Reflection.AssemblyName]::GetAssemblyName($app).Version.ToString(3) -eq $version } catch { return $false } } 'Setup did not replace the test client.'
    $zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $dist ("WAOTP-$version-portable.zip")))
    try {
        foreach ($file in $zip.Entries) {
            if ($Standalone -and $file.FullName -ne 'WAOTP.exe') { continue }
            $s = $file.Open(); $sha = [Security.Cryptography.SHA256]::Create()
            try { $hash = [BitConverter]::ToString($sha.ComputeHash($s)).Replace('-','') } finally { $s.Dispose(); $sha.Dispose() }
            if ((Get-FileHash -LiteralPath (Join-Path $dir $file.FullName)).Hash -ne $hash) { throw ('Incorrect updated file: '+$file.FullName) }
        }
    } finally { $zip.Dispose() }
    if ((Registration) -cne $before -or -not (Test-Path -LiteralPath $keep) -or (Test-Path -LiteralPath (Join-Path $dir 'Uninstall-WAOTP.exe'))) { throw 'Portable update altered registration or unrelated files.' }
    if ($Standalone -and (Test-Path -LiteralPath (Join-Path $dir 'AppxManifest.xml'))) { throw 'Standalone update added a package manifest.' }
    if ($existing -eq 0) { WaitUntil { [WAOTP.OtaSmoke.Windows]::Running($app) } 'New tray did not restart.' }
    Write-Host ("Verified signed $mode OTA 0.1.0 -> $version, including idle veto, payload replacement and preserved portable layout.")
} finally {
    # Only the synthetic instance / files under this fresh test directory.
    [WAOTP.OtaSmoke.Windows]::Close($app)
    WaitUntil { -not @(Get-Process -Name WAOTP -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $app }).Count } 'Test tray still running.'
    $cachedSetup = Join-Path $cache ("WAOTP-$version-Setup.exe")
    WaitUntil { -not @(Get-Process -Name ("WAOTP-$version-Setup") -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $cachedSetup }).Count } 'Test setup still running.'
    foreach ($path in @($app,$keep,$stdOut,$stdErr,$cachedSetup,(Join-Path $dir 'AppxManifest.xml'))) {
        if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path }
    }
    foreach ($leaf in 'Small.png','Store.png','Tile.png') {
        $path = Join-Path $bundle $leaf
        if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path }
    }
    foreach ($folder in $cache,$bundle,$dir) {
        if ((Test-Path -LiteralPath $folder -PathType Container) -and -not (Get-ChildItem -LiteralPath $folder -Force)) { [IO.Directory]::Delete($folder) }
    }
}
