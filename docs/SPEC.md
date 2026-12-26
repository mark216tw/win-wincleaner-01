# WinCleaner 功能規劃與架構規格書

> 版本：v0.1.0（規劃草稿）  
> 日期：2026-12-26

## 1. 產品定位

**WinCleaner** 是一款專為 Windows 11 設計的本地智慧型磁碟清理工具，協助使用者安全地掃描、分析並清理電腦中不再需要的檔案，針對可疑或高價值檔案提供「建議刪除」與風險分級，並支援自訂掃描位置與磁碟空間視覺化，讓硬碟空間維持整潔。

核心原則：
- **安全優先**：預設移至資源回收筒，並提供同磁碟機隔離區（支援還原）與永久刪除二次確認。
- **純本地運作**：不連網、不上傳任何檔案資訊，所有判斷皆以本地規則與雜湊比對完成。
- **透明可控**：每個項目清楚標示路徑、大小、最後存取時間、分類與風險等級，使用者可一鍵加入白名單。

---

## 2. 技術基線與規範

| 項目 | 規格 |
| --- | --- |
| 專案／組件名稱 | `WinCleaner`（命名空間：`Com.WinCleaner`） |
| 語言與執行環境 | C# / .NET 10（`net10.0-windows10.0.19041.0`） |
| 最低平台 | Windows 11（`TargetPlatformMinVersion` = `10.0.22000.0`），x64 |
| UI 框架 | **WPF**（理由：成熟穩定、免 MSIX 封裝負擔、UAC 提權與檔案系統整合直接可靠） |
| 架構模式 | MVVM（`CommunityToolkit.Mvvm`）+ DI（`Microsoft.Extensions.Hosting`） |
| 套件管理 | Central Package Management（`Directory.Packages.props`） |
| 編譯設定 | `Nullable=enable`、`TreatWarningsAsErrors=true`、file-scoped namespace |
| 設定儲存 | JSON（`%AppData%\WinCleaner\`） |
| 多語系 | WPF `.resx`（預設繁體中文 `zh-Hant`） |
| 日誌 | `Microsoft.Extensions.Logging`（寫入本機 log 檔，正式版不輸出主控台） |

---

## 3. 功能模組規劃

### 3.1 總覽與磁碟資訊（Overview）
- 列出本機所有固定磁碟機：代號、標籤、已用 / 可用 / 總容量、使用率百分比進度條。
- 辨識磁碟媒體類型（**SSD / HDD / NVMe / 未知**），透過 Windows Storage API / WMI（`MSFT_PhysicalDisk`）讀取。
- 提供「快速掃描」入口與上次掃描摘要卡片（可釋放空間、安全項目數、建議檢視數）。
- 隔離區到期提醒橫幅（若有超過 7 天尚未處理的隔離項目）。

### 3.2 系統暫存與垃圾清理（System Cleaner）
可個別勾選清理項目：
- 使用者暫存檔（`%TEMP%`、`%LocalAppData%\Temp`）
- 系統暫存檔（`C:\Windows\Temp`）*（需管理員權限）*
- 資源回收筒
- Windows 縮圖快取（`thumbcache_*.db`）
- Windows 更新下載快取（`C:\Windows\SoftwareDistribution\Download`）*（需管理員權限）*
- 系統日誌與崩潰傾印（`*.dmp`、`WER` 報告、`C:\Windows\Logs` 舊檔）*（部分需管理員權限）*

權限策略：
- 預設以一般使用者權限啟動；偵測到需要提權的項目時，介面標示「需要管理員權限」徽章，提供一鍵「以系統管理員身分重新啟動」（UAC `runas`）。

### 3.3 瀏覽器快取清理（Browser Cleaner）
支援瀏覽器：
- Microsoft Edge
- Google Chrome
- Mozilla Firefox
- Brave

清理範圍：
- 僅清理快取（Cache / Code Cache / GPUCache / Service Worker CacheStorage）與暫存檔。
- **嚴格保留**書籤、已儲存密碼、Cookie、登入狀態、瀏覽紀錄與擴充功能。

執行中偵測：
- 若偵測到瀏覽器處理程序正在執行，**不強制結束程式**；掃描/清理時自動跳過被鎖定檔案並於結果中列出跳過數與原因。
- 提供提示訊息與「我已關閉瀏覽器，重新試一次」按鈕。

### 3.4 智慧分析與建議刪除（Smart Analyzer）
純本地啟發式規則引擎，掃描結果依**三級風險分級**標示：

| 風險等級 | 說明 | 預設勾選 |
| --- | --- | --- |
| **安全可刪（Safe）** | 明確的暫存檔、空資料夾、無副作用快取 | 是 |
| **建議確認（Review）** | 重複檔案、下載資料夾舊安裝檔、久未存取大型檔 | 否 |
| **謹慎保留（Caution）** | 位於不明目錄或近期異動過的大檔案、系統相關副檔名 | 否 |

內建分析項目（門檻皆可在設定中調整）：
1. **大檔案分析**：預設篩選 `> 500 MB` 的檔案，依大小排序。
2. **重複檔案偵測**：三階段效能管線（`檔案大小分組` → `部分 Hash：前/中/後 64 KB` → `完整 SHA-256 / XXHash64 比對`），自動標記可保留的原始副本與建議刪除的重複檔（如名稱含 `(1)`、` - 複製` 或較新建立時間）。
3. **久未存取檔案**：預設超過 `90 天` 未存取且超過指定大小的檔案（自動排除 `C:\Windows`、`Program Files` 等系統目錄）。
4. **空資料夾**：由底層向上遞迴偵測空資料夾，排除受保護與唯讀系統目錄。
5. **舊安裝檔 / 殘留檔**：掃描下載目錄或自訂路徑中的舊 `.exe` / `.msi` / `.msix` / `.tmp` / `.bak` / `.old`。

### 3.5 自訂掃描位置（Custom Scan）
- 使用者可新增、編輯、啟用/停用、刪除多組自訂掃描規則：
  - 目標資料夾路徑（支援資料夾選擇器）
  - 是否包含子資料夾（遞迴）
  - 副檔名篩選（例如 `*.tmp;*.log;*.bak`，留空代表全部）
  - 最小檔案大小（MB）
  - 未存取/未修改超過天數（選填）
  - 歸類風險等級（預設 `Review`）

### 3.6 白名單與排除清單（Exclusions）
- 任何掃描結果清單（系統、瀏覽器、智慧分析、自訂、空間視覺化）皆支援右鍵／按鈕**「一鍵加入白名單」**（可選排除單一檔案或整個父資料夾）。
- 支援管理介面檢視、新增、移除排除規則：
  - 精確檔案路徑
  - 資料夾路徑（含子資料夾）
  - 萬用字元樣式（如 `*.keep`）
- 內建硬保護清單（不可覆蓋）：Windows 關鍵系統檔案與應用程式自身隔離區目錄。

### 3.7 磁碟空間視覺化（Disk Analyzer）
- 選擇任一磁碟機或指定資料夾進行目錄大小統計。
- 提供雙視圖切換：
  - **佔用排行清單**：資料夾/檔案依大小降冪排列，含比例長條圖、項目數、最後修改時間，支援雙擊鑽取（Drill-down）與麵包屑返回。
  - **樹狀區塊圖（Treemap）**：以 Squarified Treemap 呈現空間佔比，滑鼠懸停顯示路徑與大小，點擊可選取/鑽取。
- 支援操作：在檔案總管開啟位置、加入白名單、移至隔離區／資源回收筒。

### 3.8 刪除機制與隔離區（Deletion & Quarantine）
提供三種刪除策略（預設「移至資源回收筒」）：
1. **移至資源回收筒（預設）**：呼叫 Windows Shell `IFileOperation` / `SHFileOperation` 安全移入回收筒（保留原路徑還原能力）。
2. **移至隔離區（Quarantine）**：
   - 存放位置：**同磁碟機隱藏隔離資料夾**（例如 `X:\.WinCleanerQuarantine\`），避免跨磁碟搬移造成大量 I/O 與時間成本。
   - 每個磁碟區以 JSON 索引記錄原路徑、隔離時間、原始大小、檔案名稱與識別 ID（必要時處理同名衝突）。
   - 提供「隔離區管理」頁面：可勾選**還原至原路徑**、手動**永久清空**、或一鍵清理已到期項目。
   - **7 天到期提醒**：項目隔離滿 7 天後於總覽頁與隔離區頁顯示提醒徽章，**不未經同意自動刪除**。
3. **永久刪除**：直接自磁碟移除；執行前一律跳出二次確認對話框，明確顯示項目數與預計釋放容量。

錯誤處理：
- 單一檔案若遇鎖定（`IOException`）、權限不足（`UnauthorizedAccessException`）或檔案已不存在，記錄日誌並跳過，**不中斷整批作業**，完成後於摘要面板列出「成功 / 跳過 / 失敗」統計與明細。

---

## 4. 共通與基礎需求

- **應用程式圖示**：提供 `.ico` 套用至 `*.csproj`（`<ApplicationIcon>`）與視窗 `Icon`。
- **視窗狀態保存**：關閉時記錄 `Left`、`Top`、`Width`、`Height`、`WindowState`；啟動還原前檢查目前螢幕工作區（避免多螢幕拔除後視窗跑出螢幕外）。
- **單一實例**：透過 `Mutex` + Named Pipe 防止重複開啟，第二次啟動時將既有視窗喚回前景。
- **顯示模式與五款主題**（彼此獨立，透過 WPF `DynamicResource` 即時套用）：
  - 顯示模式：跟隨系統 / 淺色 / 深色（跟隨系統時監聽 Windows 主題變更事件）。
  - 配色主題：黃色護眼、經典藍、森林綠、暮色紫、中性灰（每款皆同時具備淺色與深色資源字典）。
- **無障礙與互動細節**：
  - 間距採用 4 的倍數、卡片圓角 `CornerRadius="8"`。
  - 空狀態、掃描中（含進度條、目前掃描路徑、取消按鈕）、錯誤狀態皆有獨立畫面。
  - 可點擊元素具 `AutomationProperties.Name`，圖示按鈕具 `ToolTipService.ToolTip`。
  - 設定頁含預設刪除策略、隔離區提醒天數、智慧分析門檻、白名單管理。
  - About 頁從組件屬性讀取 `Version` / `FileVersion`，說明本地離線與隱私政策。

---

## 5. 建議專案結構

```text
WinCleaner.sln
Directory.Build.props
Directory.Packages.props
src/
  WinCleaner/
    App.xaml / App.xaml.cs
    app.manifest                    # UAC / DPI / Windows 11 相容性宣告
    Assets/                         # WinCleaner.ico 等圖示資產
    Models/                         # ScanItem, DiskDriveInfo, CustomScanRule, QuarantineEntry, AppSettings...
    Services/
      Interfaces/
      Scanners/                     # System, Browser, SmartAnalyzer, CustomScan
      Deletion/                     # RecycleBin, Quarantine, PermanentDelete
      DiskAnalysis/                 # DriveInfo (SSD/HDD), DirectoryTreeScanner
      ExclusionService.cs
      SettingsService.cs
      ThemeService.cs
      SingleInstanceService.cs
      WindowStateService.cs
      ElevationService.cs
    ViewModels/                     # MainViewModel 及各分頁 ViewModel
    Views/                          # MainWindow, OverviewView, CleanerView, SmartAnalyzeView,
                                    # CustomScanView, DiskAnalyzerView, QuarantineView, SettingsView, AboutView
    Controls/                       # TreemapControl 等自訂控制項
    Helpers/                        # FormatHelper (bytes), Converters
    Strings/
      Resources.resx                # zh-Hant 預設文案
    Styles/
      BaseStyles.xaml
      Themes/                       # Light/Dark × 5 款主題資源字典
tests/
  WinCleaner.Tests/                 # xUnit：掃描規則、排除過濾、重複檔案管線、隔離區索引測試
```

---

## 6. 開發階段建議（Roadmap）

1. **Phase 1 — 骨架與基礎設施**
   - 建立 Solution、`Directory.Build.props`、`Directory.Packages.props`、DI/MVVM 啟動流程。
   - 實作 App 圖示、視窗狀態保存、單一實例、主導覽殼層、顯示模式與五款主題切換、`.resx` 資源機制。
2. **Phase 2 — 磁碟總覽與安全清理核心**
   - 磁碟機資訊與 SSD/HDD 偵測。
   - 白名單服務 + 系統暫存 / 瀏覽器快取掃描器 + 執行中偵測。
   - 三種刪除策略（回收筒 / 同磁碟機隔離區 + 7 天提醒 / 永久刪除）與按需 UAC 提權。
3. **Phase 3 — 智慧分析與自訂掃描**
   - 大檔案、重複檔案（三階段 Hash）、久未存取、空資料夾、舊安裝檔引擎。
   - 自訂掃描規則管理介面與一鍵加入白名單。
4. **Phase 4 — 磁碟空間視覺化與收尾**
   - 目錄佔用排行 + Treemap 視覺化互動元件。
   - Settings / About 頁、單元測試、例外與邊界條件打磨、`DEV_LOG.md` 與 `README.md` 補齊。

---

## 7. 非 MVP（未來可擴充）

- 清理歷史與空間釋放統計（SQLite + EF Core）
- 自訂掃描規則匯入 / 匯出（JSON）
- 系統匣常駐與排程自動掃描 / Windows 通知
- 開發者快取（NuGet、npm、pip、JetBrains 等）
- 啟動項管理與軟體解除安裝清單
- 多語系（英文等）
