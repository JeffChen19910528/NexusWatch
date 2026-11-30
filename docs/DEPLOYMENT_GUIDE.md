# Deployment guide

**English** | [繁體中文](DEPLOYMENT_GUIDE.zh-TW.md)

> What has been verified: the Docker Compose deployment has been run and passed end-to-end tests. **The steps for running
> the server on IIS or under Linux systemd have never been carried out**; try them on a test machine first.
> Only **one instance** of the server may run.

## Requirements

- PostgreSQL 15 or later (verified with 17).
- Server: ASP.NET Core Runtime 10. ICMP checks on Linux need `ping` (`iputils-ping`).
- Build machine: .NET SDK 10 or later and Node.js 22.

## Build the packages

```powershell
powershell -File scripts\publish.ps1
```

This produces `publish\server` (with the web interface), `publish\agent-windows` and `publish\agent-linux` (both agents
include the runtime and their install scripts).

## Standalone (one-click) program

```powershell
dotnet run scripts/package.cs -- win-x64      # or linux-x64, linux-arm64, osx-arm64, osx-x64, all
```

One executable with the server, the web interface, the .NET runtime, PostgreSQL and, except on macOS, an agent that
monitors the computer it runs on. The target computer needs none of these installed. See the
[README](../README.md#one-click-standalone-program) for usage, the data folder, backup, `server.env` and what has been
tested on each platform. It suits a trial or a small installation on one computer; it is not a system service, and
monitoring stops when you sign out or close it. The rest of this guide is about production deployment.

## Prepare the database

```sql
CREATE ROLE nexuswatch LOGIN PASSWORD '<strong password>';
CREATE DATABASE nexuswatch OWNER nexuswatch;
```

On startup the server creates the schema and base data (roles, permissions, metric definitions, default alert rules and
the dashboard notification channel). To control this yourself, set `Database__AutoMigrate=false` and run
`dotnet NexusWatch.Server.dll migrate` when upgrading.

## Settings (environment variables; the full list is in `.env.example`)

| Variable | Meaning |
|---|---|
| `ConnectionStrings__Database` | Required. `SSL Mode=VerifyFull` is recommended in production |
| `DataProtection__KeyDirectory` | Strongly recommended: keep it persistent, restricted and in the backup |
| `Bootstrap__AdminEmail` / `Bootstrap__AdminPassword` | First start only |
| `AllowedHosts` | The server's DNS name |
| `Smtp__*` | E-mail notifications |
| `Security__*` | HTTPS, proxies, CORS, agent certificates (see [SECURITY](SECURITY.md)) |

## Windows Server with IIS

1. Install IIS and the **ASP.NET Core 10 Hosting Bundle**.
2. Copy `publish\server` to, for example, `C:\inetpub\nexuswatch` (it contains `web.config`).
3. Create an application pool: **No Managed Code**, **Start Mode AlwaysRunning**, **Idle Time-out = 0**, periodic
   recycling off; turn on **Preload Enabled** for the site. Monitoring must keep running when nobody has the pages open,
   so all of these are needed. Install the IIS WebSocket Protocol feature.
4. Provide the settings as application pool environment variables (`environmentVariables` in
   `applicationHost.config`) or in another protected system-wide way. Do not put secrets in files in the site folder.
5. Keep the key folder outside the site folder and grant access only to `IIS AppPool\<name>`.
6. Bind an HTTPS certificate; remove the HTTP binding or use it only to redirect.
7. Check that `https://<host>/health/ready` returns `Healthy`.

Do not let overlapped recycling run two instances at once (set `disallowOverlappingRotation=true`).

## Linux server (systemd)

```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin nexuswatch
sudo mkdir -p /opt/nexuswatch /etc/nexuswatch
sudo cp -r publish/server/. /opt/nexuswatch/
sudo cp deploy/linux/nexuswatch-server.service /etc/systemd/system/
# /etc/nexuswatch/server.env: connection string, AllowedHosts, Kestrel certificate or proxy settings, bootstrap
sudo chown root:nexuswatch /etc/nexuswatch/server.env && sudo chmod 640 /etc/nexuswatch/server.env
sudo systemctl daemon-reload && sudo systemctl enable --now nexuswatch-server
```

Terminate TLS in Kestrel (`ASPNETCORE_URLS=https://…` with certificate settings) or behind nginx. A proxy must forward
WebSockets, and you must set `Security__TrustForwardedHeaders=true` and `Security__KnownProxies__0`.

## Docker Compose (evaluation)

See the README. In the container setup, checks are made **from inside the container**: `127.0.0.1` is the container
itself; use `host.docker.internal` to reach the Docker host. This setup turns off the HTTPS requirement and listens on
loopback only.

## Backup, upgrade and rollback

1. Backup: `pg_dump`, plus the key folder and the settings.
2. Upgrade: stop the service, back up, replace the program, start it (it migrates automatically), then check
   `/health/ready` and the agents.
3. Rollback: restore the database backup and the old program. While the server is down, agents buffer data (by default
   up to 2880 batches or 100 MB; beyond that the oldest are dropped and counted).

## Health checks and logs

- `/health/live` for process monitoring; `/health/ready` covers the database and background workers.
- The server logs to the console through Serilog (under IIS, configure a file or event log sink yourself). Agents log to
  the Windows Event Log or the journal.
