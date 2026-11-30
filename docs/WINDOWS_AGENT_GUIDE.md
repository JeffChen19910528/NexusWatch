# Windows agent

**English** | [繁體中文](WINDOWS_AGENT_GUIDE.zh-TW.md)

> **Verification status:** the collectors have been verified with real data on Windows 11 (not elevated, console mode).
> **The Windows service install script has never been run for real** (no environment with administrator rights was
> available); only its syntax and its refusal to run without those rights were checked.
> Carry out *Checks after installation* on a test Windows Server first.

The [standalone program](../README.md#one-click-standalone-program) already includes this agent for the computer it
runs on. This guide is for other computers, or for running the agent as a Windows service.

## Install

1. In the web interface: **Agent Management → Enroll an agent**, then copy the token.
2. Copy `publish\agent-windows` to the target computer.
3. Run this in an **administrator** PowerShell (installing needs administrator rights; the service itself does not):

```powershell
.\Install-NexusWatchAgent.ps1 -ServerUrl https://monitor.corp.example -SourcePath . `
  -WatchedServices W3SVC,MSSQLSERVER `
  -IisConfigurationAccess -IisLogPath C:\inetpub\logs\LogFiles    # IIS hosts only
```

The script copies the files to `C:\Program Files\NexusWatch\Agent`, creates the service `NexusWatchAgent` (account
`NT SERVICE\NexusWatchAgent`, delayed automatic start, restart on failure), adds the account to *Performance Monitor
Users* and *Event Log Readers*, restricts `%ProgramData%\NexusWatch\Agent`, and asks for the token.

Uninstall with `.\Uninstall-NexusWatchAgent.ps1 [-RemoveData]` and revoke the agent in the web interface.

## Permissions and data

| Data | Without administrator rights | Notes |
|---|---|---|
| CPU, memory, page file, process and thread counts, boot time | Yes (verified) | |
| Disk capacity, throughput, IOPS, latency | Yes (verified) | No latency is reported for a period without I/O |
| Physical disk health | Readable on the test host | As reported by the Windows Storage subsystem, not raw SMART; *PermissionDenied* if refused |
| Network interfaces and counters | Yes (verified) | NDIS filter layers are excluded |
| Service list and state | Yes (verified) | Windows has no *Failed* state: stopped with an exit code other than 0 or 1077 counts as *Failed* |
| Errors and critical events in the System and Application logs | Yes (verified) | The Security log is not collected |
| Process CPU | Partly | Processes of other users often cannot be read; their number is reported |
| IIS application pool state, worker count, memory | Yes (verified, through the `APP_POOL_WAS` counters) | |
| IIS site list, bindings, site state, pool identity | **Needs access to the IIS configuration** | See below |
| IIS application pool CPU | Needs to open the w3wp process | Otherwise *PermissionDenied* |
| IIS log analysis | Needs read access to the log folder | |
| Hyper-V | Needs *Hyper-V Administrators* | A computer without Hyper-V reports *Unsupported* (verified) |

## Missing permissions in console mode (no service)

The table above describes the service account. An agent run directly in PowerShell has the rights of that window, and a
window that is not elevated cannot read the IIS configuration. See
[Fixing missing permissions](../README.md#fixing-missing-permissions) in the README (run as administrator, or install
the service). `-IisConfigurationAccess` and `-IisLogPath` are parameters of the **install script**; they have no effect
in console mode.

## The permission trade-off for IIS

`-IisConfigurationAccess` lets the service account read `%windir%\System32\inetsrv\config`. Passwords stored there stay
encrypted, and the agent does not read those fields.

**Open question:** reading the **runtime state** of sites and pools through `Microsoft.Web.Administration` often needs
administrator rights. Pool state has a performance counter fallback; site state does not. If the virtual account still
cannot read `iis.site.up`, you can:

1. monitor the website with an HTTP check (recommended: it needs no extra rights and says more than *Started*); or
2. after a security review, run the service under a more privileged account. This breaks least privilege and should be
   recorded and approved.

The agent never calls Start, Stop or Recycle and never writes configuration.

## IIS logs

The logs must be in W3C format with `sc-status` (and `time-taken` for response times). On first start the agent only
notes the current end of each file; history is not imported, and later only complete new lines are counted. IIS buffers
its log, so figures can be about a minute late. A site is shown by its folder name, `W3SVC{id}`.

## Configuration file

`%ProgramData%\NexusWatch\Agent\appsettings.json` (restart the service after changes):

| `Agent:` key | Default | Notes |
|---|---|---|
| ServerUrl | | Must be https (except loopback) |
| CollectionIntervalSeconds | 30 | The agent policy in the web interface overrides it (5–3600) |
| BufferMaxBatches / BufferMaxMegabytes | 2880 / 100 | Limits of the offline buffer |
| CollectorTimeoutSeconds | 30 | |
| WatchedServices | [] | Combined with the services selected in the web interface |
| CollectProcesses / CollectEvents | true | |
| Iis:Enabled / Iis:LogDirectories | true / [] | |
| HyperVEnabled | true | |
| ClientCertificatePath | | See [SECURITY](SECURITY.md) |

The agent's identity is protected with DPAPI for the service account: **after changing the account, enroll again**.

## Checks after installation

1. `Get-Service NexusWatchAgent` shows *Running*, and
   `(Get-CimInstance Win32_Service -Filter "Name='NexusWatchAgent'").StartName` is the virtual account.
2. The web interface shows *Online*; check each collector's state and diagnostic.
3. After a reboot the service starts by itself (the identity can be read back, with no new enrollment).
4. Compare CPU, memory and disk with Task Manager and `Get-Volume`.
5. IIS: stop a **test** pool and website, confirm the alerts, then start them and confirm they resolve.
6. Disconnect the network for a few minutes; confirm the gap is filled afterwards and `dropped` is 0.

## Troubleshooting

Event Viewer → Windows Logs → Application. `Registration failed`: the token expired or was already used.
`The server rejected this agent's credential`: the agent was revoked.
