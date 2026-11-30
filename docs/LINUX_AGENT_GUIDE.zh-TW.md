# Linux Agent

[English](LINUX_AGENT_GUIDE.md) | **繁體中文**

> **驗證狀態**（Ubuntu 24.04，x64）：
> - collector：WSL2 實機資料比對，另在 Linux 容器內以非 root 執行測試。
> - systemd：以 **user service**（`Type=notify`）在 WSL2 實際執行並通過。
> - `install-agent.sh`：在拋棄式容器中完整執行（`systemctl` 以替身取代），帳號、檔案權限、啟動執行檔、解除安裝均確認。
> - **系統層級 systemd 服務（含 unit 內的 hardening 設定）尚未實際啟動過**，unit 僅通過 `systemd-analyze verify` 語法檢查。其他發行版與 ARM 未以此安裝方式測試。

[單機版](../README.zh-TW.md#一鍵啟用單機版)已內含監控本機的這個 Agent。本指南適用於其他電腦，或要把 Agent 安裝成 systemd 服務時。

## 安裝

需求：systemd、x64（套件自帶 .NET runtime；需要發行版的 `libicu`）。

```bash
# 將 publish/agent-linux 複製到目標主機後
chmod +x install-agent.sh
sudo ./install-agent.sh --server https://monitor.corp.example --source "$PWD" --watch nginx.service --watch sshd.service
# 依提示輸入 enrollment token（或用 NEXUSWATCH_TOKEN 環境變數；不要放在命令列參數）
```

安裝內容：`/opt/nexuswatch-agent`（root 擁有）、`/etc/nexuswatch-agent/appsettings.json`（640）、
`/var/lib/nexuswatch-agent`（700，身分與緩衝）、系統帳號 `nexuswatch-agent`（不可登入）、`nexuswatch-agent.service`。

解除安裝：`sudo ./uninstall-agent.sh [--remove-data]`，並在 UI 撤銷。

## 收集內容與權限

服務**不需要 root**。

| 資料 | 來源 | 備註 |
|---|---|---|
| CPU、記憶體、Swap、開機時間、行程/執行緒數 | `/proc` | CPU 頻率不可得時標示 Unsupported |
| 檔案系統容量 | `/proc/mounts` + statvfs | 僅實體 / 網路檔案系統；根目錄為 overlay 時也收 |
| 磁碟吞吐、IOPS、延遲 | `/proc/diskstats` | 無法對應區塊裝置的掛載標示 Unsupported |
| 實體磁碟清單 | `/sys/block` | **不收 SMART 健康**（需要特權存取裝置） |
| 網路 | `/sys/class/net` | 排除 `lo` 與 `veth*` |
| 行程 | .NET Process API | 少數行程 CPU 時間可能無權讀取 |
| systemd 服務 | `systemctl list-units`（固定參數、不經 shell） | 無 systemd 時 Unsupported |
| 錯誤事件 | `journalctl --priority=err` | 帳號需在 `systemd-journal` 群組，否則標示 PermissionDenied |

unit 內含 `NoNewPrivileges`、`ProtectSystem=strict`、空的 capability set、`MemoryMax=256M`、`CPUQuota=20%`。

## 設定

`/etc/nexuswatch-agent/appsettings.json`，鍵與 Windows Agent 相同（無 Iis / HyperV）。修改後 `sudo systemctl restart nexuswatch-agent`。
憑證檔 `identity.dat` 以 `0600` 保護但**未加密**。

## 安裝後檢查

1. `systemctl status nexuswatch-agent` 為 active (running)；`ps -o user= -C NexusWatch.Agen` 為 `nexuswatch-agent`。
2. UI 為 Online，檢查所有 collector（特別是 hardening 之下的 disk、network、services、events）。
3. 比對 `free -b`、`df -B1`、`systemctl list-units --type=service`。
4. 重開機後自動啟動。
5. 停止一個被監看的**測試**服務，確認告警與恢復。
6. 斷網後恢復，確認缺口補齊。

## 疑難排解

`journalctl -u nexuswatch-agent`。若 hardening 與特定環境衝突，用 `systemctl edit` 覆寫個別項目並記錄原因。
WSL 注意：沒有任何終端連線時 WSL 會關閉整個 distro，服務會跟著停止，不適合當作正式監控主機。
