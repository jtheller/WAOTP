# Shipping signed WAOTP updates

WAOTP follows [HiveDesk’s signed, idle-update model](https://github.com/jtheller/hivedesk-release). It updates in the user's desktop session, not through a privileged Windows service. Its trust root and release channel are specific to WAOTP.

## Trust and installation

The signed packaging path requires Python 3.10+ and public GitHub access to replay [pinned provider mail](../tests/mail-holdout/README.md) against the binary being packaged. Missing upstream inputs or a new recognition failure stop signing. Normal offline builds need neither Python nor network access.

The tray reads `update.manifest` and its raw 384-byte detached `update.manifest.sig` from this repository’s latest stable GitHub release. It verifies RSA-3072 / SHA-256 PKCS#1 v1.5 against the [embedded public key](../ota/public-key.xml) **before parsing the manifest**. The signed ASCII bytes have five LF-terminated lines, with no BOM:

```text
WAOTP-Update-1
version=<major.minor.patch>
file=WAOTP-<version>-Setup.exe
size=<bytes>
sha256=<64 lower-case hex digits>
```

The package URL is constructed from the fixed repository, signed version and canonical filename. Only HTTPS GitHub release redirects are followed. A stale tag, malformed signature, unexpected length or hash cannot trigger installation. Publishing between the two metadata GETs can result in a harmless failed check. Both the running and on-disk versions must be older. A cached package is rehashed with a read lock held through process creation. The updater never receives notification data.

Setup stages the replacement on the destination volume **before asking the tray to exit**. The tray checks the worker PID and tests idleness again on the same UI thread that shows codes; a busy veto leaves the current process and its executable untouched. On approval, Setup waits for that particular PID, atomically replaces the executable, and restarts the same path. No processes are killed. A failed replacement leaves the old executable available for restart. Installation metadata and optional portable assets are not a whole-directory transaction. Portable updates never register an installation or a shortcut. Windows package identities and elevated sessions use manual updates.

From 1.6.0, both a normal install and an installed OTA initialize the current user's login entry once, even if the user does not launch the tray from Setup. Later installations and tray starts leave a removed or disabled entry alone. The installer removes only its own quoted executable path at uninstall. Portable updates skip this setup step; a portable tray in a permanent local folder can initialize its own entry on first launch if no installation owns it.

## Sign and publish

The public key is checked in; the matching private key stays in the publisher’s Windows **Current User → Personal** certificate store (`CN=WAOTP OTA Release`). It is used only to sign WAOTP manifests, not as a trusted Windows root or an Authenticode signature. Never publish a PFX or generate a replacement key to get past a signing error. Back up this certificate **with its private key** as a password-protected PFX in a secure offline location; import it into the new publisher account’s Personal store if moving machines. The one-time [bootstrap script](../tools/New-OtaKey.ps1) refuses to replace an existing pin. Rotation requires a transition signed by the old key; loss of that key without a backup requires manual reinstallation with a new trust root.

1. Bump the assembly and both app manifests. Write bilingual notes in `docs/releases/vX.Y.Z.md`.
2. On the signing account, run `.\package.ps1 -SignOta` (optionally add `-DesktopSmoke -BrowserSmoke -MotionProbe`). The signer matches the certificate's actual public key to the embedded pin; a missing signer is an error. A plain `.\package.ps1` produces an **unsigned local build** and clears stale signed metadata.
3. Run `.\tests\OtaSmoke.ps1` against the signed artifacts. It tests a real in-place update in a temporary portable directory, including a visible synthetic code, a last-moment veto and retry. Add `-Standalone` to test an EXE-only directory. `build.ps1 -Test` also exercises tampering, version ordering, cancellation, allowed redirects and cache behavior using an unrelated throwaway key.
4. Commit the source and tag it. Push the commit and tag, then run `.\tools\Publish-Ota.ps1 -Tag vX.Y.Z`. Use `-VerifyOnly` for offline preflight. Publication requires a GitHub token with repository contents write access or Git Credential Manager; clients need no credentials. The script creates or resumes a draft, verifies all five GitHub digests, and only then publishes it as latest. It never replaces a published release.
5. After publication, `.\tests\OtaSmoke.ps1 -Online` exercises the real 60–90 s timer and the anonymous production channel against that release. Use the same signed artifacts locally for comparison. If no other WAOTP is running, it also verifies the new tray restarts. The synthetic old client is never shipped.

首次部署：1.3.x 没有更新器，需手动更新一次。以后由托盘自动验签、等空闲、升级并恢复。发布私钥只保存在签名账户的 Windows 证书存储中，请另做有密码的离线 PFX 备份；公开仓库只包含公钥。
