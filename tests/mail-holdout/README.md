# Mail from providers outside the development corpus

The source revisions, providers, flows and locales in [sources.json](sources.json) were selected by filename before changing the 2.2.2 detector. None of these providers supplies the training or development examples for this change.

Freeze the production extractor before opening or scoring these bodies. Render templates with fictional account metadata and a synthetic code; the expected value comes from the upstream delivery slot, not from parsing the rendered prose. Link-only flows, account alerts and previews with the delivery slot removed have no expected code. Exercise both multiline and flattened previews. Deduplicate identical rendered text and compare the installed baseline and candidate with the same inputs. Report misses, wrong values and false banners separately. If the results are used to change the extractor, they are regression data thereafter, not a fresh blind test.
