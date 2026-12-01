# Ripartenza dello sviluppo con il processo v2 (tappa 9)

Controllo automatico: `python -I scripts/rz doctor --restart [--state <STATO.json>]` (offline, non serve il demone).
Esce 0 con `READY`, 1 con `NOT READY: <motivi>`. Le task `android/` sono elencate a parte (fuori dal flusso a batch).
Prova su stato temporaneo: `scripts/tests/pv2-restart-selftest.ps1`.

Campi di `STATO.json` che il controllo legge: `process_version`, `ripartenza.moduli_concordati`, `ripartenza.moduli_provati`,
`ripartenza.vecchi_script.<nome>.{modulo,attivo}`, `ripartenza.ram_baseline`; per ogni task `in_coda`: `area`, `tipo`,
`file_dichiarati`, `brief`, e `piegata_in` se assorbita da un'altra. Le task `in_coda` parcheggiate (`rz park`) non sono
controllate: il rapporto le elenca in una riga "parcheggiate, non controllate"; prima di `rz unpark` vanno completate.

## Lista di controllo (decide il proprietario)
1. `rz doctor --restart` stampa `READY`.
2. Ordine delle task e task scartate o piegate approvati dal proprietario.
3. Pilota: un solo batch, al massimo 4 task di una sola area, gate completo locale, proprietario sul pannello.
4. Esito del pilota e `rz metrics` confrontati con la baseline del Task 2 (tempo di ciclo, costo, gate rossi).
5. Solo dopo un pilota verde e il consenso: regime (task locali e fino a 6 cloud, tutte le aree).

## Piano di ritorno (dal meno al piu drastico)
1. Disarmare il modulo che si comporta male (`ram_armed`, `telegram_armed`, `launch_armed` a `false` in `rz.toml`, poi riavvio di `rz`).
2. Riattivare il vecchio script di quel modulo (`ripartenza.vecchi_script.<nome>.attivo` torna `true` e si riavvia lo script).
3. Ultima scelta: `process_version: 1` in `STATO.json`, tornando ai vecchi script per tutto.
Non cancellare mai i vecchi script finche il modulo non e provato; ogni passo e registrato con motivo e orario.
