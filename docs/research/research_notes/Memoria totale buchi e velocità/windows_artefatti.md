# Windows 11 Home artifacts not yet captured by the "record everything" memory system (gap inventory)

Date: 2026-11-01. Scope: Windows-side sources only, single-user Win 11 Home, phase 1 (no admin) vs phase 2 (admin). Already-planned sources (AI transcripts, Telegram, foreground/idle/process log, user-readable EventLog, observed files, Sysmon, USN, 4688, 4104, browser history, GitHub, product DBs, ~/.claude, git, disk health, NTP, installed programs/drivers, IMAP, documents, Android, metrics) are NOT re-proposed.

Legend used below: **[U]** = readable as the normal user (inference unless cited), **[A]** = needs admin/SYSTEM or a VSS/raw copy (inference unless cited), **ROT** = rotates/overwrites (must be captured continuously), **STABLE** = persists until changed (periodic snapshot + diff is enough).

## Q1. Forensic artifacts (SRUM, Amcache, Shimcache, Prefetch, BAM, Jump Lists, LNK, ShellBags, thumbcache, Timeline, UserAssist, RecentDocs, Search index, plus Win11-new ones): which lose history and are worth capturing?

### Takeaway
The highest-value gaps are the *rolling-window* execution/usage artifacts: SRUM (~30 days, per-app network bytes and energy), BAM (~7 days), PCA (2-4 MB rolling), Prefetch (last 8 run times, ~1024 files), Recent LNK/RecentDocs (149 entries), PSReadLine history (4096 commands) and Defender detection history (15 days). Per-user artifacts (NTUSER/UsrClass keys, Jump Lists, LNK, Notepad tabs, notifications, PSReadLine) are readable in phase 1; SRUM, Prefetch, Amcache, Shimcache, BAM, PCA and Defender stores are phase 2 (admin/VSS). Windows Timeline (ActivitiesCache.db) is dead on Win11 24H2 and is a one-shot legacy grab only.

### Cited Findings
**SRUM (System Resource Usage Monitor)**
- Path `%WinDir%\System32\sru\SRUDB.dat`, an ESE database; records per-app bytes sent/received, network interface usage and user SIDs tied to executables; usage can persist after the app is deleted; timestamps are activity windows, not exact times — [Elcomsoft C:\Windows artifacts 2026](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/); [Velociraptor SRUM](https://docs.velociraptor.app/blog/2019/2019-12-31_digging-into-the-system-resource-usage-monitor-srum-afbadb1a375/)
- Default retention ~30 days and "constantly trimmed" after boot — [Elcomsoft SRUM 2025](https://blog.elcomsoft.com/2025/08/analyzing-the-windows-srum-database/); Binalyze says "up to 60 days (configurable)" — [Binalyze SRUM](https://kb.binalyze.com/air/features/acquisition/supported-evidence/windows-collections-detail/srum); Velociraptor author "often upwards of 60 days" in practice — [Velociraptor](https://docs.velociraptor.app/blog/2019/2019-12-31_digging-into-the-system-resource-usage-monitor-srum-afbadb1a375/). Sources conflict; treat 30 days as the safe assumption.
- File is locked on a live system; normal copy fails (needs VSS/raw copy) — [Velociraptor](https://docs.velociraptor.app/blog/2019/2019-12-31_digging-into-the-system-resource-usage-monitor-srum-afbadb1a375/). Parsers: SrumECmd (Zimmerman), SRUM-DUMP v3 (Baggett) — [SANS ISC SRUM-DUMP v3](https://isc.sans.edu/diary/31896)
- `powercfg /srumutil` dumps SRUM energy estimation data — [ComputerHope powercfg](https://www.computerhope.com/powercfg.htm)

**Prefetch**
- `%WinDir%\Prefetch\*.pf`: proof an executable ran, DLLs/dirs touched in early execution, last 8 run timestamps + run count; persists until overwritten — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)
- Folder capped at 1024 files on Win8-10 and trimmed when full — [GeeksforGeeks](https://www.geeksforgeeks.org/?p=494585) (weak source, no Microsoft confirmation). Anecdotal reports that `EnablePrefetcher=0` no longer stops the folder filling on 1809+ — [deskmodder](https://deskmodder.de/phpBB3/viewtopic.php?p=318501)

**PCA (Program Compatibility Assistant, new in Win11 22H2)**
- `C:\Windows\appcompat\pca\PcaAppLaunchDic.txt` (Explorer/GUI launches with full path + UTC time) and `PcaGeneralDb0.txt`/`PcaGeneralDb1.txt` (errors/exits) — [Sygnia](https://www.sygnia.co/?p=133); [Kaspersky via CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/); [Andrea Fortuna 2026](https://andreafortuna.org/2026/03/19/windows11-pca-artifact/)
- Rotation: when the primary file reaches 2 MB the secondary is cleared and becomes primary, so only 2-4 MB of history exist at any time — [Sygnia](https://www.sygnia.co/?p=133)
- Encoding conflict: ANSI CP-1252 per Sygnia vs UTF-16LE per Kaspersky — [Sygnia](https://www.sygnia.co/?p=133); [CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/)

**BAM/DAM**
- `HKLM\SYSTEM\CurrentControlSet\Services\bam\State\UserSettings\{SID}`: full exe path + last execution time — [winreg-kb](https://winreg-kb.readthedocs.io/en/latest/sources/system-keys/Background-activity-moderator.html); [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/)
- ~7 days of activity; older entries removed at startup; entries for deleted executables removed after reboot (single practitioner source) — [IT-Connect](https://www.it-connect.tech/forensic-windows-part-5-analyzing-bam-and-dam/)

**Amcache / Shimcache**
- Amcache `C:\Windows\AppCompat\Programs\Amcache.hve`: executable metadata, SHA1 hashes, install details, file existence — [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/)
- ShimCache `SYSTEM\CurrentControlSet\Control\Session Manager\AppCompatCache`: file existence (even after deletion), sometimes execution — [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/)

**Per-user registry (NTUSER.DAT / UsrClass.dat)** — all from [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/)
- UserAssist (`...\Explorer\UserAssist`, GUI exec, last run, count, ROT13), RunMRU (Run dialog commands), OpenSavePidlMRU / LastVisitedPidlMRU (file dialogs), RecentDocs, WordWheelQuery (Explorer search strings), TypedPaths (Explorer address bar), ShellBags (`NTUSER\...\Shell` and `UsrClass\Local Settings\Software\Microsoft\Windows\Shell`: folder opens incl. UNC, archives), MountPoints2, Terminal Server Client\Default and \Servers (RDP MRU + username), user Run/RunOnce, MUICache (GUI exe paths).
- RecentDocs has 149 numeric values; Recent folder LNKs capped at 149 on some systems (registry-controlled), oldest dropped — [Forensic Focus](https://www.forensicfocus.com/forums/general/win7-and-shortcuts/); [Cyber Triage Recents](https://www.cybertriage.com/?p=26524)
- Jump Lists: `Recent\AutomaticDestinations` and `CustomDestinations`, parsed with JLECmd — [skills.cat LNK/JumpList](https://skills.cat/skills/mukul975/anthropic-cybersecurity-skills/analyzing-lnk-file-and-jump-list-artifacts)

**Windows Timeline / ActivitiesCache.db**
- Win11 24H2: Timeline feature removed, `%LOCALAPPDATA%\ConnectedDevicesPlatform\ActivitiesCache.db` persists with no new entries (legacy data only) — [Kaspersky via CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/)
- SQLite with -wal/-shm sidecars; clipboard text entries expire after ~12 h — [inversecos](https://inversecos.com/2022/05/how-to-perform-clipboard-forensics.html)

**Windows Search index (changed in Win11)**
- `%PROGRAMDATA%\Microsoft\Search\Data\Applications\Windows\Windows.db`, `Windows-gather.db`, `Windows-usn.db` (SQLite) replace ESE `Windows.edb`; file paths + metadata in `SystemIndex_1_PropertyStore` — [CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/)

**Other Win11 user-level artifacts**
- Notepad tabs: `%LOCALAPPDATA%\Packages\Microsoft.WindowsNotepad_8wekyb3d8bbwe\LocalState\TabState` + `WindowsState`: saved AND unsaved tab content, paths, hashes, timestamps — [CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/)
- Recall (Copilot+ PCs only): `%LOCALAPPDATA%\CoreAIPlatform.00\UKP{GUID}\ImageStore` screenshots + encrypted `ukg.db` with OCR text, app dwell time — [CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/)
- Notifications: `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db` (SQLite; toasts/badges/tiles with timestamps; cleared on dismissal/uninstall) — [Velociraptor NotificationsDatabase](https://docs.velociraptor.app/exchange/artifacts/pages/windows.forensics.notificationsdatabase); [forensicnomicon](https://docs.rs/crate/forensicnomicon-data/1.4.0/source/src/catalog/descriptors/windows_logs_ext.rs)
- PSReadLine `%APPDATA%\Microsoft\Windows\PowerShell\PSReadLine\ConsoleHost_history.txt`: every interactive PowerShell command, default MaximumHistoryCount 4096 — [PSReadLine issue #1309](https://github.com/PowerShell/PSReadLine/issues/1309); [Sophos](https://community.sophos.com/intercept-x-endpoint/i/processes/live-discover---powershell-command-audit)
- WDI StartupInfo `%WinDir%\System32\WDI\LogFiles\StartupInfo\<SID>_StartupInfo*.xml`: processes started in first ~90 s after logon with command line, parent, CPU/IO — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)
- StateRepository-Machine.srd (`ProgramData\Microsoft\Windows\AppRepository\`): installed Store/modern apps incl. never-launched — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/)
- WMI repository `System32\wbem\Repository` (event subscriptions = persistence) — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)

### Inferences
- Phase 1 [U], high value, cheap: HKCU keys (UserAssist, RunMRU, TypedPaths, WordWheelQuery, RecentDocs, OpenSave/LastVisited MRU, ShellBags via HKCU\Software\Classes\Local Settings, MUICache, Terminal Server Client, MountPoints2, Run/RunOnce) read via live registry API (no hive copy needed); Recent\*.lnk + Jump Lists; PSReadLine history; Notepad TabState; wpndatabase.db (copy with SQLite backup API / shadow-free open, WAL included); ActivitiesCache.db one-shot. Volume: KB-MB per snapshot; diff hourly/daily.
- Phase 2 [A]: SRUDB.dat (tens of MB; weekly VSS copy beats 30-day loss), Prefetch (~1024 small files, a few MB to tens of MB; daily copy because the 8-timestamp window rolls on heavily used tools like dotnet/git/pwsh), Amcache.hve (MBs, daily), SYSTEM hive for Shimcache/BAM/USBSTOR (daily; BAM is ~7 days), PCA files (KB-MB, daily; 2-4 MB window), Search index DBs (can be hundreds of MB; low priority since file observation is already planned).
- Thumbcache (`%LOCALAPPDATA%\Microsoft\Windows\Explorer\thumbcache_*.db`) is [U] and keeps thumbnails of images/documents seen in Explorer even after deletion; useful but privacy-heavy (image content) — not verified in sources fetched.
- Privacy: ShellBags/RecentDocs/WordWheelQuery/Notepad TabState/notifications/thumbcache/PSReadLine can contain secrets (tokens pasted in Notepad or typed into PowerShell, OTP codes in toasts). Pipeline needs secret-scrubbing before any cloud summary; keep raw local-only.
- Recall is only on Copilot+ hardware; skip unless the PC qualifies.

### Gaps
- No primary Microsoft source for Prefetch 1024 cap, Shimcache entry cap (commonly quoted 1024), SRUM retention mechanism, or thumbcache behaviour on Win11 24H2/25H2.
- Win11 clipboard history (Win+V) storage location and 25-item limit not confirmed in fetched sources.
- Exact ACLs (user vs admin) for PCA folder, Search index DBs, setupapi logs were not documented in sources; [U]/[A] labels are inferences to verify with `icacls` on the target.

## Q2. Security telemetry not yet captured (Defender, firewall, Windows Update, Reliability, WER, BITS, tasks/services, autoruns, certs, USB, Wi-Fi, DNS, RDP, logon, BitLocker, TPM, UAC)

### Takeaway
Most security telemetry lives in EventLog channels that default to 1-20 MB with overwrite (so the planned EventLog reader must explicitly include the right channels and poll faster than they wrap), plus a handful of file stores that are outside EventLog and auto-purge: Defender DetectionHistory (15 days default) and MPLog, BITS qmgr.db, WER reports, setupapi.dev.log, Wi-Fi profiles, firewall log (OFF by default, 4 MB). Snapshotting autoruns/tasks/services/certificates and diffing is the cheapest way to see persistence changes on Home without Sysmon.

### Cited Findings
- EventLog defaults: Security log local default max 20 MB — [Policy CSP EventLogService](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-eventlogservice#specifymaximumfilesizesecuritylog); legacy MaxSize default 1 MB, Retention 0 = overwrite — [Eventlog Key](https://learn.microsoft.com/windows/win32/eventlog/eventlog-key); many Admin/Operational channels default to 1028 KB and "overwrite as needed" — [BitLocker event logs](https://learn.microsoft.com/intune/configmgr/protect/tech-ref/bitlocker/about-event-logs). Analytic/debug channels can be enabled and resized via `wevtutil set-log ... /maxsize:` — [MS troubleshoot](https://learn.microsoft.com/troubleshoot/windows-server/system-management-components/error-when-enabling-analytic-debug-event-log)
- Defender DetectionHistory `C:\ProgramData\Microsoft\Windows Defender\Scans\History\Service\DetectionHistory\`: threat names, file paths, timestamps, hashes, process info; survives cleared event logs — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/); [SANS DHParser](https://www.sans.org/blog/uncovering-windows-defender-real-time-protection-history-with-dhparser)
- Scan-history purge default 15 days (`ScanPurgeItemsAfterDelay`, 0 = never) — secondary blog [usekudu](https://usekudu.com/cleaners/system-defender-scan-history), not verified against Microsoft
- Defender MPLog `C:\ProgramData\Microsoft\Windows Defender\Support\MPLog-*.log`: process execution, file existence, scans, UTC timestamps — [CrowdStrike MPLog](https://www.crowdstrike.com/en-us/blog/how-to-use-microsoft-protection-logging-for-forensic-investigations/); Quarantine folder holds encrypted copies — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/)
- Firewall log `%windir%\system32\logfiles\firewall\pfirewall.log`: dropped/allowed logging OFF by default, default max 4096 KB, max 32767 KB, old entries deleted at limit; enable with `Set-NetFirewallProfile -LogBlocked True -LogMaxSize` — [MS Learn configure firewall log](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/configure-the-windows-firewall-log); [MS Scripting blog](https://devblogs.microsoft.com/scripting/learn-how-to-use-powershell-to-parse-the-firewall-log/)
- Windows Update: ETL in `C:\Windows\Logs\WindowsUpdate` (decode with `Get-WindowsUpdateLog`), `C:\ProgramData\USOShared\Logs\UpdateSessionOrchestration.etl`, `%systemroot%\Logs\CBS\CBS.log` — [MS Learn WU log files](https://learn.microsoft.com/windows/deployment/update/windows-update-logs); [Get-WindowsUpdateLog](https://learn.microsoft.com/powershell/module/windowsupdate/get-windowsupdatelog?view=windowsserver2025-ps). USOShared ETLs are voluminous — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/)
- Reliability Monitor via WMI `Win32_ReliabilityStabilityMetrics` and `Win32_ReliabilityRecords`; one guide claims only 28 days by default — [flamingo.run](https://www.flamingo.run/blog/windows-reliability-monitor). The "1 year" figure in the brief was NOT confirmed by any source found.
- WER `C:\ProgramData\Microsoft\Windows\WER\` (`AppCrash_*\Report.wer`: faulting exe/module, time) — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/); Minidumps `%WinDir%\Minidump\*.dmp`, `MEMORY.DMP` — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)
- BITS `C:\ProgramData\Microsoft\Network\Downloader\qmgr.db`: source URLs, destinations, job names, SIDs, notify commands, even deleted jobs (BITS is a known stealth download/persistence channel) — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/)
- Scheduled tasks: `HKLM\Software\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache`; services `SYSTEM\CurrentControlSet\Services`; Winlogon; HKLM/HKCU Run/RunOnce — [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/). WMI event subscriptions in `wbem\Repository` — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)
- USB/devices: `%WinDir%\inf\setupapi.dev.log` / `setupapi.app.log` (device/driver installs, signature checks, first-install time of USB devices) — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/); USBSTOR (vendor, model, serial, first/last times), MountedDevices, Windows Portable Devices — [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/)
- Networks: NetworkList Profiles (`SOFTWARE\...\NetworkList\Profiles`, names + first/last connection), Tcpip Interfaces (IP/DNS/gateway/DHCP) — [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/); Wi-Fi profile XML `ProgramData\Microsoft\Wlansvc\Profiles\Interfaces\{GUID}\`; `netsh wlan show wlanreport` covers only last 3 days; `System32\LogFiles\WMI\Wifi.etl` circular — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/); [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)
- RDP client: `HKCU\Software\Microsoft\Terminal Server Client\Default|Servers` (hosts + usernames) — [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/)
- Logon: 4624 gains a Remote Credential Guard field on 22H2+; NTLMv1 removed in 24H2 — [CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/)
- Panther `setupact.log`/`setuperr.log` record OS upgrades (feature updates) — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)
- OpenSSH server config `C:\ProgramData\ssh\sshd_config` (presence = SSH server installed) — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/)

### Inferences
- EventLog channels to add explicitly (names from general knowledge, not from fetched sources; verify with `wevtutil el`): `Microsoft-Windows-Windows Defender/Operational` (1116/1117 detections, 5001/5007 config/tamper changes), `Microsoft-Windows-Windows Firewall With Advanced Security/Firewall` (rule changes 2004/2006 etc.), `Microsoft-Windows-TaskScheduler/Operational` (often disabled by default on client — enable it), `Microsoft-Windows-Bits-Client/Operational`, `Microsoft-Windows-WindowsUpdateClient/Operational`, `Microsoft-Windows-DriverFrameworks-UserMode/Operational` (device connect; disabled by default), `Microsoft-Windows-Kernel-PnP/Configuration`, `Microsoft-Windows-WLAN-AutoConfig/Operational`, `Microsoft-Windows-NetworkProfile/Operational`, `Microsoft-Windows-DNS-Client/Operational` (disabled by default; high volume), `Microsoft-Windows-TerminalServices-*`, `Microsoft-Windows-BitLocker/BitLocker Management` (Home has "Device Encryption"), `Microsoft-Windows-TPM-WMI` in System, `Microsoft-Windows-CodeIntegrity/Operational`, `Microsoft-Windows-AppLocker`/SmartScreen (`Microsoft-Windows-SmartScreen/Debug`), `Microsoft-Windows-CAPI2/Operational` (cert chain; disabled by default), `Microsoft-Windows-Winlogon/Operational`, `Microsoft-Windows-User Profile Service/Operational`, `Microsoft-Windows-Shell-Core/Operational` (Run key execution), `Microsoft-Windows-WMI-Activity/Operational` (WMI persistence), `Microsoft-Windows-PowerShell/Operational` already planned (4104). Raising channel sizes with `wevtutil sl /ms:` needs admin; once raised, phase-1 reading is fine for channels whose ACL allows users (Security does not).
- Security.evtx (4624/4625 logon, 4648, 4672, 4720 account changes, 1102 clear) is [A]; on Home, audit policy is set with `auditpol` (no gpedit) — phase 2.
- UAC prompts: no dedicated default log; consent.exe launches show up in process log/4688; accept-or-deny result is not logged by default (inference).
- Snapshot+diff approach (phase 1 [U] where possible): `Get-ScheduledTask` + export XML (many readable by user), `Get-Service`/`Get-CimInstance Win32_Service` (path, start type, account), HKCU/HKLM Run keys, Startup folders, `Get-CimInstance -Namespace root\subscription __EventFilter/__EventConsumer/__FilterToConsumerBinding` (may need admin), certificate stores `Cert:\CurrentUser\Root|My` [U] and `Cert:\LocalMachine\Root` [U read] hashed thumbprint lists (rogue root CA = MITM), `netsh wlan show profiles` [U] (key material only with admin `key=clear`), `Get-NetFirewallRule` [U], `Get-MpComputerStatus` [U] (signature age, RTP on/off, tamper protection), `Get-MpThreatDetection` (likely [A]), `Get-BitLockerVolume` [A]/`manage-bde -status` [A], `Get-Tpm` [A], `Get-WinEvent` reliability via `Get-CimInstance Win32_ReliabilityRecords`. Volume: tens to hundreds of KB per daily snapshot; diffs are tiny.
- Autoruns (Sysinternals `autorunsc -a * -c -h -s`) gives a single CSV with hashes and signature status of all ASEPs; run daily (admin gives full coverage, user mode partial) — Sysinternals docs not fetched here.
- DNS: without the DNS-Client channel, `Get-DnsClientCache` [U] sampled every minute is a cheap partial substitute; full fidelity = ETW `Microsoft-Windows-DNS-Client` (phase 2 or a user-mode ETW session, which requires admin or Performance Log Users membership).
- Privacy: Wi-Fi profiles (SSIDs = home/work locations), DNS (complete browsing trail), RDP MRU, BITS URLs, Defender quarantine (actual malware samples — must be stored inert, never auto-restored).

### Gaps
- No Microsoft source on default size/retention of Defender/Operational, TaskScheduler/Operational enabled-state on Win11 25H2, or Reliability data retention (28 days vs 1 year conflict unresolved).
- MPLog rotation policy: no source found.
- Exact ACLs of DetectionHistory/BITS/WER folders for a standard user: not documented in sources found.

## Q3. Hardware / energy (battery, sleep/wake, sensors, power plans, displays, peripherals, printers)

### Takeaway
Windows keeps only short rolling windows of energy history (battery report analysis max 14 days, sleep study default 3 → 7 days, SleepStudy ETLs device-dependent), so a daily `powercfg` export is needed if energy/uptime history matters; most hardware state (monitors, peripherals, printers, power plans) is STABLE and fits a daily inventory diff.

### Cited Findings
- `powercfg /batteryreport` analyses at most 14 days even if `/duration 365` is requested — [Microsoft Q&A](https://learn.microsoft.com/en-us/answers/a/6524083)
- `powercfg /sleepstudy` default window 3 days, raised to 7 days in Win11 build 25179; `/systempowerreport` accepts 1-14 days — [ElevenForum](https://www.elevenforum.com/t/generate-sleep-study-report-in-windows-11.8298/latest)
- SleepStudy ETLs `%WinDir%\System32\SleepStudy\*.etl`: power/hardware state transitions and components keeping the system awake (Modern Standby devices), retention device/build dependent — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)
- SRUM also holds per-app energy usage, dumpable with `powercfg /srumutil` — [ComputerHope](https://www.computerhope.com/powercfg.htm)
- Last shutdown time, time zone and computer name live in the SYSTEM hive — [Cyber Triage 2026](https://www.cybertriage.com/blog/windows-registry-forensics-cheat-sheet-2026/)

### Inferences
- Daily capture: `powercfg /batteryreport /xml` (desktop without battery: skip), `powercfg /sleepstudy /xml` and `/systempowerreport` (may need admin), `powercfg /requests` sampled (what blocks sleep), `powercfg /list` + `/query` (power plan diff), `powercfg /lastwake`. Sleep/wake/boot also come from System log events (Kernel-Power 41/42/107, Power-Troubleshooter 1, Kernel-General 12/13) — channel names from general knowledge.
- Sensors: Windows exposes only a few temperatures via WMI `MSAcpi_ThermalZoneTemperature` (admin, often fake/static); real CPU/GPU temps need LibreHardwareMonitor (kernel driver, admin) or `nvidia-smi --query-gpu=temperature.gpu,power.draw --format=csv` [U] for NVIDIA. Suggest 1-minute samples into the already-planned numeric metrics layer.
- Inventory diff (daily, [U]): `Get-PnpDevice` (all devices with status), `Get-CimInstance Win32_DesktopMonitor` / `WmiMonitorID` (monitor serials), `Get-Printer` + `Get-PrintJob` (print history only if `Microsoft-Windows-PrintService/Operational` is enabled — disabled by default; event 307 records document names = privacy-sensitive), `Get-CimInstance Win32_Battery`, BIOS/firmware version `Win32_BIOS` (firmware updates are security-relevant).
- Volume: KB per day except sensor samples (~1 row/min ≈ 0.5M rows/year, a few tens of MB).

### Gaps
- No source on SleepStudy ETL retention on desktop (non-Modern-Standby) PCs, or on whether `powercfg /sleepstudy` works without admin on Win11 25H2.

## Q4. Environment snapshots for reproducibility (env vars, PATH, registry config, package managers, SDKs, IDE extensions, WSL, Docker, Ollama digests)

### Takeaway
None of these rotate (all STABLE), but they change silently and are what you need to reproduce "how did the machine look the day a gate passed/failed". A daily (and on-gate) manifest of text exports, hashed and diffed, costs KB and is phase-1 [U] for almost everything.

### Cited Findings
- No dedicated sources fetched for package-manager export commands in this research pass (time budget); the items below are inferences from tool documentation knowledge and must be verified on the target.

### Inferences
- Env: `[Environment]::GetEnvironmentVariables('User'|'Machine')`, PATH split and existence-checked; `HKCU\Environment` [U]. Secrets often sit in user env vars (API keys) — store names + SHA-256 of values, never values.
- Package/SDK manifests ([U] unless noted): `winget export -o pkgs.json --include-versions` and `winget list`; `choco list` (if present); `scoop export`; `pip list --format=json` per interpreter (`py -0p` lists them) + `pipx list --json`; `uv tool list`; `npm ls -g --json`, `pnpm ls -g`; `dotnet --info`, `dotnet --list-sdks`, `--list-runtimes`, `dotnet tool list -g`, `dotnet workload list`; NuGet global cache size; `rustup show`, `go version`, `java -version`, Android SDK `sdkmanager --list_installed`, Gradle/JDK versions (Android companion builds).
- IDE: `code --list-extensions --show-versions` (and `cursor --list-extensions`), copy `%APPDATA%\Code\User\settings.json`, `keybindings.json`, `snippets\`; Visual Studio via `vswhere -all -format json` and `.vsconfig` export; JetBrains `options\` folder.
- Shells/terminal: PowerShell `$PROFILE` files, Windows Terminal `settings.json` (`%LOCALAPPDATA%\Packages\Microsoft.WindowsTerminal_*\LocalState\`), `Get-Module -ListAvailable`, git `git config --global --list` (+ `~/.gitconfig`, `~/.ssh/config` and public key fingerprints only).
- WSL: `wsl -l -v`, `wsl --version`, `%USERPROFILE%\.wslconfig`; per distro `dpkg -l`/`apt list --installed`. Docker: `docker images --digests --format json`, `docker ps -a`, `docker volume ls`, `docker context ls`.
- Ollama: `ollama list` (name, ID = manifest digest prefix, size, modified) and the manifests under `%USERPROFILE%\.ollama\models\manifests\` (full sha256 layer digests) — record digests so a model answer can be tied to exact weights; LM Studio/other local model folders likewise (filenames + sha256).
- Windows config: `Get-ComputerInfo` (build/UBR), `Get-WindowsOptionalFeature -Online` [A], `Get-AppxPackage` [U], `Get-MpPreference` (Defender exclusions — security-critical; exclusion list readable only by admin on recent builds), `reg export` of selected HKCU subtrees (Explorer, Terminal Server Client, Run) for diff; power plan, regional/time settings, hosts file `C:\Windows\System32\drivers\etc\hosts` [U] (tampering indicator), proxy settings `netsh winhttp show proxy` [U].
- Volume: whole manifest ~0.1-2 MB/day uncompressed, near-zero after content-addressed dedup; take it also at every gate run so failures can be bisected against environment drift.

### Gaps
- No verification of Defender exclusion readability for non-admins, nor of `winget export` completeness on Win11 Home 25H2.

## Q5. What rotates/overwrites and must be captured continuously (loss-risk ranking)

### Takeaway
Rank by loss window: hours (clipboard ~12 h, live DNS cache), days (BAM ~7 d, wlanreport 3 d, sleep study 3-7 d, battery analysis 14 d, Defender history 15 d), weeks (SRUM ~30 d, Reliability possibly 28 d), size-bound rings (1 MB EventLog channels, 4 MB firewall log, 2-4 MB PCA, 149 Recent/RecentDocs, 4096 PSReadLine, ~1024 Prefetch with 8 timestamps each, circular Wifi.etl). Everything else (Amcache, Shimcache, ShellBags, Jump Lists, USBSTOR, NetworkList, setupapi, Panther, tasks, services, certs, environment manifests) is STABLE-but-mutable: periodic snapshot + diff, not streaming.

### Cited Findings
- SRUM ~30 days (constantly trimmed), some see 60 — [Elcomsoft SRUM](https://blog.elcomsoft.com/2025/08/analyzing-the-windows-srum-database/); [Binalyze](https://kb.binalyze.com/air/features/acquisition/supported-evidence/windows-collections-detail/srum)
- BAM ~7 days — [IT-Connect](https://www.it-connect.tech/forensic-windows-part-5-analyzing-bam-and-dam/)
- PCA 2-4 MB rolling — [Sygnia](https://www.sygnia.co/?p=133)
- Prefetch last 8 run times — [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/); 1024 files — [GeeksforGeeks](https://www.geeksforgeeks.org/?p=494585) (weak)
- Recent/RecentDocs 149 — [Forensic Focus](https://www.forensicfocus.com/forums/general/win7-and-shortcuts/); [Cyber Triage](https://www.cybertriage.com/?p=26524)
- PSReadLine 4096 commands — [PSReadLine #1309](https://github.com/PowerShell/PSReadLine/issues/1309)
- Clipboard entries in ActivitiesCache expire ~12 h — [inversecos](https://inversecos.com/2022/05/how-to-perform-clipboard-forensics.html)
- Defender scan history 15 days default — [usekudu](https://usekudu.com/cleaners/system-defender-scan-history) (secondary)
- EventLog channels 1 MB overwrite default; Security 20 MB — [BitLocker logs](https://learn.microsoft.com/intune/configmgr/protect/tech-ref/bitlocker/about-event-logs); [Policy CSP](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-eventlogservice#specifymaximumfilesizesecuritylog)
- Firewall log 4 MB, oldest deleted, off by default — [MS Learn](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/configure-the-windows-firewall-log)
- wlanreport 3 days; Wifi.etl circular — [Elcomsoft ProgramData](https://blog.elcomsoft.com/2026/03/windows-file-system-artefacts-under-cprogramdata/); [Elcomsoft C:\Windows](https://blog.elcomsoft.com/2026/03/investigating-windows-file-system-artifacts-under-cwindows/)
- Battery report 14 days; sleep study 3→7 days — [MS Q&A](https://learn.microsoft.com/en-us/answers/a/6524083); [ElevenForum](https://www.elevenforum.com/t/generate-sleep-study-report-in-windows-11.8298/latest)
- Reliability 28 days default (single secondary source; brief's "1 year" unconfirmed) — [flamingo.run](https://www.flamingo.run/blog/windows-reliability-monitor)
- Timeline: no new entries on 24H2 — [CybersecurityNews](https://cybersecuritynews.com/windows-11-forensic-artifacts/)

### Inferences
- Recommended cadence (phase 1 [U]): every 5-15 min tail of PSReadLine history and Recent LNK/Jump Lists (cheap; they overflow during heavy dev sessions); hourly HKCU MRU/UserAssist/ShellBags/TypedPaths/WordWheelQuery export; hourly wpndatabase.db copy; daily powercfg reports, env/package manifest, cert/task/service/firewall-rule/Wi-Fi-profile snapshots; one-shot ActivitiesCache.db.
- Phase 2 [A] cadence: daily VSS snapshot copying SRUDB.dat, Amcache.hve, SYSTEM/SOFTWARE hives, Prefetch, PCA, Defender DetectionHistory + MPLog, BITS qmgr.db, WER, setupapi*.log, firewall log (after enabling it with 20-32 MB), Windows Update ETL; one-time admin step to raise EventLog channel sizes (e.g. 64-256 MB) and enable disabled channels (TaskScheduler, DriverFrameworks-UserMode, DNS-Client, PrintService, CAPI2) and set `ScanPurgeItemsAfterDelay=0` — turns rolling stores into long-lived ones and reduces capture-timing risk. Also keep VSS restore points themselves as a free time machine (volume shadow copies hold older SRUM/Amcache/hives).
- Hashing: store every captured blob content-addressed (sha256) with capture time and source path; the "never delete" store then dedups unchanged hives/DBs, making daily full copies of tens of MB affordable (rough total phase 2: ~50-300 MB/day raw before dedup, mostly SRUDB/hives/Search index; phase 1: <10 MB/day). These volume figures are estimates, not measured.
- Self-protection: anti-forensic tools (e.g. PrivaZer, per its own page) wipe BAM and similar stores — [PrivaZer](https://privazer.com/how-to-delete-bam-background-activity-monitor-on-windows.php); the capture agent should alert when a store shrinks or its history disappears (EventLog 1102/104 clear events, PSReadLine file truncation, Prefetch emptied).

### Gaps
- No measured per-artifact sizes for a dev-workstation profile; volume estimates above are inferences.
- No authoritative 2026 Microsoft documentation found for SRUM, BAM, Prefetch or Reliability retention; all retention figures come from DFIR practitioners and should be validated empirically (record oldest entry timestamp per store on day 1 and re-check after 30/60 days).
- Velociraptor/KAPE full target lists and Zimmerman tool docs were not fetched in this pass (tool-call budget); they would be the best checklist to confirm nothing is missing.
