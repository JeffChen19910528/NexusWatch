# NexusWatch 1.0

**English** | [繁體中文](README.zh-TW.md)

Centralised infrastructure monitoring for Windows and Linux servers, IIS, databases, virtual machines, network devices
and application services. Every figure shown is actually collected. A metric that cannot be obtained is reported with
a state and a reason; it is never shown as 0 or filled with sample data.

> Some features have not been verified on physical equipment or with administrator rights; see
> [Known limitations](docs/KNOWN_LIMITATIONS.md). The documents under `docs/` are written in Traditional Chinese.

**New here?** Follow [Getting started](#getting-started-from-launch-to-seeing-this-computer).

## Getting started: from launch to seeing this computer

NexusWatch has two programs, and **both must be running** before the dashboard shows data about a computer:

```
Agent (on the monitored computer) ──sends data──▶ Server (standalone exe: API, database, dashboard) ◀── browser
```

The standalone exe is **the server only; it has no agent**. If you start nothing else, no computer appears.
These steps run the server and monitor the same Windows computer. Run the commands in PowerShell.

### Step 1: Get the programs

You need two. Skip the build for a program that already exists (building needs the .NET SDK 10 or later and Node.js 22).
Start in the project folder.

| Program | Location | If it is missing, run |
|---|---|---|
| Server (standalone) | `publish\release\NexusWatch-1.0.0-win-x64.exe` | `dotnet run scripts/package.cs` |
| Windows agent | `publish\agent-windows\NexusWatch.Agent.Windows.exe` | `powershell -ExecutionPolicy Bypass -File scripts\publish.ps1` |

After changing the source code, run the matching build command again.

### Step 2: Start the server

1. Double-click `NexusWatch-1.0.0-win-x64.exe`. A console window opens.
2. **Only the first time**, it asks you to create the administrator:
   - E-mail: press Enter to use `admin@nexuswatch.local`, or type your own.
   - Password: press Enter to generate one, or type your own twice (at least 12 characters with upper case, lower case
     and a digit). Nothing is shown while you type.
   - **A generated password is shown once: write it down now.** There is no password reset for the only administrator.
3. It is ready when you see `NexusWatch is running: http://127.0.0.1:5180`. Note the address (another port is used if
   5180 is busy).
4. **Keep this window open.** Closing it stops the server.

### Step 3: Sign in

The browser opens by itself (otherwise type the address above). Sign in with the account from step 2.
**EN / 中文** at the top right changes the language. There are no devices yet; that is expected.

### Step 4: Create an enrollment token

1. Choose **Agent Management** in the left menu.
2. Click **Enroll an agent** at the top right.
3. Enter any **Description** (for example "My computer"), keep 24 valid hours, leave *Attach to an existing device*
   empty, and click **Save**.
4. Copy the **token**. It is shown once and works for one agent; if you lose it, create another.

### Step 5: Start the agent on this computer

Open **a second** PowerShell window (administrator rights are not needed) and run this from the project folder:

```powershell
cd publish\agent-windows
$env:Agent__ServerUrl = "http://127.0.0.1:5180"                      # the address shown in step 2
$env:Agent__StateDirectory = "$env:LOCALAPPDATA\NexusWatch\Agent"    # the agent's identity and buffer
$env:Agent__EnrollmentToken = Read-Host "Paste the enrollment token"
.\NexusWatch.Agent.Windows.exe
```

**Type the commands as written; do not put the token inside them.** The text in quotes after `Read-Host` is only the
prompt. When `Paste the enrollment token:` appears, paste the token **after the colon** and press Enter. Run the lines one
at a time, so that a following command is not taken as the token.

`Registered as agent …` means it worked. **Keep this window open too.**
If you see `The enrollment token is invalid, expired or already used`, press Ctrl+C, then run the `Read-Host` line and
the exe again.

### Step 6: Look at the data

Wait about a minute (data is collected every 30 seconds by default).

| To see | Left menu |
|---|---|
| Overall status, CPU / memory / disk use, trends, database status | **Overview** |
| One computer in detail: processes, events, collector status | **Servers** → click the computer's name |
| Whether the agent is online | **Agent Management** |
| Disk use | **Disk Monitoring** |
| Windows services (turn on a service's *Watch* switch to record availability and raise alerts) | **Services** |
| Alerts | **Alert Center** (change thresholds in **Settings → Alert rules**) |

Some pages are empty for good reason: **IIS Monitoring** needs IIS on the computer (see the
[Windows agent guide](docs/WINDOWS_AGENT_GUIDE.md)); **Virtual Machines** needs Hyper-V or a vSphere connection added on
that page; **Capacity Planning** forecasts need several days of data.

### Step 7: Stop, and start again later

- **Stop:** press Ctrl+C in the agent window and in the server window (or close them). Nothing is collected while
  stopped.
- **Start again:** double-click the server exe (it does not ask for an account again), then start the agent from
  PowerShell. **No new token is needed:**

```powershell
cd publish\agent-windows
$env:Agent__ServerUrl = "http://127.0.0.1:5180"
$env:Agent__StateDirectory = "$env:LOCALAPPDATA\NexusWatch\Agent"
.\NexusWatch.Agent.Windows.exe
```

Neither window starts with Windows. The agent can be installed as a Windows service with
`Install-NexusWatchAgent.ps1` (needs administrator rights; **this install script has never been run for real**), as
described in the [Windows agent guide](docs/WINDOWS_AGENT_GUIDE.md). The standalone server has no service mode.

### When no data appears

| Symptom | What to do |
|---|---|
| The web page does not open | Check that the server window is open and use the address it shows |
| The device list is empty | The agent is not running or has not registered; read the messages in its window |
| `Registration failed` | Check `Agent__ServerUrl` and that the server is running; create a new token if it expired or was used. Stop and restart the agent after a change |
| `The server rejected this agent's credential` | The agent was revoked, or you recreated the server's data. Stop the agent, delete `%LOCALAPPDATA%\NexusWatch\Agent`, and repeat from step 4 |
| The device is *Offline* | The agent has stopped; start it again |
| A metric shows "—" | It cannot be obtained. See *Collector status* on the device page; for permissions see [Fixing missing permissions](#fixing-missing-permissions) |

### Fixing missing permissions

An agent started from a normal PowerShell window has no administrator rights, **even if your account is an
administrator**, unless you chose *Run as administrator*. Most data is unaffected. These show *Partial*,
*PermissionDenied* or "—":

| What you see | Reason | What it needs |
|---|---|---|
| IIS Monitoring: no websites or bindings; pool identity not readable (`IIS configuration cannot be read`) | The IIS configuration folder `%windir%\System32\inetsrv\config` cannot be read with normal rights. Pool state still appears because it comes from performance counters | Read access to that folder; website runtime state may need administrator rights |
| `iis-logs` is *NotConfigured* | Log analysis is **off by default** until a log folder is given. This is not a permission error | The folder setting and read access to it (the default IIS log folder usually needs administrator rights) |
| Some processes or IIS worker processes have no CPU figure | Processes of other accounts cannot be opened | Administrator |
| Hyper-V permission denied | The account may not query Hyper-V | The *Hyper-V Administrators* group, or administrator |

You can leave this alone if you do not need the data. To know only whether a website works, add an **HTTP availability
check** (see *Monitoring other things* below); it needs no extra rights.

#### Option A: run the agent as administrator (simplest for a local trial)

No folder permissions change, and it ends when you close the window. The cost is that the agent holds full administrator
rights while running (it only reads). Not recommended for long-term production use.

1. Press **Ctrl+C** in the current agent window. Run only one agent at a time.
2. Find PowerShell in the Start menu, right-click, **Run as administrator** (with the same Windows account).
3. Run the following. The new window has none of the earlier settings and does not start in the project folder, so use
   your own path:

```powershell
cd "<project folder>\publish\agent-windows"
$env:Agent__ServerUrl = "http://127.0.0.1:5180"
$env:Agent__StateDirectory = "$env:LOCALAPPDATA\NexusWatch\Agent"
$env:Agent__Iis__LogDirectories__0 = "$env:SystemDrive\inetpub\logs\LogFiles"   # only to analyse IIS logs
.\NexusWatch.Agent.Windows.exe
```

The same account keeps the existing identity, so **no new token is needed**. If Windows asks for the password of a
*different* administrator account, the identity cannot be reused: revoke the old agent in **Agent Management** and enroll
again (steps 4 and 5).

Refresh **IIS Monitoring** after about a minute. Log analysis counts only requests **added after it was turned on**; old
lines are not imported, nothing appears without traffic, and IIS may write its log about a minute late. If you moved the
log folder, use its real path.

#### Option B: install a service with only the rights it needs

The service runs under a low-privilege account of its own, and the install script grants read access to just the IIS
configuration and log folders, which suits long-term use. Limits: **this script has never been run for real**, and
website runtime state may still be unreadable. Because the account differs, first revoke the console-mode agent and
create a new token. See the [Windows agent guide](docs/WINDOWS_AGENT_GUIDE.md).

Permanently granting your everyday account read access to the IIS configuration folder is not recommended: any program
you run could then read it.

### Monitoring other things

- **Checks without an agent** (websites, ports, ping, DNS, SQL Server): first **Servers → Add device**, then
  **Network Monitoring → Availability checks → Add check**. Use the **SNMP devices** tab there for network equipment.
- **Other computers:** each needs an agent, and the standalone server accepts only local connections by default, so set
  up HTTPS with [`server.env`](#settings-serverenv) first (connections between two computers have not been tested). For
  Linux see the [Linux agent guide](docs/LINUX_AGENT_GUIDE.md).

## Features

- Agents for Windows and Linux: CPU, memory, disk, network, processes, services and events; IIS and Hyper-V on Windows.
- Checks run by the server itself: ICMP, TCP, HTTP, DNS, SQL Server, SNMP v3 and vSphere / ESXi.
- **Database status on the dashboard.** SQL Server, PostgreSQL, MySQL, MariaDB, MongoDB, Redis and Oracle services appear
  automatically once an agent reports them, together with SQL Server checks, TCP checks on common database ports, and the
  version, size and connections of NexusWatch's own database. Status means the service is running or the port answers:
  NexusWatch does not log in to monitored databases. Data that is out of date is shown as *Unknown*.
- Alerting with duration, cooldown and de-duplication; dashboard, email and webhook notifications.
- History with 5-minute and 1-hour rollups, availability, capacity forecasts and topology.
- **English and Traditional Chinese interface**, switchable at any time. The first visit follows the browser's language.
  Text generated by the server or the monitored hosts (alert messages, events, collector diagnostics) stays in English or
  in its original language.
- Three roles, audit log, light and dark themes, phone-sized layout.

Monitoring is read-only: NexusWatch never starts, stops or changes anything on a monitored system.

## Components

| Component | Location | Technology |
|---|---|---|
| Server (API, alerting, agentless checks) | `src/NexusWatch.Server` | .NET 10, ASP.NET Core, EF Core, SignalR |
| Web interface | `web/` | React 19, TypeScript, Vite, Ant Design 6, ECharts |
| Windows agent | `src/NexusWatch.Agent.Windows` | Windows Service |
| Linux agent | `src/NexusWatch.Agent.Linux` | systemd |
| Standalone one-click program | `src/NexusWatch.Launcher` | .NET 10, bundled PostgreSQL 17 |
| Database | PostgreSQL 17 | |

## One-click standalone program

One file that contains the server, the web interface, the .NET runtime and PostgreSQL. The computer that runs it needs
no .NET, Node.js, Docker or database installation.

### 1. Build the package

On the build computer you need the .NET SDK 10 or later and Node.js 22. The first build downloads PostgreSQL and checks
it against a pinned SHA-256. Windows and macOS use the built-in `tar` to unpack it; Linux needs `xz`.

```powershell
dotnet run scripts/package.cs                         # this computer's platform
dotnet run scripts/package.cs -- win-x64 linux-x64    # chosen platforms (can be built from any system)
dotnet run scripts/package.cs -- all                  # all five platforms
dotnet run scripts/package.cs -- win-x64 --skip-web   # reuse the web interface already built
```

The results and `SHA256SUMS.txt` are in `publish/release/`:

| Platform | File | Size (about) | Tested |
|---|---|---|---|
| Windows x64 | `NexusWatch-1.0.0-win-x64.exe` | 100 MB | Run on Windows 11 |
| Linux x64 | `NexusWatch-1.0.0-linux-x64.tar.gz` | 80 MB | Run on Debian 12 without .NET |
| Linux ARM64 | `NexusWatch-1.0.0-linux-arm64.tar.gz` | 80 MB | Run under emulation, **not on ARM hardware** |
| macOS Apple silicon | `NexusWatch-1.0.0-osx-arm64.tar.gz` | 165 MB | Built only, **never run** |
| macOS Intel | `NexusWatch-1.0.0-osx-x64.tar.gz` | 170 MB | Built only, **never run** |

### 2. Start it

**Windows:** double-click the `.exe`. The programs are not code-signed, so SmartScreen may warn on first use
(*More info → Run anyway*). Only do this for a file you built yourself or whose checksum matches `SHA256SUMS.txt`.

**Linux** (as a normal user, not root; needs glibc, ICU and OpenSSL, which most distributions already have):

```bash
tar -xzf NexusWatch-1.0.0-linux-x64.tar.gz
./NexusWatch-1.0.0-linux-x64/nexuswatch
```

**macOS:** the same as Linux with the `osx` file. The program is not notarized; if macOS blocks it, run
`xattr -d com.apple.quarantine nexuswatch`.

On the **first start** it asks for the administrator's e-mail address and password. Press Enter to accept
`admin@nexuswatch.local`, and Enter again to generate a password. **A generated password is shown once and is not saved
anywhere: write it down.** There is no password reset for the only administrator. The browser then opens
(usually http://127.0.0.1:5180). Later starts ask nothing.

**Stop** with Ctrl+C, by closing the window, or with `NexusWatch stop`. Monitoring happens only while the program runs.
Starting it a second time just opens the running instance.

| Command or option | Meaning |
|---|---|
| `start` (default), `stop`, `status` | Control the instance. `status` exits with 0 when running and 3 when not |
| `--port 6000` | Web port. By default 5180, or the next free port if it is busy |
| `--data-dir <folder>` | Where data is kept (or the `NEXUSWATCH_HOME` variable) |
| `--no-browser` | Do not open the browser |
| `--help` | Help. Messages follow the system language; `NEXUSWATCH_LANG=en` or `zh_TW` overrides it |

For an unattended first start, set `NEXUSWATCH_ADMIN_EMAIL` and `NEXUSWATCH_ADMIN_PASSWORD`.

### Data, backup and upgrades

| System | Default data folder |
|---|---|
| Windows | `%LOCALAPPDATA%\NexusWatch\Standalone` |
| Linux | `~/.local/share/NexusWatch/Standalone` |
| macOS | `~/Library/Application Support/NexusWatch/Standalone` |

It holds the database (`db`), encryption keys (`keys`), logs (`logs`), `settings.json` (which contains the password of
the bundled database) and the unpacked program (`app`, about 200 MB, recreated when needed).

- **Backup:** stop the program and copy the whole folder. On Windows the keys are tied to the computer, so stored
  SNMP, hypervisor and notification secrets cannot be read after moving the folder to another computer.
- **Upgrade:** back up, then run the new program. It uses the same data and updates the database schema. Going back to
  an older version needs the backup. A future PostgreSQL major version would need a data migration, which is not built.
- **Remove:** stop the program and delete the program file and the data folder.

### Settings: `server.env`

By default only the same computer can connect. To change server settings, put `KEY=VALUE` lines in a file named
`server.env` in the data folder (create the folder if it does not exist yet), then restart. Environment variables that
are already set take precedence.

Allow other computers (for example remote agents). This requires HTTPS with a certificate they trust:

```ini
ASPNETCORE_URLS=https://0.0.0.0:8443
ASPNETCORE_Kestrel__Certificates__Default__Path=C:\certs\nexuswatch.pfx
ASPNETCORE_Kestrel__Certificates__Default__Password=your-certificate-password
```

Plain HTTP on a network address is not enabled automatically: the server then refuses API calls over HTTP. You also
need to allow the port in the firewall yourself.

Use your own PostgreSQL instead of the bundled one (the first start still asks for an administrator, which is ignored
if the database already has accounts):

```ini
ConnectionStrings__Database=Host=db.internal;Database=nexuswatch;Username=nexuswatch;Password=...;SSL Mode=VerifyFull
```

`server.env` can contain secrets; keep it as protected as the rest of the data folder. Other settings such as SMTP are
listed in `.env.example`.

### Troubleshooting

- Logs are in `logs/server.log` (previous run: `server.log.previous`) and `logs/postgres.log`.
- The first start logs **one** error, `An error occurred using the connection to database 'nexuswatch'`. This is the
  check made before the database exists; it is harmless if the program goes on to start.
- Windows, "creating the database failed" mentioning a missing library: install the
  [Microsoft Visual C++ Redistributable (x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe).
- Windows reserves some port ranges (often because of Hyper-V or Docker). A port you set in `server.env` then fails with
  "access forbidden" (error 10013) although nothing is using it. List them with
  `netsh interface ipv4 show excludedportrange protocol=tcp` and choose another. The default port is skipped
  automatically when unavailable.
- If the program was killed or the computer lost power, just start it again (or run `stop`); it cleans up what was left.

The standalone program is meant for one computer: a trial or a small installation. It does not install itself as a
service or start with the system. For production use see the [deployment guide](docs/DEPLOYMENT_GUIDE.md).

The package includes PostgreSQL ([PostgreSQL License](https://www.postgresql.org/about/licence/)) as packaged by
[embedded-postgres-binaries](https://github.com/zonkyio/embedded-postgres-binaries) (Apache License 2.0).

## Run with Docker Compose (evaluation)

Requirement: Docker.

```powershell
Copy-Item .env.example .env      # set POSTGRES_PASSWORD, NEXUSWATCH_ADMIN_EMAIL, NEXUSWATCH_ADMIN_PASSWORD
docker compose --profile app up -d --build --wait
```

Open http://localhost:5180. This setup listens on loopback only and uses plain HTTP. **Do not use it in production.**
If port 5180 or 55432 is in use, change it in `.env`.

## First administrator

There is no default account or password. While the database has **no users**, the server creates the first administrator
from `Bootstrap:AdminEmail` and `Bootstrap:AdminPassword` (Docker Compose takes them from `.env`). Alternatively:

```powershell
dotnet NexusWatch.Server.dll create-admin admin@corp.example   # prompts for the password
```

Passwords need at least 12 characters with upper case, lower case and a digit. Remove the bootstrap password from the
configuration after the first sign-in.

## Adding an agent

The standalone program does not include an agent. To collect data from a computer, including the one running the
server, add one. [Getting started](#getting-started-from-launch-to-seeing-this-computer) walks through monitoring the
same computer. For a proper installation:

1. In the UI open **Agent Management → Enroll an agent** and copy the one-time token (it is shown once).
2. Build the packages: `powershell -File scripts\publish.ps1`
3. Install by following the [Windows agent guide](docs/WINDOWS_AGENT_GUIDE.md) or the
   [Linux agent guide](docs/LINUX_AGENT_GUIDE.md).

## Documentation (Traditional Chinese)

[Deployment](docs/DEPLOYMENT_GUIDE.md) · [Windows agent](docs/WINDOWS_AGENT_GUIDE.md) ·
[Linux agent](docs/LINUX_AGENT_GUIDE.md) · [Security](docs/SECURITY.md) · [Known limitations](docs/KNOWN_LIMITATIONS.md)
