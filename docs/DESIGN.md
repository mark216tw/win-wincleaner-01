# WinCleaner 系統設計文件

> 適用版本：v1.7.0

---

## 1. 核心設計原則與架構權衡

| 決策 | 選擇 | 理由與權衡 |
| --- | --- | --- |
| UI 框架 | WPF（而非 WinUI 3） | 成熟穩定、無 MSIX 封裝負擔、UAC 提權與檔案系統整合直接可靠 |
| 資料儲存 | 本機 JSON + 原子寫入 | 專案定位輕量離線工具，免 SQLite 額外依賴；搭配 `WinCleanerJsonContext` 兼顧效能與可讀性 |
| 刪除預設行為 | 移至資源回收筒 | 安全優先；提供同磁碟機隔離區與二次確認的永久刪除作為進階選項 |
| 隔離區位置 | `X:\.WinCleanerQuarantine\` | 同磁碟機僅修改目錄指標，避免跨磁碟搬移造成大量 I/O；缺點是暫不釋放該磁碟空間 |
| 權限策略 | 預設一般權限，按需提權 | 降低日常使用風險；提供可選「預設以系統管理員啟動」給進階使用者 |
| 瀏覽器鎖定處理 | 跳過並提示，不強制結束 | 避免使用者遺失未儲存分頁或表單資料 |
| `pnpm store` | 僅提示指令，不直接刪除 | pnpm 使用硬連結共用結構，直接刪除會破壞專案 `node_modules` 或產生誤導性的容量估算 |

---

## 2. 主要資料模型與本機 Schema

所有 JSON 檔案位於 `%AppData%\WinCleaner\`（隔離區索引除外）。

### 2.1 掃描與風險模型
- `RiskLevel`：`Safe`（安全可刪）、`Review`（建議確認）、`Caution`（謹慎保留）。
- `ScanCategory`：`TempFile`、`RecycleBin`、`ThumbnailCache`、`WindowsUpdateCache`、`ErrorReport`、`BrowserCache`、`DeveloperCache`、`LargeFile`、`DuplicateFile`、`OldFile`、`EmptyFolder`、`OldInstaller`、`Custom`。
- `ScanItem`：記錄 `Path`、`DisplayName`、`SizeBytes`、`Category`、`Risk`、`LastAccessTime`、`RequiresAdmin`、`IsSelected`、`Reason`、`ItemCount`。
- `DeleteResult`：記錄 `DeletedPaths`、`SucceededCount`、`SkippedCount`、`FailedCount`、`FreedBytes` 與略過／失敗明細。

### 2.2 應用程式設定（`settings.json`）
- `DisplayMode`（`System` / `Light` / `Dark`）
- `ColorTheme`（10 款獨立主題列舉）
- `DefaultDeleteStrategy`（`RecycleBin` / `Quarantine` / `Permanent`）
- `QuarantineRetentionDays`（預設 `7`）
- `StartAsAdministrator`（預設 `false`）
- 智慧分析門檻（大檔案 MB、久未存取天數等）
- `WindowStateSettings`：`Left`、`Top`（初始值 `double.NaN`，透過 `AllowNamedFloatingPointLiterals` 序列化）、`Width`、`Height`、`WindowState`。還原前檢查目前螢幕工作區，避免多螢幕拔除後視窗位於螢幕外。

### 2.3 隔離區索引（`<Drive>:\.WinCleanerQuarantine\index.json`）
- 每筆 `QuarantineEntry` 記錄：`Id`、`OriginalPath`、`StoredFileName`、`SizeBytes`、`QuarantinedAtUtc`、`IsDirectory`。
- **防損毀與鬼影清理**：
  - 寫入統一經由 `AtomicFileWriter`。
  - 若 `index.json` 解析失敗，先備份原檔（保留證據以利人工排查）再重建空索引，避免靜默覆蓋孤兒檔。
  - 讀取時檢查磁碟實體是否存在，自動過濾並記錄鬼影條目。
- 跨磁碟區搬移（`0x80070011`）會明確記錄並跳過，不執行高成本的複製＋刪除。

### 2.4 清理歷史與摘要（`cleanup_history.json`）
- `CleanupHistoryState`：累計已釋放位元組數、最近一次掃描摘要與歷史條目（`CleanupHistoryEntry`）。

---

## 3. 安全刪除與隔離區流程設計

```mermaid
flowchart TD
    START["使用者點擊清理 / 刪除"] --> CHECK{"檢查刪除策略"}
    CHECK -->|RecycleBin| RB["STA 執行緒呼叫 COM IFileOperation\n整批移至資源回收筒"]
    RB -->|整批成功| STAT["彙整 DeleteResult\n更新清理歷史與 UI"]
    RB -->|部分/整體失敗| RB_FB["以 HashSet 排除已移走項\n逐檔重試並記錄失敗原因"]
    RB_FB --> STAT
    CHECK -->|Quarantine| Q["依磁碟機分組\n移動至 X:\\.WinCleanerQuarantine\\"]
    Q --> QIDX["每磁碟機單次載入\n並原子寫回 index.json"]
    QIDX --> STAT
    CHECK -->|Permanent| CONFIRM{"顯示二次確認對話框\n項目數 + 預計釋放容量"}
    CONFIRM -->|取消| ABORT["取消作業"]
    CONFIRM -->|確認| PD["逐項永久刪除\n鎖定/權限不足記錄並跳過"]
    PD --> STAT
```

單一檔案發生 `IOException`、`UnauthorizedAccessException` 或 `FileNotFoundException` 時，一律記錄日誌並歸類至略過／失敗明細，**絕不中斷整批作業**。

---

## 4. 白名單與硬保護設計

`ExclusionService` 採「不可變快照 + 硬保護不可覆蓋」雙層設計：

1. **硬保護清單（Hard-Protected，內建不可移除）**：
   - `%SystemRoot%\System32`、`SysWOW64`、`WinSxS`、`SystemApps`（動態透過環境與 `SpecialFolder.Windows` 建立）
   - `%AppData%\WinCleaner`（應用程式自身設定與日誌）
   - 磁碟機根目錄（如 `C:\`、`D:\`）
   - 各磁碟機隔離區（`\.WinCleanerQuarantine\`）
2. **使用者規則**：
   - 精確檔案路徑（大小寫不敏感 `HashSet`）
   - 目錄前綴（已正規化補齊結尾分隔符，避免 `C:\Foo` 誤匹配 `C:\FooBar`）
   - 萬用字元（轉譯為預編譯 `Regex`，套用 `100ms` 逾時防護；逾時時保守回傳 `true` 排除該檔案，避免誤刪）

---

## 5. 外觀、主題與 UI/UX 設計

- **獨立雙維度主題系統**：`DisplayMode`（跟隨系統／淺／深）與 `ColorTheme`（10 款配色）彼此正交。
- **即時套用**：`ThemeService` 動態替換 `Application.Current.Resources.MergedDictionaries` 並使用 WPF `DynamicResource` 綁定所有色彩與筆刷。
- **10 款主題顏色**：黃色護眼、經典藍、森林綠、暮色紫、中性灰、珊瑚紅、日落橘、海洋青、櫻花粉、靛夜藍（每款皆同時定義淺色與深色色票，下拉選單內建 12×12 圓形色票預覽）。
- **視覺一致性**：
  - 間距採 4 的倍數，卡片圓角 `CornerRadius="8"`。
  - 空狀態、載入中、錯誤／警告狀態均有獨立畫面與操作入口。
  - 可點擊元素具 `AutomationProperties.Name`，圖示按鈕具 `ToolTipService.ToolTip`。
  - 左上角標題圖示直接讀取 256×256 `WinCleaner.png` 並啟用 `HighQuality` 縮放，避免 `.ico` 選錯小幀造成模糊。

---

## 6. 安全性與隱私邊界

- **零網路連線**：程式碼不含任何 HTTP 用戶端、遙測或自動更新連網邏輯。
- **防符號連結攻擊／迴圈**：掃描器全面跳過 `FileAttributes.ReparsePoint`。
- **防設定檔毀損**：所有寫入均採 `AtomicFileWriter`；隔離區損毀索引會先備份再重建。
- **日誌保留限制**：`FileLoggerProvider` 採跨日輪替、單檔 10 MB 切分、14 天自動清除，避免日誌本身無限增長。

---

## 7. 已知限制與未來規劃

- **硬編碼字串遷移**：部分 ViewModel 與 `App.xaml.cs` 繁中訊息尚未全部抽離至 `Strings/Resources.resx`，待多語系需求時統一遷移。
- **實機互動驗證**：`v1.5.0`～`v1.7.0` 新增之管理員 NTFS `$MFT` 實測、COM `IFileOperation` STA 行為、開發者快取彙整畫面仍建議於 Windows 11 實機完整手動走過。
- **未來擴充候選**：SQLite 清理歷史查詢、自訂規則匯入／匯出、系統匣排程掃描與 Windows 通知、多語系（英文等）。
