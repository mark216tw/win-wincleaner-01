# WinCleaner

Windows 11 本地智慧型磁碟清理與空間分析工具（.NET 10 / WPF）。

完全離線運作、不連網、不收集也不上傳任何檔案資訊，並以 [MIT License](LICENSE) 授權。

> 目前版本：**v1.7.0**

## 功能特色

- **磁碟總覽**
  - 顯示各固定磁碟機已用／剩餘容量、百分比與媒體類型（NVMe SSD / SSD / HDD）。
  - 使用率達 85% / 95% 自動切換警示色與危險色。
  - 顯示「累計已釋放空間」、「最近掃描摘要」卡片與「7 天隔離區到期提醒」橫幅。
- **系統垃圾清理**
  - 掃描使用者／系統暫存檔、資源回收筒、縮圖快取、Windows 更新快取與錯誤報告／崩潰傾印檔。
  - 支援按需 UAC 提權（或於設定中啟用「預設以系統管理員身分啟動」）。
- **瀏覽器快取清理**
  - 支援 Microsoft Edge、Google Chrome、Mozilla Firefox、Brave 快取清理。
  - 嚴格保留書籤、已儲存密碼、Cookie 與登入狀態。
  - 偵測到瀏覽器執行中時不強制關閉程序，自動跳過鎖定檔並提供提示與重試按鈕。
- **開發者快取清理**
  - 掃描 NuGet、npm、pip、Yarn、Cargo 等本機套件快取，以目錄為單位彙整顯示檔案數與總大小。
  - 偵測大型 Docker WSL 磁碟檔並提供提醒。
  - 針對 `pnpm store`（硬連結共用結構）僅提示執行 `pnpm store prune`，不列入直接刪除清單。
- **智慧分析與建議**
  - 純本地啟發式規則與三級風險分級（`安全可刪` / `建議確認` / `謹慎保留`）。
  - 涵蓋殘留暫存檔、舊安裝檔、大檔案、久未存取檔案、空資料夾與三階段重複檔案偵測。
- **自訂掃描與白名單**
  - 自由新增、啟用／停用與移除掃描規則（目標資料夾、副檔名、最小 MB、未存取天數、是否遞迴）。
  - 所有清單與區塊圖皆支援一鍵加入白名單；內建關鍵系統目錄硬保護。
- **磁碟空間視覺化**
  - 互動式 Squarified Treemap 區塊圖搭配佔用排行清單與可拖拉分隔線。
  - 支援點擊麵包屑返回、雙擊鑽取、開啟檔案總管位置、加入白名單與直接刪除。
  - 管理員權限下分析 NTFS 磁碟機根目錄時，優先啟用唯讀 `$MFT` 直讀引擎加速。
- **安全刪除與隔離區**
  - 預設透過 COM `IFileOperation` 移至資源回收筒（STA 執行緒批次處理，支援長路徑）。
  - 支援同磁碟機隱藏隔離區（`X:\.WinCleanerQuarantine\`，可還原、預設 7 天到期提醒）。
  - 永久刪除一律跳出二次確認對話框。
- **個人化外觀與快捷鍵**
  - 跟隨系統／淺色／深色顯示模式，搭配 10 款獨立主題顏色（均支援淺／深色）。
  - 支援 `F5`（重新整理／掃描）、`Ctrl+F`（聚焦搜尋）、`Alt+Left`（空間分析回上一層）。

## 系統需求

- **作業系統**：Windows 11（build 22000 以上）
- **架構**：`x64` 或 `arm64`
- **執行環境**：.NET 10 Desktop Runtime（Release 提供之 zip 為**非 Self-Contained 框架相依版**，不提供安裝程式，解壓縮即可執行）

## 下載與使用

請至 GitHub Releases 下載對應架構的壓縮檔：

- `WinCleaner-v1.7.0-win-x64-framework-dependent.zip`
- `WinCleaner-v1.7.0-win-arm64-framework-dependent.zip`

解壓縮至任意資料夾後執行 `WinCleaner.exe` 即可。完整操作方式請參閱 [使用指南](docs/USER_GUIDE.md)。

## 專案文件

| 文件 | 說明 |
| --- | --- |
| [使用指南](docs/USER_GUIDE.md) | 啟動方式、各頁面操作、快捷鍵、隔離區與 FAQ |
| [系統架構與技術文件](docs/ARCHITECTURE.md) | 技術堆疊、分層架構、效能設計、NTFS `$MFT` 與建置測試流程 |
| [系統設計文件](docs/DESIGN.md) | 資料模型、儲存 Schema、安全刪除與白名單設計、主題系統與限制 |
| [功能規劃與架構規格書](docs/SPEC.md) | 原始 MVP 規劃草稿與需求基線 |
| [開發紀錄](docs/DEV_LOG.md) | 各版本開發歷程、問題與解法 |
| [變更日誌](CHANGELOG.md) | 版本異動摘要 |
| [發行說明](RELEASE_NOTES.md) | 給使用者看的 v1.7.0 發行重點 |
| [MIT License](LICENSE) | 專案授權條款 |

## 從原始碼建置與測試

需求：.NET 10 SDK

```powershell
# 還原、建置與執行測試
dotnet restore WinCleaner.sln
dotnet build WinCleaner.sln
dotnet test tests/WinCleaner.Tests/WinCleaner.Tests.csproj

# 發佈非 Self-Contained（框架相依）版本
dotnet publish src/WinCleaner/WinCleaner.csproj -c Release -r win-x64 --self-contained false -p:PlatformTarget=x64 -o artifacts/win-x64
dotnet publish src/WinCleaner/WinCleaner.csproj -c Release -r win-arm64 --self-contained false -p:PlatformTarget=arm64 -o artifacts/win-arm64
```

## 隱私與安全說明

- WinCleaner 完全於本機離線運作，不連網、不收集遙測資料、不上傳任何檔案資訊。
- 所有設定、規則、白名單與清理紀錄僅儲存於本機 `%AppData%\WinCleaner\`。
- 日誌檔採跨日輪替（單檔上限 10 MB，保留 14 天）。

## 授權條款

本專案採用 [MIT License](LICENSE) 授權。
