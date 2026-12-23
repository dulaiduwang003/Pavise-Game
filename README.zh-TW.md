<div align="center">

<a href="https://pavise.club/">
  <img src="docs/icon.png" width="88" height="88" alt="Pavise 標誌">
</a>

# PAVISE

[English](README.md) · [简体中文](README.zh-CN.md) · **繁體中文** · [Guia em português](README.pt-BR.md)

### 把資源留給遊戲

**免費、開放原始碼的 Windows 遊戲執行階段資源管理工具。**<br>
依遊戲與背景程式的狀態分配資源，讓現有硬體的效能更充分地用於當前對局。

**智慧背景治理 · 逐遊戲設定 · 診斷日誌**

[![License: GPL-3.0-only](https://img.shields.io/badge/license-GPL--3.0-d6b451?style=flat-square&labelColor=171a21)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/dulaiduwang003/Pavise-Game?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game/releases/latest)
[![GitHub downloads](https://img.shields.io/github/downloads/dulaiduwang003/Pavise-Game/total?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game/releases)
[![GitHub stars](https://img.shields.io/github/stars/dulaiduwang003/Pavise-Game?style=flat-square&labelColor=171a21&color=d6b451)](https://github.com/dulaiduwang003/Pavise-Game)

**[官方網站](https://pavise.club/) · [下載與更新](https://github.com/dulaiduwang003/Pavise-Game/releases/latest) · [使用教學](https://pavise.club/docs/) · [問題回報](https://github.com/dulaiduwang003/Pavise-Game/issues)**

</div>

> 在「設定 → 一般 → 介面語言」選擇「繁體中文」。本儲存庫提供原始碼、建置方式與可執行的回歸測試。正式版下載與更新說明見[發布頁](https://github.com/dulaiduwang003/Pavise-Game/releases/latest)。

<p align="center">
  <img src="docs/screenshots/overview-zh-TW.png" width="900" alt="Pavise 概覽介面">
</p>

## Pavise 是什麼

Pavise 在遊戲進行時協調背景負載、遊戲核心、關鍵執行緒、效能優先順序與電源設定。玩家可以依硬體與遊戲調整各項功能，也能查閱原始碼和診斷日誌，確認調整與還原結果。

## 對局時的背景治理

啟用守護並辨識到遊戲後，符合條件的普通背景程式會透過 Windows Job 共用三個邏輯處理器，並受到磁碟讀寫速率限制。支援的系統也會套用背景優先順序、效率模式與計時器管理。若拓撲不允許安全地選出三個處理器，就不強制限制到三個處理器。

智慧與競技模式在遊戲位於前景時都會治理符合條件的背景程式，包含有視窗的應用程式。切離遊戲後，智慧模式會解除治理，競技模式則會維持。遊戲本體、必要相依程式、已辨識的反作弊元件及手動白名單均受保護。對局結束後，Pavise 會依改動的所有權還原臨時設定。

## 功能一覽

各項功能依 Windows 版本、硬體、驅動程式與遊戲支援情況提供。操作方式見[使用教學](https://pavise.club/docs/v3/)。

| 分組 | 功能 |
| --- | --- |
| **守護與概況** | 守護總開關、智慧／競技模式、遊戲狀態、CPU／GPU／記憶體使用率、本局已治理的處理程序及暫停服務。支援的裝置會顯示 GPU 溫度與功耗指標，功耗依資料來源區分口徑。 |
| **背景治理** | 三個邏輯處理器 Job 與磁碟限速、優先順序、EcoQoS、計時器管理、限制傳遞最佳化下載與對局中的自動維護、相依程式保護、切換視窗與離開對局時的還原。 |
| **遊戲庫與辨識** | 掃描本機平台與遊戲、加入 EXE 或執行中的遊戲、自動加入遊戲庫、搜尋、重新命名、封面管理、移除遊戲、管理忽略清單。可匯出便攜預設，並預覽預設對另一款遊戲設定的影響後再匯入。 |
| **逐遊戲調校** | 強制接管、停用全螢幕最佳化、NVIDIA ReBAR、內顯插幀、逐遊戲顯示更新率、解析度與 HDR。顯示能力以遊戲視窗所在的螢幕為準。反作弊元件一律只保護。 |
| **核心排程與隔離** | 選擇整顆核心、P 核／E 核、CCD／快取網域或個別邏輯處理器，保留單一執行緒或補齊 SMT，設定整核避讓，儲存或還原核心範圍。 |
| **效能與執行緒優先順序** | 逐遊戲控制效能優先順序和遊戲執行緒優先順序。可指定整款遊戲或關鍵執行緒。遊戲在前景持續高負載時，Pavise 會提早辨識主邏輯執行緒。若一到兩條工作執行緒在兩段取樣中都反覆排隊，讓主邏輯與畫面提交執行緒同時等候，Pavise 可將這些工作執行緒的優先順序從一般提高一級。算繪執行緒親和性可選自動雙核或手動方式，也可設定整核避讓。 |
| **對局電源** | 保持原電源計畫、由 Pavise 排程或指定現有計畫。支援 AC／DC 參數、核心停駐、EPP、睿頻、筆記型電腦廠商效能模式（聯想 SmartFan、ASUS G-Helper、藍天 InsydeDCHU）與原值還原。 |
| **計時器與記憶體** | 全域計時器解析度，計時器恆定節拍（「環境」頁開關，寫入三項開機設定，需重新開機生效，關閉即還原），對局高精度計時器請求與讀回，待命記憶體清理的預設或自訂門檻，手動記憶體回收。 |
| **遊戲輸入法** | 在「環境」頁開啟「入局切換美式鍵盤」，預設關閉。開啟後從下一局生效。Pavise 最多等候 15 秒，待遊戲視窗進入前景後向它請求切換到「英文（美國）／美式鍵盤」，每局最多一次。離開遊戲時如果仍在使用 Pavise 切換的配置，就恢復入局前的輸入法。缺少美式鍵盤時，卡片提供「新增美式鍵盤」。診斷日誌會記錄切換和恢復結果。 |
| **圖形與呈現** | 逐遊戲 NVIDIA 最高效能優先（預設關閉，寫入該遊戲的驅動程式設定，下次啟動生效，離開對局和結束 Pavise 後都保留，只在關閉此項、把遊戲移出遊戲庫、解除安裝或重設設定時還原）、NVIDIA OpenGL 驅動程式執行緒最佳化（內建開啟：偵測到遊戲使用 NVIDIA OpenGL 後，離開對局時把該遊戲驅動程式設定裡的「執行緒最佳化」設為開，下次啟動生效；只在把遊戲移出遊戲庫、解除安裝或重設設定時還原。i9-13900K 實測 Xonotic 在 20% 背景負載下從約 690 幀穩定到約 745 幀）、著色器快取容量、關閉背景遊戲錄製。 |
| **顯示卡超頻** | 「超頻」頁預設隱藏，在「設定 → 高級功能」開啟「顯示超頻頁」。支援 NVIDIA 和 AMD 獨立顯示卡，可調核心與顯示記憶體時脈、核心電壓、功耗上限、溫度上限、鎖頻，風扇可設自動、固定轉速或曲線；NVIDIA 另可編輯電壓-頻率曲線和降壓。5 個可命名設定檔一鍵切換，可選 Pavise 啟動時套用超頻，頁內即時顯示時脈、溫度和功耗曲線。設定被其他軟體改掉時自動改回。驅動程式重設或異常結束後自動還原預設並暫停超頻，確認穩定後手動解除；結束 Pavise 時還原預設。 |
| **系統增強** | VBS、記憶體完整性、Hypervisor 啟動、CPU 基礎和擴充軟體緩解措施、交流電源下的音訊喚醒及多媒體排程。變更安全功能可能降低防護、影響 Hyper-V 或 WSL2，套用與還原後可能要重新啟動。 |
| **一鍵設定** | 在「環境」頁選擇「推薦」或「極限」預設，逐項檢視設定和代價後一次套用，也可復原本次一鍵設定。推薦包含背景治理、效能優先順序、遊戲執行緒提升、託管對局電源、關閉 Game DVR 背景錄製、視窗化遊戲最佳化和系統增強；極限另加開局暫停 Windows Update 服務、提高 CPU 閒置門檻、計時器恆定節拍和停用多餘的核心追蹤工作階段。需重新開機的項目會另外標出。 |
| **效能實驗室** | 支援的 GPU 時脈與功耗限制設定、CPU 閒置原則，以及狀態驗證與還原。 |
| **顯示卡名稱** | **用途**：讓遊戲把顯示卡認成選定的型號。部分遊戲（如《三角洲行動》）依顯示卡型號選擇著色器等級，偽裝成低階型號（如 GTX 1050 Ti）後在遊戲內重新編譯著色器，遊戲會改用較輕的著色器，有玩家回報幀數提升約 60，代價是部分畫面細節可能變少；是否有效取決於遊戲如何辨識顯示卡。想回到原本的著色器，選「不偽裝」後再重新編譯一次。**用法**：可選擇修改符合條件的獨立顯示卡在 Windows 中顯示的名稱，或還原原名。套用後依提示重啟驅動程式，遊戲準備或執行中停用此操作。 |
| **白名單與保護** | 在「處理程序規則」頁管理。依執行中的處理程序、服務及 EXE 新增名稱、路徑或相依程式保護。可檢視 Windows 系統元件、遊戲平台、反作弊、網遊加速器、輸入和音訊驅動鏈及直播工具的保護狀態。 |
| **英雄聯盟與 WeGame** | 英雄聯盟專屬設定、附屬處理程序治理和還原、對局無頭模式、大廳介面還原、外掛檢查、登入和更新相依程式保護。 |
| **系統健檢** | 檢查 CPU 拓撲、顯示卡與驅動程式、記憶體、顯示器、電源、輸入鏈、儲存裝置、網路和 GPU 中斷。可檢視取樣證據、可用修復及還原記錄。 |
| **一般設定與維護** | 開機啟動、偵測到遊戲後隱藏、離開對局的確認等待、著色器快取清理（每次清理前都會跳出確認，清理後各遊戲要重新編譯，第一局、第二局會明顯卡頓，只在驅動程式更新後花屏或卡頓時使用）、重設設定、保護還原記錄、異常結束後於下次啟動復原。 |
| **視窗與外觀** | 在外觀頁調整介面縮放、明暗主題、智慧／競技的獨立配色、背景和動效。可從系統匣開啟、隱藏或離開程式。 |
| **診斷日誌與 AI 調校** | 檢視警告、錯誤和執行資訊，複製所選記錄或匯出完整原始日誌。AI 調校提示詞包含本機資訊、功能目錄、現有設定及使用者的調校目標。 |
| **MCP 服務** | 在「設定 → AI」啟用。服務預設關閉，只在本機 `127.0.0.1` 監聽，連線須提供金鑰。可讀取本機資訊與設定、調整支援的功能、匯入或匯出逐遊戲預設，並建立設定檢查點及回復指定遊戲。 |
| **更新、關於與支援** | 版本資訊、更新說明、官方網站、原始碼和支援。程式內可檢查更新、驗證簽章、下載、安裝或取消。還原與解除安裝時會處理現有的還原記錄。 |

### 裝置中斷

「裝置中斷」頁預設隱藏，在「設定 → 高級功能」開啟「顯示裝置中斷頁」。在該頁為支援的裝置手動選擇邏輯核心。選取裝置和邏輯核心，在對局外點「套用分配」。Pavise 會寫入並回讀設定，再重新啟動這台裝置，讓新分配立即生效。裝置會短暫中斷：顯示卡黑屏幾秒，網路卡短暫斷線，USB 控制器可能短暫失去鍵盤滑鼠。裝置無法立即重新啟動時，Pavise 會自動還原原值，不會留下要重新開機才生效的變更。

符合條件的 PCI/PCIe 顯示卡、網路卡、USB 主機控制器、音訊控制器和音效卡、影像擷取卡、序列埠及平行埠可手動選擇核心。Pavise 會核對裝置類別和 Windows 目前分配的中斷，確認裝置獨佔單一中斷並通過其他檢查後才開放選擇。儲存控制器、PCI 橋接器和根連接埠等受保護裝置維持唯讀，頁面會顯示原因。套用後若中斷分配超出所選 CPU 範圍或無法確認，可點「還原原值」。

MCP 可用 `list_interrupt_devices` 查看可分配的裝置、目前分配和唯讀原因（`read_only_reason`）。用 `preview_interrupt_assignment` 預覽，使用者在對話中同意後，用 `apply_interrupt_assignment`／`restore_interrupt_assignment` 分配或還原，本機不跳出確認。

## 使用前請了解

大多數功能在對局中生效，離開對局後依改動所有權自動還原。持久設定需依各項說明關閉或還原，部分操作須重新啟動電腦。刪除的檔案或清理的快取無法透過還原設定復原。

與其他會改寫處理程序優先順序或 CPU 親和性的工具同時使用，可能造成設定互相覆寫。Pavise 會依設定調整處理程序、服務、電源與登錄檔，也可能呼叫 PowerShell。請從官方管道下載並核對來源。若安全軟體阻擋操作，可先檢查診斷日誌與原始碼，再決定是否在安全軟體中允許。

實際效果取決於遊戲、硬體、驅動程式與背景負載。回報效能問題時，可在相同場景比較啟用前後的流暢度和操作回應。

## 下載與開始使用

執行環境為 **Windows 10 以上、.NET Framework 4.7.2 以上及系統管理員權限**。系統會略過本機不支援的功能。

| 下載方式 | 入口 |
| --- | --- |
| 官方完整 ZIP | [正式下載](https://pavise.club/changelog/#latest) |
| GitHub | [發布與下載](https://github.com/dulaiduwang003/Pavise-Game/releases/latest) |
| 夸克網盤 | [備用下載，請核對版本](https://pan.quark.cn/s/3c8c986b3ea4) |

1. 將完整 ZIP 解壓縮到固定資料夾，保留隨附檔案。
2. 以系統管理員身分啟動，加入實際執行遊戲的 EXE，檢查白名單和逐遊戲設定。
3. 選擇智慧或競技模式、背景治理與其他所需的功能，啟用守護後進入遊戲。
4. 離開對局後查看還原狀態。排查問題時，在「設定 → 一般 → 診斷日誌」匯出完整記錄。

更新前請先結束遊戲並正常離開舊版。程式內的更新入口是「關於 → 檢查與更新」。更新時會保留個人資料。

## 從原始碼建置

建置使用系統內建的 .NET Framework C# 編譯器和 Windows PowerShell，以及 Visual Studio Build Tools 的 MSVC x64 與 Windows SDK 工具 `link.exe`、`lib.exe`、`rc.exe`。指令碼會透過 vswhere 查找工具，也可以用 `PAVISE_MSVC_ENV` 指定環境指令碼。ETW 與 CPUID 目標檔預先由 Zig 編譯，正式建置會直接連結到 `Pavise.exe`。目錄與建置入口見[原始碼指南](docs/SOURCE-GUIDE.md)。

```bat
build.cmd -b prod
```

輸出為 `build\Pavise.exe`。建置會驗證實作與版本識別。需要用組件載入程式的測試可用 `build.cmd -b dev <輸出路徑> --il-only` 生成純 IL 版本。

## 測試

儲存庫附有回歸測試，涵蓋背景治理、設定讀取、對局與設定識別、有限重試、還原所有權、計時器及安全軟體辨識。統一測試入口如下。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/Run-PublicTests.ps1
```

## 回報與支援

回報時請附上 **Pavise 版本、Windows 版本、CPU／顯示卡、遊戲名稱、相關設定與重現步驟**。如需提供故障前後的記錄，可以在「設定 → 一般 → 診斷日誌」匯出完整日誌。

[回報問題](https://github.com/dulaiduwang003/Pavise-Game/issues) · [使用教學](https://pavise.club/docs/) · [更新記錄](https://pavise.club/changelog/)

由 **[bdth](https://github.com/dulaiduwang003)** 建立並維護。Pavise 永久免費，贊助完全自願。

巴西葡萄牙文在地化由 **Psyducks2** 貢獻。 [GitHub 個人頁面](https://github.com/Psyducks2) · [PR #35](https://github.com/dulaiduwang003/Pavise-Game/pull/35)

[自願贊助](https://pavise.club/support/) · [作者頁面](https://github.com/dulaiduwang003)

<p align="center">
  <img src="docs/wechat.png" width="220" alt="作者微信贊助 QR Code">
  <img src="docs/alipay.png" width="220" alt="作者支付寶贊助 QR Code">
</p>

本專案使用 [GNU GPL v3](LICENSE)，散布與著作權說明見 [NOTICE](NOTICE)。
