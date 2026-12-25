# 從 fork 移植到 upstream 1.8.91 的盤點

分支：`port/upstream-1.8.91`，建立於 upstream `v1.8.91`（`48568751`）。
fork 的 `main` 是 upstream 1.6.2 加上 fork commit；共同祖先為 `8d85c867`。upstream 之後改用 `net10.0-windows`、自有的 `engine/KillerPdf.Engine`（取代 PdfSharpCore），並將根目錄的 partial class 拆到 `Features/`、`Shell/`、`Controls/`，所以改為逐項移植，不做 `git merge`。

fork 自有 commit：`f2bc1a7` CJK 與 Edge 相容、`781558a` 發佈 workflow、`9a1a92c` 專案狀態、`46f2081` 原生 WPF 手寫簽名、`ac1e426` 辦公流程與繁中介面、`35ad4d3` workflow 改用 Node.js 24、`3f459d9` 無書籤 PDF 存檔修正、`c2d0916` 新增文字工具可拖曳已放置內容。`8d85c867..main` 其餘 commit 是 upstream 1.6.1／1.6.2 的工作，1.8.91 已包含。

狀態欄：**已涵蓋** = upstream 已有同等功能；**部分** = upstream 有一部分；**無** = upstream 沒有。

## 繁中用語

| # | 功能 | upstream 1.8.91 | 移植計畫 |
|---|---|---|---|
| 1 | fork 改過的 11 個既有用語：頁面上移／下移、螢光筆、手寫簽名、清除註解、匯出相容 PDF 副本、旋轉／縮放、頁碼與浮水印、憑證簽署…、使用簽名、列印頁碼提示 | 無（沿用舊譯） | 移植：保留 upstream 的 key，值改為 fork 用語 |
| 2 | 雙方都有、用語不同的 10 個 key（全形標點：連結確認、移除連結、列印進度等） | 部分 | 移植 fork 用語。例外：`Str_TT_DocInfo` 保留 upstream 的 F4（快捷鍵已改）；`Str_Print_Preparing` 保留 upstream 的 `{0}／{1}` 佔位符 |
| 3 | 全形標點與「註解」等用詞一致化（fork 新字串一律用全形「：？（）」） | 部分（upstream 譯文混用半形） | 移植：對 upstream zh-TW 做一次全形標點與用詞一致化，不更動佔位符、快捷鍵與檔案篩選格式 |
| 4 | 約 60 個 fork 新增的 key，用來在地化寫死的英文（簽署對話框、列印、文字編輯狀態列等） | 已涵蓋（upstream 用自己的 key 在地化同一批文字） | 不移植 key；只把 fork 用語套到 upstream 對應的 key |
| 5 | 依 Windows 顯示語言預設繁中 | 已涵蓋（`LocaleManager.LocaleForCulture`，含 zh-TW/HK/MO/Hant） | 不需移植 |

## 填寫與簽名

| # | 功能 | upstream 1.8.91 | 移植計畫 |
|---|---|---|---|
| 6 | 插入日期：預設西元 `yyyy/MM/dd`，可勾選民國年 `115/10/03` | 無 | 移植 `OfficeFill`（日期對話框＋預設文字放置），加單元測試 |
| 7 | 插入 ✓ 勾選記號 | 無 | 移植（與日期共用放置流程） |
| 8 | 原生 `InkCanvas` 手寫簽名：保留觸控筆取樣、點一下也留點、固定筆寬、關閉長按／輕拂手勢 | 無（仍是滑鼠事件畫 `Polyline`） | 移植 `SignatureInkCanvas.cs`；`build/test-signature-ink.ps1` 改寫成 xUnit 測試 |
| 9 | 簽名視窗：復原上一筆、取消、較大畫布與按鈕 | 無 | 移植到 `Shell/Signing.cs` |
| 10 | 簽名預設不存到本機：勾選「儲存在這台電腦供下次使用」才保存；匯入圖片時詢問 | 無（一律保存） | 移植 |
| 11 | 「新增文字」工具：拖曳已放置的文字、日期、✓、簽名即可移動；雙擊重新編輯；只有點空白處才新增；編輯框上方的移動把手；單純點選不標記為未儲存 | 無（每次點擊都新增文字框） | 移植到 `Controls/Viewer/PdfViewer.Annotations.cs`、`PdfViewer.TextEditing.cs` |
| 12 | 注音等輸入法組字時，Enter／Esc／方向鍵交給輸入法，不會提前完成或取消編輯 | 無 | 移植（`TextCompositionManager` 事件） |
| 13 | Enter 換行、Ctrl+Enter 完成 | 已涵蓋（`EditableTextShortcutPolicy`） | 不需移植 |
| 14 | 保留文字前後空白（不 `Trim`） | 無 | 移植 |
| 15 | 表單：Tab 依版面由上而下、空白鍵／Enter 切換勾選與選項、唯讀欄位不可聚焦、「提示填表欄位」底色開關、依 `/Q` 對齊 | 無 | 移植到 `PdfViewer.Forms.cs` |
| 16 | 表單欄位寫入 Unicode 值與外觀（中文姓名、地址） | 已涵蓋（引擎嵌入字型寫入 Unicode 值） | 不移植；以繁中表單實測確認 |
| 17 | CJK 文字註解先轉成圖片再燒入，避免 PdfSharpCore 亂碼 | 已涵蓋（引擎以正黑體等字型 fallback 輸出可選取的向量文字） | 不移植（舊作法會讓文字無法選取）；實測確認 |

## 儲存、匯出與簽署

| # | 功能 | upstream 1.8.91 | 移植計畫 |
|---|---|---|---|
| 18 | 原子化存檔（先寫暫存檔再替換，目標被占用時保留原檔） | 已涵蓋（`PdfEngineIntegration.ReplaceFileAtomically`，有測試） | 不需移植 |
| 19 | 存檔／另存／列印／匯出共用輸出快照；失敗時保留目前編輯與未儲存狀態；不重複燒入註解 | 架構不同（引擎改寫輸出流程） | 不移植程式碼；以 upstream 測試與實測確認行為 |
| 20 | 無書籤 PDF 編輯後無法儲存（`3f459d9`，空書籤根節點造成 xref 錯誤） | 不適用（PdfSharpCore 專屬問題） | 不移植；以無書籤 PDF 實測 |
| 21 | 偵測 Edge／Adobe 易顯示空白的來源 PDF、清除 PDF/X 標記、一般存檔前改建議匯出相容副本 | 無 | 暫不移植：成因是 PdfSharpCore 丟掉 OutputIntents 但保留 PDF/X 標記。需要用原本在 Edge 變空白的 PDF 測 upstream 引擎，仍有問題再移植 |
| 22 | 「平面化」改為「匯出相容 PDF 副本」：先說明後果、預設檔名加 `-compatible`、不得覆寫目前檔案、不清除未儲存狀態 | 部分（有 Save Flattened） | 移植用語、說明與不覆寫原檔的檢查 |
| 23 | 工具列「儲存」直接存回原檔（不再詢問覆寫或另存） | 無（upstream 會詢問） | 隨辦公工具列移植：工具列「儲存」與 Ctrl+S 同一路徑；保留 upstream 的「另一窗格也有未儲存修改」警告 |
| 24 | 憑證簽署：有未儲存修改時先另存待簽文件、輸出不得覆寫來源、覆寫前確認、對話框可捲動 | 無 | 移植到 `Controls/SignDocumentDialog.cs`、`Shell/DirtyTracking.cs` |

## 列印

| # | 功能 | upstream 1.8.91 | 移植計畫 |
|---|---|---|---|
| 25 | 頁碼範圍接受全形數字、全形逗號與連字號、頓號「、」；反向、超界、缺端點或多餘逗號都視為無效並禁止列印 | 部分（已拒絕無相符頁，但不接受全形，反向會自動對調、超界會截斷） | 移植 `Services/PrintPageRange.cs` 與測試，`PrintPreviewWindow` 改用它 |
| 26 | 預覽在取不到紙張時以 A4 為準；繁中介面邊界以毫米顯示 | 部分（已顯示紙張名稱與尺寸；後備為 Letter，邊界只用英吋） | 移植 A4 後備與毫米邊界標籤 |

## 介面

| # | 功能 | upstream 1.8.91 | 移植計畫 |
|---|---|---|---|
| 27 | 依工作分組的辦公工具列：檔案、閱讀、填寫與簽名、註解、整理頁面；窄視窗放進「更多」；底部顯示「已儲存／尚未儲存」 | 無 | 移植 `OfficeToolbar.cs`，改接 upstream 的指令，並把 upstream 新工具（圖形、量測、表單欄位、比較等）放進對應分組 |
| 28 | Esc 不會關閉主視窗 | 部分（有工具時回到選取；已是選取時仍關閉程式） | 移植 |
| 29 | 首次啟動預設淺色主題、藍色重點色、不加顆粒紋理 | 無（深色、綠色、顆粒開啟；已可在設定切換顆粒） | 移植，只影響沒有設定檔的新使用者 |
| 30 | 全域放大字級與按鈕（14pt、最小高度 36）、側欄切換條 36px、設定面板 300px | 部分（upstream 已重新設計介面，並有介面縮放） | 不移植全域尺寸；辦公工具列本身使用大按鈕 |
| 31 | 縮圖頁碼標籤在地化 | 已涵蓋（`Str_PageLabel`） | 不需移植 |

## 專案與發佈

| # | 項目 | upstream 1.8.91 | 移植計畫 |
|---|---|---|---|
| 32 | GPLv3 署名與 fork 說明：README 的 fork 說明、CHANGELOG fork 條目、`OFFICE_UX.md`、`OFFICE_UX_VALIDATION.md`、`PROJECT_STATUS.md` | 無 | 移植並改寫為 1.8.91 基底；保留 upstream LICENSE 與歷史紀錄 |
| 33 | `build-release.yml`：推 tag 時建置並發佈 GitHub Release | 無（upstream 有自己的 release-sync） | 改寫為 .NET 10 建置；upstream 的 chocolatey、winget、nuget-engine、release-sync workflow 加上 `github.repository == 'SteveTheKiller/KillerPDF'`，避免在 fork 執行 |
| 34 | 版本號 `1.6.3-office-ux` | — | 改為 `1.8.91-office-ux`（檔案版本 `1.8.91.0`） |
| 35 | `build/test-office-workflow.ps1`、`build/test-signature-ink.ps1` | — | 舊腳本綁定 net48 與 PdfSharpCore，改寫成 `KillerPDF.Tests` 的 xUnit 測試 |

## 需要使用者決定

1. **.NET 10**：一般安裝版需要 .NET 10 Desktop Runtime（安裝程式會提示）；可攜版自帶 runtime。建置需要 .NET 10 SDK（`global.json` 指定 10.0.400），本機目前只有 SDK 8.0.426。
2. **不移植的 fork 項目**：#17 CJK 轉圖片、#19 輸出快照程式碼、#20 xref 修正、#21 Edge 偵測（待實測）、#30 全域放大字級。
3. **辦公工具列**：取代 upstream 工具列成為預設，並在設定提供「使用原版工具列」切換；或完全取代。
4. **自動更新**：upstream 的更新檢查與 About 連結指向 SteveTheKiller/KillerPDF。fork 版若跟著提示更新，會被換成官方版而失去客製化。fork 1.6.3 也有同樣情況，本次先不改，另行決定。

## 移植順序

1. zh-TW 用語覆寫（#1–3）
2. 小功能：日期與 ✓（#6–7）、列印範圍與 A4／毫米（#25–26）、Esc（#28）、首次啟動預設（#29）、保留空白與輸入法防護（#12、#14）
3. 手寫簽名（#8–10）、憑證簽署防護（#24）、相容副本（#22）
4. 新增文字工具拖曳（#11）、表單鍵盤與提示開關（#15）
5. 辦公工具列（#27、#23）
6. 文件與 workflow（#32–35）
7. 建置並執行 `KillerPDF.Tests`、引擎測試與新測試

## 使用者決定（2026-10-23）

使用者同意上述建議：接受 .NET 10、不移植清單照建議、辦公工具列為預設並保留切回原版、自動更新先不改；.NET 10 SDK 10.0.402 由使用者自行安裝。完成後合併到 `main`。

## 移植結果

| # | 結果 | Commit |
|---|---|---|
| 1–3 | 已移植。工具列用語與連結、簽署相關字串改為 fork 用語；71 處標點與「註釋→註解」一致化；另修正 upstream 把「位置」譯成「職稱」、四角方位不一致。Transform 已含傾斜與透視校正，改譯「旋轉／調整」；「平面化」在工具列縮短為「匯出相容副本」以免斷行。 | `4c5f8c5e`、`71eaad76`、`4d5c8ca3` |
| 4 | 依計畫：fork 用語套到 upstream 對應的 key（狀態列、印表機、簽署訊息等 25 處）。 | `4c5f8c5e` |
| 5 | upstream 已涵蓋，未改動。 | — |
| 6–7 | 已移植。另加入頁面右鍵選單的「日期」「勾選記號」；民國年選擇會記住。日期／✓ 的文字框自動放寬為一行。 | `a22a90ce`、`e01cfc07` |
| 8–10 | 已移植。`build/test-signature-ink.ps1` 改寫為 `SignatureInkCanvasTests`。 | `3e1a509f` |
| 11 | 已移植（拖曳、雙擊重新編輯、移動把手、只點選不標記未儲存）。 | `ea4c48a4` |
| 12、14 | 已移植。 | `2a11f188` |
| 13 | upstream 已涵蓋，未改動。 | — |
| 15 | 已移植。/Q 對齊需要引擎提供欄位資訊，因此在 `PdfFormWidgetReader` 加入 `Alignment`（含引擎測試）。 | `3ddcb1d9` |
| 16 | upstream 已涵蓋；離屏流程確認中文表單頁面可存檔並重新開啟。 | — |
| 17 | 未移植轉圖片的作法。實測發現 upstream 遇到 ✓ 會讓整個存檔失敗，且漢字預設用簡體的微軟雅黑；改為加入符號字型後備，並在繁中環境優先使用微軟正黑體（fork 原本的 CJK 轉圖也以正黑體為第一順位）。 | `92cbff98` |
| 18–20 | upstream 已涵蓋或不適用，未改動。 | — |
| 21 | 暫不移植，待使用者提供在 Edge 變空白的 PDF 再實測。 | — |
| 22 | 已移植。 | `71eaad76` |
| 23 | 已移植（隨辦公工具列）。 | `4d5c8ca3` |
| 24 | 已移植。 | `dc32ce8e` |
| 25–26 | 已移植。A4／毫米依 Windows 地區是否為公制決定，而非只看繁中介面。 | `0ab69db4` |
| 27 | 已移植，並收錄 upstream 新工具（比較 PDF、形狀、測量、編輯表單欄位、匯出頁面圖片）。第一列合併檔案命令與分組分頁，只占兩列。 | `4d5c8ca3` |
| 28 | 已移植。 | `9f2e7e91` |
| 29 | 已移植。 | `dd3b85d1` |
| 30 | 未移植（使用者同意）。辦公工具列與簽名視窗本身使用較大按鈕。 | — |
| 31 | upstream 已涵蓋，未改動。 | — |
| 32 | 已移植：README fork 說明、CHANGELOG fork 條目、`OFFICE_UX.md`、`OFFICE_UX_VALIDATION.md`、`PROJECT_STATUS.md` 改寫為 1.8.91 基底。 | 本次文件 commit |
| 33 | 已移植：`build-release.yml` 先跑測試，再用原專案的 `build/build-portable.ps1` 打包未簽章的單一 `KillerPDF-Portable.exe`（使用者 2026-10-23 選擇單一 EXE）；upstream 的 Chocolatey、WinGet、NuGet、Release Sync 加上只在原專案執行的條件。打包與執行已在本機測試。 | `5c950862`、本次 workflow commit |
| 34 | 已移植：App 與引擎版本 `1.8.91-office-ux`（引擎專案要求兩者一致），組件版本仍為 1.8.91.0。 | 本次文件 commit |
| 35 | `test-signature-ink.ps1` 改為 xUnit；`test-office-workflow.ps1` 驗證的是 PdfSharpCore 的輸出快照，不適用新引擎，改以 upstream 測試、PDF 範例檢查與離屏介面流程驗證（見 `OFFICE_UX_VALIDATION.md`）。 | — |

## 後續修正：1.8.91-office-ux.1

發佈後的獨立程式碼審查找到 9 個移植引入的問題：表單簽名欄位無法用新簽名填入、新增文字工具會拖曳圖片、多頁檢視的 Tab 順序、空白鍵無法切換勾選、/Q 格式不標準時整頁欄位失效、結尾換行、待放置日期被清除、字元間距截斷日期、原版既有使用者被當成首次啟動。另有 4 個可疑處（「更多」中的選單定位、切換工具列時重建選單、輸入法旗標卡住、格狀檢視的欄位重繪）一併防範。修正在 `434b615e`、`280a3a59`、`758ef57e`、`0cb8984d`。

驗證結果（1.8.91-office-ux）：App 測試 464／464、引擎測試 1493／1493 通過；細節與尚待人工驗收的項目見 [OFFICE_UX_VALIDATION.md](../OFFICE_UX_VALIDATION.md)。

## 發佈版本：1.8.91-office-ux.2

`v1.8.91-office-ux.1` 的發佈建置在測試步驟失敗，沒有產生 Release；該 tag 保留不動。字型測試改為不切換共用的繁中偏好、缺字型時略過（`50f54720`），發佈 workflow 改為把失敗測試寫成公開註記（`2cd27056`）。程式本身與 .1 相同，以 `1.8.91-office-ux.2` 發佈。

## 發佈版本：1.8.91-office-ux.3

依實際使用回報新增的功能，不屬於舊版移植範圍：直書、勾選記號連續放置、文字框隨輸入自動加寬、繁中預設新細明體並記住使用者選的字型（`7d414892`）。細節見 CHANGELOG，本機驗證見 [OFFICE_UX_VALIDATION.md](../OFFICE_UX_VALIDATION.md)。

## 發佈版本：1.8.91-office-ux.4

新增的文字存檔後重新開啟仍可編輯（`2aabea56`）：存檔時把文字畫進自己的 Form XObject 並在 /PieceInfo 記錄設定與指紋，開啟時頁面未被其他程式修改才還原成文字框。細節見 CHANGELOG，本機驗證見 [OFFICE_UX_VALIDATION.md](../OFFICE_UX_VALIDATION.md)。

## 發佈版本：1.8.91-office-ux.5

修正 Adobe Reader 將新增的文字顯示為方框（`a52681ea`）：內嵌字型的編碼 CMap 原本同名，改為依內容命名。細節見 CHANGELOG 與 [OFFICE_UX_VALIDATION.md](../OFFICE_UX_VALIDATION.md)。

## 發佈版本：1.8.91-office-ux.6

修正辦公工具列「檔案 ▸ 最近的檔案」點了會當掉（`b3c5995b`）：選單改為傳入選單項目本身的點擊事件。細節見 CHANGELOG 與 [OFFICE_UX_VALIDATION.md](../OFFICE_UX_VALIDATION.md)。

## 發佈版本：1.8.91-office-ux.7

修正「檔案 ▸ 最近的檔案」清單一出現就關閉（`98f9978e`）：等「檔案」選單完全關閉、焦點回到按鈕後才開啟清單。細節見 CHANGELOG 與 [OFFICE_UX_VALIDATION.md](../OFFICE_UX_VALIDATION.md)。

## 發佈版本：1.8.91-office-ux.8 (從原專案 1.9.x 挑入的修正)

原作者的 1.9.0 到 1.9.2 換掉了繪製與列印引擎，並大幅改寫本分支依賴的文字編輯、存檔寫入與表單程式；試合併 v1.9.2 有 39 個檔案衝突。決定不整包合併，改為挑選適合台灣辦公文件需求、且能單獨套用的修正。目前挑入：

| 原專案提交 | 版本 | 內容 | 本分支提交 |
|---|---|---|---|
| `89cf2b1a`、`1b2358ae` | 1.9.0 | 已開啟的視窗只接手同一帳號與工作階段的開檔，pipe 限目前使用者，訊息限 32 KB 與 2 秒 | `5c3f6867` |
| `050427d6` | 1.9.2 | 附加頁面內容時保留指令分隔 | `5ef4407c`，測試改寫 `ed45a7a2` |
| `13c9ce52` | 1.9.2 | 復原/重做失敗時保留紀錄 | `d66cac91` |
| `008a0544` | 1.9.1 | 只改字級的表單欄位也會存檔 (手動移植) | `48ef4580` |

挑入的提交保留原作者為作者，訊息附原提交雜湊。原專案的部分測試使用 1.9 才有的 PdfPageContentReader 與 PdfPageRenderer，已改寫為 1.8.91 引擎可執行的檢查。原專案的版本只抓到 `refs/remotes/upstream-review/` 供比對，沒有設定 upstream remote。

## 發佈版本：1.8.91-office-ux.10 (從原專案 1.9.3 到 1.9.7 挑入的修正)

1.8.91-office-ux.9 已打 tag，但 GitHub 建置在系統管理員權限下的開檔交接測試失敗，沒有發佈；補上 `28a85d49` 後以 1.8.91-office-ux.10 發佈。

原作者 v1.9.2 之後到 v1.9.7 共 1639 個提交，大多是介面改版與 1.9 才有的功能 (EPUB/DjVu、色彩管理、右鍵卡片、分頁改版)。逐一模擬套用到本分支後，挑入以下能單獨套用、也符合台灣辦公文件需求的修正：

| 原專案提交 | 版本 | 內容 | 本分支提交 |
|---|---|---|---|
| `6de8c011` | 1.9.3 | 地區設定為民國曆等非西元曆時，PDF 內部日期仍以西元寫入；本分支的可編輯文字紀錄也一併修正 | `31d728bf` |
| `c62d690d` | 1.9.6 | 接受時區只寫到小時的 PDF 日期，例如 `+08` | `31d728bf` |
| `d2d346b2` | 1.9.7 | 語言欄位為空字串的 PDF 可以編輯與合併 (#532) | `31d728bf` |
| `1fd77ac4` | 1.9.3 | 字型 CMap 串流補上名稱與字元集，增量存檔沿用原檔的 xref 格式 (Adobe 相容) | `31d728bf` |
| `99f7f190` | 1.9.3 | 自動字級的表單欄位正確存檔，並保留原本的框線與底色 (#477) | `31d728bf` |
| `8e8f0207`、`fc1242eb`、`29e17eab` | 1.9.3、1.9.6 | 合併接受沒有反向連結的 popup 註解、大小為 0 的 ArtBox 等頁框 (Excel 匯出)，以及把沒有標記的 PDF 併入有標記的 PDF (#455、#495) | `31d728bf` |
| `82f94f00` | 1.9.3 | 填滿的矩形列印時與畫面一致 (#474) | `31d728bf` |
| `aa00c421`、`848f61ac` | 1.9.0、1.9.7 | 刪除頁面或連結後把檔案整理成單一版本，舊內容不再留在檔案裡 | `319e8ac4` |
| `065c7014`、`66106d86`、`86611770`、`c5ee5379`、`669a5751`、`28a85d49` | 1.9.5 到 1.9.7 | `killerpdf://` 連結下載前先詢問網站，只連線到公開網路且不經 proxy，轉址到其他網站再問一次；開檔交接檢查 pipe 擁有者；OCR 語言資料改從固定版本下載 | `76979897` |
| `11c7acc2`、`8d8c5792` | 1.9.0、1.9.5 | 可攜版設定檔不會因一時讀不到或斷電而遺失；開檔失敗的檔案不列入最近的檔案 | `7925c049` |

與原專案不同的地方：

- 刪除後整理成單一版本時，本分支另外讓有 `/Perms` 的檔案 (例如 Adobe Reader 延伸權限的表單) 維持增量存檔。原專案從 1.9.1 起由重寫流程拒絕這類檔案，1.8.91 的重寫流程不會。
- 原專案用 1.9 頁面繪製器比對畫面的測試，改寫為直接檢查外觀串流與檔案內容；拿掉修正時這些測試會失敗。
- 未挑入：`fda9a131` (本分支的解析器不會走到那段修復)、`1e883988` (本分支沒有註解面板)、`065c7014` 的 Office 轉檔部分 (本分支沒有 Word/Excel 轉 PDF)、`8d8c5792` 的存檔失敗清理 (本分支的存檔流程沒有對應程式)。
- 影響：內網網站的 PDF，以及只能透過 proxy 上網的環境，無法再用 `killerpdf://` 連結開啟。

## 引擎換成原專案 v2.0.1 (2026-12-25，於 1.8.91-office-ux.12 發佈)

`engine/` 整個換成原專案 v2.0.1 的內容，取代原本 1.8.91 的引擎加逐項挑入。介面、辦公工具列與 PDFium 顯示都沒有動。

換引擎的原因：挑入單一修正越來越難，多半要手動改寫。本分支對引擎的自有修改只有 3 處，整個替換再補回比較省工。

### 本分支對引擎的修改

程式裡都標了 `Fork:`，對應的測試放在 `engine/KillerPdf.Engine.Tests/Fork/`。

| 位置 | 修改 | 測試 |
|---|---|---|
| `Signing/PdfDetachedSignatureWriter.cs`、`Signing/PdfSignatureOptions.cs` | 可見簽章的文字可指定內嵌字型，中文不會變成問號 | `SignatureAppearanceFontTests` |
| `Authoring/PdfEmbeddedTrueTypeFontFactory.cs` | 字型有用到自訂編碼對照表時，依內容命名，避免 Adobe Reader 顯示方框 | `EncodingMapNameTests`，另改原專案 `PdfEmbeddedTrueTypeFontFactoryTests` 的一個斷言 |
| `Documents/PdfFormWidgetReader.cs` | 表單對齊 `/Q` 格式錯誤時當作靠左或取最接近的值，不讓整頁欄位失敗 | `FormAlignmentTests` |
| `Documents/PdfContentRedaction.cs` (`IsOutlineAroundRegions`) | 塗黑時，只描邊的外框或格線如果沒有線條碰到塗黑範圍就保留，不必整頁轉成影像。於 1.8.91-office-ux.13 加入 | `RedactionOutlineTests`，另從原專案 `PdfContentRedactionTests.DetailInTheFillOrAtAnEdgeStillAsks` 移除 3 個外框案例 |

`TaiwanCalendarDateTests` 沒有對應的修改，只確認民國曆設定下日期仍以西元寫入。

專案檔的差異：

- `KillerPdf.Engine.csproj`：版本號跟著 App。排除 `Documents/PdfOnnxOcrRuntime.cs`，因此不需要 OnnxRuntime 與 System.Numerics.Tensors。Pkcs 沿用 9.0.21。
- `KillerPdf.Engine.Tests.csproj`：測試套件沿用本分支的版本。排除 6 個需要 CoreJ2K 或 OnnxRuntime 的測試檔。
- `third_party/OpenJPEG` 只放 win-x64 的 `openjp2.dll` 與授權文件。

### 下次升級引擎的步驟

1. 用原專案的標籤覆蓋 `engine/` 與 `third_party/OpenJPEG` 的上述檔案，保留 `engine/KillerPdf.Engine.Tests/Fork/`。
2. 補回上表的修改和 2 個專案檔的差異。
3. 建置，依錯誤調整 App。跑引擎與 App 的全部測試。
4. 打包可攜版。payload 清單有差異時，更新 `build/payload-files.txt`。

不必每版都跟，有需要的修正或功能時再升級。
