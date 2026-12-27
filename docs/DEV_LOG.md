# 開發紀錄

最新紀錄放最上面。每次開發工作都要更新，不要事後補寫。

---

## 2026-12-27 - v1.9.2

### 目標
在「只顯示分類」明細標題左側新增返回箭頭，方便一鍵回到分類彙總。

### 變更
- `src/WinCleaner/Views/CleanerView.xaml`：新增 `BackIconButtonStyle`，於 `GroupFilterText` 左側加入返回箭頭按鈕（綁定 `ShowSummaryCommand`）；僅在有分類篩選文字時顯示該列，避免「逐檔明細」出現空白列。
- `Directory.Build.props`：版本遞增至 `1.9.2`。

### 待辦／已知限制
- 尚未於實機 UI 目測確認間距與深色模式 hover 樣式。

---

## 2026-12-27 - v1.9.1（文件同步與 GitHub Release）

### 目標
同步文件版本至 v1.9.1，並發佈 `x64` 與 `arm64` 非 Self-Contained zip 壓縮檔至 GitHub Release。

### 變更
- `README.md`、`RELEASE_NOTES.md`、`docs/USER_GUIDE.md`：更新版本號與下載檔名至 `v1.9.1`。
- 發佈 `WinCleaner-v1.9.1-win-x64-framework-dependent.zip` 與 `WinCleaner-v1.9.1-win-arm64-framework-dependent.zip`（非 Self-Contained，不含安裝程式）。

### 問題與解法
- 使用者需求範本包含 `app-prerelease.apk`；本專案為 Windows WPF 桌面應用（非 Android），不適用 APK 建置。

### 待辦／已知限制
- 同 v1.9.1。

---

## 2026-12-27 - v1.9.1

### 目標
避免在空間視覺化誤刪系統與程式檔；讓永久刪除中途失敗的結果如實呈現。

### 變更
- `ExclusionService.IsViewOnlyLocation`：Windows、Program Files、Program Files (x86) 及其內容僅供檢視；只套用於空間視覺化，清理模組（如 Windows\Temp）不受影響。
- `DeletionService`：資料夾刪除失敗時比對前後內容，有刪掉東西即記為 `PartialCount` 並累計 `FreedBytes`。
- 清理頁與空間視覺化顯示部分刪除訊息；新增測試；版本 1.9.1。

### 待辦／已知限制
- 停用的刪除按鈕與部分刪除訊息尚未實機操作確認。
- 保護範圍僅限系統磁碟的上述資料夾，其他磁碟的程式資料夾不受限。
- 部分刪除的項目保留原顯示大小，需重新掃描或分析。

## 2026-12-27 - v1.9.0

### 目標
依介面檢視結果改善五項：分類彙總、控制項樣式與深色模式、一鍵掃描、介面小修、刪除回饋。

### 變更
- `Styles/ControlStyles.xaml`、`Helpers/Placeholder.cs`：內建控制項的主題樣式與提示文字；`ThemeService` 同步標題列深淺色。
- `Models/ScanGroup.cs`、`CleanerView(Model)`：分類彙總與逐檔明細切換。
- `OverviewView(Model)`、`MainViewModel`：一鍵掃描三個清理模組。
- `DiskAnalyzerViewModel`、`Helpers/DiskTreePruner.cs`：刪除進度、上層大小更新、寫入清理紀錄。
- `QuarantineService.RestoreAsync` 新增失敗原因回呼。
- 新增 `ScanGroupTests`、`DiskTreePrunerTests`；版本 1.9.0。

### 待辦／已知限制
- 掃描仍逐檔建立項目，彙總只改善顯示與操作，記憶體用量不變。
- 空間視覺化刪除與隔離區還原失敗畫面未以實際刪除操作驗證。
- 深色模式實機確認：一鍵掃描、分類彙總、分類核取（UI Automation 切換會套用）、逐檔明細、自訂掃描、空間視覺化空狀態、設定頁、提權對話框；淺色模式確認總覽與自訂掃描。
- 下拉選單展開、右鍵選單、隔離區頁與有資料的空間視覺化畫面未實機確認。

## 2026-12-27 - v1.8.1

### 目標
修正架構檢視發現的三個問題：隔離區索引未驗證、MFT 直讀少算、提權重啟競爭條件。

### 變更
- `QuarantineService`：列出、還原、永久刪除前驗證索引路徑；拒絕連結型隔離區；新建（或尚無項目且為目前使用者所有的）隔離資料夾限制 ACL 為目前使用者、Administrators、SYSTEM。
- `NtfsMftScanner`：未讀滿 `$MFT` 時退回一般掃描；合併擴充記錄的檔名；修改時間改取 `$STANDARD_INFORMATION`；壓縮／稀疏／WOF 檔取配置大小。
- `ElevationService`：重啟前釋放單一實例鎖定，失敗時取回，涵蓋所有提權入口。
- 新增隔離區與 MFT 記錄解析測試；版本 1.8.1。

### 待辦／已知限制
- MFT 直讀僅以合成記錄測試，尚未以管理員權限在實機磁碟比對。
- UAC 提權重啟流程尚未實機操作。
- 隔離資料夾權限限制後，同一台電腦的其他使用者無法使用同一磁碟的隔離區；以另一個管理員帳號提權建立時，原使用者也無法存取。
- 已含隔離項目的舊資料夾維持原權限（仍有路徑驗證）。

---

## 2026-12-27 - v1.8.0

### 目標
依使用者要求移除重複檔案分析功能。

### 變更
- 刪除 `DuplicateFileDetector`、其單元測試，以及 `MergeDuplicates` 與對應測試。
- `SmartAnalyzerScanner`：移除雜湊比對階段與完整檔案清單；目錄掃描進度改對應 0–99%。
- 移除 `ScanCategory.DuplicateFile`，更新介面文案與文件。
- 版本遞增至 1.8.0（功能移除，AssemblyVersion 同步為 1.8.0.0）。

### 待辦／已知限制
- 尚未實際開啟程式操作智慧分析頁面。

---

## 2026-12-27 - v1.7.8

### 目標
修正可能造成誤刪或資料遺失的問題。

### 變更
- `QuarantineService`：分批「先寫索引、再搬移」，取消時回傳已完成部分。
- `RecycleBinHelper`：送出前比對回收筒容量；資料夾以 `IFileOperationProgressSink` 擋下永久刪除；移除 `SHFileOperation` 退路。
- `ExclusionService`／`DeletionService`：保護關鍵目錄與含白名單內容的資料夾；取消時回報部分結果；區分 `FreedBytes` 與 `MovedBytes`。
- 掃描器：回收筒與暫存副檔名預設不勾選、暫存檔 24 小時過濾、重複檔併入已列項目。
- 新增 `DeletionSafetyTests`。

### 問題與解法
- 實測 40 GB 稀疏檔（回收筒上限約 26 GB）被直接永久刪除且回報成功；單一檔案的刪除前回呼旗標與正常回收相同，只能事先比對容量。

### 待辦／已知限制
- 清空隔離區後釋放的容量尚未計入累計釋放空間。
- 非固定磁碟（隨身碟、網路磁碟）的項目不會移至回收筒，會顯示略過。
- 尚未以實際操作驗證清理頁面的確認對話框與結果橫幅。

---

## 2026-12-27 - v1.7.7

### 目標
為重複檔案雜湊比對加上有限平行度，並對超過 2 GB 的疑似重複大檔略過完整 SHA-256 計算與提示警告。

### 變更
- `Services/Scanners/DuplicateFileDetector.cs`：當同大小群組或候選桶檔案數 >= 4 時使用 `Parallel.ForEach`（`MaxDegreeOfParallelism = Clamp(ProcessorCount / 2, 1, 4)`）加速部分雜湊與完整雜湊；進度節流改用 `Volatile.Read` / `Interlocked.CompareExchange` 確保執行緒安全；新增選用參數 `maxFullHashBytes` 與 `onOversizedSkipped`，超過上限的大檔於通過部分雜湊後略過完整 SHA-256。
- `Services/Scanners/SmartAnalyzerScanner.cs`：傳入 `2 GB` 上限並將略過數量顯示於 `ScanResult.Warnings`。
- `tests/WinCleaner.Tests/DuplicateFileDetectorTests.cs`：新增 `maxFullHashBytes` 略過與回報測試。
- `Directory.Build.props`：版本遞增至 `1.7.7`。

### 問題與解法
- 無。

### 待辦／已知限制
- 若使用者需要對超過 2 GB 的檔案強制做完整 SHA-256，可於設定頁補上開關。

---

## 2026-12-27 - v1.7.6

### 目標
修正智慧分析停在「正在比對重複檔案雜湊…」時完全沒有進度回饋，並避免讀取雲端佔位檔造成卡住。

### 變更
- `Services/Scanners/DuplicateFileDetector.cs`：新增 `DuplicateScanProgress` 與選用 `progress` 回呼（節流 100ms），即時回報階段（部分雜湊／完整雜湊）、進度計數與目前檔名；略過 `Offline` / `RecallOnOpen` / `RecallOnDataAccess` 雲端佔位檔避免觸發下載；完整 SHA-256 改用 `IncrementalHash` 分塊讀取並於每 128 KB 檢查取消權杖。
- `Services/Scanners/SmartAnalyzerScanner.cs`：將重複檔案比對進度對應至 `80%–99%` 並顯示階段與目前檔名。
- `tests/WinCleaner.Tests/DuplicateFileDetectorTests.cs`：驗證 `progress` 回呼事件與計數。
- `Directory.Build.props`：版本遞增至 `1.7.6`。

### 問題與解法
- 原本 `SmartAnalyzerScanner` 在呼叫 `DuplicateFileDetector.FindDuplicates` 前只固定回報一次 `85%`，比對期間 UI 狀態與進度條完全不動；補齊進度回呼與分塊取消檢查後可即時看到進度並立即取消。

### 待辦／已知限制
- 若使用者資料夾內有大量同大小大檔，目前仍為單執行緒循序計算雜湊。

---

## 2026-12-27 - v1.7.5

### 目標
修正清理完成後「查看略過／失敗明細」清單項目過多時沒有捲軸、無法往下捲動的問題。

### 變更
- `Views/CleanerView.xaml`：將 `Expander` 內的 `ItemsControl` 外層包上 `ScrollViewer`（`MaxHeight="200"`、`VerticalScrollBarVisibility="Auto"`、`HorizontalScrollBarVisibility="Disabled"`）。
- `Directory.Build.props`：版本遞增至 `1.7.5`。

### 問題與解法
- 無。

### 待辦／已知限制
- 無。

---

## 2026-12-27 - v1.7.4

### 目標
修正進度條在不定進度／批次移至資源回收筒時靜止不動的問題，並補齊清理略過項目的原因明細與日誌。

### 變更
- `Styles/BaseStyles.xaml`：於 `CleanProgressBarStyle` 補上以 `OpacityMask` + `TranslateTransform` 驅動的 `Indeterminate` 跑馬燈動畫，修正 `IsIndeterminate="True"` 時橫條靜止的問題（同步修正總覽頁與磁碟分析頁）。
- `Models/CleanProgress.cs`、`ViewModels/CleanerViewModel.cs`：新增選用欄位 `IsIndeterminate`，讓批次移至資源回收筒期間能顯示流動進度條。
- `Services/Deletion/DeletionService.cs`：所有略過分支（白名單、已不存在、移至隔離區失敗、永久刪除受阻、移至資源回收筒失敗）皆將原因寫入 `ErrorDetails`（上限 200 筆並提示省略數量），並為資源回收筒略過項目補上 Warning 日誌。
- `Directory.Build.props`：版本遞增至 `1.7.4`。

### 問題與解法
- 無。

### 待辦／已知限制
- 無。

---

## 2026-12-27 - v1.7.3

### 目標
掃描與清理時顯示進度百分比、清理完成後發送 Windows 原生通知，並修正完成後畫面上方重複出現兩則相同「清理完成」訊息的問題。

### 變更
- `Models/ScanProgress.cs`、`Models/CleanProgress.cs`：擴充掃描進度 `Percent` 欄位並新增清理進度模型。
- `Services/Scanners/DirectoryScanHelper.cs` 與各掃描器（系統、瀏覽器、開發者快取、智慧分析、自訂掃描）：加入分階段百分比推進回報。
- `Services/Interfaces/IDeletionService.cs`、`Services/Deletion/DeletionService.cs`、`Services/Interfaces/IQuarantineService.cs`、`Services/Deletion/QuarantineService.cs`：改用 `IProgress<CleanProgress>` 回報處理項數與百分比。
- `Services/Interfaces/INotificationService.cs`、`Services/NotificationService.cs`、`App.xaml.cs`：新增免額外套件的 Windows Toast 通知服務（註冊 HKCU `AppUserModelId`），於清理完成後發送摘要通知。
- `ViewModels/CleanerViewModel.cs`、`Views/CleanerView.xaml`、`ViewModels/MainViewModel.cs`、`ViewModels/CustomScanViewModel.cs`：顯示百分比進度條與文字；完成時 `StatusText` 改顯示剩餘項數，不再與 `ResultBanner` 重複顯示相同的「清理完成」訊息。
- `Models/AppSettings.cs`、`ViewModels/SettingsViewModel.cs`、`Views/SettingsView.xaml`：新增 `EnableWindowsNotifications` 開關（預設開啟）。
- `Directory.Build.props`：版本遞增至 `1.7.3`。

### 問題與解法
- 無。

### 待辦／已知限制
- 尚未於實體 Windows 11 桌面確認未封裝模式 Toast 通知顯示與圖示效果。

---

## 2026-12-27 - v1.7.2

### 目標
將其餘頁面的 `DataGridCheckBoxColumn` 統一改為可單擊勾選的 `DataGridTemplateColumn`，並將一般權限提權提示改為支援主題配色與「本次啟動不再提示」的自訂對話框。

### 變更
- `Views/CustomScanView.xaml`、`Views/QuarantineView.xaml`：將 `DataGridCheckBoxColumn` 改為 `DataGridTemplateColumn` + `CheckBox`，統一為單擊即可切換勾選狀態。
- `Views/ElevationPromptDialog.xaml`、`Views/ElevationPromptDialog.xaml.cs`：新增套用 `DynamicResource` 主題配色的提權提示對話框，包含受限項目清單、「本次啟動不再提示」勾選框與操作按鈕。
- `ViewModels/CleanerViewModel.cs`：以 `ElevationPromptDialog` 取代原生 `MessageBox`，並新增 `_suppressElevationPrompt` 記住本次啟動內的免提醒選擇。

### 問題與解法
- 無。

### 待辦／已知限制
- 無。

---

## 2026-12-27 - v1.7.1

### 目標
優化快速掃描流程、一般權限提權提示，以及修正掃描結果無法單擊勾選的問題。

### 變更
- `ViewModels/OverviewViewModel.cs`、`ViewModels/MainViewModel.cs`：點擊「快速掃描」導覽至「系統清理」後立即觸發 `ScanCommand`。
- `ViewModels/CleanerViewModel.cs`：開始掃描前，若具備 `IElevationService` 且目前為一般權限（目前為系統清理頁），彈出提示說明受限項目（`Windows\Temp`、`SoftwareDistribution\Download` 等）並詢問是否以系統管理員身分重啟；取消或選「否」則繼續以一般權限掃描。
- `Views/CleanerView.xaml`：將 `DataGridCheckBoxColumn` 改為 `DataGridTemplateColumn` + `CheckBox`，修正必須先點列進入編輯模式才能勾選的 WPF `DataGrid` 行為，改為單擊即可勾選。

### 問題與解法
- `dotnet build --no-restore` 預設並行建置在沙箱回傳失敗且無錯誤訊息 → 改用 `dotnet build --no-restore -m:1` 通過，0 警告 0 錯誤。

### 待辦／已知限制
- `Views/CustomScanView.xaml` 與 `Views/QuarantineView.xaml` 仍使用 `DataGridCheckBoxColumn`，尚未比照改為 `DataGridTemplateColumn`。

---

## 2026-12-26 - v1.7.0（文件、授權與 GitHub 發佈）

### 目標
補齊繁體中文專案文件、MIT License，建立並推送至 GitHub 私人檔案庫 `win-wincleaner-01`，並發佈 `x64` 與 `arm64` 非 Self-Contained zip 壓縮檔至 GitHub Release（不提供安裝程式）。

### 變更
- `LICENSE`：新增 MIT License（`Copyright (c) 2026 mark216tw`）。
- `README.md`、`CHANGELOG.md`、`RELEASE_NOTES.md`：更新至 `v1.7.0` 並補齊下載、建置、授權與文件導覽說明。
- `docs/USER_GUIDE.md`：新增完整繁體中文使用指南（啟動、快捷鍵、各頁面操作、隔離區、FAQ 與本機資料路徑）。
- `docs/ARCHITECTURE.md`：新增系統架構與技術文件（技術堆疊、Mermaid 架構圖、DI、NTFS `$MFT`、三階段重複檔偵測、原子寫入與日誌輪替）。
- `docs/DESIGN.md`：新增系統設計文件（設計權衡、資料模型與 Schema、刪除流程圖、白名單硬保護與主題系統）。

### 問題與解法
- `WinCleaner.csproj` 原設 `<PlatformTarget>x64</PlatformTarget>`，發佈 `win-arm64` 時於命令列傳入 `-p:PlatformTarget=arm64` 覆寫，不影響原本預設開發建置。

### 待辦／已知限制
- 非 Self-Contained 版本需預先安裝對應架構的 .NET 10 Desktop Runtime。
- 尚未於 ARM64 Windows 11 實機驗證執行狀況。

---

## 2026-12-26 - v1.7.0

### 目標
完成全面品質與可靠性加固：原子寫入共用化、隔離區索引損毀保護、回收筒 COM STA 執行緒與部分成功判定、應用程式關閉儲存同步、日誌輪替與保留上限、開發者快取彙整與 `pnpm store` 硬連結安全提示、搜尋防抖與選取一致性，以及測試隔離與核心二進位解析單元測試。

### 變更
- `Helpers/AtomicFileWriter.cs`：新增共用原子 JSON 寫入（`.tmp` + `FlushAsync` + `File.Move(overwrite: true)`）與損毀檔案備份工具。
- `Services/SettingsService.cs`、`Services/ExclusionService.cs`、`Services/CustomScanRuleService.cs`、`Services/CleanupHistoryService.cs`：統一改用 `AtomicFileWriter`，並新增可選 `storageDirectory` 參數以利測試隔離；`ExclusionService` 新增 `SystemApps`、`%AppData%\WinCleaner`、磁碟機根目錄硬保護及 Regex 100ms 逾時防護（逾時保守視為排除）。
- `Services/Deletion/QuarantineService.cs`：改用 `AtomicFileWriter`；損毀 `index.json` 先備份再重建，避免靜默覆蓋孤兒檔；`GetEntriesAsync` 過濾並記錄磁碟已不存在的鬼影條目。
- `Services/Deletion/RecycleBinHelper.cs`：`IFileOperation` 改於 STA 執行緒執行；批次失敗退回前先以 `HashSet` 辨識已實際移走的路徑，避免部分成功被誤報為略過。
- `Services/FileLoggerProvider.cs`：新增跨日自動輪替、單檔 10 MB 切分與 14 天保留自動清除。
- `App.xaml.cs`、`Views/MainWindow.xaml.cs`：移除重複的 fire-and-forget `SaveAsync`，`OnExit` 改為同步等待儲存與 `StopAsync`（2 秒逾時）並記錄例外；取消 UAC 後補上 `_singleInstance.TryAcquire()` 失敗處理。
- `Services/Scanners/DeveloperCacheScanner.cs`：改以快取目標目錄為單位彙整為單列（顯示檔案數與總大小）；`pnpm store` 因硬連結共用結構改為僅提示 `pnpm store prune`，不納入刪除清單。
- `ViewModels/CleanerViewModel.cs`：`SearchText` 加入 180ms 防抖、快取 `VisibleItemCount`、`SelectAll`/`SelectSafeOnly`/`ClearSelection` 統一作用於篩選後可見項，篩選啟用時於摘要顯示可見筆數。
- `Services/DiskAnalysis/NtfsMftScanner.cs`、`WinCleaner.csproj`：開放 `ApplyFixup`、`DecodeDataRuns`、`DataRun` 為 `internal` 並加入 `InternalsVisibleTo`。
- `tests/WinCleaner.Tests/`：將 `ExclusionServiceTests` 隔離至臨時目錄並補測新增硬保護路徑；新增 `AtomicFileWriterTests`、`NtfsMftScannerTests`、`SettingsServiceTests`。
- `Directory.Build.props`：版本遞增至 `1.7.0`。

### 問題與解法
- 新增單元測試時捕獲真實隱藏 bug：`WindowStateSettings.Left`/`Top` 預設為 `double.NaN`，`System.Text.Json` 預設拒絕序列化 `NaN` 導致初次儲存 `AppSettings` 失敗 → 在 `WinCleanerJsonContext` 啟用 `JsonNumberHandling.AllowNamedFloatingPointLiterals` 修正。
- `FileLoggerProvider` 編譯錯誤 `CS8604` → 改傳非 null 的 `todayStamp` 給 `GetLogFilePath`。

### 待辦／已知限制
- ViewModel 與 `App.xaml.cs` 硬編碼繁中字串抽離至 `Strings/Resources.resx` 留待多語系需求時統一遷移。
- `AGENTS.md` 中的 TFM 範例（`19041.0`）與 `Directory.Build.props`（`22000.0`）尚未同步。
- 尚未於 Windows 11 互動式視窗實測新版開發者快取彙整畫面與 `IFileOperation` STA 行為。

---

## 2026-12-26 - v1.6.0

### 目標
執行全面 UI/UX 與高報酬功能優化：修正欄位排序與自訂規則自動存檔、強化掃描結果篩選/右鍵選單/明細報告、升級空間視覺化互動與直接刪除、新增首頁統計摘要/磁碟警示色、隔離區批次操作、開發者快取掃描與鍵盤快捷鍵。

### 變更
- `Views/CleanerView.xaml`、`Views/CleanerView.xaml.cs`、`ViewModels/CleanerViewModel.cs`：新增關鍵字搜尋、風險等級篩選、「僅安全項」、風險色框 Badge、右鍵選單（開啟位置／複製路徑／排除單項／排除父資料夾）、略過/失敗明細 `Expander`、複製報告、空狀態提示、內嵌模式（隱藏重複標題/邊距），以及 `SortMemberPath="SizeBytes"`。
- `Views/DiskAnalyzerView.xaml`、`Views/DiskAnalyzerView.xaml.cs`、`ViewModels/DiskAnalyzerViewModel.cs`：新增磁碟快速按鈕、可點擊麵包屑、`GridSplitter` 拖拉分隔、雙擊鑽取、`SortMemberPath` 數值排序、直接依預設刪除策略移除節點。
- `Views/OverviewView.xaml`、`ViewModels/OverviewViewModel.cs`、`Models/DiskDriveInfo.cs`：磁碟使用率依 `85% / 95%` 切換警示/危險色、磁碟卡片「分析空間 ›」直達分析頁、新增「累計已釋放空間」與「最近掃描摘要」卡片。
- `Views/QuarantineView.xaml`、`ViewModels/QuarantineViewModel.cs`：新增「全選／清除選取」、「一鍵清理已到期」、空狀態提示與 `SortMemberPath="SizeBytes"`。
- `Views/CustomScanView.xaml`、`ViewModels/CustomScanViewModel.cs`：新增規則表單改為可折疊 `Expander`、`IsEnabled` 勾選變更自動存檔、內嵌 `CleanerView` 移除雙層標題與邊距。
- `Models/CleanupHistoryEntry.cs`、`Models/CleanupHistoryState.cs`、`Services/Interfaces/ICleanupHistoryService.cs`、`Services/CleanupHistoryService.cs`、`Services/WinCleanerJsonContext.cs`：新增本機 JSON 清理紀錄與最近掃描摘要（Source Gen 序列化 + 原子寫入）。
- `Models/ScanCategory.cs`、`Services/Scanners/DeveloperCacheScanner.cs`：新增開發者快取掃描器（NuGet / npm / pip / Yarn / pnpm / Cargo）與大型 Docker WSL 磁碟檔提醒。
- `Views/MainWindow.xaml.cs`、`ViewModels/MainViewModel.cs`、`App.xaml.cs`：註冊新服務與「開發者快取」頁面，加入 `F5` 重新整理/掃描、`Ctrl+F` 聚焦搜尋、`Alt+Left` 空間分析回上一層。
- `Directory.Build.props`：版本遞增至 `1.6.0`。

### 問題與解法
- 無。

### 待辦／已知限制
- 尚未於 Windows 11 實機視窗逐項點擊驗證新版 UI 互動與右鍵選單。

---

## 2026-12-26 - v1.5.0

### 目標
新增管理員模式專用的唯讀 NTFS `$MFT` 直讀分析器，將整顆 NTFS 磁碟機根目錄的空間分析速度大幅提升；非管理員或非 NTFS／失敗時自動退回平行 `FileSystemEnumerable<T>`。

### 變更
- `Services/DiskAnalysis/NtfsMftScanner.cs`：實作唯讀 `CreateFileW`（`\\.\X:`）＋`FSCTL_GET_NTFS_VOLUME_DATA`＋Record 0 `$DATA` data runs 解析＋Update Sequence Array fixup＋分塊（4 MB）循序讀取 `$MFT`＋`$FILE_NAME`／`$DATA` 屬性解析（含擴充記錄大小合併）＋迭代式目錄樹重建。
- `Services/DiskAnalysis/DirectoryAnalyzerService.cs`：注入 `IElevationService` 與 `ILogger<DirectoryAnalyzerService>`，管理員掃描 NTFS 根目錄時優先走 `NtfsMftScanner.TryScanVolume`，任何異常皆記錄並無縫退回 `FileSystemEnumerable<T>`。
- `Directory.Build.props`：版本遞增至 `1.5.0`。

### 問題與解法
- `FSCTL_ENUM_USN_DATA` 不包含檔案大小（需額外逐檔 stat 反而更慢）→ 改採真正唯讀直讀 `$MFT` Record 並解析 `$DATA` 屬性大小，一次循序讀取完成名稱、父層、時間與大小。

### 待辦／已知限制
- 尚未於管理員實機權限下實測大容量的 NTFS 磁碟機直讀耗時與數值比對。

---

## 2026-12-26 - v1.4.0

### 目標
執行底層效能與技術架構全面優化：低配置檔案枚舉、受控平行掃描、批次刪除與隔離區索引寫入、零配置白名單比對、`JsonSerializerContext` 源碼生成、非同步批次日誌、UI 批次集合更新、輕量化 `TreemapControl` 與全域例外攔截。

### 變更
- `Services/WinCleanerJsonContext.cs`、`Services/SettingsService.cs`、`Services/CustomScanRuleService.cs`、`Services/ExclusionService.cs`、`Services/Deletion/QuarantineService.cs`：改用 `System.Text.Json` Source Generator 取代反射序列化。
- `Services/Interfaces/IExclusionService.cs`、`Services/ExclusionService.cs`：新增 `IsExcludedNormalized(ReadOnlySpan<char>)`，預先補齊前綴分隔符並使用 `HashSet<string>.GetAlternateLookup<ReadOnlySpan<char>>()` 與 `Span` Regex，消除掃描熱路徑字串配置。
- `Services/DiskAnalysis/DirectoryAnalyzerService.cs`：改為 `FileSystemEnumerable<T>` 迭代式走訪＋頂層目錄受控平行掃描（上限 4），避免遞迴爆堆疊與大量 `FileInfo` 配置。
- `Services/Scanners/DirectoryScanHelper.cs`、`Services/Scanners/SmartAnalyzerScanner.cs`：改用 `FileSystemEnumerable<T>` 搭配 `FileSystemName.MatchesSimpleExpression` 單次走訪，並將進度回報改為 100ms 時間節流。
- `Services/Scanners/DuplicateFileDetector.cs`：移除冗餘 `FileInfo.Exists` 檢查、小於 192KB 直接進完整雜湊、部分雜湊改為零配置 64-bit hash、完整雜湊改用 `SHA256.HashData` + `stackalloc` + `HashKey32` 結構體 + `FileOptions.SequentialScan`。
- `Services/Deletion/RecycleBinHelper.cs`、`Services/Interfaces/IQuarantineService.cs`、`Services/Deletion/QuarantineService.cs`、`Services/Deletion/DeletionService.cs`：新增單一 `IFileOperation` 批次移至資源回收筒（失敗自動退回逐檔重試），以及隔離區每磁碟機單次載入/寫回 `index.json`（並明確記錄跨磁碟區 `0x80070011`）。
- `Services/FileLoggerProvider.cs`：改用 `Channel<string>` 單一背景寫入器與長連線 `StreamWriter` 非同步批次落盤。
- `ViewModels/CleanerViewModel.cs`：清理後改為一次替換 `ObservableCollection<ScanItem>`，避免逐項 `Remove` 觸發 N 次版面重排。
- `Controls/TreemapControl.cs`：重構為繼承 `FrameworkElement` 直接透過 `OnRender(DrawingContext)` 繪製，搭配凍結筆刷、2 DIP resize 門檻與輕量命中測試。
- `App.xaml.cs`：啟動流程補上 `try/catch`，並掛載 `AppDomain.CurrentDomain.UnhandledException` 與 `TaskScheduler.UnobservedTaskException`。
- `Directory.Build.props`：版本遞增至 `1.4.0`。

### 問題與解法
- 未引入額外 `System.IO.Hashing` NuGet 套件以符合 `Directory.Packages.props` 規範，改以零依賴 BCL `SHA256.HashData` + 內聯 64-bit 快速部分雜湊達成高效能低配置。

### 待辦／已知限制
- 大型磁碟分析未來可評估選用管理員模式下的 NTFS USN Journal / MFT 直讀以進一步壓縮掃描時間。

---

## 2026-12-26 - v1.3.1

### 目標
修正主題顏色下拉選單底部出現空白空間／空白項，並將左下角權限狀態文字置中。

### 變更
- `Views/SettingsView.xaml`：主題顏色 `ComboBox` 關閉虛擬化（`VirtualizingPanel.IsVirtualizing="False"`、`ScrollViewer.CanContentScroll="False"`）、改用 `StackPanel` 作為 `ItemsPanel` 並將 `MaxDropDownHeight` 設為 `420`，避免 10 個項目展開時在底部產生空白列。
- `Views/MainWindow.xaml`：左下角權限狀態文字加上 `HorizontalAlignment="Center"` 與 `TextAlignment="Center"`。
- `Directory.Build.props`：版本遞增至 `1.3.1`。

### 問題與解法
- 確認 `ColorThemes` 與 `Resources.resx` 皆僅有 10 項，無空資料列；屬 WPF `ComboBox` 預設虛擬化捲動與 `Padding` 造成的底部空白空間。

### 待辦／已知限制
- 尚未於 Windows 11 實機視窗重新目視確認展開清單。

---

## 2026-12-26 - v1.3.0

### 目標
將 App 圖示更換為掃把頭造型、在關於頁補充功能說明、主題顏色下拉選單加入 12×12 圓形色票，並將管理員狀態文字調整為「目前為系統管理員權限」。

### 變更
- `Assets/WinCleaner.ico`、`Assets/WinCleaner.png`：重新繪製傾斜圓角掃把頭＋閃光漸層圖示（1024×1024 超採樣輸出 16/20/24/32/40/48/64/256 ICO 與 256×256 PNG）。
- `Strings/Resources.resx`、`Strings/Resources.Designer.cs`、`ViewModels/AboutViewModel.cs`、`Views/AboutView.xaml`：新增「主要功能說明」卡片，簡述系統清理、瀏覽器快取、智慧分析、自訂掃描與白名單、空間視覺化與安全刪除／隔離區功能。
- `ViewModels/OptionItem.cs`、`ViewModels/SettingsViewModel.cs`、`Views/SettingsView.xaml`：新增可選 `SwatchHex` 欄位並於主題顏色 `ComboBox` `ItemTemplate` 加入 12×12 圓形色票。
- `Strings/Resources.resx`：`ElevationBadgeAdmin` 更新為「目前為系統管理員權限」。
- `Directory.Build.props`：版本遞增至 `1.3.0`。

### 問題與解法
- 無。

### 待辦／已知限制
- 尚未於 Windows 11 實機視窗手動確認掃把頭圖示、色票下拉選單與關於頁排版。

---

## 2026-12-26 - v1.2.0

### 目標
更換清晰的新版 App 圖示、修正左上角標題圖示模糊與下拉選單文字未置中問題、新增預設以系統管理員身分啟動設定，並將「配色主題」更名為「主題顏色」且擴充至 10 種配色。

### 變更
- `Assets/WinCleaner.ico`、`Assets/WinCleaner.png`、`WinCleaner.csproj`、`Views/MainWindow.xaml`：重新繪製盾牌勾選＋閃光漸層圖示（含 16/20/24/32/40/48/64/256 px 幀）；左上角標題改用 256×256 PNG 搭配 `HighQuality` 縮放，避免 WPF 讀取 `.ico` 小尺寸幀導致模糊。
- `Models/AppSettings.cs`、`Services/SingleInstanceService.cs`、`App.xaml.cs`、`ViewModels/SettingsViewModel.cs`、`Views/SettingsView.xaml`：新增 `StartAsAdministrator`（預設以系統管理員身分啟動）選項與啟動自動提權流程（先釋放 Mutex 再拉起 UAC，若取消則取回鎖定並繼續啟動）。
- `Views/CleanerView.xaml`、`Views/SettingsView.xaml`：補上 `VerticalContentAlignment="Center"` 與 `ComboBox.ItemContainerStyle` 垂直置中，修正下拉選單文字偏上方問題。
- `Models/ColorTheme.cs`、`Services/ThemeService.cs`、`Strings/Resources.resx`、`Strings/Resources.Designer.cs`、`ViewModels/SettingsViewModel.cs`：將「配色主題」改名為「主題顏色」，新增珊瑚紅、日落橘、海洋青、櫻花粉、靛夜藍 5 款主題（共 10 種，均支援淺/深色模式）。
- `Directory.Build.props`：版本遞增至 `1.2.0`。

### 問題與解法
- 左上角 `Image` 直接綁定 `.ico` 會被 WPF 選到小尺寸幀再放大變模糊 → 改用獨立 256×256 `WinCleaner.png` 並啟用 `HighQuality` 縮放。
- WPF `ComboBox` 設 `Padding` 未設 `VerticalContentAlignment="Center"` 導致文字偏上 → 統一補齊 `VerticalContentAlignment="Center"` 與 `ComboBoxItem` 樣式。

### 待辦／已知限制
- 尚未於 Windows 11 實機視窗手動確認所有 10 款主題視覺對比、新版圖示與 UAC 自動提權流程。

---

## 2026-12-26 - v1.1.0

### 目標
完成 P0～P2 全項目高報酬效能、正確性與使用體驗優化。

### 變更
- `Services/ExclusionService.cs`：改用不可變預編譯規則快照（精確路徑 `HashSet`、目錄前綴陣列、預編譯 `Regex`），並以 `SpecialFolder.Windows` 動態建立硬保護清單。
- `Services/Deletion/QuarantineService.cs`：`index.json` 改為 `.tmp` + `FlushAsync` + `File.Move(overwrite: true)` 原子寫入。
- `Models/DeleteResult.cs`、`Services/Deletion/DeletionService.cs`、`ViewModels/CleanerViewModel.cs`：刪除作業移入 `Task.Run` 避免凍結 UI；回傳 `DeletedPaths` 僅移除實際成功項目；以計數器與批次抑制旗標消除 `SelectionSummary` O(N²) 重算，掃描結果整批替換 `ObservableCollection`。
- `Models/ScanCategory.cs`、`Services/Scanners/DirectoryScanHelper.cs`、`SmartAnalyzerScanner.cs`、`CustomScanScanner.cs`、`Services/DiskAnalysis/DirectoryAnalyzerService.cs`：統一改用 `DirectoryInfo.EnumerateFileSystemInfos()` 減少重複 NTFS 查詢並全數跳過 `ReparsePoint`；殘留暫存檔改標記為 `ScanCategory.TempFile`。
- `Services/Scanners/DuplicateFileDetector.cs`：部分雜湊緩衝區改用 `ArrayPool<byte>.Shared`。
- `Controls/TreemapControl.cs`、`Views/DiskAnalyzerView.xaml`：升級為 Squarified Treemap、補「其他（N 項）」彙整區塊與右鍵選單（開啟位置／加入白名單）。
- `Views/CleanerView.xaml`、`ViewModels/MainViewModel.cs`：系統清理警告橫幅新增「以管理員重啟」按鈕。
- `Services/Deletion/RecycleBinHelper.cs`：優先使用 COM `IFileOperation`（支援長路徑）並修正空資源回收筒回傳 `E_UNEXPECTED` 誤判失敗。
- `Directory.Build.props`：版本遞增至 `1.1.0`。
- `Directory.Packages.props`：`Microsoft.NET.Test.Sdk` 由 `17.14.2` 升級至 `18.11.0`（修正 `VSTEST_ARTIFACTS_DIRECTORY` 環境變數未設定警告）。

### 問題與解法
- 無。

### 待辦／已知限制
- 尚未實際於 Windows 11 互動式視窗驗證 `IFileOperation` 與 Treemap 右鍵選單操作。

---

## 2026-12-26 - v1.0.0

### 目標
完成 Phase 4（磁碟空間視覺化）與 MVP 文件收尾，正式完成 WinCleaner v1.0.0。

### 變更
- `Models/DiskTreeNode.cs`、`Services/DiskAnalysis/DirectoryAnalyzerService.cs`：單次遞迴掃描計算目錄大小與佔比（避開 ReparsePoint 與排除清單，支援取消與進度回報）。
- `Controls/TreemapControl.cs`：純 WPF `Canvas` 遞迴切分區塊圖，支援滑鼠懸停提示與點擊鑽取。
- `ViewModels/DiskAnalyzerViewModel.cs`、`Views/DiskAnalyzerView.xaml`：整合區塊圖與佔用排行清單，支援進入子資料夾、返回上一層、在檔案總管開啟位置與加入白名單。
- `README.md`、`CHANGELOG.md`、`RELEASE_NOTES.md`：補齊專案與發行文件。
- `Directory.Build.props`：版本遞增至 `1.0.0`。

### 問題與解法
- 無。

### 待辦／已知限制
- 非 MVP 擴充項目（SQLite 清理歷史、規則匯入匯出、系統匣排程掃描、開發者快取、多語系）留待後續版本視需求規劃。
- 尚未實際於 Windows 11 互動式視窗啟動進行完整 UI 手動點擊測試。

---

## 2026-12-26 - v0.3.0

### 目標
完成 Phase 3：智慧分析（大檔案、重複檔案三階段雜湊、久未存取、空資料夾、舊安裝檔）與自訂掃描規則管理介面。

### 變更
- `Models/CustomScanRule.cs`、`Services/CustomScanRuleService.cs`：JSON 自訂掃描規則管理（`%AppData%\WinCleaner\custom_rules.json`）。
- `Services/Scanners/DuplicateFileDetector.cs`：實作三階段重複檔案偵測（大小分組 → 前/中/後 64 KB 部分 SHA-256 → 完整 SHA-256），自動排序保留原始副本。
- `Services/Scanners/SmartAnalyzerScanner.cs`：涵蓋下載、桌面、文件、影片、圖片目錄，偵測殘留暫存檔、舊安裝檔、大檔案、久未存取檔案、空資料夾與重複檔案並標記風險等級。
- `Services/Scanners/CustomScanScanner.cs`：依啟用的自訂規則（副檔名、最小 MB、未存取天數、是否遞迴）執行掃描。
- `ViewModels/CustomScanViewModel.cs`、`Views/CustomScanView.xaml`：提供規則新增/移除（含 `OpenFolderDialog`）、白名單檢視與移除，並重用 `CleanerView` 顯示結果與執行清理。
- `tests/WinCleaner.Tests/DuplicateFileDetectorTests.cs`：新增重複檔案偵測單元測試（全部 12/12 通過）。

### 問題與解法
- 無。

### 待辦／已知限制
- 尚未實作 Phase 4：磁碟空間視覺化（排行清單 + Treemap）。

---

## 2026-12-26 - v0.2.0

### 目標
完成 Phase 2：白名單服務、系統暫存與瀏覽器快取掃描器、資源回收筒／同磁碟機隔離區（含 7 天到期提醒）／永久刪除引擎。

### 變更
- `Models/`：新增 `RiskLevel`、`ScanCategory`、`ScanItem`、`ScanProgress`、`ScanResult`、`DeleteResult`、`QuarantineEntry`、`ExclusionRule`。
- `Services/ExclusionService.cs`：JSON 白名單管理，支援精確路徑、資料夾前綴、萬用字元，並硬保護 `System32`、`SysWOW64`、`WinSxS` 與 `.WinCleanerQuarantine`。
- `Services/Deletion/`：實作 `RecycleBinHelper`（`SHFileOperation` / `SHQueryRecycleBin` / `SHEmptyRecycleBin`）、`QuarantineService`（同磁碟機隱藏 `X:\.WinCleanerQuarantine\` 與 `index.json`，支援還原與到期統計）、`DeletionService`（三策略派送，鎖定/權限不足自動跳過）。
- `Services/Scanners/`：實作 `DirectoryScanHelper`、`SystemCleanerScanner`（使用者/系統 Temp、資源回收筒、縮圖快取、Windows 更新快取、WER/CrashDumps）、`BrowserCacheScanner`（Edge / Chrome / Firefox / Brave 快取與執行中偵測，不強制 kill）。
- `ViewModels/` & `Views/`：新增可重用的 `CleanerViewModel` / `CleanerView`（含一鍵加入白名單、取消掃描、永久刪除二次確認）與 `QuarantineViewModel` / `QuarantineView`；`OverviewView` 新增 7 天隔離區到期提醒橫幅。
- `tests/WinCleaner.Tests/ExclusionServiceTests.cs`：新增白名單硬保護與規則比對測試（全部 11/11 通過）。

### 問題與解法
- `CleanerView.xaml` 初版按鈕 `IsEnabled` 使用了 `Converter={x:Null}` → 改在 `CleanerViewModel` 提供 `CanExecuteAction => !IsBusy` 直接綁定。

### 待辦／已知限制
- 尚未實作 Phase 3：智慧分析（大檔案、重複檔案三階段雜湊、久未存取、空資料夾、舊安裝檔）與自訂掃描規則介面。
- 尚未實作 Phase 4：磁碟空間視覺化（排行清單 + Treemap）。

---

## 2026-12-26 - v0.1.0

### 目標
完成 WinCleaner 規格規劃（`docs/SPEC.md`）與 Phase 1 專案骨架及基礎設施。

### 變更
- `docs/SPEC.md`：新增功能規劃與架構規格書。
- `AGENTS.md`：補齊「專案專屬補充」（WPF、Windows 11、`Com.WinCleaner`、安全刪除策略）。
- `WinCleaner.sln`、`Directory.Build.props`、`Directory.Packages.props`：建立 .NET 10 WPF + xUnit 方案與中央套件版本管理。
- `src/WinCleaner/Assets/WinCleaner.ico`：產生多尺寸應用程式圖示（16/32/48/256）。
- `src/WinCleaner/Strings/Resources.resx` / `Resources.Designer.cs`：建立繁體中文預設資源。
- `src/WinCleaner/Styles/`：建立基底樣式與動態主題字典。
- `src/WinCleaner/Services/`：實作 `SettingsService`、`ThemeService`（跟隨系統/淺/深 × 5 款獨立主題）、`WindowStateService`、`SingleInstanceService`（Mutex + Named Pipe）、`ElevationService`（按需 UAC 提權）、`DiskInfoService`（`DeviceIoControl` SSD/NVMe/HDD 識別）、`FileLoggerProvider`。
- `src/WinCleaner/ViewModels/`、`Views/`：完成主導覽殼層、`OverviewView`（磁碟清單）、`SettingsView`、`AboutView` 與 Phase 2-4 預留頁。
- `tests/WinCleaner.Tests/ByteSizeFormatterTests.cs`：新增單位格式化單元測試（7 筆通過）。

### 問題與解法
- `NETSDK1135`：`TargetPlatformMinVersion`（`10.0.22000.0`）高於範本的 `TargetFramework`（`10.0.19041.0`）→ 確認本機已具備 `microsoft.windows.sdk.net.ref` `10.0.22000.57` 後，將 `Directory.Build.props` 的 `TargetFramework` 調整為 `net10.0-windows10.0.22000.0`。
- `CS8669`：`Resources.Designer.cs` 需明確加上 `#nullable enable` → 已補上並通過 `TreatWarningsAsErrors`。

### 待辦／已知限制
- 尚未實作 Phase 2：白名單服務、系統暫存與瀏覽器快取掃描器、資源回收筒／同磁碟機隔離區／永久刪除引擎。
- 尚未實作 Phase 3：智慧分析（大檔案、重複檔案三階段雜湊、久未存取、空資料夾、舊安裝檔）與自訂掃描規則。
- 尚未實作 Phase 4：磁碟空間視覺化（排行清單 + Treemap）。

---

## 2026-11-23 - v1.0.0

### 目標
調整共用開發規範：UI 改為 WinUI 3／WPF 二選一、App 圖示與視窗狀態列為必做、平台提高為 Windows 11 以上。

### 變更
- `AGENTS.md`：技術基線 UI 改為 WinUI 3（建議）／WPF 二選一，平台改 Windows 11（build 22000）以上。
- `AGENTS.md`：專案結構、程式碼規範、共用界面補上 WPF 對照（.resx、DynamicResource、NavigationView 替代、WindowChrome 等）。
- `AGENTS.md`：第 5 章拆為「必要／選用」，App 圖示與視窗狀態改為必做並補兩框架作法。
- `AGENTS.md`：`TargetPlatformMinVersion` 改 `10.0.22000.0`，TFM 維持 `net10.0-windows10.0.19041.0`；發佈指令分 WinUI 3／WPF。
- `AGENTS.md`：專案專屬補充新增 UI 框架與最低平台欄位。

### 問題與解法
- 無。

### 待辦／已知限制
- 尚未建立實際專案驗證兩框架範本。
