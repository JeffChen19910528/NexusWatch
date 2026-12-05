# 已知限制

[English](KNOWN_LIMITATIONS.md) | **繁體中文**

## 尚未在真實環境驗收

| 項目 | 目前驗證程度 | 需要 |
|---|---|---|
| Windows Agent 以 Windows Service 執行 | 只有主控台模式；安裝腳本未執行 | 管理員權限的 Windows Server |
| Linux 系統層級 systemd 服務與 hardening | user service 通過；安裝腳本在容器中以替身 systemctl 執行 | root 權限的 Linux 主機 |
| IIS 站台清單、繫結、站台狀態、Pool 身分、Pool CPU（`Microsoft.Web.Administration` 路徑） | **僅以假資料單元測試**；實際主機上因權限不足走降級路徑 | 可授權的 IIS 伺服器 |
| IIS 日誌分析、HTTP 4xx/5xx 統計 | 以樣本日誌測試；實際日誌資料夾存取被拒 | 有日誌讀取權的 IIS 伺服器 |
| Hyper-V | 只有「未安裝角色」路徑是真實的；其餘為假資料 | Hyper-V 主機 |
| VMware vCenter / ESXi | VMware 官方 **vcsim 模擬器**＋假 SOAP 回應 | 真實 vCenter / ESXi |
| SNMP | 容器中的 **net-snmp**（v3 SHA256+AES、v2c） | 實體交換器、路由器、防火牆 |
| SQL Server 可用性 | 假的 TDS 監聽器 | 真實 SQL Server |
| Email 通知 | 假 SMTP（無 TLS、無驗證） | 真實郵件伺服器 |
| 伺服器部署在 IIS / Linux systemd | 只有文件與 unit 檔 | 對應主機 |
| 用戶端憑證 | 處理器層級測試 | 真實 mTLS 環境 |

## 功能限制

- **vSphere：** 不查詢 VM 網路吞吐（標示 Unsupported）。Guest 記憶體需要 VMware Tools，且是 vSphere quickStats 的估計值。多主機時主機數據為加總。
- **Hyper-V：** 不回報 guest 實際記憶體用量（只有指派量）、虛擬磁碟容量、VM 網路；主機使用率看 Agent 的系統指標。
- **SQL Server：** 只檢查 TDS pre-login，不驗證登入、資料庫或查詢健康。
- **SNMP：** 裝置健康只有可用性與 HOST-RESOURCES CPU（支援時）；不含廠商 MIB（溫度、電源等）。介面最多 512。
- **磁碟健康：** Windows 為 Storage 子系統摘要，不含原始 SMART；Linux 不收集。
- **IIS：** HTTP 狀態分布與回應時間只來自日誌。沒有按回應時間分佈的百分位彙總，只有各週期 P95 的最大值。
- **總覽網路吞吐**加總所有介面（含虛擬介面），虛擬化主機上可能重複計算。
- **Dashboard 自訂**僅能顯示/隱藏與排序，不能拖曳或調整大小。
- **容量預測**為線性外推，至少需要 3 天、48 個小時點；只以合成資料測試，尚無長期真實資料驗證。
- **可用率**只計算有觀測到的期間；監控中斷期間不列入。
- 監看中的序列若不再回報（例如磁碟被移除），既有告警會保持開啟直到手動解決或停用規則。
- Windows 沒有「執行中但無回應」的服務偵測。
- 沒有排程式維護視窗（只能設定裝置或告警抑制到某時間點）。
- 沒有 MFA、AD/LDAP、SSO；沒有多租戶；沒有任何自動修復功能（刻意）。
- TimescaleDB 未提供。Proxmox 只預留介面。
- 介面支援英文與繁體中文。**伺服器或受監控主機產生的文字不翻譯**：告警訊息、設備事件、收集器診斷、通知內容、
  稽核記錄，以及大部分欄位驗證錯誤訊息（驗證函式庫產生）。
- 切換語言會重新建立畫面，尚未送出的表單內容與目前分頁選擇會重置。

## 資料庫監控

- 狀態只代表**服務是否執行中**或**連接埠是否有回應**，不代表資料庫可以正常查詢。不收集受監控資料庫的大小、連線數、
  複寫或備份狀態（需要各引擎的帳密，本版未做）。只有 NexusWatch 自身的 PostgreSQL 顯示版本、大小、連線數。
- 自動偵測依服務名稱判斷。以容器執行、自訂服務名稱、或以一般行程啟動的資料庫（含 SQL Server LocalDB）不會被偵測，
  需另外新增 SQL Server 或 TCP 檢查。
- TCP 檢查只有指向 1433、1521、3306、5432、6379、27017 時才列為資料庫端點。
- 以**真實的資料庫引擎服務**做自動偵測尚未在實際主機驗證；偵測邏輯以自動化測試驗證。

## 單機版

- **macOS 兩個套件只完成打包，從未執行過。** Linux ARM64 只在模擬環境執行過。Linux x64 只在 Debian 12 與 .NET SDK 容器測試。
- Windows 版只在一台已安裝開發工具的 Windows 11 測試，**未在全新安裝的 Windows 驗證**。內附的 PostgreSQL 沒有附
  `vcruntime140.dll`；缺少時啟動器會依結束碼提示安裝 VC++ 可轉散發套件，這個提示路徑也未實際觸發過。
- 執行檔沒有數位簽章，macOS 版未公證，可能被 SmartScreen、Gatekeeper 或防毒軟體攔阻。
- 不會安裝成系統服務、不會開機自動啟動、沒有系統匣圖示或自訂圖示；主控台視窗需保持開啟。
- **內建 Agent：**
  - macOS 套件沒有內建 Agent（專案沒有 macOS Agent）。
  - 以和程式相同的權限執行。需要更高權限的資料（見 [Windows Agent 指南](WINDOWS_AGENT_GUIDE.zh-TW.md)）會顯示部分可用或缺少。
  - Linux 版只在沒有 systemd 的容器中測試過，服務與事件收集器顯示「不支援」；未在有 systemd 的 Linux 系統測試。
  - 以**主機名稱與平台**判斷這台電腦是否已有 Agent。若另一台同名、同平台的電腦也回報到此伺服器：它的 Agent 仍有效時，
    內建 Agent 不會啟動；它的 Agent 已撤銷時，內建 Agent 會接手它的設備與歷史資料。遇到這種情況請使用 `--no-agent`。
  - 身分只屬於一個資料庫。用 `server.env` 改接其他資料庫或重建資料庫後，請停止程式並刪除資料夾中的 `agent` 資料夾。
- 內附 PostgreSQL 二進位檔來自第三方重新封裝的 zonky `embedded-postgres-binaries`（Maven Central），版本與 SHA-256
  固定於 `scripts/package.cs`；安全更新需手動改版號與雜湊後重新打包。沒有 PostgreSQL 主要版本升級功能。
- 沒有內建自動更新、自動備份與管理員密碼重設。
- `settings.json` 以明文保存內附資料庫的密碼（資料庫只監聽本機；Linux/macOS 上檔案權限為 600，Windows 依使用者設定檔權限）。
- Windows 上停止時伺服器與 Agent 行程是直接結束（資料庫則是正常關閉）；伺服器狀態都在資料庫交易中。
- 中文等非英文路徑已測試。若路徑含系統字碼頁無法表示的字元（例如英文版 Windows 上的中文使用者名稱），**未驗證**，
  失敗時請用 `--data-dir` 指定英數路徑。
- 第一次啟動的 `server.log` 會有一筆資料庫連線錯誤（migration 建立資料庫前的探測），不影響使用。
- 以 `server.env` 開放給其他電腦連線時，只實測過本機位址上的自簽憑證 HTTPS，未做跨電腦連線。內建 Agent 優先使用本機的
  HTTP 位址；沒有時使用以 `localhost` 連線的 HTTPS 位址，憑證必須適用於該名稱。可在 `server.env` 用 `Agent__ServerUrl` 指定。

## 規模與可用性

- 負載測試最多 2000 個**模擬** Agent（30 秒間隔），產生器、伺服器與 PostgreSQL 在同一台電腦。**未做長時間（soak）測試**、
  未跨實體網路測試，無代理探測未做負載測試。
- 伺服器只能單一實例，無高可用。
- 容量報表每次請求都彙總整個區間：600 萬筆 rollup 時約 1 秒。
- 每個 Agent 的序列上限限制了被入侵主機灌入資料的速度，但不限制整個彙總保留期內的累計量；發現時請撤銷該 Agent。

## 其他

- Linux / 容器上的 Data Protection 金鑰檔未加密。
- 秘密遮罩以樣式比對，無法保證完整。
- ESLint 9 已被上游標示停止支援（目前相容性考量未升級）。
- UI 元件庫打包後約 1.26 MB（gzip 約 400 KB）。
