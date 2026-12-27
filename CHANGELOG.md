# CHANGELOG

所有重要變更均記錄於此文件。

## [1.9.1] - 2026-12-27
### Changed
- 空間視覺化中，Windows 與 Program Files（含 x86）本身及其內容僅供檢視，刪除按鈕停用。

### Fixed
- 永久刪除資料夾中途失敗時顯示為「略過」且未計入已釋放容量，改為回報「部分刪除」。

## [1.9.0] - 2026-12-27
### Added
- 掃描結果預設以「分類彙總」顯示，可整類勾選，並可展開單一分類的逐檔明細。
- 總覽「一鍵掃描」：依序掃描系統清理、瀏覽器快取與開發者快取，顯示可安全釋放的容量。
- 明細清單新增「最後存取」欄；偵測到瀏覽器執行中時提供「關閉瀏覽器後重新掃描」。
- 輸入框提示文字、空間視覺化空狀態、隔離區還原失敗原因。

### Changed
- 輸入框、下拉選單、核取方塊、表格、分頁籤、捲軸與右鍵選單改用主題樣式，深色模式下標題列一併變深。
- 空間視覺化刪除時顯示進度、更新上層資料夾大小，並列入清理紀錄。

### Fixed
- 螢幕閱讀器將左側選單讀成類別名稱。

## [1.8.1] - 2026-12-27
### Fixed
- 隔離區索引遭竄改時，可能刪除或移動隔離區以外的檔案。
- NTFS MFT 直讀在 `$MFT` 碎片化或檔名位於擴充記錄時少算；修改時間與壓縮／稀疏檔大小不準確。
- 由畫面按鈕以管理員身分重啟時，新程序可能因舊程序尚未結束而自行退出。

### Changed
- 新建的隔離資料夾僅限目前使用者、系統管理員與 SYSTEM 存取。

## [1.8.0] - 2026-12-27
### Removed
- 移除智慧分析的重複檔案偵測（三階段雜湊比對）。

## [1.7.8] - 2026-12-27
### Fixed
- 移至隔離區中途取消或當機時，已搬移的檔案未寫入索引而無法還原。
- 超過資源回收筒容量的檔案或資料夾會被靜默永久刪除。
- 整個資料夾刪除時，內部的白名單項目一併被刪除。
- 智慧分析的大型／久未存取檔案不會列入重複檔案。

### Changed
- 禁止刪除系統與使用者關鍵目錄本身。
- 「資源回收筒」項目預設不勾選，清空前需確認；`.tmp`／`.bak`／`.old` 改為「建議確認」且不勾選。
- 暫存資料夾僅列出建立與修改均超過 24 小時的檔案。
- 清理結果區分「釋放」與「移出」；累計釋放空間只計入實際釋放量。

## [1.7.0] - 2026-12-26
### Added
- 新增 `AtomicFileWriter` 共用原子 JSON 寫入工具（`.tmp` + `FlushAsync` + `File.Move(overwrite: true)`）與損毀檔案備份機制。
- 新增 `AtomicFileWriterTests`、`NtfsMftScannerTests`、`SettingsServiceTests` 單元測試，並開放 `NtfsMftScanner` 內部解析方法給測試專案驗證。
- 新增 `LICENSE`（MIT License）、[使用指南](docs/USER_GUIDE.md)、[系統架構與技術文件](docs/ARCHITECTURE.md) 與 [系統設計文件](docs/DESIGN.md)。

### Changed
- `SettingsService`、`ExclusionService`、`CustomScanRuleService`、`CleanupHistoryService` 與 `QuarantineService` 統一改用 `AtomicFileWriter`，並支援注入臨時目錄隔離測試。
- `ExclusionService` 新增 `SystemApps`、`%AppData%\WinCleaner`、磁碟機根目錄硬保護，以及 Regex 100ms 逾時防護。
- `QuarantineService` 遇到損毀 `index.json` 時改為先備份再重建，並自動過濾與記錄磁碟上已不存在的鬼影條目。
- `RecycleBinHelper` 的 COM `IFileOperation` 改於 STA 執行緒執行，並修正批次失敗退回前誤判部分成功路徑的問題。
- `FileLoggerProvider` 加入跨日輪替、單檔 10 MB 切分與 14 天保留自動清除。
- `DeveloperCacheScanner` 改以目錄為單位彙整顯示檔案數與總大小；`pnpm store` 改為僅提示執行 `pnpm store prune`。
- `CleanerViewModel` 的 `SearchText` 加入 180ms 防抖並統一選取操作作用於篩選後可見項。
- `App.xaml.cs` `OnExit` 改為同步等待設定儲存與 Host 停止（2 秒逾時），並補齊取消 UAC 後重新取得單一實例鎖定失敗的處理。

### Fixed
- 修正 `WinCleanerJsonContext` 未啟用 `AllowNamedFloatingPointLiterals`，導致初次儲存包含 `double.NaN` 的視窗座標設定失敗的問題。
- 修正 `FileLoggerProvider` 編譯警告 `CS8604`。

## [1.6.0] - 2026-12-26
### Added
- 掃描結果新增關鍵字搜尋、風險等級篩選、「僅安全項」、風險 Badge、右鍵選單、略過／失敗明細折疊區與複製報告。
- 磁碟空間分析新增磁碟快速按鈕、可點擊麵包屑、`GridSplitter` 分隔、雙擊鑽取、數值排序與直接刪除節點。
- 總覽頁新增「累計已釋放空間」與「最近掃描摘要」卡片、磁碟使用率 85% / 95% 警示色，以及「分析空間 ›」直達按鈕。
- 隔離區新增全選／清除選取、「一鍵清理已到期」與空狀態提示。
- 新增 `DeveloperCacheScanner`（NuGet / npm / pip / Yarn / pnpm / Cargo 與 Docker WSL 磁碟檔提醒）及 `CleanupHistoryService`。
- 新增全域快捷鍵：`F5`、`Ctrl+F`、`Alt+Left`。

### Changed
- 自訂掃描規則新增表單改為可折疊 `Expander`，`IsEnabled` 勾選變更自動存檔，並移除內嵌 `CleanerView` 重複標題與邊距。

## [1.5.0] - 2026-12-26
### Added
- 新增管理員模式專用的唯讀 NTFS `$MFT` 直讀分析器（`NtfsMftScanner`），加速整顆 NTFS 磁碟機根目錄空間分析；非管理員或非 NTFS 時自動退回 `FileSystemEnumerable<T>`。

## [1.4.0] - 2026-12-26
### Changed
- `SettingsService`、`CustomScanRuleService`、`ExclusionService`、`QuarantineService` 改用 `System.Text.Json` Source Generator（`WinCleanerJsonContext`）。
- `ExclusionService` 新增零配置 `IsExcludedNormalized(ReadOnlySpan<char>)`。
- `DirectoryAnalyzerService` 與掃描輔助工具改用 `FileSystemEnumerable<T>` 迭代走訪與受控平行掃描（上限 4），並加入 100ms 進度節流。
- `DuplicateFileDetector` 改用 `SHA256.HashData`、`stackalloc` 與零配置部分雜湊，搭配 `FileOptions.SequentialScan`。
- `RecycleBinHelper` 新增單一 `IFileOperation` 批次處理；`QuarantineService` 改為每磁碟機單次載入與寫回索引。
- `FileLoggerProvider` 改用 `Channel<string>` 非同步批次寫入。
- `TreemapControl` 重構為 `FrameworkElement` 直接以 `OnRender(DrawingContext)` 繪製。
- `App.xaml.cs` 掛載全域未處理例外攔截。

## [1.3.1] - 2026-12-26
### Fixed
- 修正主題顏色下拉選單底部出現空白空間的問題（關閉虛擬化並改用 `StackPanel`）。
- 左下角權限狀態文字改為置中對齊。

## [1.3.0] - 2026-12-26
### Added
- 關於頁新增「主要功能說明」卡片。
- 主題顏色下拉選單加入 12×12 圓形色票。

### Changed
- 更換 App 圖示為傾斜圓角掃把頭＋閃光漸層設計（多尺寸 `.ico` 與 256×256 `.png`）。
- 管理員狀態文字更新為「目前為系統管理員權限」。

## [1.2.0] - 2026-12-26
### Added
- 新增 `StartAsAdministrator`（預設以系統管理員身分啟動）設定與啟動自動提權流程。
- 主題顏色擴充至 10 款（新增珊瑚紅、日落橘、海洋青、櫻花粉、靛夜藍，皆支援淺／深色模式）。

### Fixed
- 修正左上角標題圖示模糊問題（改用 256×256 PNG + `HighQuality` 縮放）。
- 修正 `ComboBox` 文字垂直置中對齊問題。

## [1.1.0] - 2026-12-26
### Changed
- `ExclusionService` 改用不可變預編譯規則快照並動態建立系統硬保護清單。
- `QuarantineService` 索引改為原子寫入；刪除作業移入 `Task.Run` 並僅移除實際成功項目。
- 掃描走訪統一跳過 `ReparsePoint`；`TreemapControl` 升級為 Squarified Treemap 並支援右鍵選單。
- `RecycleBinHelper` 優先採用 COM `IFileOperation` 並修正空回收筒誤判失敗問題。
- 系統清理警告橫幅新增「以管理員重啟」按鈕。

## [1.0.0] - 2026-12-26
### Added
- 完成 MVP Phase 4：磁碟空間視覺化（`DirectoryAnalyzerService`、`TreemapControl`、`DiskAnalyzerView`）。
- 補齊 `README.md`、`CHANGELOG.md`、`RELEASE_NOTES.md`。

## [0.3.0] - 2026-12-26
### Added
- 完成 MVP Phase 3：`DuplicateFileDetector`、`SmartAnalyzerScanner`、`CustomScanRuleService`、`CustomScanScanner`、`CustomScanView`。

## [0.2.0] - 2026-12-26
### Added
- 完成 MVP Phase 2：`ExclusionService`、`RecycleBinHelper`、`QuarantineService`、`DeletionService`、`SystemCleanerScanner`、`BrowserCacheScanner`、`CleanerView`、`QuarantineView`。

## [0.1.0] - 2026-12-26
### Added
- 完成 MVP Phase 1：.NET 10 WPF 專案骨架、App 圖示、繁體中文 `.resx`、跟隨系統／淺／深模式 × 5 款獨立主題、視窗狀態還原、單一實例、按需 UAC 提權、磁碟資訊與 SSD/NVMe/HDD 識別。
