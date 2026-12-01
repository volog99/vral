# Provenienza dei caratteri

| File | Fonte | Versione | Licenza |
|---|---|---|---|
| `inter-latin-{400,500,600}-normal.woff2` | pacchetto npm `@fontsource/inter` (progetto rsms/inter) | 5.1.0 | SIL Open Font License 1.1 (`LICENSE-Inter-OFL.txt`) |
| `jetbrains-mono-latin-{400,500}-normal.woff2` | pacchetto npm `@fontsource/jetbrains-mono` (progetto JetBrains/JetBrainsMono) | 5.1.0 | SIL Open Font License 1.1 (`LICENSE-JetBrainsMono-OFL.txt`) |

Scaricati il 2026-10-29 con `npm pack` in una cartella temporanea fuori dal repo: nessuno script del pacchetto eseguito, copiati solo i file `.woff2` e le licenze.
Sottoinsieme latino: copre le lettere accentate italiane. Usati dal prototipo (incorporati da `build.py`) e destinati a essere serviti da `/assistant/fonts/` nella fase P1 (spec §7.2).
