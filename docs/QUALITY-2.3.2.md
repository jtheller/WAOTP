# WAOTP 2.3.2 quality record

The reported Google Cloud email contains a six-character mixed letter/digit code. The installed 2.3.1 executable extracted it from both the complete body and a flattened rendering. Notification access was allowed, but the original notification was no longer in the Windows snapshot. We cannot determine whether that client's preview contained the code, was truncated, or was missed for another reason. Replaying synthetic text is not proof of the cause of the original incident.

## Extraction changes

The original four span projections and the delivery projection are retained. A separate role classifier reads words immediately around the proposed value, without the sender, locale, candidate characters, or document-level authentication heading. It may reject a reference; it cannot propose a new credential. Explicit assignments and actual input instructions take precedence. Both format fallback and inferred candidates obey the same reference check, so rejecting a value cannot accidentally return it through fallback.

Training uses authored contrasts in `model/roles.tsv`, original training examples, flattened layouts and independently varied authentication headings. Neutral boilerplate is explicitly *not* evidence of a named reference. The model is still a small discriminative classifier, not a general language model. It does not guarantee comprehension of every language or message.

The quotation resolver now recognizes an explicitly assigned Japanese phrase and keeps a quotation modifying a following noun from becoming a credential. This fixes the mixed kanji/kana phrase and the quoted membership-screen name in the audit.

## Measured results

| Fixed suite | 2.3.1 | 2.3.2 |
| --- | --- | --- |
| 500-preview audit | 60 exact; 2 misses; 25 false alerts; 413 quiet | 62 exact; 0 misses; 0 wrong values; 438 quiet |
| Existing public/template/stress suite, 6,285 previews | 14 documented misses; no wrong values or false alerts | Same; no new errors |
| Existing provider suite, 410 previews | 88 exact; 322 quiet | Same |
| Added provider rendering, 135 previews | Compared in the audit in normalized layouts | 36 exact; 99 quiet |
| Google and additional role contrasts, 52 previews | Diagnostic comparison only | 26 exact; 26 quiet |

The 500-preview audit was frozen before this fix. It includes 62 positive and 438 negative previews: published WordPress/Nextcloud OTP templates, Gitea account/link flows, a frozen GitHub Status snapshot, and 47 authored messages. Original/flattened/clipped layouts are deduplicated, but they are related variants, not 500 independent emails. Its case digest is `02a4d4a444f93b5e6ad4d7c29774717ff427e8ccaa7ecc255a3d9b9d089e0afb`. These errors informed development, so final results are regression measurements, not a blind estimate of real-world accuracy.

The added role contrasts initially exposed a German username error. That reading is recorded as a development failure; the corrected set is now regression data. The 55-language suites retain their two numeric and 12 phrase abstentions. No new expected failures were added to make the checks pass.

The 47 authored audit messages and Google/role contrasts now run in every test build. Signed packaging additionally fetches 19 hash-pinned source files from Gitea, WordPress and Nextcloud, on top of the previous provider suite. Source revisions and byte digests are in `tests/mail-holdout/reference-sources.json`; private account metadata is not used.

## Notification lifecycle

The cursor previously used only notification ID and creation time. It now compares an in-memory SHA-256 digest of the text too. Unit tests exercise unchanged ID/time with changed content, unchanged snapshots, history suppression, changed credentials and suppression of a repeated credential. No notification text or code is logged or persisted.

`build.ps1 -NotificationSmoke` exercises the actual Windows listener with a uniquely registered synthetic sender. A Google-format preview ending before the code stays silent. Replacing it with the complete code produces exactly one callback; repeated polling does not repeat it. On this machine, that replacement changes the Windows ID and time, so it is **not** the proof of the same-ID unit case.

A separate experiment with `ToastNotifier.Update` returned success, but the local listener and sender history kept returning the initial text. That experiment did not establish a usable updated-body path and is not counted as a passing integration test. This release only promises to reconsider changed text that Windows actually exposes. It cannot infer a code missing from the notification, and it does not read mailboxes or OCR the user's screen.

## Reproduction

Run `build.ps1 -Test` for offline regression gates; `tests/Test-MailProviders.ps1 -Application <built-exe>` for pinned provider templates; and `build.ps1 -NotificationSmoke` in a Windows desktop session with notification access already allowed. The established public corpus commands and documented abstentions remain in `tests/corpus/README.md`.
