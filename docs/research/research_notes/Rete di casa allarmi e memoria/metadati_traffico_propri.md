# Recording traffic metadata of the owner's own devices (Windows 11 PC, Android phone)

Data: 2026-11-01 · Stato: research notes (input for the R2/R3 design spec, not evidence of implementation) · Autore: research subagent

Scope: metadata only (who/what process, when, to where, how much, DNS name, TLS fingerprint), on the owner's own devices with consent. Out of scope by assignment: other people's devices, network-wide capture, MITM of others, covert monitoring.

## 1. Windows 11 capture without a custom kernel driver

### Takeaway
The best no-own-driver stack is an elevated user-mode ETW consumer (Microsoft-Windows-Kernel-Network for every TCP/UDP connect/accept/send/recv with PID and sizes, plus Microsoft-Windows-DNS-Client for query name/result with PID), via the .NET TraceEvent library; Sysmon (events 3 + 22) is a ready-made alternative that ships its own Microsoft-signed driver, WFP auditing (5156/5158) is complete but "High" volume and has no byte counts, and polling GetExtendedTcpTable misses short-lived flows and is only a fallback/enrichment.

### Cited Findings
**ETW (event tracing, user-mode consumer, elevated)**
- Microsoft-Windows-Kernel-Network provider event IDs: 10/11 = DataSent/DataReceived, 12/15 = ConnectionAttempted/ConnectionAccepted, 42/43 = UDP send/receive; attaching to this provider is only possible when running as NT_USER/SYSTEM (i.e., elevated) — [Velociraptor Windows.ETW.KernelNetwork](https://docs.velociraptor.app/artifact_references/pages/windows.etw.kernelnetwork)
- The kernel TCP/IP event classes (TcpIp_V0/V1) carry daddr, saddr, dport, sport, size and PID ("identifier of the process associated with the request"); event types 10–16 = send, receive, connect, disconnect, retransmit, accept, reconnect (docs are legacy, min client Windows XP — old but still the schema reference) — [Microsoft Learn TcpIp_V0_TypeGroup1](https://learn.microsoft.com/en-us/Windows/win32/etw/tcpip-v0-typegroup1), [TcpIp_V1_TypeGroup1](https://learn.microsoft.com/en-us/windows/win32/etw/tcpip-v1-typegroup1)
- TcpIp_TypeGroup2 (ConnectIPV4/AcceptIPV4) adds TCP options and a `connid` "unique connection identifier used to correlate events belonging to the same connection" — [Microsoft Learn TcpIp_TypeGroup2](https://learn.microsoft.com/en-us/windows/win32/etw/tcpip-typegroup2)
- Microsoft-Windows-DNS-Client provider GUID {1c95126e-7eea-49a9-a3fe-a378b03ddb4d}, messages in dnsapi.dll — [winevt-kb](https://winevt-kb.readthedocs.io/en/latest/sources/eventlog-providers/Provider-Microsoft-Windows-DNS-Client.html)
- DNS-Client event 3008 (query completed) has QueryName, QueryType, QueryOptions, QueryStatus, QueryResults; PID/process (e.g. msedge) come from the ETW event header. Known issue: QueryResults may include extra A/AAAA records from the ADDITIONAL section (not only the ANSWER) — [gist by rep](https://gist.github.com/rep/a459f639cf267949e24c1f55c6c5aeeb)
- Microsoft.Diagnostics.Tracing.TraceEvent latest version 4.0.0 (updated 2026-10-14), ships netstandard2.0 (computed compatible with .NET 8/9/10); includes TraceEventSession (enables ETW providers, real-time) and EtwTraceEventSource — [NuGet](https://www.nuget.org/packages/Microsoft.Diagnostics.Tracing.TraceEvent)

**Sysmon (Sysinternals; installs its own boot-start driver + protected-process service)**
- Sysmon is "a Windows system service and device driver"; the service runs as a protected process; the driver installs as boot-start. Page published 2026-09-10; runs on Windows 11+ / Server 2019+ — [Microsoft Learn Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon)
- Event 3 (NetworkConnect): TCP/UDP connections, **disabled by default**, linked to a process by ProcessId/ProcessGuid, with source/destination hostnames, IPs, ports, IPv6 flag; default install has "no network monitoring" — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon)
- Event 22 (DNSEvent): generated "when a process executes a DNS query, whether the result is successful or fails, cached or not"; telemetry exists since Windows 8.1 — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon)
- Config: include/exclude rules per event (e.g. log NetworkConnect only on 443/80, exclude an image); `DnsLookup` (reverse DNS) default True — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon)
- Sysmon events carry no byte counts (event 3 fields listed are process, IPs, ports, hostnames) — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon) (absence inferred from the field list)
- Native "built-in Sysmon" as a Windows 11 optional feature: announced Nov 2025; shipped to Insider Dev/Beta (builds 26300.7733 / 26220.7752) in Feb 2026, off by default, enable optional feature then `sysmon -i` — [BleepingComputer](https://bleepingcomputer.com/news/microsoft/microsoft-rolls-out-native-windows-11-sysmon-security-monitoring), [Windows Insider blog](https://blogs.windows.com/windows-insider/2026/02/03/announcing-windows-11-insider-preview-build-26300-7733-dev-channel). Status conflict: Microsoft's KB5077241 page says the feature "has been removed from the documentation and is planned for a future release" — [Microsoft Support KB5077241](https://support.microsoft.com/en-gb/help/5077241); a lower-authority blog claims GA in March 2026 KB5079473 — [TurboGeek](https://www.turbogeek.co.uk/?p=9467). Note: the owner's PC is build 26300 (Dev channel), so the optional feature may already be present.

**WFP auditing (Security log)**
- Subcategory "Filtering Platform Connection" emits 5154/5155 listen permitted/blocked, 5156/5157 connection permitted/blocked, 5158/5159 bind permitted/blocked; FilterID for permitted TCP is often 0 — [Microsoft Learn WFP Auditing](https://learn.microsoft.com/windows/win32/fwp/auditing-and-logging)
- Policy "Audit Filtering Platform Connection": default off; Microsoft labels it "Volume: High" — [Policy CSP - Audit](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-audit)
- Enable via `auditpol /set /subcategory:"Filtering Platform Connection" /success:enable /failure:enable` (admin); Windows 11 adds Filter Origin and Interface Index fields to 5157/5152 (blocks) — [Microsoft Learn Filter origin audit](https://learn.microsoft.com/windows/security/operating-system-security/network-security/windows-firewall/filter-origin-documentation)
- Events are written to the system Security log — [WFP Auditing](https://learn.microsoft.com/windows/win32/fwp/auditing-and-logging)

**Polling the connection tables**
- GetExtendedTcpTable enumeration is a "point-in-time snapshot"; "short-lived connections may be missed" — [Binalyze KB](https://kb.binalyze.com/air/features/acquisition/acquisition-profiles/windows-collections/tcp-connections)
- Polling fails for short-lived flows like DNS/DHCP; event tracing is the suggested alternative (2013, old) — [Wireshark-dev](https://lists.wireshark.org/archives/wireshark-dev/201304/msg00239.html)
- TIME_WAIT rows have owning PID 0, breaking per-process attribution (2011, old) — [Len Holgate](https://lenholgate.com/blog/2011/02/getextendedtcptable-mib-tcptable-owner-pid-and-time-wait.html)

**Per-connection byte counts (ESTATS)**
- Extended TCP stats are disabled by default per connection; must be enabled with SetPerTcpConnectionEStats, which requires Administrators membership and an elevated (requireAdministrator) process; GetPerTcpConnectionEStats with TcpConnectionEstatsData returns TCP_ESTATS_DATA_ROD_v0 — [GetPerTcpConnectionEStats](https://learn.microsoft.com/windows/win32/api/iphlpapi/nf-iphlpapi-getpertcpconnectionestats), [SetPerTcpConnectionEStats](https://learn.microsoft.com/windows/win32/api/iphlpapi/nf-iphlpapi-setpertcpconnectionestats)
- Check EnableCollection in the Rw struct; if enabling failed the Rod data is "meaningless random data". Since Win10 1709 do not disable/re-enable stats (counters may not reset and other apps get confused); store previous values and subtract — [SetPerTcpConnectionEStats](https://learn.microsoft.com/windows/win32/api/iphlpapi/nf-iphlpapi-setpertcpconnectionestats)
- Row must be an existing TCP connection (from GetTcpTable) — [GetPerTcpConnectionEStats](https://learn.microsoft.com/windows/win32/api/iphlpapi/nf-iphlpapi-getpertcpconnectionestats)

**How named tools do it**
- Portmaster (Windows): own kernel driver in the stack via WFP; kernel caches verdicts, only new connections go to user mode; Linux uses nfqueue + eBPF//proc for socket→PID — [Safing docs OS Integration](https://docs.safing.io/portmaster/architecture/os-integration), [DeepWiki (secondary, auto-generated)](https://deepwiki.com/safing/portmaster/3.3-process-and-connection-tracking). Windows PID attribution: DeepWiki says from WFP classify context with IP Helper fallback; the official wiki lists IP Helper (iphlpapi) — sources disagree.
- Portmaster limitation: domain↔connection matching uses resolved IPs, so two processes using different domains on the same IP can be mismatched — [Safing docs](https://docs.safing.io/portmaster/architecture/os-integration)
- Portmaster PR (March 2026) adds owner-PID tracking in the Windows kext and split-tunnel redirect verdict (dev stage) — [GitHub PR #2137](https://github.com/safing/portmaster/pull/2137)
- simplewall: pure WFP configuration tool (does not use Windows Firewall), optional dropped-packet log (Win7+) and allowed-packet log (Win8+) to file; filters persist after the app exits — [simplewall GitHub mirror](https://github.com/Mastade/simplewall), [Neowin 3.7](https://www.neowin.net/software/simplewall-wfp-tool-37/)

### Inferences
- Recommended R2 design: a SYSTEM/elevated .NET 10 service using TraceEvent 4.0 real-time session on Kernel-Network (connect/accept/send/recv/UDP) + DNS-Client; aggregate send/recv sizes per connection in memory and emit one flow record on disconnect/idle (Zeek-like). This gives byte counts and PID without own driver and without the High-volume Security log.
- Join DNS→connection by (PID, resolved IP, time window) — this avoids Portmaster's documented cross-process mismatch because ETW DNS events carry the PID.
- Sysmon 3/22 is a good "second witness" (protected process, harder for malware to tamper than our service) and needs no code, but adds a third-party driver; native Sysmon on build 26300 may make it zero-install. No byte counts → cannot replace ETW.
- WFP 5156 is most useful for blocks (5157) and as a tamper-evident cross-check, not as the main source.
- Polling GetExtendedTcpTable + ESTATS is only worth it for long-lived TCP enrichment (RTT, retransmits); it misses UDP/QUIC bytes and short flows.

### Gaps
- No measured CPU % or events/day for Kernel-Network or DNS-Client ETW on a desktop; no primary Microsoft manifest page for Kernel-Network payload fields was fetched (field names come from legacy TcpIp classes + Velociraptor).
- DNS-Client event 3020 and exact event set (3006/3008/3020) not confirmed from a primary source.
- Whether Kernel-Network send/recv events are emitted per packet or per batch (impacts volume) not confirmed.
- GlassWire, TinyWall and osquery internals not found in this pass (osquery's `process_open_sockets` is known to be table-polling, but not cited here).
- Microsoft-Windows-TCPIP provider (connection-level events) not researched in detail.

## 2. Android capture (own phone, no root)

### Takeaway
A local VpnService app is the only root-free way to see per-connection metadata with per-app attribution (Android 10+ via ConnectivityService owner lookup; reliable DNS attribution on Android 12+), but Android allows only one VPN at a time, so it conflicts with a real VPN unless the monitor app itself chains to the VPN (RethinkDNS proxies to WireGuard); NetworkStatsManager gives coarse per-app byte buckets with only a user-granted Usage Access permission and no VPN.

### Cited Findings
- "There's only one active service per user or profile. Starting a new service automatically stops an existing service." — [Android Developers VPN guide](https://developer.android.com/develop/connectivity/vpn)
- Always-on VPN since Android 7.0, system can start it at boot; lockdown ("Block connections without VPN") blocks non-VPN traffic; apps outside allow/disallow lists lose network under lockdown; apps binding to a specific network lose connectivity under lockdown — [Android VPN guide](https://developer.android.com/develop/connectivity/vpn)
- Per-app VPN: allow list OR disallow list (not both); lists fixed at establish(); `allowBypass()` lets apps pick their own network — [Android VPN guide](https://developer.android.com/develop/connectivity/vpn)
- VPN service must be foreground (startForeground, non-dismissible notification) on Android 8.0+ — [Android VPN guide](https://developer.android.com/develop/connectivity/vpn)
- Android 14: apps targeting it must declare a foreground service type or get MissingForegroundServiceTypeException — [Android 14 FGS types](https://developer.android.com/about/versions/14/changes/fgs-types-required); whether VpnService is exempt was not confirmed (see Gaps).
- NetGuard: "The only way to build a no-root firewall on Android is to use the Android VPN service"; cannot run alongside other VPNs ("Android doesn't allow chaining of VPN services"); IPv4/IPv6 TCP/UDP; doesn't work for work profile/Secure Folder/dual apps, can't handle incoming connections; PRO logs all outgoing traffic and exports PCAP — [NetGuard GitHub](https://github.com/M66B/NetGuard)
- PCAPdroid: VpnService, "No external VPN is actually created, the traffic is processed locally"; per-app connections view; shows SNI or DNS query per connection; nDPI protocol detection; only outgoing connections captured; non-root mode alters L3/L4 headers; PCAP dump; PCAPNG (paid) stores app UIDs/direction; malware detection is a paid feature; root mode gives near 1:1 capture — [PCAPdroid quick start](https://emanuele-f.github.io/PCAPdroid/quick_start)
- PCAPdroid changelog: option to disable blocking of private DNS (v1.5.2), fix for repeated local TCP connects when private DNS enabled (v1.6.3) — [PCAPdroid releases](https://github.com/emanuele-f/PCAPdroid/releases)
- RethinkDNS: per-flow owner from ConnectivityService on Android 10+ (/proc/net on ≤9); "DNS tracking is reliable on Android 12+", heuristic on ≤11; DNS relayed to user-chosen DoH/DoT/DNSCrypt/ODoH; logs latency, query, answer; proxifies TCP/UDP over SOCKS5/HTTP CONNECT/WireGuard, multiple WireGuard upstreams split per app; on-device blocklists not possible under Play distribution — [rethink-app GitHub](https://github.com/celzero/rethink-app)
- Android resolves DNS on behalf of apps, so per-app DNS attribution is not straightforward (forum citing rethink) — [F-Droid forum](https://forum.f-droid.org/t/reality-of-foss-projects-a-conspiracy/15199?page=4)
- With Private DNS (DoT) enabled, queries go to the DoT server even when a VPN app is active (community answer, not official) — [Tor forum](https://forum.torproject.org/t/android-orbot-with-private-dns-enabled/10405)
- NetworkStatsManager exists in android.app.usage with NetworkStats.Bucket and UsageCallback — [Android reference](https://developer.android.com/reference/android/app/usage/NetworkStatsManager) (the fetched page did not expose permission/bucket details; see Gaps)

### Inferences
- R3 design: two tiers. Tier A (always, zero conflict): NetworkStatsManager per-UID rx/tx buckets with Usage Access — cheap, no VPN slot used, good for "app X used 300 MB on mobile at night" signals. Tier B (opt-in): own local VpnService (or adopt RethinkDNS/PCAPdroid exports) for per-connection DNS/SNI/IP metadata; must chain to the owner's real VPN via WireGuard upstream (RethinkDNS pattern), otherwise it displaces it.
- For DNS capture via VPN, Private DNS (DoT, port 853) must be off or set to "automatic" and DoT blocked so Android falls back to the VPN's DNS (PCAPdroid's "block private DNS" option implies this mechanism); in strict mode the monitor loses query names and only sees SNI/IP.
- Target Android 12+ for reliable per-app DNS attribution.

### Gaps
- Battery impact of VpnService monitors: no measured figures found (NetGuard page gives none).
- Official Android statement on Private DNS strict mode vs VpnService DNS not found; only community source.
- Android 14–16 FGS type for VpnService (whether exempt, or `systemExempted`/`specialUse`) not confirmed from primary docs.
- NetworkStatsManager permission (PACKAGE_USAGE_STATS), bucket size (believed 2 h) and per-UID query method signatures not confirmed from the fetched page.
- No 2023–2026 academic paper on per-app traffic monitoring was retrieved in this pass.

## 3. Turning metadata into security signals

### Takeaway
High-signal, low-noise: matches against curated threat feeds (abuse.ch ThreatFox/URLhaus, Hagezi TIF) and "first time this app/process contacted this domain"; medium: JA4 fingerprint changes for a known process and beaconing scores (RITA-style interval/size regularity); noisy: newly-registered-domain lists and aggressive tracker tiers, which are better used as enrichment than as alerts.

### Cited Findings
- JA4+ suite: JA4 (TLS client), JA4S, JA4H, JA4L/LS, JA4X, JA4SSH, JA4T/TS, JA4D, JA4N, scanners; a_b_c structure allows hunting on parts (e.g. GreyNoise JA4_ac) — [FoxIO ja4 GitHub](https://github.com/FoxIO-LLC/ja4)
- Licensing: JA4 (TLS client) BSD-3, no patent claims; other JA4+ methods patent-pending under FoxIO License 1.1 (academic and internal business use, no monetization; OEM license for vendors) — [FoxIO ja4](https://github.com/FoxIO-LLC/ja4)
- JA4 sorts ciphers and extensions (robust to Chromium's 2023 extension-order randomization and to "cipher stunting"); fingerprints still change as TLS libraries update, roughly yearly; implementations in Python, Rust, Zeek, Wireshark plugin; database at ja4db.com; example malware fingerprints incl. Cobalt Strike, Sliver, IcedID, Qakbot, LummaC2 — [FoxIO ja4](https://github.com/FoxIO-LLC/ja4)
- OCSF Network Activity has `ja4_fingerprint_list` (JA4+ objects) and a `tls` object — [OCSF 1.4.0 Network Activity](https://schema.ocsf.io/1.4.0/classes/network_activity)
- ThreatFox exports require a personal Auth-Key in the URL; since 2025-05-01 IOCs older than 6 months expire and are excluded from API and exports — [ThreatFox export](https://threatfox.abuse.ch/export/)
- One free abuse.ch Auth-Key reportedly works across ThreatFox, URLhaus, MalwareBazaar; URLhaus API at urlhaus-api.abuse.ch/v1/ (secondary source) — [Archivarix](https://echo.archivarix.net/archive/urlhaus)
- Hagezi tiers (counts vary per build): Light 78,564; Normal 175,760; Pro 211,739 (recommended); Pro++ 225,088; Ultimate 283,426 (high breakage). TIF (malware, C2, phishing, scams) Full 1,851,038 / Medium 318,186 / Mini 192,317 + IP list; updates daily 11:00 UTC (mirror every 4–8 h); formats Adblock, DNSMasq, Wildcard, RPZ — [Hagezi GitHub](https://github.com/hagezi/dns-blocklists)
- Hagezi NRD lists (Stamus Labs data, may lag days) up to ~3M entries per weekly band; entropy NRD/DGA lists; author warns they "can spike memory usage and include false positives" — [Hagezi GitHub](https://github.com/hagezi/dns-blocklists)
- Beaconing (RITA approach as described in a patent): total score = average of interval score (skew, dispersion, connection-count) and data-size score (skew, dispersion, smallness); jitter from uniform RNG keeps data symmetric so skew still detects it; dispersion weakens with more jitter; Bowley skew and median deviation used — [USPTO 11356345](https://image-ppubs.uspto.gov/dirsearch-public/print/downloadPdf/11356345); background — [Black Hills InfoSec Zeek+RITA](https://www.blackhillsinfosec.com/?p=14990), [Active Countermeasures](https://www.activecountermeasures.com/threat-hunting-ip-based-beacons-video-blog/)
- Sysmon itself "does not provide analysis of the events it generates" — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon)

### Inferences
- Signal ranking for a personal assistant: (1) feed hit (ThreatFox/URLhaus/Hagezi TIF) on DNS name or IP — alert; (2) new destination domain for a signed, known process (per-process baseline) — low-urgency notice, batched daily; (3) unsigned/new binary with outbound traffic — alert; (4) beacon score high for a non-browser process to a non-CDN destination — notice; (5) JA4 change for a process with stable history (e.g. a "chrome.exe" with non-Chrome JA4) — alert-worthy masquerade signal; (6) tracker lists (Hagezi Normal/Pro) — statistics/recall, not alerts; NRD — enrichment only.
- JA4 of own outbound TLS needs the ClientHello bytes: on Windows without a driver that means ETW does not provide it (no payload); options are an NDIS/pktmon capture of handshake packets only, or skip JA4 in R2. On Android a local VpnService sees ClientHello so JA4 is cheap there.
- Using FoxIO's BSD JA4 (client) only avoids license issues; JA4S/JA4X etc. are fine for personal/internal use under FoxIO License 1.1 but would need checking if the product is ever sold.
- Updates: pull feeds daily (Hagezi cadence) and keep an expiry consistent with ThreatFox's 6-month window.

### Gaps
- No quantitative false-positive rates found for any of these signals on a single home PC/phone.
- RITA's current exact thresholds/formulas not confirmed from RITA source (patent is an embodiment description).
- CISA feeds (AIS/KEV) and OISD list details not researched in this pass.
- Whether Windows pktmon/ETW NDIS capture can extract ClientHello without own driver was not researched.

## 4. Data volume, field schemas and privacy-preserving defaults

### Takeaway
Use a Zeek conn.log-like flow record (5-tuple, ts, duration, bytes/packets each way, state, plus process and DNS name) and map it to OCSF Network Activity (class 4001) for interoperability; per-flow records (not per-packet events) keep volume manageable, and the "High" volume of raw WFP/ETW events argues for in-memory aggregation, filtering and short raw retention.

### Cited Findings
- Zeek conn.log fields: ts, uid, id (orig_h/orig_p/resp_h/resp_p), proto, service, duration, orig_bytes, resp_bytes, conn_state (S0, SF, REJ, RSTO/RSTR, OTH…), local_orig, local_resp, missed_bytes, history, orig_pkts, orig_ip_bytes, resp_pkts, resp_ip_bytes, tunnel_parents, ip_proto, optional community_id — [Zeek docs conn/main.zeek](https://docs.zeek.org/en/master/scripts/base/protocols/conn/main.zeek.html)
- OCSF 1.4.0 Network Activity class_uid 4001, activity_id 1 Open, 2 Close, 3 Reset, 4 Fail, 5 Refuse, 6 Traffic, 7 Listen; src_endpoint/dst_endpoint, connection_info, traffic, tls, ja4_fingerprint_list, actor (process), disposition/action; type_uid = class_uid*100+activity_id — [OCSF 1.4.0](https://schema.ocsf.io/1.4.0/classes/network_activity)
- Windows audit for Filtering Platform Connection: "Volume: High" — [Policy CSP - Audit](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-audit)
- Sysmon recommends rule filtering because "events can be noisy and gathering everything is not possible" — [Sysmon](https://learn.microsoft.com/en-us/sysinternals/downloads/sysmon)
- PCAPdroid non-root captures only outgoing connections; full URLs only for plaintext HTTP — [PCAPdroid](https://emanuele-f.github.io/PCAPdroid/quick_start)

### Inferences
- Proposed record (one per flow): ts_start, ts_end, device, process image + hash/signer (Windows) or package/UID (Android), pid/ProcessGuid, proto, local/remote ip:port, direction, bytes/pkts in/out, conn_state, dns_name (from DNS join), sni, ja4 (if available), community_id, feed_hits[], first_seen_for_process flag. Map to OCSF 4001 for export.
- Rough volume (inference, not measured): ~200 B/flow compressed-ish JSON; a desktop doing 10–50k flows/day → 2–10 MB/day raw; DNS events similar order. Measure in phase R2 before fixing retention.
- Privacy defaults: metadata only (no payload, no URL paths), local storage only, no IPs of LAN peers beyond the owner's devices, raw flow retention short (e.g. 30 days) with longer retention for daily per-process/domain aggregates, encrypted at rest, owner-visible on/off and an audit log of the monitor's own config changes; per-app exclusions (e.g. banking/health apps) on Android.

### Gaps
- No published measurements of conn.log or IPFIX bytes per flow / flows per day for a single desktop or phone were found.
- IPFIX information elements (RFC 7012 / IANA registry) were not fetched in this pass; mapping (e.g. octetDeltaCount, flowStartMilliseconds, applicationId) is left for the spec author to verify.
- OCSF Network Traffic object fields (bytes_in/bytes_out/packets) not confirmed from the fetched page.
