# WAOTP

**English** · [简体中文](README.zh-CN.md)

WAOTP puts verification codes from Windows notifications in a small strip at the top right of your screen. Click the strip or press **F11** to copy the code. If your cursor is already in an editable field, WAOTP also tries to fill it in. There is no main window. Right-click the tray icon for settings.

![WAOTP strip: 008214, Click or F11 to copy or autofill, and a dismiss glyph](preview.en.png)

## Install and get started

1. Download the file ending in **Setup.exe** from the [latest release](https://github.com/jtHeller/WAOTP/releases/latest). Choose English or Simplified Chinese in Setup. It installs for your account without administrator privileges. For a portable copy, extract **portable.zip** and run **WAOTP.exe**.
2. Start WAOTP and allow notification access if Windows asks. WAOTP listens for new notifications whenever it is running and has access. If you previously denied access, right-click the tray icon → **Notification access settings**. Listening starts automatically once you grant access.
3. Find the ticket with a “7” in the notification area (it may be under **∧**). Right-click it and choose **Try a sample strip** to preview it without permission. Choose **Exit** to stop listening; open WAOTP again to resume.

The interface follows your Windows display language by default. Choose **语言 / Language** in the tray menu to switch between English and Simplified Chinese. The change applies to visible strips immediately. The installed app has a Start menu shortcut and can be removed from **Installed apps** or **Apps & features**.

From **1.6.0**, **Start with Windows** is on for a new installation or the first upgrade from an older version. WAOTP opens in the tray when you sign in to your Windows account. Right-click the tray icon → **Start with Windows** to toggle it. Once turned off, it stays off across restarts and OTA updates. If you disabled WAOTP in Windows Startup apps, the same menu item opens the system controls to enable it again.

A portable copy also defaults to starting at sign-in the first time you run it from a permanent folder on a local fixed drive. Copies in temporary or network locations, or alongside an installed copy, do not register. Turn off startup before moving or deleting a portable copy.

## Automatic updates

Starting with **1.4.0**, the running tray checks the official stable release 60–90 seconds after launch, then every 15 minutes. It downloads and verifies updates in the background. It waits for all code strips, the tray menu and any notification permission prompt to close before upgrading in place and restarting. If another code arrives at that moment, the update waits again. Language and startup preferences are preserved. No Windows service or reboot is required.

Right-click the tray icon → **Updates** to see your version, check now, or turn off **Update automatically when idle**. With this off there are no background update requests: checking manually reports a new version, then **Download and install when idle** applies it. Installed copies retain their registration; portable copies update their own files. Elevated, Windows package-managed and unsupported locations can be updated from the release page.

**On 1.3.x, run the [new installer](https://github.com/jtheller/WAOTP/releases/latest) or replace your portable copy once.** Those versions did not contain an updater.

## The strip and tray icon

The square, solid-color banner glides in horizontally and settles flush with the right edge of the monitor containing the pointer. The code, hint and **×** travel together. Windows desktop composition plays both transitions using the edge motion from Microsoft’s [WinJS animation library](https://github.com/winjs/winjs/blob/master/src/js/WinJS/Animations.js).

The strip reads **“Click or F11 to copy or autofill”**. Click the banner or press **F11** to copy. The strip shows **“Copied”** as soon as the clipboard is ready, then slides out. If a writable field already had focus, WAOTP also tries to insert the code at the caret, replacing only the selection. A missing field, a focus change or a website that rejects input has no effect on the copy and produces no extra message.

If several strips are visible, only the newest one still available to copy shows **F11**. Holding the key copies once. When no strip can be copied, the foreground app keeps its usual F11 behavior. If another app already owns the shortcut, the strip offers just the click action.

Since **2.2.0**, autofill presses **Enter** once when the original field contains exactly the verification code. For a row of OTP cells, every digit must match and the last cell must still have focus. A code inserted into a longer draft, a page change, a truncated code or an unconfirmed fill skips Enter. Uncheck **Press Enter after autofill** in the tray menu to keep autofill without submission.

**Shift+click** to copy only. Domain-bound SMS codes are also copy-only. WAOTP does not move focus. Clicking **×**, or letting the **15-second** timeout expire, dismisses the strip without copying or filling. Up to three strips appear per monitor. If Windows animations are off, strips appear and disappear immediately.

The banner uses the accent colour from Windows **Settings → Personalization → Colors**. The code, copy hint and **×** use whichever has more contrast: black or white. Changing the accent also recolours banners already on screen. In a Windows contrast theme, the banner uses the theme’s selected-item background and text colours.

The half-torn ticket has no background. It is black on light taskbars and white on dark ones. A separate drawing keeps the tear and the “7” legible at 16 pixels. If Windows and apps use different color modes, the tray follows Windows. The app, Start menu and installer use the same ticket.

![The same tray icon on light and dark taskbars](tray-preview.png)

## Recognition and privacy

Since **2.0**, an on-device multilingual model reads what the recipient is being asked to do and which value belongs to that action. An instruction to sign in can identify a credential even without the word “code”. There is no language or sender allowlist, and no first-run model download. The underlying embeddings were trained on 101 languages; accuracy varies. See the [method, 55-language comparison and known misses](model/README.md).

Since **2.3**, an account or order mentioned in a subject does not automatically disqualify the next value. WAOTP distinguishes a reference field from a value the surrounding sentences ask you to enter. The [provider mail checks](tests/mail-holdout/README.md) run on the release executable before OTA signing.

| Notification title or text | What gets copied |
| --- | --- |
| Your verification code is 004812. | `004812` |
| “Verify your account”, then “006418” on its own line, followed by “is your verification code.” | `006418` |
| Phone Link SMS: Your Apple Account code is: 048316. Do not share it with anyone. | `048316` |
| Riferimento della spedizione: 810492. Per accedere al tuo profilo, inserisci 037561. | `037561` |
| Your sign-in code is 120 034. | `120034` |
| Your security code is AB12-CD34. | `AB12-CD34` |
| Purchase: QXVTYKAZ · Amount: 8,400 JPY · Purchase authorization password: 081729 | `081729` |
| Subject: “porkbun.com \| Email Code”; a later preview line reads VXQKJZMPTR | `VXQKJZMPTR` |
| “Verify your identity”, then “Type 054183 on the original page.” | `054183` |
| A7b9C2 on its own | `A7b9C2` |
| Your code is “Blue Moon”. | `Blue Moon` |
| 订单 765432，验证码 004812，五分钟内有效。 | `004812` |
| Error code: 004812 / Order number: 123456 | No strip |

WAOTP reads the subject and preview of each notification together. “Email Code”, “two-step verification”, and “confirm your sign-in” can identify a code several lines away, regardless of the sender. It recognizes numeric codes, up to 16 letters or mixed characters, grouped codes, and explicitly marked short phrases. Case and leading zeroes are preserved.

In payment notifications, a value explicitly labelled “Purchase authorization password” or its equivalent takes priority. Merchant names, amounts and transaction IDs are excluded even if they resemble codes. A preview containing only those details, or two conflicting labelled passwords, produces no strip. Labels can appear beside their values or on separate lines.

The parser handles localized verification prompts, SMS domain footers and decimal digits such as Arabic-Indic and Devanagari. In flattened mail previews it uses the field label, punctuation and surrounding text together. An Android app hash is not a verification code. See the [public sources, test results and known misses](tests/corpus/README.md).

Without sign-in wording, a long uppercase string on a line by itself can still qualify if it looks random. Links, email addresses and labelled order or ticket numbers are excluded. Two equally plausible values produce no strip. If Windows only shows a link or cuts off the code, open the original message.

WAOTP uses the [Windows notification listener API](https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/notification-listener). WAOTP never sends notifications or codes over the network. To help diagnose missed or misclassified codes on the device where it runs, WAOTP keeps a rolling local log of the last **20** new or changed notification checks (original text, app ID/name, binding type, and extraction decision) at `%LOCALAPPDATA%\JTWorks\WAOTP\recent-checks.jsonl`; older entries are automatically replaced and you can delete the file at any time. The updater anonymously reads this project’s GitHub release assets and their official download hosts; it does not read the clipboard.

Only clicking the strip or pressing its advertised **F11** shortcut copies a code. **Ctrl+V** pastes the code. If **Win+V** history is enabled, the code appears as a new local entry and you can still select and paste the text you copied before it. WAOTP [turns off cross-device sync for this copy only](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats). It does not change Windows settings or read, delete or rewrite existing history items.

Old notifications are not replayed. In-app messages, hidden text, image-only notifications, and notifications withdrawn between reads may not be available.

**Windows Mail limitation:** the classic Mail client can expose an empty body or a 100-character preview, including a hidden email preheader. A Google Cloud message investigated on 2026-12-11 had its code beyond that preview. WAOTP 2.3.2 does not fetch the missing email body, so it still misses this case even though its extractor reads the complete email correctly. See the [local investigation and verification limits](docs/QUALITY-2.3.2.md#windows-mail-investigation-2026-12-11).

Targets Windows 10 version 1607 and later, and Windows 11. Real notifications were tested on Windows 10 22H2. If the sample works but no codes appear, check that the original notification reached Windows Notification Center with readable text, then check **Notification access settings** in the tray menu. On desktops that expose snapshots but no change events, WAOTP checks about once a second.

## Build from source

Use Windows PowerShell 5.1. The app uses the .NET Framework compiler and WinRT metadata included with Windows. Only packaging requires [Unicode NSIS 3](https://nsis.sourceforge.io/Download) (tested with 3.12).

```powershell
.\build.ps1 -Test
.\package.ps1
```

The app is written to `app/WAOTP.exe`. The installer, portable ZIP and SHA-256 checksums are written to `dist/`. Use `-MakeNsis` to override the compiler location. Packaging rebuilds the app and runs the parser and notification cursor checks.

Ordinary builds do not require a private key. Official OTA releases use a dedicated WAOTP RSA key. See the [maintainer guide](docs/UPDATES.md) for signing, idle-update tests, backup and publication.

- On an interactive desktop with notification access, `.\package.ps1 -DesktopSmoke` checks a real toast, its colours, language, copy feedback, dismissal and 15-second timeout. A separate test window checks Win32 and WPF fields, read-only controls and focus changes. The desktop colours and real clipboard are left alone.
- On an interactive desktop, `.\build.ps1 -MotionProbe` measures the time between visible positions of a synthetic banner. It checks that the text travels with it, that motion continues during a UI-thread stall, and that clicks land during entry. It samples its own test area and saves no images.
- On an interactive desktop with Edge, `.\build.ps1 -BrowserSmoke` uses a new browser profile and a local page to check copy feedback, number fields, segmented inputs, iframes and focus changes. It does not inspect existing tabs or change the clipboard.
- Regular checks use a separate Windows clipboard to test native paste and history policies. In a disposable account with history enabled and an empty clipboard and history, `.\build.ps1 -ClipboardHistorySmoke` copies two ordinary texts and two codes, checks the order of all four entries, and selects and pastes each one to verify its text. The fixture never clears existing history to make room.
- On a test account with no WAOTP installation or running instance, `.\tests\SetupSmoke.ps1 -Installer .\dist\WAOTP-2.3.2-Setup.exe` verifies Chinese and English setup, login startup, upgrading a running copy, and uninstalling while preserving unrelated files.
- For developers who need a separate package identity, the portable ZIP includes a [manifest](app/AppxManifest.xml) declaring notification access. With Windows Developer Mode enabled, exit WAOTP and run `Add-AppxPackage -Register (Resolve-Path .\AppxManifest.xml).Path` from the extracted directory, then launch it from Start. Keep the directory in place or unregister with `Get-AppxPackage -Name JTWorks.CodeStrip | Remove-AppxPackage`. A normal installation does not require this step.
