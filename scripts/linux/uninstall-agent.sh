#!/usr/bin/env bash
# Removes the service and program files. --remove-data also deletes the credential, buffer and configuration.
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo "Run as root." >&2; exit 1; }
systemctl disable --now nexuswatch-agent.service 2>/dev/null || true
rm -f /etc/systemd/system/nexuswatch-agent.service
systemctl daemon-reload
rm -rf /opt/nexuswatch-agent
if [[ "${1:-}" == "--remove-data" ]]; then
  rm -rf /var/lib/nexuswatch-agent /etc/nexuswatch-agent
  userdel nexuswatch-agent 2>/dev/null || true
fi
echo "Agent removed. Remember to revoke it under Agent Management."
