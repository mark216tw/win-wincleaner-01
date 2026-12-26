# WinCleaner 系統架構與技術文件

> 適用版本：v1.7.0  
> 目標框架：`net10.0-windows10.0.22000.0`（Windows 11 build 22000 以上）

---

## 1. 技術堆疊

| 層級 | 技術／套件 | 說明 |
| --- | --- | --- |
| 語言 | C#（latest） | 啟用 `Nullable`、`ImplicitUsings`、`TreatWarningsAsErrors`、file-scoped namespace |
| 執行環境 | .NET 10 | 支援 `win-x64` 與 `win-arm64` 框架相依發佈 |
| UI 框架 | WPF | 成熟穩定、免 MSIX 封裝負擔、UAC 與 Win32 整合直接 |
| MVVM | `CommunityToolkit.Mvvm` 8.4.2 | `ObservableObject`、`RelayCommand`、來源產生器 |
| DI／Host | `Microsoft.Extensions.Hosting` 10.0.16 | 服務註冊、生命週期與日誌抽象 |
| 序列化 | `System.Text.Json` Source Gen | `WinCleanerJsonContext`，避免反射序列化 |
| 單元測試 | xUnit 2.9.3 + Test SDK 18.11.0 | 測試專案 `tests/WinCleaner.Tests/` |
| 套件管理 | Central Package Management | 版本集中於 `Directory.Packages.props` |

---

## 2. 專案目錄結構

```text
win-wincleaner-01/
├── Directory.Build.props          # 共用編譯設定與版本號（1.7.0）
├── Directory.Packages.props       # 中央套件版本管理
├── WinCleaner.sln                 # Visual Studio / dotnet solution
├── LICENSE                        # MIT License
├── README.md / CHANGELOG.md / RELEASE_NOTES.md
├── docs/                          # 文件目錄（SPEC、USER_GUIDE、ARCHITECTURE、DESIGN、DEV_LOG）
├── src/WinCleaner/
│   ├── App.xaml / App.xaml.cs     # Host 啟動、DI 註冊、單一實例、全域例外攔截
│   ├── app.manifest               # DPI / Windows 11 相容性宣告
│   ├── Assets/                    # WinCleaner.ico、WinCleaner.png
│   ├── Controls/                  # TreemapControl（自繪 FrameworkElement）
│   ├── Helpers/                   # AtomicFileWriter、ByteSizeFormatter、Converters
│   ├── Models/                    # 領域資料模型與設定 DTO
│   ├── Services/
│   │   ├── Interfaces/            # 所有服務介面
│   │   ├── Scanners/              # System、Browser、Developer、Smart、Custom、DuplicateFileDetector
│   │   ├── Deletion/              # DeletionService、RecycleBinHelper、QuarantineService
│   │   ├── DiskAnalysis/          # DirectoryAnalyzerService、NtfsMftScanner
│   │   └── ...                    # Settings、Theme、WindowState、SingleInstance、Elevation、Exclusion、History、Logger
│   ├── Strings/                   # 繁體中文 Resources.resx 與 Designer
│   ├── Styles/                    # BaseStyles.xaml、Themes/
│   ├── ViewModels/                # MainViewModel 與各頁面 ViewModel
│   └── Views/                     # MainWindow 與各頁面 XAML
└── tests/WinCleaner.Tests/        # 核心邏輯與解析器單元測試
```

---

## 3. 分層架構圖

```mermaid
flowchart TD
    UI["Views (WPF XAML)"] --> VM["ViewModels (CommunityToolkit.Mvvm)"]
    UI --> CTRL["Controls (TreemapControl)"]
    VM --> IF["Services/Interfaces"]
    IF --> SCAN["Scanners\nSystem / Browser / Developer / Smart / Custom"]
    IF --> DEL["Deletion Engine\nDeletionService / RecycleBinHelper / QuarantineService"]
    IF --> DISK["Disk Analysis\nDirectoryAnalyzerService / NtfsMftScanner"]
    IF --> INFRA["Infrastructure\nSettings / Exclusion / Theme / WindowState / History / Elevation / Logger"]
    SCAN --> EXCL["ExclusionService\nSpan 零配置比對 + 硬保護"]
    SCAN --> DUP["DuplicateFileDetector\n三階段雜湊管線"]
    DISK --> EXCL
    DEL --> IO["Win32 COM / FileSystem"]
    DISK --> IO
    INFRA --> JSON["AtomicFileWriter\n+ WinCleanerJsonContext"]
```

---

## 4. 啟動生命週期與依賴注入

由 `App.xaml.cs` 負責協調：

1. **單一實例檢查**：`SingleInstanceService.TryAcquire()`（具名 `Mutex`）。若已有實例，透過 Named Pipe 喚醒原視窗並退出。
2. **全域例外攔截**：掛載 `DispatcherUnhandledException`、`AppDomain.CurrentDomain.UnhandledException` 與 `TaskScheduler.UnobservedTaskException`。
3. **Host 與 DI 建置**：
   - 註冊 `FileLoggerProvider`（`Channel<string>` 背景非同步批次寫入，跨日輪替）。
   - 所有核心服務、掃描器、`MainViewModel`、`MainWindow` 皆以 `Singleton` 註冊。
4. **設定載入與按需自動提權**：
   - 載入 `settings.json`。
   - 若 `StartAsAdministrator == true` 且目前非管理員：先釋放 Mutex，呼叫 UAC `runas`；若使用者取消 UAC，嘗試重新取得 Mutex，若已被其他實例搶佔則喚醒既有視窗並退出。
5. **資料預載與主題初始化**：載入 `exclusions.json`、`custom_rules.json`、`cleanup_history.json`，初始化 `ThemeService`。
6. **視窗顯示與退出**：啟動 Named Pipe 監聽；`OnExit` 同步等待 `settingsService.SaveAsync()`、`IDisposable` 釋放與 `_host.StopAsync(2s)`。

---

## 5. 核心效能與底層技術

### 5.1 低配置檔案枚舉與受控平行掃描
- `DirectoryScanHelper`、`SmartAnalyzerScanner`、`CustomScanScanner` 與 `DirectoryAnalyzerService` 皆改用 `System.IO.Enumeration.FileSystemEnumerable<T>` 迭代式走訪，避免遞迴爆堆疊與大量 `FileInfo` 配置。
- 統一跳過 `ReparsePoint`（符號連結／連接點）以防止無窮迴圈與誤刪目標資料。
- 頂層目錄受控平行掃描（併發上限 4），掃描進度回報以 100ms 節流避免飽和 UI Dispatcher。

### 5.2 唯讀 NTFS `$MFT` 直讀引擎（`NtfsMftScanner`）
當滿足「**管理員權限 + NTFS 磁碟區 + 掃描根目錄**」時，`DirectoryAnalyzerService` 優先呼叫 `NtfsMftScanner.TryScanVolume`：

```mermaid
flowchart LR
    A["CreateFileW (\\\\.\\X:)\n唯讀開啟"] --> B["FSCTL_GET_NTFS_VOLUME_DATA\n取得磁區與 MFT 資訊"]
    B --> C["解析 Record 0\n$DATA Data Runs"]
    C --> D["4 MB 分塊循序讀取 $MFT\n套用 USA Fixup"]
    D --> E["解析 $FILE_NAME 與 $DATA\n合併擴充記錄大小"]
    E --> F["迭代式重建 DiskTreeNode"]
```

- 任何異常（非 NTFS、權限不足、I/O 錯誤）皆會記錄警告並無縫退回 `FileSystemEnumerable<T>`。
- `ApplyFixup`、`DecodeDataRuns` 與 `DataRun` 以 `internal` + `InternalsVisibleTo("WinCleaner.Tests")` 開放單元測試驗證。

### 5.3 三階段重複檔案偵測（`DuplicateFileDetector`）
1. **大小分組**：僅針對檔案大小相同且數量 ≥ 2 的候選群組進行後續計算。
2. **部分快速雜湊**：檔案小於 192 KB 直接進入完整雜湊；其餘取前／中／後各 64 KB 搭配 `ArrayPool<byte>.Shared` 計算零配置 64-bit 雜湊。
3. **完整 SHA-256**：使用 `SHA256.HashData` + `stackalloc` + `HashKey32` 結構體與 `FileOptions.SequentialScan`，降低 GC 與磁碟隨機 I/O。

### 5.4 零配置白名單比對（`ExclusionService`）
- 規則更新時重建不可變的預編譯快照：精確路徑 `HashSet`、已補齊分隔符的目錄前綴陣列、預編譯 `Regex`（設定 100ms 逾時，逾時保守視為排除）。
- 熱路徑提供 `IsExcludedNormalized(ReadOnlySpan<char>)`，搭配 `HashSet<string>.GetAlternateLookup<ReadOnlySpan<char>>()` 與 `Span` Regex，避免大量字串配置。

### 5.5 輕量化空間視覺化（`TreemapControl`）
- 繼承 `FrameworkElement` 直接覆寫 `OnRender(DrawingContext)` 繪製 Squarified Treemap。
- 凍結筆刷資源、設定 2 DIP 縮放重繪門檻，並以輕量幾何命中測試處理滑鼠懸停、點擊與右鍵選單。

### 5.6 原子寫入與序列化
- `WinCleanerJsonContext` 以 `System.Text.Json` Source Generator 編譯期產生序列化程式，並啟用 `JsonNumberHandling.AllowNamedFloatingPointLiterals`（相容視窗座標初始值 `double.NaN`）。
- `AtomicFileWriter` 執行「寫入 `.tmp` → `FlushAsync` → `File.Move(overwrite: true)`」，降低當機或斷電導致 JSON 檔案毀損的風險；解析損毀時提供備份工具保留原始檔案。

### 5.7 非同步批次日誌（`FileLoggerProvider`）
- 使用 `Channel<string>` 與單一背景寫入器搭配長連線 `StreamWriter` 非同步落盤。
- 內建跨日自動輪替、單檔 10 MB 切分與 14 天保留自動清除。

---

## 6. 執行緒模型與 UI 響應性

- 所有 I/O、掃描、雜湊、刪除與隔離操作皆在背景執行緒（`Task.Run` / `async`）執行。
- `CleanerViewModel` 的 `SearchText` 使用 180ms 防抖；清理或掃描完成後整批替換 `ObservableCollection<ScanItem>`，避免逐項觸發版面重排。
- COM `IFileOperation` 移至資源回收筒時明確建立並執行於 **STA 執行緒**，符合 Windows Shell 要求。

---

## 7. 建置、測試與發佈

### 單元測試範圍（`tests/WinCleaner.Tests/`）
- `AtomicFileWriterTests`：原子寫入、覆寫與損毀備份驗證。
- `ByteSizeFormatterTests`：容量單位格式化。
- `DuplicateFileDetectorTests`：三階段重複檔案偵測與保留策略。
- `ExclusionServiceTests`：硬保護路徑與規則比對（隔離於臨時目錄）。
- `NtfsMftScannerTests`：USA Fixup 與 Data Runs 二進位解碼。
- `SettingsServiceTests`：設定預設值、序列化（含 `NaN`）與往返讀寫。

### 常用指令
```powershell
dotnet restore WinCleaner.sln
dotnet build WinCleaner.sln
dotnet test tests/WinCleaner.Tests/WinCleaner.Tests.csproj

# 發佈框架相依（Non-Self-Contained）版本
dotnet publish src/WinCleaner/WinCleaner.csproj -c Release -r win-x64 --self-contained false -p:PlatformTarget=x64 -o artifacts/win-x64
dotnet publish src/WinCleaner/WinCleaner.csproj -c Release -r win-arm64 --self-contained false -p:PlatformTarget=arm64 -o artifacts/win-arm64
```
