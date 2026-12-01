# CONTRATTO-ESEGUIBILE — le regole dei confini LACUNE come controlli eseguibili

| Data | Stato | Autore |
|---|---|---|
| 2026-11-03 | approvata | Carlo (run cloud CONTRATTO-ESEGUIBILE-SPEC1) |

Spec #147, chiesta dall'owner. Oggi il contratto della serie LACUNE (L1-L39 di
`LACUNE-confini.md`, firme minime, decisioni 1-23 di `LACUNE-decisioni-rev17.md`, vincoli di `LACUNE-comune.md`) è
testo: il critico spende un giro a trovare ciò che uno script vede, come un `alla sosta` senza qualifica o un ID doppio. Questa spec rende **eseguibili** le regole meccaniche: un file di regole leggibile a macchina accanto ai confini
e controlli nuovi in `scripts/lint-spec.py`. Le regole di giudizio restano al critico: lo script gliele consegna come lista,
senza dire «ok» al suo posto.

## Rapporti con codice e spec esistenti

- **Estende #72** (`LACUNE-confini.md`, madre per L27) senza riscrivere nessuna riga Lnn: ogni regola eseguibile cita
  la riga o la decisione da cui nasce (campo `origin`, CEX-03); il testo di regola resta nei confini e nel comune.
  Le modifiche necessarie ai confini (una riga nuova per il file di regole) stanno in §10, non in §3.
- **Righe lette**: L1 e L24 (origini di R01 e J2), L26 (prefissi: tabella del comune, nessuna collisione con i 2 lettere UMANO, C17, C24), L27
  (estensioni: madre citata per ID o sezione, modifiche in §10), L28 (OD1-OD13 decise: non tornano in §11). Le
  decisioni 1, 20 e 23 sono, con L1 e L24, la fonte di singole regole (§3.2, §3.3), lette, non ridefinite.
  Righe possedute: nessuna.
- **Codice esistente** (`scripts/lint-spec.py` sulla base 30400024, Python: grep):
  `interfaces_by_line` (26-41) legge già la tabella «firma minima» e si riusa per CEX-06; `order_warnings` (52-75)
  controlla l'ordine dei numeri e i test doppi in §7 e si estende con buchi e duplicati (CEX-08); `BARE_D` (21) e
  `OLD_RANGE` (23) restano; `ALLOWED_PREFIXES` (19) fa già fallire un diff fuori dalle spec e protegge anche il file di
  regole (CEX-S1); `main` (78-155) aggiunge il caricamento delle regole.
- **Codice C# citato** con `scripts/ref.ps1`: `RepositoryRoadmapFileTests` in
  `tests/Ryzhuk.Assistant.Tests/RepositoryRoadmapFileTests.cs:7-23` è il precedente di «documento come contratto
  controllato». `AllowsChannel`: `ref.ps1` risponde «no symbol matches» (esiste solo nelle spec, GUI §3.2): le regole
  controllano il testo che lo nomina, non il codice.
- **Eccezione dichiarata ai nomi C#**: i pezzi sono uno script Python e un file TOML, non tipi C#; i test sono
  `unittest` (`python -I`) in `scripts/tests/lint_spec_test.py`. Nomi in inglese come per il C#.
- **Perché non nel bot** (PROCESSO §15): `lint-spec.py` sta fuori da `rz` ed è citato dai brief di 64 run in corso;
  spostarlo ora cambia il comando a metà serie. Fase 1 resta lì; fase 2 lo porta in `rz` con una voce in
  `scripts/rz/automazioni.toml` (§9, CEX-Q1).
- **RECURRING-FINDINGS** (sola lettura): le sue righe sono reperti di codice, script e processo, non di testo delle
  spec (CEX-D9). Cinque classi vincolano però il linter, e sono applicate: soppressione dal contenuto controllato
  (CEX-D5), file di politica come documento neutro (CEX-S1), troncamento silenzioso e «nessun test selezionato»
  (CEX-D6), testo letto come un altro tipo (CEX-D6), self-test rosso non eseguito da nessun gate (CEX-13, §10).

## 1. Decisioni

| ID | Decisione | Perché / fonte | p |
|---|---|---|---|
| CEX-D1 | Le regole stanno in **un file TOML** `docs/research/briefs/LACUNE-regole.toml`, accanto ai confini, letto con `tomllib` della libreria standard (Python 3.11, nessuna dipendenza, compatibile con `python -I`). Policy come dati versionati e provati. | OPA 1.0 (2024): politica come codice, regole versionate, controllate da `opa check` prima dell'uso | 0,80 |
| CEX-D2 | Il TOML **non copia** nomi d'interfaccia né membri: quelli si leggono dalla tabella «firma minima» dei confini con `interfaces_by_line`. Una regola vive in un posto solo (vincolo 6 del comune). | L27; `.claude/rules/docs.md` | 0,90 |
| CEX-D3 | Ogni regola eseguibile ha `origin` obbligatorio (grammatica chiusa di CEX-03) e due esempi, `bad` e `good`; il self-test prova che `bad` scatta e `good` no. Una regola senza esempi o con `origin` che non esiste nei confini o nelle decisioni è un errore. | Anthropic, valutatori a codice deterministici e riproducibili (2026) | 0,85 |
| CEX-D4 | Le **regole di giudizio** hanno `kind = "judgment"`: nessun pattern, nessun FAIL né WARN, mai contate in `SPEC OK`; lo script le stampa come lista `CRITICO Jn` con la domanda da porsi. | Gu e al., survey LLM-as-a-Judge (2024): bias e instabilità del giudice crescono con criteri vaghi e lunghi | 0,85 |
| CEX-D5 | **Nessuna soppressione dal testo controllato**: niente marcatori in linea nella spec. Un'eccezione sta solo nel TOML (`[[allow]]` con file, regola, riga di testo esatta e motivo) e la scrive il coordinatore. | RECURRING-FINDINGS, «Scanner suppression supplied by the scanned content» | 0,90 |
| CEX-D6 | **Fallisce chiuso**: TOML presente ma illeggibile, con tipo sbagliato (`level` non in `fail`/`warn`, `pattern` non stringa), `kind` sconosciuto o zero regole caricate, oppure assente senza `--base` ⇒ `SPEC FAIL`, mai `SPEC OK` silenzioso. Unica eccezione, dichiarata: una base **più vecchia** del TOML (le spec già in corso, base 30400024) ⇒ modo storico, solo i controlli attuali più una riga `WARN rules: absent on base, new checks skipped` (CEX-Q3). Il run non può fabbricarsi il modo storico: un TOML aggiunto o tolto dal run fallisce già per `ALLOWED_PREFIXES`. | RECURRING-FINDINGS: troncamento mai successo; «no test selected»; lint che accetta il tipo sbagliato | 0,90 |
| CEX-D7 | Le regole di **testo** (`kind` `absent`, `requires`) **saltano i code span e i blocchi di codice** (fra backtick o fra recinti: sono esempi e nomi) e **non saltano** le virgolette «…»: lì stanno proprio frasi e dialoghi per l'owner, il bersaglio di decisione 1. Le regole di **struttura** (`ownership`, `prefix`, `unique`, `sources`, `questions`) leggono il testo intero, blocchi C# compresi: R03 guarda proprio dentro i blocchi di §3. Ogni unità di testo (CEX-S3) si legge unita (a capo = uno spazio), così un qualificatore sulla riga dopo vale. | decisione 1; L1 | 0,75 |
| CEX-D8 | Con `--base` le regole si leggono **dalla base** (`git show <base>:docs/research/briefs/LACUNE-regole.toml`), non dall'albero di lavoro: un run non indebolisce le regole che lo giudicano. Senza `--base` si usa il file locale e lo script lo dice in una riga `RULES local`. | CEX-S1 | 0,80 |
| CEX-D9 | Misura in due numeri per regola: reperti che avrebbe preso in RECURRING-FINDINGS (oggi 0 per tutte: là non ci sono reperti di testo delle spec) e colpi sulle spec già scritte. Misura del 2026-11-03 sui rami `origin/task/*-SPEC1` (85 file di spec su 43 rami, diff da LACUNE-BASE): 11 file e 32 righe con una forma nuda di sosta (R01); 0 file per R02. Il confronto con i reperti del critico va in §10. | misura osservata, comando in §10 | 0,70 |

## 2. Requisiti

| ID | Requisito |
|---|---|
| CEX-01 | Il TOML ha `version`, una lista `[[rule]]` e una lista `[[allow]]`. Ogni regola: `id` (`R01`… o `J1`…), `origin`, `kind` (`absent`, `requires`, `ownership`, `prefix`, `unique`, `sources`, `questions`, `judgment`), `level` (`fail`/`warn`, assente per `judgment`), `scope` (sezioni, es. `["§11"]`, vuoto = tutta la spec), `pattern` e `unless` (regex), `message`, `bad`, `good`; per `judgment` `ask` al posto di `pattern`. |
| CEX-02 | Ogni colpo stampa una riga `FAIL <id> line <n>: <message> (<origin>)` o `WARN <id> line <n>: …`; le righe attuali di `lint-spec.py` restano identiche (nessun consumatore cambia). |
| CEX-03 | `origin` è una lista separata da virgole; ogni parte è una di: `decisione N` (N fra le righe della tabella di `LACUNE-decisioni-rev17.md`), `Lnn` (righe dei confini), `Cnn` (righe di `UMANO-confini.md`), `OD<n>` (1-13), `comune vincolo N` (punti di «Vincoli per tutte»), `comune struttura`, `comune autocritica (<lettera a-g>)`. Ogni parte deve risolversi, altrimenti errore del file di regole. |
| CEX-04 | R01 (sosta nuda): le forme `alla sosta`, `da fermo`, `a mezzo fermo` non seguite da `confermata (GUI-D7)` ⇒ FAIL con la riga del colpo. `unless` si prova sul testo del paragrafo unito dopo il colpo (CEX-D7); il codice non conta. |
| CEX-05 | R02 (norma come fatto): `viola`, `violano`, `violerebbe` e `è illegale` fuori dai backtick ⇒ FAIL con il suggerimento «scrivi "rischia" e cita le eccezioni; per citare la forma usa i backtick»; il sostantivo `violazione` non conta. |
| CEX-06 | R03 (interfaccia ridefinita): in §3 una dichiarazione `interface`, `record`, `enum` o `class` seguita da `<Nome>`, dove `<Nome>` è un'interfaccia o un record principale della firma minima di una riga **non** passata in `--owns` ⇒ FAIL con riga e proprietario. |
| CEX-07 | R04 (prefisso, FAIL): il prefisso proprio (il più frequente fra gli ID definiti) deve essere quello della riga del comune che ha lo slug del file; non può essere il prefisso di un'altra riga né un 2 lettere UMANO (L26, C17, C24). Con `--twin` vale lo slug della riga di una delle due gemelle, e le due hanno lo stesso prefisso (decisione 20). R10 (prefisso senza riga, WARN): file il cui slug non ha riga nella tabella ⇒ «riga da proporre al coordinatore». |
| CEX-08 | R05 (ID doppio): lo stesso ID definito due volte ⇒ FAIL; con `--twin <file>` il controllo vale sull'unione delle due gemelle (decisione 20). R06 (buchi): numerazione con un buco ⇒ WARN, calcolato anch'esso sull'unione quando c'è `--twin`. |
| CEX-09 | R07 (fonti): almeno 3 righe di `### Fonti` o `## Fonti` con un anno 2024-2026 e un ID di decisione o requisito della spec ⇒ altrimenti WARN: soglia scritta nel vincolo 1 del comune (decisione 25, §10 punto 9). |
| CEX-10 | R08 (punti per l'owner): ogni unità di testo (CEX-S3) di un punto `XXX-Qn` di §11, anche a lista con A, B e p sulle righe dopo, contiene `A`, `B` e una `p` (regex `p\s*=\s*0[.,]\d+`: `p=0,75` e `p=0.7`) ⇒ altrimenti FAIL con la riga; R09: ogni riga di §11 che nomina `OD<n>` ⇒ WARN da controllare (una regex non distingue la citazione dalla riapertura: il giudizio resta a J11) (L28, vincolo 10 del comune). |
| CEX-11 | Le regole `judgment` si stampano dopo i colpi come `CRITICO <id>: <ask> (<origin>)`, una per riga, sempre tutte, e non cambiano esito né codice di uscita. |
| CEX-12 | `--self-test` esegue `bad` e `good` di ogni regola eseguibile e stampa `RULES OK (<n>)` o `RULES FAIL`; una regola eseguibile senza esempi è FAIL. |
| CEX-13 | I test Python di §7 e `--self-test` girano in un gate esistente (fase 1: `scripts/check-docs.ps1`, §10); un self-test non eseguito da nessun gate non conta come prova. |
| CEX-14 | `--stats` stampa per ogni regola il numero di colpi; la stessa uscita serve alla misura di CEX-D9 sui rami delle spec. |

## 3. Pezzi

Python 3.11 in `scripts/`, dati in TOML. Nessun tipo C#: eccezione dichiarata nei Rapporti.

### 3.1 Formato del file di regole

```toml
version = 1

[[rule]]
id = "R01"
origin = "decisione 1"
kind = "absent"
level = "fail"
scope = []
pattern = '(?i)\b(alla sosta|da fermo|a mezzo fermo)\b'
unless = '^ confermata \(GUI-D7\)'
message = "scrivi «alla sosta confermata (GUI-D7)» o «finché `AllowsChannel` è falso»; per citare la forma usa i backtick"
bad = "La proposta arriva alla sosta."
good = "La proposta arriva alla sosta confermata (GUI-D7)."

[[rule]]
id = "J1"
origin = "decisione 1"
kind = "judgment"
ask = "ogni testo rimandato è un avviso breve («finché AllowsChannel è falso») o una proposta o dialogo (sosta confermata)?"

[[allow]]
file = "docs/superpowers/specs/<file>.md"
rule = "R01"
text = "<riga esatta>"
reason = "<motivo, scritto dal coordinatore>"
```

`unless` si prova sul testo subito dopo il colpo. Una `allow` vale solo per la riga di testo identica: se la riga
cambia, l'eccezione decade e il colpo torna.

### 3.2 Regole eseguibili della fase 1

| Regola | Kind | Livello | Origine | Che cosa vede |
|---|---|---|---|---|
| R01 | absent | fail | decisione 1, L1 | sosta senza `confermata (GUI-D7)` (CEX-04) |
| R02 | absent | fail | comune vincolo 2 | `viola` e simili al posto di `rischia` (CEX-05) |
| R03 | ownership | fail | L27, comune vincolo 6 | tipo della firma minima dichiarato da chi non possiede la riga (CEX-06) |
| R04 | prefix | fail | L26, C17, C24 | prefisso diverso dalla tabella o in collisione (CEX-07) |
| R05 | unique | fail | comune struttura, decisione 20 | ID definito due volte, anche fra gemelle (CEX-08) |
| R10 | prefix | warn | L26 | slug del file senza riga nella tabella del comune (CEX-07) |
| R06 | unique | warn | comune struttura | buco nella numerazione (CEX-08) |
| R07 | sources | warn | comune vincolo 1 | meno di 3 fonti 2024-2026 legate a un ID (CEX-09) |
| R08 | questions | fail | comune struttura | punto di §11 senza A, B o p (CEX-10) |
| R09 | questions | warn | L28, comune vincolo 10 | `OD<n>` in una riga di §11, da controllare (CEX-10) |

### 3.3 Regole di giudizio (al critico, una per una)

| Regola | Origine | Domanda per il critico |
|---|---|---|
| J1 | decisione 1 | avviso breve o proposta e dialogo: il qualificatore scelto è quello giusto? |
| J2 | L24 | ogni messaggio all'owner ha il Kind adatto e l'`Access` più alto degli input? |
| J3 | comune vincolo 2 | la norma si applica a Carlo (uso personale)? se no, «buona pratica» e «rischia» se distribuito |
| J4 | comune vincolo 1 | la fonte è primaria e dice davvero ciò per cui è citata? (lo script vede solo anno e ID) |
| J5 | comune vincolo 1, comune autocritica (e) | avanguardia: la soluzione da manuale è solo la fase 1 dichiarata? |
| J6 | comune autocritica (c) | coerenza con le sorelle che leggono le stesse interfacce |
| J7 | comune vincolo 8, OD3 | nessun dato sensibile e nessun nome del datore di lavoro |
| J8 | comune vincolo 4 | nessuna coscienza o emozione provata dichiarata |
| J9 | comune autocritica (a) | la spec copre davvero la richiesta della sua riga |
| J10 | L27 | una modifica alla madre è scritta in §10 e non fatta di nascosto in §3 |
| J11 | L28, comune vincolo 10 | un `OD<n>` segnalato da R09 è citato come applicato o rimesso in discussione? |
| J12 | decisione 23, L24 | `Unknown` è confrontato come `Caveau` e mai come 0, anche in prosa e nei blocchi di codice? |

### 3.4 Interfaccia dello script

`python -I scripts/lint-spec.py <spec> [--base <ref>] [--owns …] [--uses …] [--rules <toml>] [--twin <spec>]
[--stats]` e `python -I scripts/lint-spec.py --self-test [--rules <toml>]`. Funzioni nuove: `load_rules(path_or_ref)`
(valida tipi e `origin`, CEX-D6, CEX-03), `strip_code_spans(line)` (CEX-D7), `apply_rule(rule, text, ctx)` (un
dispatcher per `kind`, nessun `eval`), `judgment_list(rules)` (CEX-11), `self_test(rules)` (CEX-12).

## 4. Flusso

1. Lo script legge la spec e, con `--base`, il TOML della base (CEX-D8); valida il file di regole (CEX-D6).
2. Esegue i controlli attuali (CEX-02), poi ogni regola eseguibile nel suo `scope`: di testo sui paragrafi uniti e senza
   codice, di struttura sul testo intero (CEX-D7), togliendo i colpi coperti da una `allow` identica. Base senza TOML
   ⇒ solo i controlli attuali e il WARN del modo storico (CEX-D6).
3. Stampa `WARN`, poi `FAIL`, poi la lista `CRITICO` (CEX-11), poi `SPEC OK` o `SPEC FAIL (<n>)`.
4. Il run corregge ogni FAIL e controlla ogni WARN prima del commit; il coordinatore riesegue il lint con la base del
   brief (fa fede, CEX-S7); il critico riceve la lista `CRITICO` e giudica solo quella più ciò che vede da sé.

## 5. Difese

| ID | Difesa |
|---|---|
| CEX-S1 | Il file di regole è un file di politica del gate: un run di spec non può toccarlo (`ALLOWED_PREFIXES` già fallisce un diff fuori dalle spec) e con `--base` le regole vengono dalla base (CEX-D8); da aggiungere a `docs/process/SECURITY-PATHS.txt` (§10). |
| CEX-S2 | Nessun codice dal TOML: niente `eval`, `exec` o import; i `kind` sono un elenco chiuso; `tomllib` legge solo dati. |
| CEX-S3 | Regex con tetto: al massimo 200 caratteri; ammessi letterali, classi, ancore, `\b`, `(?i)` iniziale e gruppi con alternanza **non quantificati** (R01 passa); vietati ogni quantificatore subito dopo `)` e più di un quantificatore illimitato per pattern. Il modulo `re` non ha timeout: ogni regola gira nel lint in un sottoprocesso con 2 s di tetto, oltre ⇒ FAIL (fallisce chiuso). Unità di testo: una riga di tabella, una voce di lista o un paragrafo di prosa, rientri tolti; oltre 4000 caratteri ⇒ FAIL `unit too long`. |
| CEX-S4 | L'uscita cita al massimo 80 caratteri della riga colpita: lo script non ricopia nei log pezzi lunghi di spec. |
| CEX-S5 | Con `--base` **tutti** i file di politica vengono dalla base: confini, comune, decisioni, `UMANO-confini.md` e TOML; un file di politica mancante sulla base ⇒ FAIL (fuori dal modo storico del solo TOML). La guardia dei percorsi usa `git diff --no-renames --name-only <base>` contro l'albero di lavoro più i file non tracciati: vede il vecchio nome di un rinomino e le modifiche non ancora committate (il lint gira prima del commit). |
| CEX-S6 | Sezioni trovate solo dalle righe di titolo già validate (inizio riga, fuori dai blocchi di codice), mai con una ricerca nel testo: un titolo finto in un code span non sposta `scope`. Vale anche per i controlli attuali e per il modo storico. Uno `scope` che seleziona zero righe ⇒ FAIL rules. Recinti secondo CommonMark (``` o ~~~ a inizio riga, chiusura lunga almeno quanto l'apertura); un recinto non chiuso ⇒ FAIL `unclosed fence` (CEX-D5). |
| CEX-S7 | Il giudicato non sceglie il giudice: `--rules` insieme a `--base` ⇒ errore; la base deve essere un antenato di `HEAD` (uguale ammessa, prima del primo commit), altrimenti FAIL. Il run può scegliersi una base sbagliata, quindi fa fede la riesecuzione del coordinatore con la base del brief (§4), non l'uscita citata dal run. |

## 6. Errori

| Caso | Effetto |
|---|---|
| TOML assente o illeggibile | `FAIL rules: <motivo>`, `SPEC FAIL` (CEX-D6) |
| `kind` sconosciuto, `level` o `pattern` di tipo sbagliato, zero regole | `FAIL rules R<nn>: …`, `SPEC FAIL` |
| `origin` che non si risolve | `FAIL rules R<nn>: origin '<x>' not found` (CEX-03) |
| `--base` senza il TOML sulla base | modo storico: controlli attuali e `WARN rules: absent on base, new checks skipped` (CEX-D6, CEX-Q3) |
| TOML assente senza `--base` | `FAIL rules: missing` (CEX-D6) |
| regex rifiutata da CEX-S3 | `FAIL rules R<nn>: unsafe pattern` |
| `allow` senza `reason` | `FAIL rules allow: reason missing` |

## 7. Test

File `scripts/tests/lint_spec_test.py`, `unittest`, eseguito con `python -I -m unittest`; spec di prova come stringhe
in file temporanei. Ogni test con git crea un repo usa e getta (tempfile + git init) e non tocca mai il checkout.

| Test | Prova |
|---|---|
| `test_bare_sosta_fails_with_line` | una spec con `alla sosta` nudo alla riga 12 ⇒ `FAIL R01 line 12` e `SPEC FAIL` (CEX-04) |
| `test_qualified_sosta_passes` | `alla sosta confermata (GUI-D7)` ⇒ nessun colpo R01 |
| `test_wrapped_qualifier_passes` | forma a fine riga e `confermata (GUI-D7)` sulla riga dopo, anche rientrata, stessa unità ⇒ nessun colpo (CEX-D7) |
| `test_code_span_is_skipped` | la forma nuda fra backtick o in un blocco di codice non scatta (CEX-D7) |
| `test_guillemets_are_checked` | la forma nuda fra «…» scatta (CEX-D7) |
| `test_viola_fails_violazione_passes` | `viola` ⇒ FAIL R02; `violazione` ⇒ niente (CEX-05) |
| `test_foreign_interface_declared_fails` | `interface IDrivingState` in §3 senza `--owns L1` ⇒ FAIL R03 col proprietario GUI (CEX-06) |
| `test_foreign_interface_in_csharp_block_fails` | la stessa dichiarazione dentro un blocco ```csharp di §3 ⇒ FAIL R03 (le regole di struttura leggono il codice, CEX-D7) |
| `test_owned_interface_declared_passes` | lo stesso con `--owns L1` ⇒ niente R03 |
| `test_prefix_mismatch_fails` | prefisso diverso dalla riga dello slug ⇒ FAIL R04 (CEX-07) |
| `test_prefix_umano_collision_fails` | prefisso uguale a un 2 lettere UMANO ⇒ FAIL R04 |
| `test_twin_slug_accepted` | gemella con slug proprio e `--twin` sulla spec della riga ⇒ niente R04 (decisione 20) |
| `test_slug_without_row_warns` | slug assente dalla tabella ⇒ WARN R10 |
| `test_duplicate_id_fails_across_twins` | stesso ID in spec e `--twin` ⇒ FAIL R05 (CEX-08) |
| `test_numbering_gap_warns` | `XXX-01`, `XXX-03` ⇒ WARN R06; con `--twin` che definisce `XXX-02` niente WARN |
| `test_two_sources_warn` | due fonti 2024-2026 ⇒ WARN R07, esito invariato (CEX-09) |
| `test_question_without_b_fails` | riga Q senza B ⇒ FAIL R08 (CEX-10) |
| `test_list_style_question_p_on_following_line` | punto Qn a lista con A, B e `p=0.7` sulle righe dopo ⇒ niente R08; senza la `p` ⇒ FAIL R08 (CEX-10) |
| `test_reopened_od_warns` | riga Q che chiede OD5 ⇒ WARN R09 |
| `test_judgment_rule_has_no_automatic_check` | una regola `judgment` con testo che le corrisponderebbe ⇒ nessun FAIL né WARN, esito invariato, solo la riga `CRITICO J1` nella lista (CEX-11) |
| `test_judgment_list_always_complete` | tutte le J del TOML stampate anche su una spec pulita |
| `test_valid_rules_load` | il TOML della fase 1 si carica senza errori, con R01-R10 e J1-J12 (CEX-01) |
| `test_missing_rules_file_fails_closed` | TOML assente senza `--base` ⇒ `SPEC FAIL`, mai `SPEC OK` (CEX-D6) |
| `test_base_without_rules_is_legacy_mode` | `--base` più vecchia del TOML ⇒ controlli attuali e il WARN del modo storico, nessuna regola nuova (CEX-D6) |
| `test_wrong_type_fails_closed` | `level = 1` o `pattern = true` ⇒ FAIL rules |
| `test_unknown_origin_fails` | `origin = "decisione 99"` e `origin = "L1, decisione 99"` ⇒ FAIL rules; `"comune autocritica (c)"` si risolve (CEX-03) |
| `test_allow_needs_exact_line_and_reason` | `allow` su riga diversa non copre; senza `reason` FAIL (CEX-D5) |
| `test_rules_read_from_base` | con `--base` una regola tolta nell'albero di lavoro scatta ancora (CEX-D8) |
| `test_policy_files_read_from_base` | confini cancellati o svuotati nell'albero di lavoro ⇒ R03 usa quelli della base; confini assenti sulla base ⇒ FAIL (CEX-S5) |
| `test_rename_and_uncommitted_edit_caught` | rinomino dei confini dentro `docs/superpowers/specs/` e modifica non committata del comune ⇒ FAIL `touched outside the spec` (CEX-S5) |
| `test_fake_heading_in_code_span_ignored` | un code span con un finto titolo di §11 e una `p` in Rapporti non salva una §11 senza `p` (CEX-S6) |
| `test_unclosed_fence_fails` | recinto ``` aperto e mai chiuso ⇒ FAIL (CEX-S6) |
| `test_rules_flag_with_base_refused` | `--rules` con `--base` ⇒ errore; base non antenata ⇒ FAIL (CEX-S7) |
| `test_slow_pattern_times_out` | pattern con alternanza ripetuta su un testo lungo ⇒ rifiutato dalla sintassi o `RULES FAIL` per tempo (CEX-S3) |
| `test_unsafe_pattern_rejected` | `(a+)+` e l'alternanza `a` o `aa` ripetuta con `+` sul gruppo ⇒ FAIL rules (CEX-S3) |
| `test_self_test_requires_examples` | regola senza `bad` ⇒ `RULES FAIL` (CEX-12) |
| `test_self_test_bad_must_fire` | regola il cui `bad` non scatta, o il cui `good` scatta ⇒ `RULES FAIL` (CEX-12) |
| `test_stats_counts_hits` | `--stats` su una spec con due colpi R01 stampa `R01 2` (CEX-14) |
| `test_hit_excerpt_capped` | riga colpita di 300 caratteri ⇒ estratto di al massimo 80 (CEX-S4) |
| `test_existing_output_unchanged` | le righe attuali di `lint-spec.py` sulla spec di prova restano identiche (CEX-02) |

## 8. Rischi noti

- **Falsi positivi**: la misura trova usi che forse non sono rimandi (`legato alla sosta` come nome di un luogo): `allow`
  del coordinatore, senza allentare R01. Anche R02 ne ha: «un'idea che li `viola` è scartata» non parla di norme (CEX-Q2).
- **Fiducia di troppo in `SPEC OK`**: un verde meccanico non è un voto; la lista `CRITICO` resta in uscita.
- **Deriva dal contratto**: una riga Lnn cambia e la regola no; CEX-03 lega la regola alla sua origine e il coordinatore
  riguarda il TOML a ogni revisione.
- **Regex fragili** sull'italiano (elisioni, maiuscole): ogni regola porta `bad` e `good` e il self-test le prova.

## 9. Fasi

- **Fase 1** (questa spec, dichiarata fase 1): TOML con R01-R10 e J1-J12, caricamento fail-closed, self-test, test
  Python di §7, in `scripts/lint-spec.py`, e cablaggio dei test e di `--self-test` in `check-docs.ps1` (CEX-13).
- **Fase 2**: `rz spec lint` dentro `rz` con la voce in `automazioni.toml` (modalità `prova`),
  `--stats` sui rami delle spec per la misura di CEX-D9.
- **Fase 3**: regole proposte dai reperti del critico (un reperto ripetuto due volte e falsificabile diventa una
  regola R o, se non è meccanico, una J), con la stessa misura prima e dopo.

## 10. Da verificare prima del piano

1. **Pezzo condiviso che manca nei confini**: il file `LACUNE-regole.toml` vale per tutte le spec; serve una riga
   nuova dei confini (L46), «Regole eseguibili del contratto», con un solo proprietario: la
   riga #72 (coordinatore), contenuto compreso. Il formato sta in CEX §3.1 come estensione di L27.
2. Aggiungere `docs/research/briefs/LACUNE-regole.toml`, `scripts/lint-spec.py` e i file che le regole leggono
   (`LACUNE-confini.md`, `LACUNE-comune.md`, `LACUNE-decisioni-rev17.md`, `UMANO-confini.md`) a
   `docs/process/SECURITY-PATHS.txt` **prima** del piano (CEX-S1, CEX-S5); oggi nessuno dei sei è nell'elenco;
   `docs/process/` è fuori dal perimetro di questo run. Due classi nuove proposte per RECURRING-FINDINGS:
   guardia dei percorsi su `--name-only base...HEAD` cieca a rinomini e modifiche non committate; ricerca di sezione
   non ancorata all'inizio riga spostata da un titolo finto.
3. Il cablaggio in `check-docs.ps1` dei test Python di §7 e di `--self-test` (CEX-13) è in fase 1; oggi nessun gate esegue
   test Python di `scripts/` fuori da `scripts/rz/tests/`, da verificare.
4. Misura di CEX-D9 contro i reperti del critico: i rapporti dei gruppi 1-6 non stanno nel repo (gli Storici del comune
   e dei confini ne danno solo il riassunto); la conta «regola ⇒ reperti presi» è da verificare quando
   il coordinatore li fornisce. Comando della base: per ogni ramo `origin/task/*-SPEC1`, `git diff --name-only
   origin/task/LACUNE-BASE...<ramo> -- docs/superpowers/specs/` e grep delle forme nude fuori dai backtick.
5. RECURRING-FINDINGS non ha una classe per i reperti di testo delle spec: proporne una («regola del contratto
   violabile da script ma lasciata al critico») spetta al coordinatore.
6. Data esatta del rilascio di OPA 1.0 (fine 2024 secondo l'annuncio, da verificare sulla pagina della release).
7. Data esatta del post Anthropic sulle valutazioni degli agenti (2026 secondo le copie indicizzate, da verificare).
8. Vale (linter di prosa con regole YAML `existence`, `substitution`, `conditional`) è il modello di R01 e R02: la
   documentazione ufficiale non è stata letta in questo run, da verificare prima di copiarne i nomi dei tipi.
9. Soglia di R07 (CEX-09): la soglia 3 fonti sta nel vincolo 1 del comune (decisione 25, 2026-11-03); R07 resta WARN come da CEX-09.

### Fonti

| Fonte | Anno | Decisione |
|---|---|---|
| Open Policy Agent, «Announcing OPA 1.0» e release v1.0.0 (openpolicyagent.org, github.com/open-policy-agent/opa) | 2024 | CEX-D1 |
| J. Gu e al., «A Survey on LLM-as-a-Judge», arXiv:2411.15594 (v6 rivista nel 2025) | 2024 | CEX-D4 |
| H. Li e al., «LLMs-as-Judges: A Comprehensive Survey on LLM-based Evaluation Methods», arXiv:2412.05579 | 2024 | CEX-D4 |
| Anthropic, «Demystifying evals for AI agents» (anthropic.com/engineering): valutatori a codice, a modello e umani | 2026 | CEX-D3 |
| Python 3.11, modulo `tomllib` (docs.python.org) | 2022 | CEX-D1 (non 2024-2026: fonte tecnica di supporto) |

## 11. Punti aperti per l'owner

| ID | Domanda | A | B | Risposta prevista |
|---|---|---|---|---|
| CEX-Q1 | Dove vive il linter nella fase 1? | A: resta `scripts/lint-spec.py` con la riga «perché non nel bot», e passa in `rz` nella fase 2 a serie LACUNE chiusa | B: va subito in `rz spec lint` e i brief in corso cambiano comando | A, p=0,75 |
| CEX-Q2 | R02 (`viola` invece di `rischia`) blocca o avvisa? | A: blocca (FAIL), perché una norma scritta come fatto è un errore che il critico ha già chiesto di correggere | B: avvisa (WARN), perché `viola` può essere usato anche fuori dalle norme | A, p=0,65 |
| CEX-Q3 | Le spec già scritte su una base senza file di regole? | A: modo storico (CEX-D6): su quelle basi solo i controlli attuali più un WARN, e il consolidamento (#73) passa le regole nuove su tutte le spec una volta, dalla base che le contiene | B: lo script prende sempre le regole dalla testa di `task/LACUNE-BASE`, qualunque sia la base, e le 11 spec con la forma nuda falliscono subito e vanno corrette prima del consolidamento | A, p=0,70 |

## 12. Approvazione

Owner — 2026-11-03 — «Tutte previste»

## Storico

- 2026-11-03 — creata dal run cloud CONTRATTO-ESEGUIBILE-SPEC1 sulla base `task/LACUNE-BASE` 30400024 (spec #147,
  prefisso CEX), con la misura della base sui rami delle spec LACUNE.
- 2026-11-03 — dopo il revisore di correttezza (CHANGES, nessun high): regole di struttura sul codice, paragrafi uniti
  per R01, grammatica chiusa di `origin`, modo storico per le basi senza TOML, R04 solo FAIL e R10 nuovo WARN, vecchia
  R10 su `Unknown` diventata J12, gemelle in R04 e R06, test aggiunti, rifiuto di ogni quantificatore su un gruppo.
- 2026-11-03 — dopo il revisore di sicurezza (CHANGES, nessun high): CEX-S5 file di politica dalla base e guardia senza
  rinomini, CEX-S6 sezioni ancorate e recinto non chiuso, CEX-S7 niente `--rules` con `--base`, sintassi regex
  ristretta con tetto di tempo nel self-test, elenco completo per SECURITY-PATHS.
- 2026-11-03 — dopo il ricontrollo (CHANGES, nessun high): sintassi regex che ammette R01, tetto di tempo nel lint,
  unità di testo definite, base uguale a `HEAD` ammessa, recinti CommonMark, CEX-S6 anche sui controlli attuali.
- 2026-11-03 — rev. 1 — correzioni del critico fresco G8 (CEX-09, CEX-10, §7, CEX-13, §8, Rapporti, §10 confini)
- 2026-11-03 — rev. 2 — ricontrollo del critico G8
- 2026-11-03 — approvata dall'owner («Tutte previste»: accettate le risposte previste dei punti aperti).
