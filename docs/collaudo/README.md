# Collaudo del PC

Questa cartella contiene i rapporti del collaudo completo dell'assistente sul PC del proprietario.
Ogni prova ha una sua cartella con data (per esempio `2026-11-28-pc`) e dentro:
`rapporto.md` (il rapporto in italiano semplice: ogni fase e ogni pagina e "VA", "NON VA" oppure "SALTATA"),
`giro-lettura.md` e `giro-lettura.json` (le pagine di lettura provate una per una), `foto/` (le foto del pannello) e `log/` (i registri grezzi).
L'assistente viene acceso su dati finti in una cartella temporanea: i tuoi dati veri non vengono toccati.
Per lanciare tutto: `powershell -NoProfile -File scripts/collaudo-pc.ps1`
(il piano e in `docs/superpowers/plans/2026-11-28-collaudo-pc.md`).

Opzioni utili:
- `-Fase 4` fa solo il giro «da proprietario» (pagine di lettura e i 12 scenari di `scripts/collaudo/scenari.psd1`).
- `-ModelloLocale` prova anche la chat, solo con un modello sul PC (mai a pagamento).
- Solo il giro, scegliendo gli scenari: `powershell -NoProfile -File scripts/collaudo/tour-proprietario.ps1 -Scenari "2,3,4"`.
- `-SoloVerifica` (sul giro) controlla soltanto che la cartella dei dati sia finta ed esce senza accendere niente.
