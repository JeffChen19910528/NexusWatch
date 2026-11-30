#!/usr/bin/env bash
# Installs the NexusWatch agent as a systemd service under an unprivileged system account.
#
#   sudo ./install-agent.sh --server https://monitor.corp.example --source ./agent-linux [--watch nginx.service]...
#
# The enrollment token is read from the terminal, or from NEXUSWATCH_TOKEN, so it stays out of the process list.
set -euo pipefail

server="" source_dir="" allow_http=false
watched=()
install_dir=/opt/nexuswatch-agent
config_dir=/etc/nexuswatch-agent
state_dir=/var/lib/nexuswatch-agent
user=nexuswatch-agent

while [[ $# -gt 0 ]]; do
  case "$1" in
    --server) server="$2"; shift 2 ;;
    --source) source_dir="$2"; shift 2 ;;
    --watch) watched+=("$2"); shift 2 ;;
    --allow-insecure-http) allow_http=true; shift ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

[[ $EUID -eq 0 ]] || { echo "Run as root (installation only; the service runs as $user)." >&2; exit 1; }
[[ -n "$server" && -n "$source_dir" ]] || { echo "--server and --source are required." >&2; exit 2; }
case "$server" in
  https://*|http://localhost*|http://127.0.0.1*) ;;
  *) [[ $allow_http == true ]] || { echo "--server must use https." >&2; exit 2; } ;;
esac
# Values are written into JSON, so reject characters that would change its structure.
for value in "$server" ${watched[@]+"${watched[@]}"}; do
  [[ "$value" != *[\"\\]* ]] || { echo "Quotes and backslashes are not allowed: $value" >&2; exit 2; }
done
[[ -f "$source_dir/NexusWatch.Agent.Linux" ]] || { echo "Self-contained agent not found in $source_dir (run scripts/publish.ps1)." >&2; exit 1; }
command -v systemctl >/dev/null || { echo "systemd is required." >&2; exit 1; }

id "$user" >/dev/null 2>&1 || useradd --system --no-create-home --home-dir "$state_dir" --shell /usr/sbin/nologin "$user"
# Journal read access for event collection; no other privilege is granted.
if getent group systemd-journal >/dev/null; then usermod -aG systemd-journal "$user"; fi

systemctl stop nexuswatch-agent.service 2>/dev/null || true
install -d -m 0755 "$install_dir"
cp -r "$source_dir"/. "$install_dir"/
chown -R root:root "$install_dir"
chmod -R go-w "$install_dir"
chmod 0755 "$install_dir/NexusWatch.Agent.Linux"
install -d -m 0750 -o root -g "$user" "$config_dir"
install -d -m 0700 -o "$user" -g "$user" "$state_dir"

if [[ ! -f "$state_dir/identity.dat" ]]; then
  token="${NEXUSWATCH_TOKEN:-}"
  if [[ -z "$token" ]]; then read -r -s -p "Enrollment token (from Agent Management): " token; echo; fi
  [[ -n "$token" ]] || { echo "An enrollment token is required." >&2; exit 1; }
  (umask 077; printf '%s' "$token" > "$state_dir/enroll.token")
  chown "$user:$user" "$state_dir/enroll.token"
fi

watch_json=""
for service in ${watched[@]+"${watched[@]}"}; do watch_json+="${watch_json:+, }\"$service\""; done
cat > "$config_dir/appsettings.json" <<JSON
{
  "Agent": {
    "ServerUrl": "$server",
    "EnrollmentTokenFile": "$state_dir/enroll.token",
    "AllowInsecureHttp": $allow_http,
    "WatchedServices": [$watch_json]
  }
}
JSON
chown root:"$user" "$config_dir/appsettings.json"
chmod 0640 "$config_dir/appsettings.json"

install -m 0644 "$(dirname "${BASH_SOURCE[0]}")/nexuswatch-agent.service" /etc/systemd/system/nexuswatch-agent.service
systemctl daemon-reload
systemctl enable --now nexuswatch-agent.service
sleep 3
systemctl --no-pager --lines=10 status nexuswatch-agent.service
echo "Installed. Confirm the agent is Online under Agent Management and review every collector status."
