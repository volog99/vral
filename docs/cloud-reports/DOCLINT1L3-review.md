# Security review DOCLINT1L3 (revisore-sicurezza)

Verdict: APPROVE
Head: ec2b1bcb6e80730199473b0dd6be4b07b786bad1

Range: task/BATCH1128B...task/DOCLINT1L3 -- scripts (bfc9714, 2d14fe5, 94f98d1, ec2b1bc).

## Round 3 (ec2b1bc)
- R2-F1 closed. `_md_files` (scripts/rz/docs.py:169-178) prunes subfolders with `_is_link`, an lstat-based check that covers
  S_ISLNK and FILE_ATTRIBUTE_REPARSE_POINT. Pruning happens before os.walk descends (topdown default), the file filters use
  `_is_link`, and no os.path.islink or isjunction call is left in docs.py.
- Re-ran the round-2 junction emulation (dir symlink with os.path.islink patched blind) on ec2b1bc: only
  `LINK docs/a.md:1 -> out/secret.md (outside repo)`, PROBES []. Nothing outside the repo is read or probed.
- `test_linked_subfolder_and_file_are_pruned_even_when_islink_is_blind` covers the case, red on the old code per the coordinator.
- test_docs_links: 36 run, OK, 1 skipped. Tests changed in this task only add lines (0 removed).
- Real tree: `--links` output is byte-identical to the base (15 LINK lines).
- UNVERIFIED, not blocking: `test_real_junction_is_outside_and_not_probed` runs only on Windows and could not run here. By trace
  its logic is sound: the junction is pruned in `_md_files`, the target walk stops at the reparse point through lstat
  (recorded as non-following), and the junction is removed before the tempdirs.
- Possible Windows-only test risk (not security): if %TEMP% is an 8.3 short path, self.root differs from realpath. The recorder
  would then flag inside paths, and the symlink/junction recorder tests would go red. Run them once on the owner machine.

## Earlier rounds
- Round 1: F1 (junctions on Python 3.11), O1 (top-level linked SCAN_TOPS) and O2 (recorder blind to stat on the link path).
  All three were fixed in 94f98d1.
- Round 2: R2-F1 (os.walk followed junction subfolders), fixed in ec2b1bc.
- Still sound:
  - The target walk lstats only the prefixes under real_root, never through a link.
  - `..` is normalised lexically first.
  - No realpath on targets.
  - TOCTOU is acceptable for a lint.
  - The probe recorder fails on the base code, and the root-ancestor exclusion hides no doc-derived probe.

## New recurring class (for RECURRING-FINDINGS)
- Link detection on Windows with `os.path.islink`/`os.path.isjunction` alone misses junctions on Python < 3.12 and other
  reparse points. Use lstat `st_file_attributes & FILE_ATTRIBUTE_REPARSE_POINT`.
- `os.walk(top, followlinks=False)` still follows a `top` that is a symlink, and it follows junction subdirectories on Windows
  (it checks only islink). Prune `dirs` with an lstat-based link check.
