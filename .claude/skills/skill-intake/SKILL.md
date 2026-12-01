---
name: skill-intake
description: Checklist to review an external skill, plugin, MCP server or hook before adopting it in this repo. Owner-invoked only (/skill-intake <source>).
argument-hint: "<repo-or-release-url>"
disable-model-invocation: true
---

# Skill intake review

Read-only review of third-party agent tooling. Nothing from the source is installed, executed or trusted until the decision below is recorded.

## Steps
1. **Fetch safely**: download or clone into its OWN new, empty temp dir outside this repo. Never run its scripts, installers, hooks or `npm`/`pip` commands. Read files as data only.
2. **Provenance**: record source repo, owner, exact commit or release tag, license, and whether the license also covers the assets you would copy (prompts, templates, data). Popularity (stars, downloads) is not trust.
3. **Inspect** helper scripts, package manifests, MCP configs, plugin manifests and install instructions for:
   - writes to user-global locations (`~/.claude`, profile, registry, PATH, global settings)
   - credential handling and secret exposure (env dumps, token files, logs, uploads)
   - shell pipelines such as `curl | sh`, `iex`, unpinned remote installs
   - postinstall / lifecycle hooks and auto-running hooks
   - network calls at run time: if instructions or code are fetched live, pin a reviewed local copy instead
   - destructive commands (`rm -rf`, force push, reset, drive or data-dir deletion)
   - approval bypass (`--dangerously-*`, permission allow-alls) and sandbox disabling
4. **Decide**: `copy-with-attribution` (license allows; keep source, commit, license note), `rewrite` (take the idea, write it in our own words and rules), `fixture-only` (test input, never executed), or `reject`.
5. **Authorization**: the owner pre-authorizes non-delicate downloads of pinned versions. Anything delicate (credentials, user-global writes, network at run time, approval or sandbox changes) is asked to the owner, never silently excluded or silently adopted.

## Report (max 15 lines)
`Source:` repo @ commit/tag, owner. `License:` id, covers assets yes/no. `Surfaces:` files and configs inspected. `Risks:` one line each, with file:line. `Decision:` one of the four. `Evidence:` what you read or grepped, temp dir used.

Idea source: 45ck/skill-harness `skill-provenance-reviewer` (MIT); rewritten for this repo.
