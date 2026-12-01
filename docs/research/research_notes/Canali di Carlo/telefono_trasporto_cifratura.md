# Android companion, phone-PC transport, E2E messaging and a SIM for the agent (late 2026)

Date: 2026-11-02 · Status: research notes (design input, not evidence of implementation; not legal advice) · Author: Carlo (worker fork, Claude Opus 5.5)
Legend as in `notifiche_e_canali.md`.

## 1. Waking the phone

- Doze: Google recommends FCM over a home-made persistent connection; **high-priority** FCM only for messages that end in
  a user-visible notification; a foreground service keeps network access; `isIgnoringBatteryOptimizations()` checks the
  exemption; Doze can be forced with `adb shell dumpsys deviceidle force-idle`. **[verified]**
  ([Doze and App Standby](https://developer.android.com/training/monitoring-device-state/doze-standby))
- UnifiedPush with a self-hosted ntfy distributor delivers pushes without Google Play Services (Nextcloud Talk, Matrix
  clients). **[verified]** ([Nextcloud guide](https://nextcloud.com/?p=430119), [etke.cc ntfy](https://etke.cc/help/extras/ntfy/))

Takeaway: FCM as a **content-free wake-up** (random id only), content fetched over our own encrypted channel; UnifiedPush
as the Google-free option.

## 2. Reaching the home PC

- Tailscale (WireGuard mesh, NAT traversal) is the common way to reach a home PC from a phone; Headscale is a self-hosted
  coordination server that works with the official clients but lags in features. Android "Always-on VPN" reconnects badly
  in some reports (disconnects after idle, "block non-VPN connections" conflicts); ~5% battery a day reported for a
  WireGuard always-on tunnel. **[verified, secondary]**
  ([knazarov](https://knazarov.com/posts/connecting_to_home_pc_from_mobile_phone/),
  [Tailscale forum](https://forum.tailscale.com/t/android-alwayson-waning-sentiments-re-tailscale/3984),
  [Open WebUI](https://docs.openwebui.com/ecosystem/computer/phone-and-remote/tailscale.md))
- Tailnet Lock: nodes must be signed by trusted node keys, so the coordination server alone cannot add a device.
  **[memory]** (tailscale.com/kb/1226/tailnet-lock)

Takeaway: mesh with Tailnet Lock, no port open on the router, plus application-level signatures with the device keys
(VERIF factor A) so the mesh is never the only lock.

## 3. End-to-end encryption

- Telegram Bot API: the bot talks to Telegram's servers; only secret chats are E2E and bots are not in secret chats; a bot
  reads everything sent to it. Cloud chats = transport encryption + server-side storage. **[verified]**
  ([Telegram APIs](https://core.telegram.org/api), [sleekflow](https://sleekflow.io/blog/telegram-api))
- Telegram Bot API 9.3 (2025-12-31) added `sendMessageDraft` (stream a reply while it is generated); 10.3 (2026-08-24)
  added `can_stop`/`keep_on_stop` and `sendRichMessageDraft`; 9.1-9.2 added checklists. **[verified]**
  ([Bot API changelog](https://core.telegram.org/bots/api-changelog))
- Signal: PQXDH (2023) then SPQR, the "triple ratchet", released 2025-10-02: ML-KEM ratchet mixed with the Double Ratchet,
  formally analysed with Cryspen. **[verified]** ([signal.org/blog/spqr](https://signal.org/blog/spqr/))
- Matrix bots get E2EE through matrix-nio/vodozemac. **[verified, secondary]** ([pypi adapter](https://pypi.org/project/erispulse-matrixadapter/4.3.0/))
- MLS, RFC 9420 (2023), is the IETF group E2E standard. **[memory]**

Takeaway: Telegram is fine for "something happened, open the app" and for non-private chat; private classes travel only
in our own app, E2E with keys we hold.

## 4. The agent's own phone and SIM

- Android roles: `ROLE_SMS` (API 29) gives the default SMS app `SMS_DELIVER`, and requires SENDTO/respond-via-message
  components; `ROLE_CALL_SCREENING` for screening calls; roles need user consent via `createRequestRoleIntent`.
  **[verified]** ([RoleManager](https://developer.android.com/reference/android/app/role/RoleManager))
- Android 15 hides one-time codes from untrusted notification listeners; Android 16 also redacts them on the lock screen.
  The default SMS app receives the SMS itself, so a companion that holds `ROLE_SMS` is not affected. **[verified]**
  ([Android Authority](https://androidauthority.com/android-15-two-factor-authentication-codes-3492585),
  [Android 16](https://www.androidauthority.com/android-16-sensitive-notifications-lock-screen-3501564))
- Italy: only the line holder can ask for a SIM replacement or portability (AGCOM 86/21/CIR); SPID/CIE allowed for SIM
  activation; the SIM must be registered to an identified person (the owner). **[verified, secondary]**
  ([smartworld](https://www.smartworld.it/news/attivazione-sim-semplificata-spid-cie.html),
  [telefonino.net](https://www.telefonino.net/notizie/portabilita-nuove-regole-dal-7-novembre/))

## 5. A brain on the phone when the PC is off

- LiteRT-LM (Google AI Edge) runs Gemma on Android CPU/GPU/NPU; Gemma 3n E2B ~16 tok/s decode on an S24 Ultra; Gemma 4 E2B
  ~47-52 tok/s decode, TTFT ~0.3 s, 676 MB peak on an S26 Ultra (Google's own numbers). **[verified]**
  ([LiteRT-LM overview](https://ai.google.dev/edge/litert-lm/overview))

Takeaway: a small on-device model is enough for a declared "modalità ridotta" (PORTA PC-19 T1) when the PC is off; it must
pass the same identity and safety exam before it may speak as Carlo (MENTE DM9).

## Gaps
- Battery-killer behaviour of the specific phones (owner's target in RFC-022 §5; Carlo's phone not bought) must be measured.
- Tailnet Lock and Telegram `disable_notification` come from memory: re-read before the plan.
