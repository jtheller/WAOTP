#requires -Version 5.1
# One-time publisher bootstrap. Never replace an existing update trust root.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$dir = Join-Path (Split-Path $PSScriptRoot) 'ota'
$out = Join-Path $dir 'public-key.xml'
if (Test-Path -LiteralPath $out) { throw 'An OTA public key already exists. Use its matching signing certificate.' }
$null = [IO.Directory]::CreateDirectory($dir)
$cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=WAOTP OTA Release' -FriendlyName 'WAOTP OTA manifest signer' -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyUsage DigitalSignature -KeyExportPolicy Exportable -CertStoreLocation Cert:\CurrentUser\My -NotAfter ([DateTime]::Now.AddYears(15))
$rsa = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
try {
    $p = $rsa.ExportParameters($false)
    $xml = '<RSAKeyValue><Modulus>' + [Convert]::ToBase64String($p.Modulus) + '</Modulus><Exponent>' + [Convert]::ToBase64String($p.Exponent) + '</Exponent></RSAKeyValue>'
    [IO.File]::WriteAllText($out, $xml, [Text.Encoding]::ASCII)
} finally { $rsa.Dispose() }
Write-Host 'Created the WAOTP manifest signing certificate in CurrentUser\My. Only the public key was written to the repository.'
