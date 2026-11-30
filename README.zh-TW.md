# NexusWatch 1.0

[English](README.md) | **繁體中文**

集中式基礎設施監控平台：Windows／Linux 伺服器、IIS、資料庫、虛擬機器、網路設備與應用服務。
畫面上的每個數值都來自實際收集；無法取得的指標會標示狀態與原因，不會顯示成 0，也不會用假資料填補。

> 部分功能尚未在實體設備或需要管理員權限的環境驗證，詳見 [已知限制](docs/KNOWN_LIMITATIONS.md)。

**第一次使用？** 直接照 [使用步驟](#使用步驟從啟動到看到本機資料) 操作。

## 使用步驟：從啟動到看到本機資料

NexusWatch 分成兩個程式，**兩個都要執行**，儀表板才看得到電腦的資料：

```
Agent（裝在被監控的電腦） ──回傳資料──▶ 伺服器（單機版 exe：API、資料庫、儀表板） ◀── 瀏覽器
```

單機版 exe **只有伺服器，不含 Agent**。只啟動它，畫面上不會有任何電腦。
以下以「在同一台 Windows 電腦上執行伺服器並監控自己」為例，指令都在 PowerShell 執行。

### 步驟 1：準備程式

需要兩樣東西。已經存在就跳過打包（打包的電腦需要 .NET SDK 10 以上與 Node.js 22）。先切換到專案資料夾。

| 需要的程式 | 位置 | 沒有時執行 |
|---|---|---|
| 伺服器（單機版） | `publish\release\NexusWatch-1.0.0-win-x64.exe` | `dotnet run scripts/package.cs` |
| Windows Agent | `publish\agent-windows\NexusWatch.Agent.Windows.exe` | `powershell -ExecutionPolicy Bypass -File scripts\publish.ps1` |

修改過程式碼後，需要重新執行對應的打包指令。

### 步驟 2：啟動伺服器

1. 雙擊 `NexusWatch-1.0.0-win-x64.exe`，會開啟一個黑色的主控台視窗。
2. **只有第一次**會要求建立管理員帳號：
   - 電子郵件：直接按 Enter 使用 `admin@nexuswatch.local`，或輸入自己的。
   - 密碼：直接按 Enter 由系統產生；或自行輸入兩次（至少 12 字元，含大小寫字母與數字）。輸入時畫面不會顯示字元。
   - **系統產生的密碼只顯示一次，請立刻記下來。** 唯一管理員的密碼沒有重設功能。
3. 看到 `NexusWatch 已啟動：http://127.0.0.1:5180` 就完成了。請記下網址（5180 被占用時會換成別的埠）。
4. **這個視窗要一直開著**，關掉就停止服務。

### 步驟 3：登入網頁

瀏覽器會自動開啟（沒有的話，手動輸入上面的網址）。用步驟 2 的帳號密碼登入。
右上角的 **EN／中文** 可以切換語言。此時還沒有任何設備，是正常的。

### 步驟 4：取得註冊權杖

1. 左側選單點 **Agent 管理**。
2. 點右上角 **註冊 Agent**。
3. **說明**填任意名稱（例如「我的電腦」），有效時數保留 24，「附加到現有設備」留空，然後按 **儲存**。
4. 複製畫面上的**權杖**。它只顯示一次、只能註冊一個 Agent；弄丟了就再建立一個。

### 步驟 5：啟動本機的 Agent

**另外開一個** PowerShell 視窗（不需要系統管理員），在專案資料夾執行：

```powershell
cd publish\agent-windows
$env:Agent__ServerUrl = "http://127.0.0.1:5180"                      # 與步驟 2 顯示的網址相同
$env:Agent__StateDirectory = "$env:LOCALAPPDATA\NexusWatch\Agent"    # Agent 的身分與暫存資料
$env:Agent__EnrollmentToken = Read-Host "貼上註冊權杖"
.\NexusWatch.Agent.Windows.exe
```

**指令照抄，不要把權杖寫進指令裡。** `Read-Host` 引號中的文字只是提示。執行到該行時畫面會出現
`貼上註冊權杖:`，在冒號**後面**貼上權杖再按 Enter。整段一次貼上時，請確認最後一行有執行（沒有就按 Enter）；
建議一行一行執行，避免後面的指令被當成權杖。

出現 `Registered as agent …` 代表註冊成功。**這個視窗也要保持開著。**
若出現 `The enrollment token is invalid, expired or already used`，按 Ctrl+C，重新執行 `Read-Host` 那一行與 exe。

### 步驟 6：查看資料

等大約一分鐘（預設每 30 秒收集一次）：

| 想看什麼 | 左側選單 |
|---|---|
| 整體狀態、CPU／記憶體／磁碟用量、趨勢、資料庫狀態 | **總覽** |
| 單一電腦的詳細資料、處理程序、事件、收集器狀態 | **伺服器** → 點電腦名稱 |
| Agent 是否上線 | **Agent 管理** |
| 磁碟用量 | **磁碟監控** |
| Windows 服務（要記錄可用率與發出告警時，開啟該服務的「監看」開關） | **服務** |
| 告警 | **告警中心**（門檻在 **設定 → 告警規則** 調整） |

有些頁面沒有資料是正常的：**IIS 監控**需要這台電腦裝有 IIS（見 [Windows Agent 指南](docs/WINDOWS_AGENT_GUIDE.md)）；
**虛擬機器**需要 Hyper-V 或在該頁新增 vSphere 連線；**容量規劃**的預估需要累積數天資料。

### 步驟 7：停止與下次啟動

- **停止：** 在 Agent 視窗與伺服器視窗分別按 Ctrl+C（或直接關閉視窗）。停止期間不會收集資料。
- **下次啟動：** 先雙擊伺服器 exe（不會再詢問帳號），再開 PowerShell 啟動 Agent。**不需要新的權杖**：

```powershell
cd publish\agent-windows
$env:Agent__ServerUrl = "http://127.0.0.1:5180"
$env:Agent__StateDirectory = "$env:LOCALAPPDATA\NexusWatch\Agent"
.\NexusWatch.Agent.Windows.exe
```

這種視窗模式不會開機自動啟動。Agent 可用 `Install-NexusWatchAgent.ps1` 安裝成 Windows 服務（需要系統管理員，
**此安裝腳本尚未實際執行驗證過**），做法見 [Windows Agent 指南](docs/WINDOWS_AGENT_GUIDE.md)。單機版伺服器沒有服務模式。

### 看不到資料時

| 狀況 | 處理方式 |
|---|---|
| 網頁打不開 | 確認伺服器視窗還開著，網址與視窗中顯示的相同 |
| 設備清單是空的 | Agent 沒有執行或尚未註冊成功，查看 Agent 視窗的訊息 |
| `Registration failed` | 先確認 `Agent__ServerUrl` 正確、伺服器正在執行；權杖過期或用過就重新建立。修改後要停止 Agent 再啟動 |
| `The server rejected this agent's credential` | Agent 在伺服器端已被撤銷；重建過伺服器資料時也要重新註冊。停止 Agent、刪除 `%LOCALAPPDATA%\NexusWatch\Agent`，再從步驟 4 做起 |
| 設備顯示「離線」 | Agent 已停止，重新啟動它 |
| 某個指標顯示「—」 | 無法取得該指標。到設備頁面的「收集器狀態」查看原因；若是權限問題，見[權限不足怎麼處理](#權限不足怎麼處理) |

### 權限不足怎麼處理

用一般 PowerShell 執行的 Agent 沒有系統管理員權限。**即使你的帳號是管理員，沒有選「以系統管理員身分執行」也一樣。**
大部分資料不受影響；下列項目會顯示「部分可用」「權限不足」或「—」：

| 看到的情況 | 原因 | 需要的權限 |
|---|---|---|
| IIS 監控：沒有網站清單、繫結；集區識別身分「無法讀取」（`IIS configuration cannot be read`） | IIS 設定資料夾 `%windir%\System32\inetsrv\config` 一般權限無法讀取。集區狀態改由效能計數器取得，所以仍看得到 | 讀取該資料夾；網站的執行狀態可能需要系統管理員 |
| `iis-logs` 顯示「未設定」 | 記錄分析**預設關閉**，要指定記錄資料夾。這項不是權限錯誤 | 指定資料夾，並能讀取它（IIS 預設記錄資料夾通常需要系統管理員） |
| 部分處理程序或 IIS 工作者處理序沒有 CPU 數值 | 無權開啟其他帳號的處理程序 | 系統管理員 |
| Hyper-V 權限不足 | 帳號不能查詢 Hyper-V | *Hyper-V Administrators* 群組或系統管理員 |

不需要這些資料的話可以不處理。只想知道網站能不能用，可新增 **HTTP 可用性檢查**（見下方「監控其他對象」），不需要任何額外權限。

#### 方法 A：以系統管理員身分執行 Agent（本機試用最簡單）

不會修改任何資料夾權限，關掉視窗就結束；代價是 Agent 在這段期間擁有完整管理員權限（Agent 只做唯讀收集），
不建議長期用在正式環境。

1. 在原本的 Agent 視窗按 **Ctrl+C**。同一時間只能執行一個 Agent。
2. 開始功能表搜尋 PowerShell，按右鍵選 **以系統管理員身分執行**（請用同一個 Windows 帳號）。
3. 執行下列指令。管理員視窗不會保留之前的設定，也不在專案資料夾，路徑要換成你的：

```powershell
cd "<專案資料夾>\publish\agent-windows"
$env:Agent__ServerUrl = "http://127.0.0.1:5180"
$env:Agent__StateDirectory = "$env:LOCALAPPDATA\NexusWatch\Agent"
$env:Agent__Iis__LogDirectories__0 = "$env:SystemDrive\inetpub\logs\LogFiles"   # 要分析 IIS 記錄才需要
.\NexusWatch.Agent.Windows.exe
```

同一個帳號會沿用原本的身分，**不需要新權杖**。如果系統要求輸入「另一個」管理員帳號的密碼，Agent 的身分資料無法沿用，
需要先在 **Agent 管理** 撤銷舊的 Agent，再依步驟 4、5 重新註冊。

約一分鐘後重新整理 **IIS 監控**。IIS 記錄只統計**啟用分析之後新增**的請求，不匯入舊記錄；沒有人瀏覽網站就不會有數字，
而且 IIS 寫入記錄可能延遲約一分鐘。若記錄資料夾改過位置，請填實際路徑。

#### 方法 B：安裝成服務，只授與需要的權限

服務以低權限的專用帳號執行，安裝腳本只授與 IIS 設定與記錄資料夾的讀取權，適合長期使用。限制：**這個腳本尚未實際執行驗證過**；
網站的執行狀態可能仍讀不到。服務使用另一個帳號，所以要先撤銷視窗模式的 Agent、建立新權杖。步驟見
[Windows Agent 指南](docs/WINDOWS_AGENT_GUIDE.md)。

不建議把 IIS 設定資料夾的讀取權永久授與自己的日常帳號：之後用該帳號執行的任何程式都能讀取 IIS 設定。

### 監控其他對象

- **不用安裝 Agent 的檢查**（網站、連接埠、Ping、DNS、SQL Server）：先到 **伺服器 → 新增設備**，
  再到 **網路監控 → 可用性檢查 → 新增檢查**。網路設備用同一頁的 **SNMP 設備** 分頁。
- **其他電腦：** 那台電腦要安裝 Agent，而且單機版預設只接受本機連線，要先依
  [`server.env`](#進階設定serverenv) 設定 HTTPS（跨電腦連線尚未實際測試）。Linux 見 [Linux Agent 指南](docs/LINUX_AGENT_GUIDE.md)。

## 功能

- Windows 與 Linux Agent：CPU、記憶體、磁碟、網路、處理程序、服務、事件；Windows 另支援 IIS 與 Hyper-V。
- 伺服器自行執行的檢查：ICMP、TCP、HTTP、DNS、SQL Server、SNMP v3、vSphere／ESXi。
- **儀表板自動顯示資料庫狀態。** Agent 回報後，SQL Server、PostgreSQL、MySQL、MariaDB、MongoDB、Redis、Oracle
  服務會自動出現；同時顯示 SQL Server 檢查、指向常見資料庫埠的 TCP 檢查，以及 NexusWatch 自身資料庫的版本、大小與
  連線數。狀態代表「服務執行中」或「連接埠有回應」，NexusWatch 不會登入受監控的資料庫。資料過期時顯示「未知」。
- 告警支援持續時間、冷卻時間與去重；可透過儀表板、電子郵件、Webhook 通知。
- 歷史資料（5 分鐘與 1 小時彙整）、可用率、容量預測、基礎架構拓撲。
- **中英文介面**，可隨時切換；第一次開啟時依瀏覽器語言決定。由伺服器或受監控主機產生的文字
  （告警訊息、事件、收集器診斷）維持英文或原始語言。
- 三種角色、稽核記錄、深淺色主題、手機版面。

監控為唯讀：NexusWatch 不會在受監控系統上啟動、停止或修改任何東西。

## 組成

| 元件 | 位置 | 技術 |
|---|---|---|
| 伺服器（API、告警、免 Agent 檢查） | `src/NexusWatch.Server` | .NET 10、ASP.NET Core、EF Core、SignalR |
| Web 介面 | `web/` | React 19、TypeScript、Vite、Ant Design 6、ECharts |
| Windows Agent | `src/NexusWatch.Agent.Windows` | Windows Service |
| Linux Agent | `src/NexusWatch.Agent.Linux` | systemd |
| 一鍵啟用單機版 | `src/NexusWatch.Launcher` | .NET 10、內附 PostgreSQL 17 |
| 資料庫 | PostgreSQL 17 | |

## 一鍵啟用單機版

單一檔案，內含伺服器、Web 介面、.NET Runtime 與 PostgreSQL。執行它的電腦**不需要**安裝 .NET、Node.js、Docker 或資料庫。

### 1. 打包

打包用的電腦需要 .NET SDK 10 以上與 Node.js 22。第一次打包會下載 PostgreSQL，並與固定的 SHA-256 比對。
解壓縮時 Windows 與 macOS 使用內建的 `tar`，Linux 需要 `xz`。

```powershell
dotnet run scripts/package.cs                         # 打包目前這台電腦的平台
dotnet run scripts/package.cs -- win-x64 linux-x64    # 指定平台（任一系統都能打包其他平台）
dotnet run scripts/package.cs -- all                  # 全部五個平台
dotnet run scripts/package.cs -- win-x64 --skip-web   # 沿用已建置好的 Web 介面
```

成品與 `SHA256SUMS.txt` 位於 `publish/release/`：

| 平台 | 檔案 | 大小（約） | 測試情況 |
|---|---|---|---|
| Windows x64 | `NexusWatch-1.0.0-win-x64.exe` | 100 MB | 已在 Windows 11 實際執行 |
| Linux x64 | `NexusWatch-1.0.0-linux-x64.tar.gz` | 80 MB | 已在未安裝 .NET 的 Debian 12 實際執行 |
| Linux ARM64 | `NexusWatch-1.0.0-linux-arm64.tar.gz` | 80 MB | 以模擬方式執行過，**未在 ARM 實機測試** |
| macOS Apple 晶片 | `NexusWatch-1.0.0-osx-arm64.tar.gz` | 165 MB | 僅完成打包，**從未執行過** |
| macOS Intel | `NexusWatch-1.0.0-osx-x64.tar.gz` | 170 MB | 僅完成打包，**從未執行過** |

### 2. 啟動

**Windows：** 雙擊 `.exe`。程式沒有數位簽章，第一次執行時 SmartScreen 可能出現警告（按「其他資訊 → 仍要執行」）。
請只對自己打包、或雜湊值與 `SHA256SUMS.txt` 相符的檔案這樣做。

**Linux**（請用一般使用者，不要用 root；需要 glibc、ICU 與 OpenSSL，多數發行版已內建）：

```bash
tar -xzf NexusWatch-1.0.0-linux-x64.tar.gz
./NexusWatch-1.0.0-linux-x64/nexuswatch
```

**macOS：** 作法同 Linux，改用 `osx` 的檔案。程式未經 Apple 公證；若被系統擋下，執行
`xattr -d com.apple.quarantine nexuswatch`。

**第一次啟動**會詢問管理員的電子郵件與密碼。按 Enter 使用 `admin@nexuswatch.local`，密碼處再按 Enter 由系統產生。
**系統產生的密碼只顯示一次，不會儲存在任何地方，請立刻記下來。** 唯一管理員的密碼沒有重設功能。
接著會自動開啟瀏覽器（通常是 http://127.0.0.1:5180）。之後啟動不會再詢問。

**停止**：按 Ctrl+C、直接關閉視窗，或執行 `NexusWatch stop`。只有程式執行時才會進行監控。
重複啟動只會開啟已在執行中的畫面。

| 指令或參數 | 說明 |
|---|---|
| `start`（預設）、`stop`、`status` | 控制執行中的實例。`status` 執行中回傳 0，未執行回傳 3 |
| `--port 6000` | 網頁連接埠。預設 5180，被占用時自動往後找可用的埠 |
| `--data-dir <資料夾>` | 資料存放位置（或設定環境變數 `NEXUSWATCH_HOME`） |
| `--no-browser` | 不自動開啟瀏覽器 |
| `--help` | 說明。訊息語言依系統設定，可用 `NEXUSWATCH_LANG=en` 或 `zh_TW` 指定 |

無人值守的第一次啟動，請設定 `NEXUSWATCH_ADMIN_EMAIL` 與 `NEXUSWATCH_ADMIN_PASSWORD`。

### 資料、備份與升級

| 系統 | 預設資料位置 |
|---|---|
| Windows | `%LOCALAPPDATA%\NexusWatch\Standalone` |
| Linux | `~/.local/share/NexusWatch/Standalone` |
| macOS | `~/Library/Application Support/NexusWatch/Standalone` |

裡面有資料庫（`db`）、加密金鑰（`keys`）、記錄（`logs`）、`settings.json`（含內附資料庫的密碼），
以及解開的程式檔（`app`，約 200 MB，需要時會自動重建）。繁體中文 Windows 上的中文資料夾路徑已測試通過。

- **備份：** 先停止程式，再複製整個資料夾。Windows 上的金鑰綁定該電腦，把資料夾搬到另一台電腦後，
  已儲存的 SNMP、虛擬化平台與通知通道密鑰會無法解開。
- **升級：** 先備份，再執行新版程式；它會沿用原有資料並更新資料庫結構。要退回舊版必須使用備份還原。
  日後若更換 PostgreSQL 主要版本需要資料轉換，目前尚未提供。
- **移除：** 停止程式後，刪除程式檔與資料夾即可。

### 進階設定：`server.env`

預設只有本機可以連線。要調整伺服器設定時，在資料夾中建立 `server.env`（資料夾還不存在就先建立），
每行寫一個 `KEY=VALUE`，然後重新啟動。已經設定的環境變數優先於這個檔案。

讓其他電腦（例如遠端 Agent）連入，必須使用對方信任的 HTTPS 憑證：

```ini
ASPNETCORE_URLS=https://0.0.0.0:8443
ASPNETCORE_Kestrel__Certificates__Default__Path=C:\certs\nexuswatch.pfx
ASPNETCORE_Kestrel__Certificates__Default__Password=你的憑證密碼
```

改用網路位址的 HTTP 時，系統不會自動放行：伺服器會拒絕經由 HTTP 的 API 呼叫。防火牆的連接埠需要自行開放。

不用內附資料庫、改接自己的 PostgreSQL（第一次啟動仍會詢問管理員；若該資料庫已有帳號則不會套用）：

```ini
ConnectionStrings__Database=Host=db.internal;Database=nexuswatch;Username=nexuswatch;Password=...;SSL Mode=VerifyFull
```

`server.env` 可能含有密鑰，請和資料夾中的其他檔案一樣妥善保護。SMTP 等其他設定見 `.env.example`。

### 疑難排解

- 記錄在 `logs/server.log`（上一次執行：`server.log.previous`）與 `logs/postgres.log`。
- 第一次啟動的記錄中會有**一筆**錯誤 `An error occurred using the connection to database 'nexuswatch'`。
  這是資料庫建立前的檢查；只要程式接著正常啟動，就不影響使用。
- Windows 上「建立資料庫失敗」並提到缺少程式庫時，請安裝
  [Microsoft Visual C++ 可轉散發套件 (x64)](https://aka.ms/vs/17/release/vc_redist.x64.exe)。
- Windows 會保留某些連接埠範圍（常見於啟用 Hyper-V 或 Docker 時）。在 `server.env` 指定到這些埠時，即使沒有程式使用，
  也會出現「存取權限不足」（錯誤 10013）。用 `netsh interface ipv4 show excludedportrange protocol=tcp` 查看後改用其他埠。
  預設連接埠不可用時，程式會自動改用下一個。
- 程式被強制結束或電腦斷電後，直接重新啟動（或執行 `stop`）即可，它會清理遺留的行程。

單機版適合單一電腦的試用或小型使用，不會安裝成系統服務，也不會開機自動啟動。正式環境部署請看
[部署指南](docs/DEPLOYMENT_GUIDE.md)。

套件內含 PostgreSQL（[PostgreSQL License](https://www.postgresql.org/about/licence/)），二進位檔來自
[embedded-postgres-binaries](https://github.com/zonkyio/embedded-postgres-binaries)（Apache License 2.0）。

## 用 Docker Compose 執行（試用）

需求：Docker。

```powershell
Copy-Item .env.example .env      # 填入 POSTGRES_PASSWORD、NEXUSWATCH_ADMIN_EMAIL、NEXUSWATCH_ADMIN_PASSWORD
docker compose --profile app up -d --build --wait
```

開啟 http://localhost:5180 。此設定只綁定 loopback 且使用 HTTP，**不可用於正式環境**。
若 5180 或 55432 已被使用，請在 `.env` 修改。

## 首次管理員

沒有預設帳號密碼。當資料庫**沒有任何使用者**時，伺服器用 `Bootstrap:AdminEmail`／`Bootstrap:AdminPassword`
（Docker Compose 由 `.env` 帶入）建立第一個管理員；或執行：

```powershell
dotnet NexusWatch.Server.dll create-admin admin@corp.example   # 會提示輸入密碼
```

密碼至少 12 字元，含大小寫與數字。首次登入後請清除設定中的 bootstrap 密碼。

## 加入 Agent

單機版沒有內含 Agent。要收集某台電腦的資料（包含執行伺服器的這台），需要另外加入。監控本機的逐步操作見
[使用步驟](#使用步驟從啟動到看到本機資料)；正式安裝的流程：

1. 在介面開啟 **Agent 管理 → 註冊 Agent**，複製一次性權杖（只顯示一次）。
2. 建置套件：`powershell -File scripts\publish.ps1`
3. 依 [Windows Agent 指南](docs/WINDOWS_AGENT_GUIDE.md) 或 [Linux Agent 指南](docs/LINUX_AGENT_GUIDE.md) 安裝。

## 文件

[部署](docs/DEPLOYMENT_GUIDE.md) · [Windows Agent](docs/WINDOWS_AGENT_GUIDE.md) · [Linux Agent](docs/LINUX_AGENT_GUIDE.md) ·
[安全](docs/SECURITY.md) · [已知限制](docs/KNOWN_LIMITATIONS.md)
