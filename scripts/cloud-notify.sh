#!/usr/bin/env bash
# Send Telegram messages from a cloud session to the owner (structured HTML, nothing truncated).
# Body layout (Italian, fixed sections): docs/process/RAPPORTO-SCHEMA.md "Telegram message v2".
# Usage: scripts/cloud-notify.sh ACK|REPORT|BLOCKED <task-id> [text-from-stdin-or-arg]
# Needs env CLOUD_TG_TOKEN and CLOUD_TG_CHAT (set in the cloud environment, never in the repo).
# Layout comes from scripts/cloud-notify-format.py (python3); without python3 a plain message is sent.
# CLOUD_NOTIFY_DRYRUN=1 prints the chunks instead of sending (self-test, needs no token).
# Fails soft: always exits 0 so a network problem never breaks the task.
kind="${1:-INFO}"; task="${2:-?}"; shift 2 2>/dev/null
body="${*:-}"
[ -z "$body" ] && [ ! -t 0 ] && body="$(cat)"
if [ -z "${CLOUD_NOTIFY_DRYRUN:-}" ] && { [ -z "${CLOUD_TG_TOKEN:-}" ] || [ -z "${CLOUD_TG_CHAT:-}" ]; }; then
  echo "cloud-notify: CLOUD_TG_TOKEN/CLOUD_TG_CHAT not set, skipped" >&2; exit 0
fi
here="$(cd "$(dirname "$0")" && pwd)"
# REPORT/CHIUSA bodies follow the Italian v2 layout (docs/process/RAPPORTO-SCHEMA.md): warn (never block) when a required section is missing
case "$kind" in REPORT|CHIUSA|report|chiusa)
  if command -v python3 >/dev/null 2>&1 && [ -f "$here/cloud-notify-format.py" ]; then
    miss="$(printf '%s' "$body" | python3 -I "$here/cloud-notify-format.py" --check 2>/dev/null)"
    [ -n "$miss" ] && echo "cloud-notify: warning, missing sections: $miss" >&2
  fi;;
esac
hhmm="$(date -u +%H:%M)"
mode=HTML
chunks=()
if command -v python3 >/dev/null 2>&1 && [ -f "$here/cloud-notify-format.py" ]; then
  while IFS= read -r -d '' c; do chunks+=("$c"); done < <(printf '%s' "$body" | python3 -I "$here/cloud-notify-format.py" "$kind" "$task" "$hhmm" 2>/dev/null)
fi
if [ "${#chunks[@]}" -eq 0 ]; then
  mode=""
  text="[cloud] ${kind} ${task} ${hhmm}Z"
  [ -n "$body" ] && text="${text}"$'\n'"${body}"
  while [ -n "$text" ]; do chunks+=("${text:0:3500}"); text="${text:3500}"; done
fi
for c in "${chunks[@]}"; do
  [ -z "$c" ] && continue
  if [ -n "${CLOUD_NOTIFY_DRYRUN:-}" ]; then printf '%s\n=====\n' "$c"; continue; fi
  code="$(curl -sS -m 20 -o /dev/null -w "%{http_code}" \
    "https://api.telegram.org/bot${CLOUD_TG_TOKEN}/sendMessage" \
    --data-urlencode "chat_id=${CLOUD_TG_CHAT}" \
    --data-urlencode "text=${c}" \
    ${mode:+--data-urlencode "parse_mode=${mode}"} \
    --data-urlencode "disable_web_page_preview=true")" || code="000"
  # stdout on purpose: cloud-cost-report.ps1 counts a notice as sent only on a `cloud-notify: http 200` stdout line
  echo "cloud-notify: http ${code}"
  if [ -n "$mode" ] && [ "$code" != "200" ]; then
    # Telegram refused the markup: resend this part as plain text (tags removed, entities unescaped), never drop it
    plain="$(printf '%s' "$c" | sed -e 's/<[^>]*>//g' -e 's/&lt;/</g' -e 's/&gt;/>/g' -e 's/&amp;/\&/g')"
    code="$(curl -sS -m 20 -o /dev/null -w "%{http_code}" "https://api.telegram.org/bot${CLOUD_TG_TOKEN}/sendMessage" \
      --data-urlencode "chat_id=${CLOUD_TG_CHAT}" --data-urlencode "text=${plain}" \
      --data-urlencode "disable_web_page_preview=true")" || code="000"
    echo "cloud-notify: http ${code}"
  fi
done
exit 0
