# Linux agent

**English** | [繁體中文](LINUX_AGENT_GUIDE.zh-TW.md)

> **Verification status** (Ubuntu 24.04, x64):
> - Collectors: compared with real data on WSL2, and tested as a non-root user in a Linux container.
> - systemd: run and passed as a **user service** (`Type=notify`) on WSL2.
> - `install-agent.sh`: run completely in a throw-away container (with a stand-in for `systemctl`); account, file
>   permissions, starting the program and uninstalling were confirmed.
> - **The system-wide systemd service, including the hardening settings in the unit, has never actually been started**;
>   the unit only passed `systemd-analyze verify`. Other distributions and ARM were not tested with this install method.

The [standalone program](../README.md#one-click-standalone-program) already includes this agent for the computer it
runs on. This guide is for other computers, or for running the agent as a systemd service.

## Install

Requirements: systemd and x64 (the package includes the .NET runtime; the distribution's `libicu` is needed).

```bash
# after copying publish/agent-linux to the target computer
chmod +x install-agent.sh
sudo ./install-agent.sh --server https://monitor.corp.example --source "$PWD" --watch nginx.service --watch sshd.service
# enter the enrollment token when asked (or use the NEXUSWATCH_TOKEN variable; do not put it on the command line)
```

It installs `/opt/nexuswatch-agent` (owned by root), `/etc/nexuswatch-agent/appsettings.json` (640),
`/var/lib/nexuswatch-agent` (700, identity and buffer), the system account `nexuswatch-agent` (no login) and
`nexuswatch-agent.service`.

Uninstall with `sudo ./uninstall-agent.sh [--remove-data]` and revoke the agent in the web interface.

## Data and permissions

The service **does not need root**.

| Data | Source | Notes |
|---|---|---|
| CPU, memory, swap, boot time, process and thread counts | `/proc` | CPU frequency is *Unsupported* when not available |
| File system capacity | `/proc/mounts` and statvfs | Physical and network file systems only; an overlay root is included |
| Disk throughput, IOPS, latency | `/proc/diskstats` | Mounts that map to no block device are *Unsupported* |
| Physical disk list | `/sys/block` | **No SMART health** (it needs privileged device access) |
| Network | `/sys/class/net` | `lo` and `veth*` are excluded |
| Processes | .NET Process API | The CPU time of a few processes may not be readable |
| systemd services | `systemctl list-units` (fixed arguments, no shell) | *Unsupported* without systemd |
| Error events | `journalctl --priority=err` | The account must be in the `systemd-journal` group, otherwise *PermissionDenied* |

The unit sets `NoNewPrivileges`, `ProtectSystem=strict`, an empty capability set, `MemoryMax=256M` and `CPUQuota=20%`.

## Configuration

`/etc/nexuswatch-agent/appsettings.json` uses the same keys as the Windows agent (without IIS and Hyper-V). After
changes run `sudo systemctl restart nexuswatch-agent`. The credential file `identity.dat` is protected by mode `0600`
but **not encrypted**.

## Checks after installation

1. `systemctl status nexuswatch-agent` shows active (running), and `ps -o user= -C NexusWatch.Agen` shows
   `nexuswatch-agent`.
2. The web interface shows *Online*; check every collector, especially disk, network, services and events under the
   hardening settings.
3. Compare with `free -b`, `df -B1` and `systemctl list-units --type=service`.
4. It starts by itself after a reboot.
5. Stop a watched **test** service; confirm the alert and the recovery.
6. Disconnect and reconnect the network; confirm the gap is filled.

## Troubleshooting

`journalctl -u nexuswatch-agent`. If a hardening setting conflicts with your environment, override that one setting with
`systemctl edit` and record why. On WSL: when no terminal is connected, WSL shuts down the whole distribution and the
service with it, so it is not suitable as a production monitored host.
