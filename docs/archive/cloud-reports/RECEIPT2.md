ESITO: ✅ RECEIPT2 fatto. Ricevuta v2 a campi con lunghezza (`v2:` in Sig), v1 ancora valide, righe JSON con chiavi doppie rifiutate. Base adad974, head 24c9598 (+ commit del rapporto).
SERVE DA TE: merge di task/RECEIPT2 (cloud-merge.ps1). Nessuna classe Slow toccata.
Comandi: verify -Stage build exit 0 "BUILD PASS 0 errors, 0 warnings"; -Stage test -Filter Audit: rosso prima "Failed: 7, Passed: 18" (AuditReceiptTests), verde dopo "Passed: 458, Failed: 0"; -Stage fast exit 0 "Passed: 7486, Failed: 0, Skipped: 34"; gitleaks scan origin/main "no leaks found" (x2).
File: src/Ryzhuk.Assistant.Core/Audit/AuditLedger.cs +60/-6, tests/.../Audit/AuditReceiptTests.cs +108 (Canonical e Sign senza hunk).
C1 NewRecords_CarryTheV2ReceiptMarker (rosso: "2 out of 2 items did not pass") + NewRecordsCarrySig verde.
C2 PipeSwappedInSignedField_FailsReceipt_NamingTheLine x4 reason/detail, |<->¦ (rosso prima: tutti 4 Failed).
C3 V1Receipts_StillVerify (fixture firmata col messaggio v1); ReceiptWithTheWrongVersionMarker_Fails (v1+marca v2, v2 senza marca, v3, base64 rotto): mutazione "v2 accetta anche v1" -> "Failed ReceiptWithTheWrongVersionMarker_Fails".
C4 DuplicateProperty_FailsVerify_/FailsVerifyReceipts_AsUnreadableLine (rossi prima).
C5 mutazione messaggio v1 per record nuovi + via AllowDuplicateProperties -> "Failed: 7" (4 pipe, 2 dup, marca); ripristinato.
C6 filtro Audit "Passed: 458, Failed: 0".
Revisori: revisore-codice "VERDICT: APPROVE" (medium test base64 rotto: corretto in 24c9598); revisore-sicurezza "VERDICT: APPROVE".
Aperti (low, fuori scope): Verify() lancia NRE su "reason"/"mac" null (già su main, fallisce chiuso); test di modifica non copre ogni campo firmato; commento Sig in AuditRecord.cs; record v1 restano malleabili per |/¦ (legacy).
Perché non nel bot: nessuno script nuovo.
