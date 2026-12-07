# Mail from providers outside the development corpus

The source revisions, providers, flows and locales in [sources.json](sources.json) were selected by filename before changing the 2.2.2 detector. None of these providers supplies the training or development examples for this change.

Freeze the production extractor before opening or scoring these bodies. Render templates with fictional account metadata and a synthetic code; the expected value comes from the upstream delivery slot, not from parsing the rendered prose. Link-only flows, account alerts and previews with the delivery slot removed have no expected code. Exercise both multiline and flattened previews. Deduplicate identical rendered text and compare the installed baseline and candidate with the same inputs. Report misses, wrong values and false banners separately. If the results are used to change the extractor, they are regression data thereafter, not a fresh blind test.

### Results for 2.3.0

| Providers and order reserved | Distinct previews | First blind reading | Final regression |
| --- | ---: | --- | --- |
| [django-allauth](https://github.com/pennersr/django-allauth), [Bitwarden](https://github.com/bitwarden/server), [Authelia](https://github.com/authelia/authelia), [authentik](https://github.com/goauthentik/authentik) | 246 | 66/70 codes; 176/176 correctly quiet | 70/70 codes; 176/176 quiet |
| [Rauthy](https://github.com/sebadob/rauthy), [Grafana](https://github.com/grafana/grafana) | 152 | 15/16 codes; 136/136 quiet | 16/16 codes; 136/136 quiet |
| [PocketBase](https://github.com/pocketbase/pocketbase) | 12 | 2/2 codes; 10/10 quiet | Same frozen extractor |

On the same 410 deduplicated previews v2.2.2 missed five of 88 credentials; v2.3.0 missed none. Both left all 322 negatives quiet and neither returned a wrong code. These are 170 provider/flow/locale records from 55 pinned files rendered in multiple layouts, including negative controls. They are not 410 independently sampled user emails. Some upstream locales share English defaults; identical text counts once. Project sources are read as data and all identifiers are fictional.

The [first misses](first-blind.tsv) were four flattened Turkish/Chinese previews whose instructions preceded the value and whose disclaimers followed it. The [second miss](second-blind.tsv) was a flattened Polish preview: the format parser found the sole labelled value but the whole-message score vetoed it. Both results were recorded **before** changing the decision logic again. The final extractor was [frozen](https://github.com/jtheller/WAOTP/commit/e6a511470abd84335e6f59dc7d0c7ba7c8d2cd81) before inspecting the last provider; that last independent sample is small.

Separately, the offline role matrix mixes subject nouns, instructions, senders, values, reference IDs and layouts. The same value can be a credential or an ID. Of 308 positive variants v2.2.2 read 12 and v2.3.0 reads 308; both leave the 142 negative variants quiet. This deliberately targets the reported weakness and is not a population accuracy estimate. The pre-existing [public mail/SMS corpus](../corpus/README.md) and [55-language suite](../../model/README.md) keep their documented misses.

From the repository root, run `./build.ps1 -Test` for offline checks and `./tests/Test-MailProviders.ps1 -Application ./app/WAOTP.exe` for providers (Windows, Python 3.10+, public network). The latter reproduces and verifies the fixture digests and applies the **built executable** to the combined set. A missed code, wrong code, false alert or changed fixture fails the check. Pull requests and the signed release build both run it. No inference service, provider account or private mailbox is involved.
