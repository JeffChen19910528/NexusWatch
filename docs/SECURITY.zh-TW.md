# 安全設計

[English](SECURITY.md) | **繁體中文**

本版未經第三方安全稽核或滲透測試。2026-12-05 做過一次內部弱掃與滲透測試，見[測試報告](TEST_REPORT.zh-TW.md)。

## 使用者

- ASP.NET Core Identity（PBKDF2 雜湊）；密碼 ≥12 字元含大小寫與數字；連續 5 次失敗鎖定 15 分鐘。
- 無預設帳密。登入失敗訊息一致，避免帳號列舉。
- Cookie：HttpOnly、SameSite=Strict、正式環境 Secure、8 小時滑動到期。角色或停用變更最多 1 分鐘內使既有工作階段失效。
- RBAC 以權限 claim 授權（`Permissions` / `RolePermissions`）。最後一位有效管理員不可停用或降級。
- **不支援** MFA、LDAP/AD、SSO。

## Web 防護

- CSRF：所有以 cookie 驗證的非 GET API 需要 antiforgery token。
- CORS 預設不開放任何其他來源（`Security:AllowedOrigins`）。
- 標頭：CSP（script 僅同源；style 因 UI 元件庫需要 `unsafe-inline`）、`X-Frame-Options: DENY`、`nosniff`、`no-referrer`；API 回應 `no-store`。
- 速率限制：登入、註冊、每個 Agent 憑證、每個 IP。多個 Agent 可能共用一個 NAT 位址，因此 Agent 呼叫有獨立的每 IP 額度
  （`RateLimits:AgentPerIpPerMinute`，預設 30000）；其他請求用 `RateLimits:PerIpPerMinute`（預設 3000）。
- 即時推播 Hub 只接受同源或 `Security:AllowedOrigins` 列出的來源。帳號被修改、改密碼或登出時，該使用者既有連線會被切斷。
  反向代理必須保留原始 `Host` 標頭。
- 每個 Agent 在原始資料保留期內最多 `Agents:MaxSeriesPerAgent`（預設 10000）個指標序列，且新序列的第一筆樣本不得早於
  一天前。超出的樣本會被拒絕並寫入記錄。
- 請求本文中的 NUL 字元會移除、查詢字串中的會拒絕；Agent 資料中無法使用的項目會丟棄。
- 輸入驗證用 FluentValidation；資料庫存取為 EF Core 與參數化 SQL；搜尋字串中的萬用字元會跳脫。
- HTTPS：`Security:RequireHttps`（非 Development 預設 true）。HTTP 的 API 請求直接**拒絕**而非轉址，並啟用 HSTS。
  試用用途的 Docker Compose 刻意關閉且只綁定 127.0.0.1。

## Agent

- 註冊需管理員產生的 token：隨機 256 位元、一次性（含併發）、最長 7 天、只存雜湊。單機版內建的 Agent 透過伺服器的本機指令
  取得效期 1 小時的 token；這個指令和 `create-admin` 一樣，需要伺服器的設定與資料庫存取權。
- 每個 Agent 有獨立 256 位元 secret，伺服器只存 SHA-256（高熵隨機值，不需慢速雜湊）。
- 兩階段輪替：新 secret 第一次被使用後才撤銷舊的，回應遺失不會造成 Agent 失聯。撤銷立即生效。
- 憑證儲存：Windows 用 DPAPI（執行帳號範圍）；Linux 用專屬帳號與 `0600` 檔案權限（**未加密**，root 可讀）。
- Agent 預設拒絕對非 loopback 伺服器使用 HTTP，不跟隨轉址。token 檔註冊後刪除。
- 伺服器不接受 Agent 提交 `device.up`、`probe.*`、`snmp.*`。Agent 仍可回報自身裝置的任意其他數值：
  被入侵的主機可以偽造**自己的**指標。

### 用戶端憑證（選用的第二因子）

伺服器設 `Security:AllowAgentCertificates=true`（Kestrel 直接終止 TLS），Agent 設 `Agent:ClientCertificatePath`
（PFX；密碼用環境變數 `Agent__ClientCertificatePassword` 提供）。註冊時伺服器記錄 SHA-256 指紋，之後必須同時出示。
信任來自指紋釘選，不驗證憑證鏈。換憑證時在 Agent Policy 清除綁定並重新註冊。
此功能以處理器層級測試驗證，**尚未以真實 mTLS 交握驗收**；經反向代理或 IIS 終止 TLS 時需另行設定，本版未支援以標頭轉送憑證。

## 第三方憑證與秘密

- SNMP 密碼 / community、vSphere 密碼、webhook 簽章密鑰以 ASP.NET Data Protection 加密儲存，API 永不回傳。
  變更目標位址時必須重新輸入，避免把已存密碼送到別的主機。
- 金鑰目錄 `DataProtection:KeyDirectory` **必須備份並限制存取**；遺失就無法解密已存秘密。
  Windows 以機器層級 DPAPI 保護金鑰（同機其他程序理論上可解密，仍需檔案權限）。
  **Linux / 容器上金鑰檔未加密**，只靠檔案權限（啟動時會有警告）。
- SMTP 密碼與資料庫連線字串由環境變數或受保護的設定提供；`.env` 已列入 `.gitignore`。
- 事件訊息、診斷與稽核細節套用樣式遮罩（`password=`、`token`、URL 內帳密等）。遮罩是樣式比對，**無法保證**抓到所有秘密。
  Windows 事件日誌與 journal 內容可能含敏感資訊，不需要時設 `Agent:CollectEvents=false`。
- 程序清單只收名稱與用量，不收命令列參數。IIS 只讀身分類型與帳號名稱，不讀密碼。

## 唯讀原則

沒有任何遠端執行、修復、重啟服務、改防火牆或改 VM 的功能。vSphere 只呼叫查詢與登入登出（有測試）；
SNMP 只用 GET / GETBULK。

## 探測的濫用面

探測目標必須是單一主機（拒絕 CIDR、範圍、清單），只有管理員可建立，並封鎖 link-local（含雲端 metadata）與多播位址。
內網位址是合法監控目標，因此**管理員可讓伺服器連到任何內網單一端點**；請以伺服器的網路 ACL 限制範圍。
Webhook 同樣套用封鎖清單且不跟隨轉址。

## 稽核

登入（含失敗）、使用者、裝置、群組、Agent、規則、通知通道、告警操作、探測、SNMP、hypervisor、拓撲、設定變更會寫入 `AuditLogs`。
稽核表沒有防竄改機制，具資料庫權限者可修改。

## 上線檢查清單

1. 以有效憑證啟用 HTTPS，保持 `Security:RequireHttps=true`，設定 `AllowedHosts`。
2. 資料庫使用專用帳號、TLS、限制來源；定期備份。
3. 保護並備份金鑰目錄。
4. 首次登入後移除 bootstrap 密碼。
5. 反向代理後方才開 `Security:TrustForwardedHeaders`，並列出 `KnownProxies`（否則稽核 IP 與速率限制會是代理的 IP）。
6. 限制伺服器的對外連線範圍。
