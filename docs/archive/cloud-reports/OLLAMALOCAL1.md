# OLLAMALOCAL1 report
Base 97714f9 (origin/main); head = task/OLLAMALOCAL1 tip (see git log).
- verify -Stage build: BUILD PASS 0 errors 0 warnings. -Stage fast -NoRestore: Passed 7151, Failed 0, Skipped 34. Slow classes not run here (none touched).
- Chat namespace tests: Passed 249, Failed 0 (criterion 4).
- Red before code: 7 failed of 13, e.g. Validate_RejectsNonLoopbackHosts...(url: "http://192.168.1.10:11434") (criterion 2).
- Criterion 1: Validate_AcceptsLoopbackHosts (5 cases) + Validate_AcceptsProductionDefaultOptions green.
- Criterion 3: mutation Dns => uri.Host.StartsWith("127.") turned red: (url: "http://127.0.0.1.nip.io:11434"), Failed 1 of 13; reverted.
- Files: ChatSettings.cs (+16, IsLoopbackHost on parsed HostNameType/IPAddress, fixed message, no value echo), OllamaLoopbackTests.cs (new), ChatConfigurationTests.cs (3 lines: 127.0.0.2 in JSON, line 139 assertion, and the client.Uri assertion of the same fixture).
- revisore-codice: APPROVE (minor: optional reject cases localhost. / localhost@evil.test).
- revisore-sicurezza: APPROVE WITH FIXES (diff correct, no host-parse bypass found).
- OPEN (medium, out of brief scope: ModelProviderClient/Memory files untouched): OllamaApiClient in ChatServiceCollectionExtensions.cs:33 and MemoryServiceCollectionExtensions.cs:25 use a default HttpClient that honours system/env proxy and redirects, so a proxy without local bypass could still carry owner text. Follow-up: SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false } + test. Add class "loopback URL, proxy-honoring transport" to RECURRING-FINDINGS.
- Why not in the bot: pure config validation, no repeated model step.
