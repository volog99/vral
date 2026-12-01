# COM0 report
base: 6b1958b (origin/main); head: 6742298 (task/COM0, pushed; report commit follows)
files (git diff --stat): docs/process/COMUNICAZIONE.md (new, 18 lines), docs/DOCUMENTATION_INDEX.md (+1)
criterio 1: MET - table columns ID, regola, controllo, stato, criterio di rimozione; all 8 rows have a non-empty removal criterion (read back, no test: docs only)
criterio 2: MET - rows COM1..COM8 cite R-numbers (1,2,4,9,10,12-14,25-27,29,30,34-38,40-42,57,65,67,69,70,77) and are all `trial`
criterio 3: MET - index lists COMUNICAZIONE.md and the research archive
criterio 4: MET - git diff --stat shows only docs files
commands: git push origin task/COM0 exit 0; gitleaks not installed -> regex scan of git diff origin/main..HEAD, no match (grep exit 1)
verify.ps1 not run: docs-only diff, no code or test touched
reviewers: revisore-codice and revisore-sicurezza NOT run (docs-only, no src or SECURITY-PATHS file touched; pick-reviewer not run)
decision taken: the brief gives no group-to-rule mapping for COM1..COM8; I grouped the rules by theme (see registry), owner may regroup
non verificato: rule grouping vs the owner's planned COM1..COM8; research file lines 1-40 plus grepped rule rows only, not read whole
why not in the bot: n/a (no script proposed)
