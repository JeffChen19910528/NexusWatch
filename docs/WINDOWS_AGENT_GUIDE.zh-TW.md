# Windows Agent

[English](WINDOWS_AGENT_GUIDE.md) | **繁體中文**

> **驗證狀態：** collector 已在 Windows 11（非管理員、主控台模式）以真實資料驗證。
> **Windows Service 安裝腳本尚未實際執行過**（尚未在具管理員權限的環境測試），僅通過語法檢查與「非管理員時拒絕執行」。
> 請先在測試用 Windows Server 完成下方的「安裝後檢查」。

[單機版](../README.zh-TW.md#一鍵啟用單機版)已內含監控本機的這個 Agent。本指南適用於其他電腦，或要把 Agent 安裝成 Windows 服務時。

## 安裝

1. UI → Agent Management → Enroll an agent，複製 token。
2. 將 `publish\agent-windows` 複製到目標主機。
3. 以**系統管理員** PowerShell 執行（安裝需要管理員；服務本身不是）：

```powershell
.\Install-NexusWatchAgent.ps1 -ServerUrl https://monitor.corp.example -SourcePath . `
  -WatchedServices W3SVC,MSSQLSERVER `
  -IisConfigurationAccess -IisLogPath C:\inetpub\logs\LogFiles    # 僅 IIS 主機需要
```

腳本會：複製到 `C:\Program Files\NexusWatch\Agent`、建立服務 `NexusWatchAgent`（帳號 `NT SERVICE\NexusWatchAgent`、延遲自動啟動、失敗自動重啟）、
加入 *Performance Monitor Users* 與 *Event Log Readers*、鎖定 `%ProgramData%\NexusWatch\Agent` 權限、提示輸入 token。

解除安裝：`.\Uninstall-NexusWatchAgent.ps1 [-RemoveData]`，並在 UI 撤銷該 Agent。

## 權限與各項資料

| 資料 | 非管理員 | 備註 |
|---|---|---|
| CPU、記憶體、Page file、行程/執行緒數、開機時間 | 可（已驗證） | |
| 磁碟容量、吞吐、IOPS、延遲 | 可（已驗證） | 該週期沒有 I/O 時不回報延遲 |
| 實體磁碟健康 | 測試主機可讀 | 為 Windows Storage 子系統回報值，非原始 SMART；被拒時標示 PermissionDenied |
| 網路介面與計數器 | 可（已驗證） | NDIS filter 虛擬層會排除 |
| 服務清單與狀態 | 可（已驗證） | Windows 無 Failed 狀態：停止且結束碼非 0/1077 視為 Failed |
| 事件日誌 System/Application 的 Error、Critical | 可（已驗證） | Security 日誌不收集 |
| 行程 CPU | 部分 | 其他使用者的行程常無權讀取，會列出數量 |
| IIS App Pool 狀態、worker 數、記憶體 | 可（已驗證，經 `APP_POOL_WAS` 計數器） | |
| IIS 站台清單、繫結、站台狀態、Pool 身分 | **需讀取 IIS 設定** | 見下節 |
| IIS App Pool CPU | 需能開啟 w3wp 行程 | 否則 PermissionDenied |
| IIS 日誌分析 | 需日誌資料夾讀取權 | |
| Hyper-V | 需 *Hyper-V Administrators* | 非 Hyper-V 主機回報 Unsupported（已驗證） |

## 視窗模式（未安裝服務）出現權限不足

上表是服務帳號的情況。直接在 PowerShell 執行 Agent 時，權限等同該視窗；未提升權限的視窗讀不到 IIS 設定。
處理步驟（以系統管理員身分執行，或改裝成服務）見 [README 的「權限不足怎麼處理」](../README.zh-TW.md#權限不足怎麼處理)。
`-IisConfigurationAccess`、`-IisLogPath` 是**安裝腳本**的參數，對視窗模式無效。

## IIS 監控的權限取捨

`-IisConfigurationAccess` 授予服務帳號讀取 `%windir%\System32\inetsrv\config`。其中的密碼仍是加密的，Agent 也不讀取該欄位。

**未確定事項：** 站台與 Pool 的**執行時狀態**經由 `Microsoft.Web.Administration` 取得時，IIS 常要求管理員權限。
Pool 狀態有計數器後備；站台狀態沒有。若驗收發現虛擬帳號仍讀不到 `iis.site.up`，可選擇：

1. 以 HTTP 探測監控網站可用性（建議，不需任何額外權限，也比「Started」更能反映實際狀況）；或
2. 經資安核准後讓服務以較高權限帳號執行。這違反最小權限原則，需明確記錄與核准。

Agent 絕不呼叫 Start / Stop / Recycle，也不寫入設定。

## IIS 日誌

需要 W3C 格式且欄位含 `sc-status`（回應時間另需 `time-taken`）。首次啟動只記錄目前檔尾，不匯入歷史；之後只計算新增的完整行。
IIS 緩衝寫入日誌，數字可能延遲約一分鐘。站台以資料夾名稱 `W3SVC{id}` 表示。

## 設定檔

`%ProgramData%\NexusWatch\Agent\appsettings.json`（修改後重啟服務）：

| `Agent:` 鍵 | 預設 | 說明 |
|---|---|---|
| ServerUrl | | 必須 https（loopback 除外） |
| CollectionIntervalSeconds | 30 | UI 的 Agent Policy 可覆蓋（5–3600） |
| BufferMaxBatches / BufferMaxMegabytes | 2880 / 100 | 離線緩衝上限 |
| CollectorTimeoutSeconds | 30 | |
| WatchedServices | [] | 與 UI 勾選的服務聯集 |
| CollectProcesses / CollectEvents | true | |
| Iis:Enabled / Iis:LogDirectories | true / [] | |
| HyperVEnabled | true | |
| ClientCertificatePath | | 見 [SECURITY](SECURITY.zh-TW.md) |

識別資料以 DPAPI 綁定服務帳號；**換服務帳號後必須重新註冊**。

## 安裝後檢查

1. `Get-Service NexusWatchAgent` 為 Running；`(Get-CimInstance Win32_Service -Filter "Name='NexusWatchAgent'").StartName` 為虛擬帳號。
2. UI 顯示 Online；逐一檢查 collector 狀態與診斷。
3. 重開機後服務自動啟動（確認 DPAPI 身分可讀回、不需重新註冊）。
4. 比對工作管理員 / `Get-Volume` 的 CPU、記憶體、磁碟。
5. IIS：停止一個**測試**集區與網站，確認告警觸發，啟動後解除。
6. 斷網數分鐘後恢復，確認缺口補齊、`dropped` 為 0。

## 疑難排解

事件檢視器 → Windows 記錄 → 應用程式。`Registration failed`：token 過期或已用過。`The server rejected this agent's credential`：Agent 已被撤銷。
