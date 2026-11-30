#requires -Version 5.1
# Publish a tagged build atomically: no client sees "latest" before both signed
# metadata files and the version-pinned installer are present and verified.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][ValidatePattern('^v(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$')][string]$Tag, [switch]$VerifyOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dist = Join-Path $root 'dist'
$version = $Tag.Substring(1)
$repo = 'https://api.github.com/repos/jtheller/WAOTP'
$setup = "WAOTP-$version-Setup.exe"; $zip = "WAOTP-$version-portable.zip"
$names = $setup,$zip,'SHA256SUMS.txt','update.manifest','update.manifest.sig'
$files = @{}
foreach ($name in $names) {
    $f = Get-Item -LiteralPath (Join-Path $dist $name)
    $files[$name] = @{ File=$f; Hash=(Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
}
$csp = [Security.Cryptography.CspParameters]::new(24)
$csp.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
$rsa = [Security.Cryptography.RSACryptoServiceProvider]::new($csp)
try {
    $rsa.PersistKeyInCsp = $false
    $rsa.FromXmlString([IO.File]::ReadAllText((Join-Path $root 'ota\public-key.xml')))
    $data = [IO.File]::ReadAllBytes($files['update.manifest'].File.FullName)
    if (-not $rsa.VerifyData($data,[Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'),[IO.File]::ReadAllBytes($files['update.manifest.sig'].File.FullName))) { throw 'Invalid OTA signature.' }
} finally { $rsa.Dispose() }
$lines = 'WAOTP-Update-1',"version=$version","file=$setup",('size='+$files[$setup].File.Length),('sha256='+$files[$setup].Hash)
if ([Text.Encoding]::ASCII.GetString($data) -cne (($lines -join [char]10) + [char]10) -or $files[$setup].File.VersionInfo.ProductVersion -cne $version) { throw 'Manifest does not describe this installer.' }
$sums = [IO.File]::ReadAllLines($files['SHA256SUMS.txt'].File.FullName)
if ($sums.Length -ne 2 -or $sums[0] -cne ($files[$setup].Hash+'  '+$setup) -or $sums[1] -cne ($files[$zip].Hash+'  '+$zip)) { throw 'Checksum file does not describe these assets.' }
$notes = [IO.File]::ReadAllText((Join-Path $root ("docs\releases\"+$Tag+'.md')))
if ($VerifyOnly) { Write-Host ('Verified signed local release '+$Tag); return }
$sha = (git -C $root rev-parse HEAD).Trim()
$tagCommit = (git -C $root rev-parse --verify ($Tag+'^{commit}'))
if ($LASTEXITCODE -ne 0 -or $tagCommit -cne $sha -or (git -C $root status --porcelain)) { throw 'Publish from a clean checkout at the specified tag.' }

$token = $env:GH_TOKEN
if (-not $token) { $token = $env:GITHUB_TOKEN }
if (-not $token) {
    $query = "protocol=https"+[char]10+"host=github.com"+[char]10+[char]10
    $oldInteractive=$env:GCM_INTERACTIVE; $oldPrompt=$env:GIT_TERMINAL_PROMPT
    try {
        $env:GCM_INTERACTIVE='never'; $env:GIT_TERMINAL_PROMPT='0'
        $record = $query | git credential fill | ConvertFrom-StringData
        if ($LASTEXITCODE -ne 0 -or -not $record.password) { throw 'No GitHub release credential available.' }
        $token = $record.password
    } finally { $env:GCM_INTERACTIVE=$oldInteractive; $env:GIT_TERMINAL_PROMPT=$oldPrompt }
}
$headers = @{ Authorization=('Bearer '+$token); 'User-Agent'='WAOTP-release'; Accept='application/vnd.github+json'; 'X-GitHub-Api-Version'='2022-11-28' }
$remote = Invoke-RestMethod ($repo+'/commits/'+$Tag) -Headers $headers -TimeoutSec 25
if ($remote.sha -cne $sha) { throw 'Push the verified tag before publishing.' }
$releases = @(Invoke-RestMethod ($repo+'/releases?per_page=100') -Headers $headers -TimeoutSec 25 | ForEach-Object { $_ })
$draft = $releases | Where-Object { $_.tag_name -ceq $Tag } | Select-Object -First 1
if ($draft -and -not $draft.draft) { throw 'That release is already public; published releases are not replaced.' }
if (-not $draft) {
    $body = @{tag_name=$Tag; target_commitish=$sha; name=('WAOTP '+$version); body=$notes; draft=$true; prerelease=$false} | ConvertTo-Json -Compress
    $draft = Invoke-RestMethod ($repo+'/releases') -Method Post -Headers $headers -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body)) -TimeoutSec 30
}
$upload = [uri]($draft.upload_url.Split('{')[0])
if (-not $draft.draft -or $draft.tag_name -cne $Tag -or $upload.Scheme -cne 'https' -or $upload.Host -cne 'uploads.github.com') { throw 'Unexpected draft or upload destination.' }
foreach ($name in $names) {
    $asset = $draft.assets | Where-Object name -CEQ $name | Select-Object -First 1
    if (-not $asset) {
        $type = switch ($files[$name].File.Extension) { '.zip'{'application/zip'} '.txt'{'text/plain'} default{'application/octet-stream'} }
        $asset = Invoke-RestMethod ($upload.AbsoluteUri+'?name='+[uri]::EscapeDataString($name)) -Method Post -Headers $headers -ContentType $type -InFile $files[$name].File.FullName -TimeoutSec 90
    }
    if ($asset.name -cne $name -or $asset.state -ne 'uploaded' -or $asset.size -ne $files[$name].File.Length -or $asset.digest -cne ('sha256:'+$files[$name].Hash)) { throw ('Draft digest mismatch: '+$name) }
    Write-Host ('Verified draft asset: '+$name)
}
$url = $repo+'/releases/'+$draft.id
$check = Invoke-RestMethod $url -Headers $headers -TimeoutSec 25
if (-not $check.draft -or $check.tag_name -cne $Tag -or $check.assets.Count -ne $names.Count) { throw 'Unexpected draft contents.' }
foreach ($asset in $check.assets) {
    if ($asset.name -cnotin $names -or $asset.digest -cne ('sha256:'+$files[$asset.name].Hash)) { throw 'Draft changed before publication.' }
}
$release = Invoke-RestMethod $url -Method Patch -Headers $headers -ContentType 'application/json' -Body '{"draft":false,"prerelease":false,"make_latest":"true"}' -TimeoutSec 30
if ($release.draft -or $release.tag_name -cne $Tag) { throw 'Release did not publish.' }
Write-Host $release.html_url
