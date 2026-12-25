# OTP extraction corpus

The tests call the same `CodeReader.Extract` method that consumes Windows notification text. No real inbox, telephone number, account or clipboard is used. Network access is a maintainer opt-in; WAOTP and the normal test build do not fetch templates.

## Sources and scope

[formats.tsv](formats.tsv) contains 219 scenarios: payment authorizations, sign-in and account recovery, SMS, quoted phrases, letter-only codes, localized digits, flattened previews, and messages that should produce no strip. Examples model the [WICG origin-bound SMS format](https://wicg.github.io/sms-one-time-codes/), [Google SMS Retriever](https://developers.google.com/identity/sms-retriever/verify), [Twilio Verify](https://www.twilio.com/docs/verify/verification-templates), [Amazon Cognito](https://docs.aws.amazon.com/cognito/latest/developerguide/cognito-user-pool-settings-message-customizations.html), [Supabase email templates](https://supabase.com/docs/guides/auth/auth-email-templates), [Alibaba Cloud SMS](https://help.aliyun.com/zh/sms/user-guide/verification-code-template-specifications) and [Tencent Cloud SMS](https://cloud.tencent.com/document/faq/382/13301). The Phone Link regression uses the reported Apple Account wording with a fictional sender number and test codes.

The optional importer reads **actual published bodies**, not example verification requests or users’ received messages. It downloads 256 source files at these Git revisions, substitutes test values and renders the visible text. The bodies are not redistributed with WAOTP.

| Project | Input |
| --- | --- |
| [Appwrite](https://github.com/appwrite/appwrite/tree/8fa1eb8f459b2a2dfe6d4daa23b0ad168bfbc590/app/config/locale) | Email table templates and translations: sign-in, recovery, verification, MFA, magic links, and session alerts; SMS where published. |
| [Keycloak](https://github.com/keycloak/keycloak/tree/c49922556b0743b2682cff7a685025628696a1f2/themes/src/main/resources-community/theme/base/email/messages) | Localized code, email verification link, and password reset link bodies; English comes from the base theme at the same revision. |
| [Ory Kratos](https://github.com/ory/kratos/tree/b86338da04a040247a07f46100a86dcfb3875909/courier/template/courier/builtin/templates) | Plaintext registration, login, recovery, verification emails and SMS, including invalid requests and link-only alternatives. |
| [ZITADEL](https://github.com/zitadel/zitadel/tree/f4e886ff92e703e4b4ea1a55ce64bb82b3e7be4b/internal/notification/static/i18n) | Account initialization, phone and email verification, OTP, password changes and other account notices. |
| [Mozilla Accounts](https://github.com/mozilla/fxa/tree/70c56e8adaaadc7b82860545d02963dc70289df1/packages/fxa-auth-server/lib/senders/emails) and [its translations](https://github.com/mozilla/fxa-content-server-l10n/tree/67050b2a42527641888acfea2b745a1a377e42a4/locale) | Plaintext sign-in and account-confirmation codes plus new-device, password-change, reset and recovery notices. The importer uses the English fallback when a selected translation is missing or requires an unsupported Fluent expression. |

The importer produces 1,077 upstream records. It also produces 1,887 separate stress records by adding labelled merchant, order and amount fields, removing the code, or doing both. These are **derived cases**, not additional real templates. The runner compares separate notification elements with single-line text when applicable, tries the declared code shapes and removes exact duplicates across the whole run. Missing translations and repeated identical bodies do not inflate the totals. Upstream letters, branding, dates and contact details are not evidence the parser can rely on; known payment amounts, links, business identifiers and receipt fields compete with the OTP in the test data.

## Measured results

The original comparison used the same **6,134 distinct inputs**, same answers and same runner for both releases. A wrong value on a positive is counted separately from a false alert when there is no code.

| Version | Exact code (2,387 positives) | Missed | Wrong code | Correctly silent (3,747 negatives) | False alerts |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1.8.0 | 1,180 | 1,187 | 20 | 3,691 | 56 |
| 1.9.0 | 2,373 | 14 | 0 | 3,747 | 0 |

In 1.9.3 the checked-in suite grew from 991 to **1,063** distinct notifications. On the 72 additional account-code cases, 1.9.2 found 6 of 56 codes and raised one false alert on 16 negatives. Version 1.9.3 found all 56 and stayed silent on all 16. Across the combined **6,206** cases, the only misses were the same 14 documented below, with no wrong code or false alert.

In 2.2.2 the verification-email fixtures add 79 distinct inputs: 57 codes and 22 negatives. All 79 pass, including the title, value and caption on separate lines, flattened previews, and account numbers that appear near a verification prompt. The combined run now covers 6,285 inputs, with the same 14 documented misses and no wrong codes or false alerts.

The unmodified upstream bodies produce 1,760 cases (891 distinct records contributed a new input); their modified counterparts produce 3,383. Mozilla was added after the initial four-source pass: the first run got 754/814 original Mozilla cases right, without a wrong code or false alert. Its flattened prompts exposed a missing relationship between a localized field name ending in a colon and the following credential. After that change the same 814 cases pass; those final results are **regression results**, not an independent accuracy estimate.

The [14 documented misses](known-abstentions.tsv) are variants of four Bulgarian/Indonesian account-creation and phone-added bodies with an unexplained number. The upstream template confirms that it is an OTP; the text shown to the user does not identify it as one. WAOTP leaves it alone. These misses are still counted in the table. There is no sender or template-ID exception in the application. These results do not estimate correctness on a random inbox.

## Reproduce on Windows

From the repository root, run `.\tests\Test-Detection.ps1` for the unified local suite (`core.tsv`, `multilingual.tsv`, `roles.tsv`, `quotes.tsv`, plus `known-limits.tsv`); `.\build.ps1 -Test` includes it with `--roles-matrix`. Python 3.9+ (standard library only) is needed **only** for the optional upstream fetch:

```powershell
$caseDir = Join-Path $env:TEMP ('waotp-public-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($caseDir)
$publicCases = Join-Path $caseDir 'upstream.tsv'
$stressCases = Join-Path $caseDir 'stress.tsv'
python -B tests/corpus/fetch_public.py --output $publicCases --stress-output $stressCases
.\tests\Test-Detection.ps1 -Application .\app\WAOTP.exe -Corpus @($publicCases, $stressCases)
```

SHA-256: upstream `c2d8d194efafdad4ec4887570a65a99a3d97d93424145ed6cff297c8810c9e0f`; derived stress `a26eff645366c91435fce0044abd63c8c78c4891a7698442e086af4e356fc36a`. Pass `-ShowFailures` to list each failure. The public gate tolerates **only** a missed positive at a listed case and layout; a returned wrong value, false alert or any new miss fails it. Without `-PublicBenchmark` every mismatch fails.
