# Local semantic extraction

WAOTP 2.0 contains a discriminative span model. It answers “which value in this text is the recipient meant to use to authenticate?” It cannot generate a password or contact an inference service. The language selector in the tray affects UI text only.

The frozen teacher is [MinishLab's potion-multilingual-128M](https://huggingface.co/minishlab/potion-multilingual-128M/tree/73908c3438cf03b6a01bcb9611d62b23d0726f08). Its authors describe distillation from BGE-M3 and training on 101 languages in the [model card](https://huggingface.co/minishlab/potion-multilingual-128M/blob/73908c3438cf03b6a01bcb9611d62b23d0726f08/README.md). The upstream model and tokenizer are maintainer inputs, not required downloads for users. See the [MIT notice](THIRD-PARTY-NOTICE.txt), also embedded in the application.

[Training examples](train.tsv) label spans in 162 original messages in nine languages. Each marker labels the credential or a distractor, independent of the digits or alphabet used to print it. The builder combines clauses in both orders and fits one regularized logistic classifier to 892 labelled span occurrences, using four views of pretrained subword embeddings: left of the value, right of it, the enclosing clause, and the wider message. A value on its own line borrows nearby text. The coefficient projections are precomputed for 485,619 lexical subwords, quantized and shipped in the executable (about 7.5 MiB compressed). No language ID, list of senders, translation service, Python installation or model download is involved at runtime.

Ordinary prose is scored in the background. We only propose values present in the text. Numeric runs, alternating letters/digits and explicitly quoted phrases can provide candidates. Unicode decimal digits are read by code point, including supplementary planes. Format evidence still matters: a domain-bound SMS stays copy-only, a definite payment password field is respected, and unrelated reference fields, URLs and hidden values are not candidates. If different values independently look like usable credentials, the prose path abstains. If the semantic evidence is inconclusive, existing format evidence can still recognize a bare code. This is a small positional classifier over static embeddings, not a conversational model. Unfamiliar languages, long-range negation, or a code that is absent from the notification remain difficult.

## Evaluation

The learner reads only the training file above. [Development messages](development.tsv) helped choose the decision policy. The unified [multilingual suite](../tests/detection/multilingual.tsv) contains 56 cases in 25 languages (`set-a`) and 60 in 30 **different** languages (`set-b`). They include paired login/delivery wording with the same six digits, examples without “code”, competing values and ambiguity. These are authored test cases, not a random sample of users' messages.

| Test conditions | Correct codes | Missed codes | Wrong codes | Silent negatives | False alerts |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1.9.3, both suites | 0 | 59 | 0 | 57 | 0 |
| First pass on the 25-language set | 27 | 2 | 0 | 25 | 2 |
| First pass on the reserved 30-language set | 30 | 0 | 0 | 27 | 3 |
| 2.0 final, both suites | 57 | 2 | 0 | 57 | 0 |

After the first pass we added varied training prose and required independent competing credential readings to abstain. After opening the reserved set we raised the global numeric decision threshold; the final line is a **regression** result. The two remaining misses are the specific Portuguese and Ukrainian paraphrases listed in [known-limits.tsv](../tests/detection/known-limits.tsv). The gate permits only abstention on those exact messages, never a wrong value. Twelve additional script fixtures in [multilingual.tsv](../tests/detection/multilingual.tsv) cover native-script words and alphanumeric codes, Arabic/Japanese phrases, Osmanya decimal digits, and a year-shaped value used as a password versus a calendar year. The separate [6,285-case corpus](../tests/corpus/README.md) retains its 14 documented abstentions, with no wrong codes or false alerts. None of these results establishes accuracy on all the world's languages.

## Rebuild the derived weights

Shipping builds use the checked-in resource and need no Python or network. To reproduce it, download model.safetensors and tokenizer.json from the pinned teacher revision above to a scratch directory. Both SHA-256 digests are checked before either is used. Use Python 3.13 with numpy 2.2.6, scikit-learn 1.7.2, safetensors 0.6.2 and tokenizers 0.22.1, then run these from the repository root:

~~~powershell
python -B model/build_context.py --source <scratch-directory>
.\build.ps1 -Test
~~~

As of 2.3 the four original span projections are accompanied by a separate classifier trained on the [delivery clauses](delivery.tsv). It reads only the first following clause: does it ask the reader to enter the value just shown, or does it describe a reference, direct the reader to a link, or say the code is elsewhere? Source offsets and field ownership are shared by both the format and prose paths. Explicitly assigned IDs stay excluded, but an unqualified noun in a subject cannot veto a value that its own instruction supports. The model's job is to select a span in the preview, not infer a missing value.

The combined compressed resource is 8,846,865 bytes; SHA-256: 94645b556aae5d36543bc069a86ceb078756583d29a50a60ff8dd2399e142cde. The signed installer and OTA payload contain the complete resource.

As of 2.3.1 the two readers share the boundaries of each quoted literal. A store name or menu caption cannot supply part of its text as a credential. For ordinary words without a direct assignment, the reader checks how the words are used in the same clause, reusing the delivery projection with the quoted text removed. This separates a notice *about* signing in from a request to enter a particular phrase. Calendar units also distinguish dates such as 12月7日 from mixed-script identifiers. This change does not retrain the weights.

The [notice and password contrasts](../tests/detection/quotes.tsv) render 81 distinct previews. The unified runner also replays the 116 multilingual inputs with quotation marks around every six-digit span, then with those numbers replaced by distinct word phrases. These suites retain the same two numeric and 12 word-phrase abstentions recorded in [known-limits.tsv](../tests/detection/known-limits.tsv); no wrong answers or false alerts are permitted. These are regression checks, not a population accuracy estimate.

Version 2.3.2 adds an independent reference-role reader trained on [role contrasts](roles.tsv) and the existing training messages. It reads the nearest four subwords on either side and up to twenty on either side within the clause; the proposed value and the document-level heading are excluded. It only rejects named references and cannot select a new code. Input instructions and assignments remain stronger evidence. Neutral text is not treated as a reference merely because it lacks authentication words. Flattened inputs and independent headings are training augmentations. The original span/delivery projections are unchanged.

The WAC4 resource is 5,487,124 bytes, SHA-256 `a32508e55b695a6f4c4f3871b42482ec657395fa9050192b6bcb989c35d5102a` (down from WAC3's 11,699,681 bytes and ~20.8 MB resident heap to ~6.7 MB resident heap, keeping all 485,619 subwords with zero collisions via 48-bit bucketed FNV hashes, `uint8` unigram costs, and symmetric per-column `int8` projections at 0.99978 min / 0.99990 mean cosine similarity). `model/pack_wac4.py` converts a WAC3 file to WAC4 using Python + `numpy`; `model/build_context.py` emits WAC4 directly when retraining from the pinned upstream embeddings. See the [2.3.2 quality record](../docs/QUALITY-2.3.2.md) for measured gains, known misses, and the unconfirmed original Google notification failure.
