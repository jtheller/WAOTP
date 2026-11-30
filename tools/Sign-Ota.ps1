#requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Setup)
$ErrorActionPreference = 'Stop'
$setupFile = Get-Item -LiteralPath $Setup
$version = $setupFile.VersionInfo.ProductVersion
if ($version -notmatch '^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$' -or
    $setupFile.Name -cne "WAOTP-$version-Setup.exe" -or $setupFile.Length -le 0 -or $setupFile.Length -gt 32MB) { throw 'Unexpected installer identity, name or size.' }
$pin = [xml][IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot) 'ota\public-key.xml'))
$key = $null
foreach ($cert in (Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.HasPrivateKey -and $_.Subject -eq 'CN=WAOTP OTA Release' })) {
    $pub = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
    if (-not $pub) { continue }
    try { $p = $pub.ExportParameters($false) } finally { $pub.Dispose() }
    if ([Convert]::ToBase64String($p.Modulus) -ceq $pin.RSAKeyValue.Modulus -and [Convert]::ToBase64String($p.Exponent) -ceq $pin.RSAKeyValue.Exponent) {
        $key = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
        break
    }
}
if (-not $key) { throw 'No private signing certificate matches the public key pinned by WAOTP.' }
try {
    $hash = (Get-FileHash -LiteralPath $setupFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $lines = 'WAOTP-Update-1', "version=$version", ('file=' + $setupFile.Name), ('size=' + $setupFile.Length.ToString([Globalization.CultureInfo]::InvariantCulture)), "sha256=$hash"
    $data = [Text.Encoding]::ASCII.GetBytes(($lines -join [char]10) + [char]10)
    $signature = $key.SignData($data, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $pub = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
    try {
        if (-not $pub.VerifyData($data, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)) { throw 'Signature did not verify.' }
    } finally { $pub.Dispose() }
    [IO.File]::WriteAllBytes((Join-Path $setupFile.DirectoryName 'update.manifest'), $data)
    [IO.File]::WriteAllBytes((Join-Path $setupFile.DirectoryName 'update.manifest.sig'), $signature)
    Write-Host "Signed and verified the OTA manifest for WAOTP $version."
} finally { $key.Dispose() }
