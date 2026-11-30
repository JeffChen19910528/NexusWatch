# 部署指南

[English](DEPLOYMENT_GUIDE.md) | **繁體中文**

> 驗證範圍：Docker Compose 部署已實際執行並通過端到端測試。**IIS 與 Linux systemd 的伺服器部署步驟尚未實際執行**，請先在測試機驗收。
> 伺服器只能部署**一個實例**。

## 需求

- PostgreSQL 15 以上（以 17 驗證）。
- 伺服器：ASP.NET Core Runtime 10。ICMP 探測在 Linux 需要 `ping`（`iputils-ping`）。
- 建置機：.NET SDK 10 以上、Node.js 22。

## 建置套件

```powershell
powershell -File scripts\publish.ps1
```

產出 `publish\server`（含 Web 介面）、`publish\agent-windows`、`publish\agent-linux`（後兩者自帶 runtime，含安裝腳本）。

## 單機版（一鍵啟用）

```powershell
dotnet run scripts/package.cs -- win-x64      # 或 linux-x64、linux-arm64、osx-arm64、osx-x64、all
```

單一執行檔內含伺服器、Web 介面、.NET Runtime、PostgreSQL，以及監控本機的 Agent（macOS 除外）。目標電腦不需安裝上述任何一項。
使用方式、資料位置、備份、`server.env` 與各平台測試情況見 [README](../README.zh-TW.md#一鍵啟用單機版)。
適合單機試用或小型使用；它不是系統服務，登出或關閉程式後就停止監控。以下章節是正式環境部署。

## 資料庫初始化

```sql
CREATE ROLE nexuswatch LOGIN PASSWORD '<strong password>';
CREATE DATABASE nexuswatch OWNER nexuswatch;
```

伺服器啟動時自動建立 schema 與基礎資料（角色、權限、指標定義、預設告警規則、Dashboard 通知通道）。
手動控制請設 `Database__AutoMigrate=false` 並在升級時執行 `dotnet NexusWatch.Server.dll migrate`。

## 設定（環境變數，完整清單見 `.env.example`）

| 變數 | 說明 |
|---|---|
| `ConnectionStrings__Database` | 必填。正式環境建議 `SSL Mode=VerifyFull` |
| `DataProtection__KeyDirectory` | 必填建議；持久化、限制存取、納入備份 |
| `Bootstrap__AdminEmail` / `Bootstrap__AdminPassword` | 僅首次 |
| `AllowedHosts` | 伺服器的 DNS 名稱 |
| `Smtp__*` | Email 通知 |
| `Security__*` | HTTPS、代理、CORS、Agent 憑證（見 [SECURITY](SECURITY.zh-TW.md)） |

## Windows Server + IIS

1. 安裝 IIS 與 **ASP.NET Core 10 Hosting Bundle**。
2. 複製 `publish\server` 到例如 `C:\inetpub\nexuswatch`（已含 `web.config`）。
3. 建立應用程式集區：**No Managed Code**、**啟動模式 AlwaysRunning**、**Idle Time-out = 0**、停用定期回收，網站開啟 **Preload Enabled**。
   背景監控必須在沒人開網頁時持續執行，這幾項缺一不可。安裝 IIS 的 WebSocket Protocol 功能。
4. 以應用程式集區環境變數（`applicationHost.config` 的 `environmentVariables`）或系統層級受保護方式提供設定；不要把秘密寫進網站目錄的檔案。
5. 金鑰目錄放在網站目錄外，只授權 `IIS AppPool\<名稱>`。
6. 綁定 HTTPS 憑證；移除 HTTP 繫結或僅用於轉址。
7. 驗證 `https://<host>/health/ready` 回 `Healthy`。

不要啟用重疊回收造成兩個實例同時執行（設 `disallowOverlappingRotation=true`）。

## Linux Server (systemd)

```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin nexuswatch
sudo mkdir -p /opt/nexuswatch /etc/nexuswatch
sudo cp -r publish/server/. /opt/nexuswatch/
sudo cp deploy/linux/nexuswatch-server.service /etc/systemd/system/
# /etc/nexuswatch/server.env：連線字串、AllowedHosts、Kestrel 憑證或代理設定、bootstrap
sudo chown root:nexuswatch /etc/nexuswatch/server.env && sudo chmod 640 /etc/nexuswatch/server.env
sudo systemctl daemon-reload && sudo systemctl enable --now nexuswatch-server
```

TLS 可由 Kestrel 直接終止（`ASPNETCORE_URLS=https://…` 與憑證設定），或放在 nginx 後方：
需轉送 WebSocket，並設 `Security__TrustForwardedHeaders=true` 與 `Security__KnownProxies__0`。

## Docker Compose（試用）

見 README。容器版的探測是**從容器內發出**：`127.0.0.1` 指容器本身，連 Docker 主機請用 `host.docker.internal`。
compose 設定關閉 HTTPS 要求，只綁定 loopback。

## 備份、升級、回復

1. 備份：`pg_dump` 加上金鑰目錄與設定。
2. 升級：停止服務 → 備份 → 覆蓋程式 → 啟動（自動 migrate）→ 檢查 `/health/ready` 與 Agent 狀態。
3. 回復：還原資料庫備份與舊版程式。停機期間 Agent 會緩衝資料（預設最多 2880 批或 100 MB，超過丟最舊的並計數）。

## 健康檢查與記錄

- `/health/live`：給行程監控；`/health/ready`：資料庫與背景工作。
- 伺服器用 Serilog 輸出到主控台（IIS 下請另行設定檔案或事件日誌 sink）；Agent 寫入 Windows 事件日誌或 journal。
