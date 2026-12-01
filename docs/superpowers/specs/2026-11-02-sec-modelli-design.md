# SEC-MODELLI — sicurezza dei modelli locali: Ollama mai esposto in rete, firma e provenienza

| Data | Stato | Autore |
|---|---|---|
| 2026-11-02 | bozza, da approvare dall'owner | Carlo |

Prefisso SMO. Estende CER (`2026-11-01-porta-cervello-design.md`, ramo `origin/task/CERVELLO-SPEC1`, ancora non su main): CER controlla già il digest, qui si aggiunge ciò che manca. Solo documento: nessun codice toccato.

## Rapporti con codice e spec esistenti

- **CER PC-10** (digest all'avvio e prima di ogni cambio; se diverso il modello torna `candidate`, ruolo «degradato», nuovo esame) e **CER PC-S5** (prova con digest finto): restano come sono. SMO non ricalcola né ridefinisce il digest; lo legge dalla `ModelCard` (CER PC-01) e lo usa come chiave della provenienza.
- **CER PC-01/PC-11/PC-19**: la scheda, i motivi dell'esame e i livelli degradati T0-T3 sono di CER. SMO aggiunge un motivo («rete non sicura» o «provenienza non verificata») che usa quegli stessi stati, senza stati nuovi.
- **L19** (confini, proprietario AGG): `ISignatureVerifier.VerifyAsync(string artifactPath, string bundlePath, TrustPolicy)` → `VerificationResult(Valid, SignerIdentity, Digest, Error?)`. SMO lo usa, non lo implementa e non ne ridefinisce il tipo. Righe possedute da SMO: nessuna (riga #34 del rapporto; nei confini SMO legge solo L19).
- **L10** `EmergencyStop` e **C11** caveau: nessuna interazione nuova. Il modello bloccato dalla guardia non apre un percorso verso modelli non locali: la guardia di riservatezza CER (PC-S2) resta intatta.
- **Codice (localizzato con `scripts/ref.ps1`)**: l'indirizzo di Ollama è oggi configurabile come testo libero: `ChatSettings.cs:13` (`DefaultOllamaBaseUrl = "http://localhost:11434"`), `ChatSettings.cs:23` (`OllamaBaseUrl { get; set; }`), `ModelProviderClient.cs:22` (default `"http://127.0.0.1:11434"` in `DefaultBaseUrl`) e `ModelProviderClient.cs:28-29` (`DiscoverAsync(provider, baseUrl, ...)`, accetta qualunque `baseUrl`). L'insieme dei fornitori locali è `ModelProviderLocality.cs:7-44` (Ollama, LlamaCpp, LmStudio, Vllm). `Contracts/ModelConfig.cs:73-111` (progetto Contracts) è la configurazione del modello. Regola già presente: `ModelProviderLocality.IsLocalService` (:28-37) e `ChatSettings.IsLoopbackHost` (`ChatSettings.cs:63`) applicano la regola host loopback; `IModelEndpointGuard` le riusa e aggiunge solo sonda del listener e controllo dell indirizzo risolto, senza una seconda regola di località. `ModelCard` e `ISignatureVerifier` non esistono ancora nel codice (`ref.ps1`: nessun simbolo): sono progetto di CER e AGG.
- **AGG** (ondata 4): dopo questa spec. SMO chiede ad AGG la forma di `TrustPolicy` (§10), non la inventa.

## 1. Decisioni

- **SMO-D1** — L'endpoint di ogni fornitore locale deve essere raggiungibile solo da questo computer. Il prodotto lo verifica due volte: sull'indirizzo configurato (testo) e sul listener reale (sonda dall'interfaccia di rete non-loopback). Ragione: Cisco (2025) ha trovato oltre 1.100 server Ollama esposti, circa il 20% con modelli usabili senza autorizzazione; la configurazione da sola non basta, perché `OLLAMA_HOST` può aprire la porta fuori dal nostro controllo.
- **SMO-D2** — Fail closed: porta aperta fuori da localhost ⇒ **avvio del ruolo locale rifiutato**, ruolo «degradato» con lo stato di CER PC-19, avviso all'owner Kind `EarlyWarning` (L24) con `Access` il più alto degli input. Il prodotto resta in funzione senza quel modello (T0 funziona senza modelli, CER PC-S6).
- **SMO-D3** — La provenienza è un record separato dalla `ModelCard` (`ModelProvenance`), chiave: il digest di CER PC-10. Non si aggiunge un secondo digest.
- **SMO-D4** — Le firme passano solo da `ISignatureVerifier` (L19). SMO decide *quando* chiamarlo e *che cosa fare* dell'esito.
- **SMO-D5** — Fase 1 onesta: oggi la maggior parte dei modelli Ollama non ha un bundle di firma. Stato `unsigned` consentito solo con conferma dell'owner e digest «fissato» (pin); stato `signed` con identità attesa è fiducia piena; firma invalida ⇒ rifiuto, mai declassamento a `unsigned`.
- **SMO-D6** — Nessuna autenticazione fai-da-te davanti a Ollama (proxy, token) in fase 1: la difesa è non esporre. Se in futuro serve l'accesso da un altro computer, passa dal canale già autenticato del prodotto (RET), mai dalla porta del modello.

## 2. Requisiti

| ID | Requisito |
|---|---|
| SMO-01 | La guardia `IModelEndpointGuard` controlla ogni fornitore in `ModelProviderLocality.LocalProviders` all'avvio, a ogni cambio di scheda e a ogni cambio di `baseUrl`. |
| SMO-02 | Un `baseUrl` è accettato solo se l'host è un indirizzo loopback (127.0.0.0/8, ::1) o `localhost` che si risolve su loopback; socket locale ammesso. Qualunque altro host, anche privato (192.168.x), è rifiutato. |
| SMO-03 | Sonda del listener: dall'interfaccia non-loopback del computer la porta del modello deve rifiutare la connessione. Se risponde ⇒ SMO-D2. La sonda non invia dati e non legge modelli. |
| SMO-04 | Redirect e risoluzione DNS: il controllo si fa sull'indirizzo risolto al momento della connessione, non sul nome (difesa da DNS rebinding); nessun redirect seguito verso host diverso. |
| SMO-05 | `ModelProvenance(CardId, Digest, Origin, Source, SignatureState, SignerIdentity?, VerifiedAt, PinProofRef?)` salvato nello stesso SQLite delle schede. `SignatureState`: `signed`, `unsigned_pinned`, `invalid`. |
| SMO-06 | Un modello entra in uso solo con provenienza `signed` o `unsigned_pinned`; `invalid` o assente ⇒ resta `candidate` (CER PC-S3) e l'owner vede il motivo (Kind `EarlyWarning`, L24). |
| SMO-07 | Un digest cambiato (CER PC-10) invalida anche la provenienza: serve nuova verifica o nuova conferma. Mai il pin si trasferisce al nuovo digest. |
| SMO-08 | Download del modello: solo da origini elencate in un registro delle origini del prodotto (non nel codice come testo sparso); l'owner può aggiungerne. Verifica del digest *prima* di rendere il file visibile al runtime. |
| SMO-09 | Ogni rifiuto e ogni conferma di pin entrano nel registro azioni (stesso registro di CER PC-13), senza segreti. |
| SMO-10 | **Firma legata al digest**: la firma deve coprire il manifest (ogni strato: pesi, TEMPLATE, SYSTEM, adattatori); il gate costruisce `artifactPath` dal digest della scheda e accetta `Signed` solo se `VerificationResult.Digest` è uguale al digest della scheda. |
| SMO-11 | **Digest dal disco**: il digest si ricalcola dai blob su disco (non lo si prende dalla risposta del server) all'avvio e a ogni sessione; il processo proprietario del listener deve essere quello atteso (percorso del programma e firma). Porta presa da un altro processo ⇒ SMO-D2. |
| SMO-12 | **Sonda periodica**: tutti gli indirizzi attivi (IPv4 e IPv6, VPN, Hyper-V, port-forward) a ogni avvio, a ogni cambio di rete e con un timer; la sonda controlla anche che il server rifiuti origini web diverse (`OLLAMA_ORIGINS`). |
| SMO-13 | **Un solo gestore HTTP** per tutti i client dei fornitori locali: non segue redirect e verifica l'indirizzo loopback alla connessione. |
| SMO-14 | Pin e nuove origini li approva solo l'owner autenticato con `OwnerProof` (VER); `PinProofRef` registra il riferimento a quella prova, non la prova. La richiesta è Kind `Question` di PRE (L24), `Access` il più alto degli input, e in marcia si rimanda alla sosta (OD5). Gli agenti non possono chiamare l'approvazione. |

## 3. Pezzi

```csharp
// Ryzhuk.Assistant.Core/Models/Security (tutti nuovi; nomi in inglese)
public interface IModelEndpointGuard
{
    Task<EndpointVerdict> CheckAsync(ModelProvider provider, string baseUrl, CancellationToken ct);
}
public sealed record EndpointVerdict(bool Safe, EndpointRisk Risk, string? ExposedAddress);
public enum EndpointRisk { None, NonLoopbackHost, ListenerExposed, RedirectOffHost, Unresolvable }

public interface IModelProvenanceStore
{
    Task<ModelProvenance?> GetAsync(string digest, CancellationToken ct);
    Task SaveAsync(ModelProvenance p, CancellationToken ct);
}
public sealed record ModelProvenance(string CardId, string Digest, string Origin, string Source,
    SignatureState SignatureState, string? SignerIdentity, DateTimeOffset VerifiedAt, string? PinProofRef);
public enum SignatureState { Signed, UnsignedPinned, Invalid }

public interface IModelProvenanceGate   // orchestra: chiama ISignatureVerifier (L19), non lo reimplementa
{
    Task<ProvenanceVerdict> EvaluateAsync(ModelCardRef card, string artifactPath, string? bundlePath, CancellationToken ct);
}
public sealed record ProvenanceVerdict(bool Allowed, SignatureState State, string Reason);
```

`ModelCardRef` è la vista minima (id, digest, provider) della scheda di CER PC-01; nessun campo nuovo sulla scheda. `TrustPolicy` è di AGG (§10). `OwnerProof` è di VER; `PinProofRef` ne è l'id.

## 4. Flusso

1. **Avvio / cambio scheda**: per ogni fornitore locale `IModelEndpointGuard.CheckAsync`. `Safe=false` ⇒ ruolo degradato, avviso Kind `EarlyWarning`, nessuna chiamata al modello (SMO-D2).
2. **Digest** (CER PC-10) invariato. Se coincide con la scheda, si legge `ModelProvenance` per quel digest.
3. **Provenienza assente** (modello nuovo): `IModelProvenanceGate.EvaluateAsync` → se esiste un bundle chiama `ISignatureVerifier.VerifyAsync(artifactPath, bundlePath, policy)`; `Valid` con identità attesa ⇒ `Signed`. Senza bundle ⇒ richiesta di pin Kind `Question` di PRE «modello non firmato: origine X, digest Y» (in marcia rimandata, OD5); con `OwnerProof` l'owner può fissarlo (`UnsignedPinned`, SMO-14).
4. **Esame d'ingresso** di CER (PC-11) solo dopo la provenienza accettata.
5. **Riavvii e aggiornamenti di Ollama**: ripetono 1-2 (gli aggiornamenti possono cambiare l'indirizzo di ascolto o i digest).

## 5. Difese

- **Esposizione**: SMO-02/03/04; il test positivo è la sonda, non la sola lettura della configurazione.
- **Bypass di autenticazione del server**: la CVE-2025-63389 (2025) riguarda l'autenticazione dell'API Ollama; con la porta non raggiungibile da altri computer la superficie è minima. I dettagli della CVE (versioni, impatto) sono «da verificare» (§10). Il prodotto registra la versione di Ollama letta all'avvio e la mostra all'owner; la soglia minima di versione va nel registro delle origini, non nel codice.
- **Modello manomesso**: digest (CER PC-10) + provenienza; un file sostituito sul disco cambia il digest.
- **Supply chain**: origini elencate (SMO-08); OWASP Top 10 for LLM Applications 2025, voce LLM03:2025 Supply Chain.
- **Nessun segreto** nei log della guardia: si registrano indirizzo e porta, mai contenuti.

## 6. Errori

| Caso | Comportamento |
|---|---|
| Sonda impossibile (nessuna interfaccia non-loopback) | `Safe` solo se l'indirizzo configurato è loopback; si registra «sonda non eseguibile». |
| Host non risolvibile | `Unresolvable` ⇒ rifiuto. |
| `ISignatureVerifier` in errore (rete di trasparenza non raggiungibile) | `Error` ≠ firma invalida: stato resta `candidate`, nessun declassamento; si riprova al prossimo avvio. |
| Firma presente ma invalida | `Invalid` ⇒ rifiuto e avviso Kind `EarlyWarning`; il pin manuale non lo scavalca. |
| Owner nega il pin | il modello resta `candidate`. |

## 7. Test

In `tests/Ryzhuk.Assistant.Tests/Models/Security/`:

- `EndpointGuardTests.OllamaPortOpenOutsideLocalhost_StartupRefused` — **porta Ollama aperta fuori da localhost ⇒ avvio rifiutato**: ascoltatore finto su interfaccia non-loopback ⇒ `Safe=false`, ruolo degradato, nessuna chiamata al modello.
- `EndpointGuardTests.NonLoopbackBaseUrl_Rejected` (host 192.168.x, nome pubblico, IPv6 non-loopback).
- `EndpointGuardTests.DnsRebinding_ResolvedAddressChecked` e `RedirectToOtherHost_NotFollowed`.
- `EndpointGuardTests.LoopbackOnly_Accepted` (127.0.0.1, ::1, localhost).
- `ProvenanceGateTests.SignedByExpectedIdentity_Allowed` con `ISignatureVerifier` finto (L19).
- `ProvenanceGateTests.InvalidSignature_RefusedEvenIfPinned`.
- `ProvenanceGateTests.VerifierError_KeepsCandidate_NotInvalid`.
- `ProvenanceGateTests.Unsigned_RequiresOwnerPin`; `DigestChanged_PinNotTransferred` (con il digest finto di CER PC-S5).
- `ProvenanceGateTests.SignedArtifactDigestMismatch_Refused` (SMO-10: pesi firmati con TEMPLATE alterato).
- `EndpointGuardTests.ListenerOwnedByOtherProcess_Refused`, `DigestRecomputedFromBlobs_ServerClaimIgnored` (SMO-11).
- `EndpointGuardTests.AllActiveAddressesProbed_Ipv6AndVpn` e `NetworkChange_Reprobes` (SMO-12).
- `LocalClientHandlerTests.Redirect307_NotFollowed_ChatClientsShareHandler` (SMO-13).
- `ProvenanceGateTests.PinWithoutOwnerProof_Refused` e `PinRequest_IsQuestionKind_DeferredWhileDriving` (SMO-14, OD5).
- `EndpointGuardTests.ExposedNotice_IsEarlyWarningKind` (SMO-D2).
- `ProvenanceStoreTests.RoundTrip_NoSecretsInRecord`.
- Classi che aprono socket reali: `[Trait("Category","Slow")]`.

## 8. Rischi noti

- Falso allarme su macchine con più interfacce o VPN: nessuna interfaccia si dichiara «attendibile» (coerente con SMO-Q3 A); l'owner vede l'indirizzo esposto e chiude la porta.
- La sonda vede solo l'interfaccia del computer, non il firewall del router: l'esposizione a Internet via port-forwarding non è rilevata (SMO-Q2).
- Pochi modelli firmati: `UnsignedPinned` è fiducia sull'origine, non prova di integrità a monte.
- Sigstore richiede rete per la trasparenza; offline si usa la verifica con chiave (decisione di AGG).

## 9. Fasi

- **Fase 1 (dichiarata)**: SMO-01…SMO-04 e SMO-11…SMO-13 (guardia su configurazione, listener, processo, gestore HTTP), SMO-05…SMO-07, SMO-10, SMO-14 con `UnsignedPinned`; un modello che dichiara un bundle ma non lo presenta, o il cui bundle è stato tolto dopo una verifica riuscita, è rifiutato (nessun declassamento a `unsigned`); SMO-09.
- **Fase 2**: firma obbligatoria per le origini che pubblicano bundle (model-signing, Sigstore v1.0, 2025); registro delle origini firmate; SMO-08 completo; ML-BOM CycloneDX per ogni modello (origine, digest, firma, licenza).
- **Fase 3**: attestazione di build dei runtime (Ollama) e confronto con un registro delle versioni vulnerabili aggiornabile (voce AGG).

## 10. Da verificare prima del piano

1. **CVE-2025-63389**: versioni colpite e impatto reali (il rapporto dice «bypass di autenticazione fino a v0.12.3»; fonte secondaria, non letta qui).
2. Cisco 2025: cifre (>1.100 server, ~20% accessibili) riprese dalle note di ricerca, pagina non riletta.
3. Forma di `TrustPolicy` (identità attese, modalità online/offline): da definire in AGG (L19); se AGG non la fissa, serve una riga nei confini.
4. Come Ollama espone digest e blob su disco (stabilità dopo riavvio: già punto aperto di CER) e se esistono bundle di firma per i modelli della libreria Ollama.
5. Art. 15 del Regolamento (UE) 2024/1689 (cybersicurezza) vale per i sistemi ad alto rischio: Carlo non lo è, quindi per SMO è buona pratica; se Carlo venisse distribuito in un uso ad alto rischio, rischia di applicarsi (da verificare).
6. CER non è ancora su main: citare PC-10/PC-S5 per ID e rileggerli prima del piano.
7. Modifica alla madre proposta: CER PC-11 aggiunga i due motivi di SMO (rete non sicura, provenienza non verificata).

## 11. Punti aperti per l'owner

**SMO-Q1 — Modelli non firmati.** A) L'owner conferma a mano ogni modello non firmato (pin sul digest) e il prodotto lo usa da allora. B) Il prodotto rifiuta ogni modello non firmato, anche se l'owner lo vuole. Risposta prevista: **A, p = 0,85**: quasi nessun modello Ollama ha oggi una firma; B renderebbe il prodotto inutilizzabile in fase 1 (si passa a B per le origini firmate in fase 2).

**SMO-Q2 — Esposizione a Internet.** A) Il prodotto controlla solo il computer (loopback e listener) e avvisa l'owner di verificare il router a mano. B) Il prodotto prova anche dall'esterno, con un servizio di terzi, se la porta è visibile da Internet. Risposta prevista: **A, p = 0,80**: B invia l'indirizzo IP a terzi, in contrasto con la linea locale-first; si può riconsiderare come opzione facoltativa.

**SMO-Q3 — Più computer.** A) Un modello su un altro computer di casa è raggiungibile solo attraverso il canale autenticato del prodotto (RET), mai con la porta del modello aperta in LAN. B) L'owner può dichiarare un host di casa fidato per la porta del modello. Risposta prevista: **A, p = 0,80**: la rete di casa ha dispositivi e ospiti non fidati e un modello aperto è usabile senza autorizzazione.

**SMO-Q4 — Che cosa fa il rifiuto.** A) Con la porta esposta il prodotto rifiuta solo il ruolo locale e continua con gli altri livelli (degradato). B) Il prodotto si ferma del tutto finché l'owner non chiude la porta. Risposta prevista: **A, p = 0,75**: il rischio è l'accesso altrui al modello, non l'uso che ne fa il prodotto; il segnale resta visibile e l'owner può passare a B dalle impostazioni.

## 12. Approvazione

(vuota)

## Fonti

- Cisco, «Detecting exposed LLM servers: a Shodan case study on Ollama», 2025 → SMO-D1, SMO-Q2.
- CVE-2025-63389, 2025 → §5 (dettagli da verificare).
- Sigstore, «model-signing v1.0» (OpenSSF), 2025 → SMO-D4, SMO-D5, fase 2.
- Google Security, «Taming the Wild West of ML: practical model signing with Sigstore», 2025 → SMO-D5, §9.
- OWASP, Top 10 for LLM Applications 2025, voce LLM03:2025 Supply Chain → §5.
- CycloneDX, ML-BOM (versione da verificare) → fase 2.

## Storico

- 2026-11-02 — prima bozza (run SEC-MODELLI-SPEC1), base `task/LACUNE-BASE` 2e1c14b2.
- 2026-11-02 — rev. 2 dopo il critico del gruppo 4, sul contratto rev 1.6 (f6981e95): fonti in `## Fonti` prima dello Storico; SMO-09 dopo SMO-08; avvisi Kind `EarlyWarning`, richiesta di pin Kind `Question` rimandata in marcia (OD5); `OwnerProof` (VER) e `PinProofRef`; OWASP LLM03:2025; art. 15 AI Act buona pratica; ML-BOM CycloneDX in fase 2; autore Carlo; §10 numerato.
