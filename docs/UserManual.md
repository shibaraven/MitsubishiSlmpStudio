# Mitsubishi SLMP Studio 使用說明書

版本日期：2026-07-03  
適用對象：設備工程師、電控工程師、產線維護人員、系統導入人員

## 1. 系統用途

Mitsubishi SLMP Studio 是一套用於三菱 PLC 的監控、讀寫、劇本自動控制與資料紀錄工具。系統透過乙太網路使用 SLMP / MC Protocol 3E 幀與 PLC 通訊，可用於現場調機、DIO 對應、資料收集、配方寫入、自動化劇本、告警監控與 Web Dashboard 長駐服務。

主要能力：

- 多台 PLC 連線與同步監控
- PLC Tag / DIO 管理
- GX Works 風格 IO LIST 監看
- 通訊診斷：Ping、TCP、SLMP Binary/ASCII、EndCode、原始 HEX
- 手動讀寫：Bool、Int16、UInt16、Int32、Real、Str
- 拖拉式劇本控制：條件、等待、寫入、脈衝、變數、計算、配方、DB、MQTT、OPC UA、HTTP
- MySQL 資料紀錄與配方管理
- Runtime Service 與 Web Dashboard
- Alarm Center、Scenario Debugger / Simulator
- MQTT Sparkplug、OPC UA Server、HTTP 整合
- 角色權限、操作稽核、Store-and-forward

## 2. 支援範圍

支援 PLC：

- MELSEC iQ-F / FX5U 系列 Profile
- MELSEC Q / L / iQ-R 系列 Profile
- PLC 端需支援並啟用 SLMP / MC Protocol 3E Ethernet 通訊

支援軟元件：

- 位元元件：`X`、`Y`、`M`、`L`、`F`、`V`、`B`、`S`、`SM`、`SB`、`DX`、`DY`、`TS`、`TC`、`SS`、`SC`、`CS`、`CC`
- 字元件：`D`、`W`、`R`、`ZR`、`SD`、`SW`、`Z`、`TN`、`SN`、`CN`

位址規則：

- FX5U 的 `X/Y` 依八進位
- Q/R/L/iQ-R 的 `X/Y` 依十六進位
- `D100.0`、`D100.15` 可作為 Bool bit 位址
- `D100` 也可作為整個 word 的 0/1 Bool 訊號

## 3. 環境需求

開發與操作環境：

- Windows 10 / Windows 11
- Visual Studio 2022
- .NET Framework 4.8
- PLC 與電腦在可通訊的網路環境

選配環境：

- MySQL 8.x 或相容版本
- MQTT Broker，例如 Mosquitto、EMQX
- OPC UA Client，例如 UaExpert
- 瀏覽器：Chrome、Edge

常用 Port：

- PLC SLMP / MC：依 PLC 端設定，範例常用 `2050`
- Runtime Web Dashboard：預設 `5055`
- MQTT：預設 `1883`
- OPC UA：預設 `4840`
- MySQL：預設 `3306`

## 4. 啟動方式

### 4.1 使用 Visual Studio 啟動 App

1. 開啟 `MitsubishiSlmpStudio.sln`
2. 將 `SlmpStudio.App` 設為啟動專案
3. 按 `F5` 執行

如果 Visual Studio 顯示「無法直接啟動輸出類型為類別庫的專案」，請確認啟動專案是 `SlmpStudio.App`，不是 `MitsubishiSlmp`。

### 4.2 直接啟動 App

建置後可直接執行：

```powershell
D:\PG\MitsubishiSlmpStudio\src\SlmpStudio.App\bin\Debug\net48\SlmpStudio.App.exe
```

### 4.3 啟動 Runtime Demo

Demo 模式不連 PLC，會產生模擬資料，適合展示 Web Dashboard。

```powershell
dotnet run --project src\SlmpStudio.Runtime\SlmpStudio.Runtime.csproj -- --demo
```

開啟：

```text
http://localhost:5055/
```

### 4.4 使用專案檔啟動 Runtime

```powershell
dotnet run --project src\SlmpStudio.Runtime\SlmpStudio.Runtime.csproj -- --project D:\path\cell.slmpproj --web http://localhost:5055/
```

### 4.5 安裝成 Windows Service

請用系統管理員 PowerShell 執行，路徑請換成實際檔案位置。

```powershell
sc.exe create SlmpStudio.Runtime binPath= "\"D:\PG\MitsubishiSlmpStudio\src\SlmpStudio.Runtime\bin\Debug\net48\SlmpStudio.Runtime.exe\" --project \"D:\path\cell.slmpproj\" --web http://localhost:5055/" start= auto
sc.exe start SlmpStudio.Runtime
```

停止服務：

```powershell
sc.exe stop SlmpStudio.Runtime
```

## 5. 第一次建立專案流程

建議順序：

1. 到 `PLC 連線` 建立 PLC 清單
2. 到 `通訊診斷` 確認 IP、Port、Binary/ASCII、測試位址
3. 到 `IO LIST` 建立 X/Y/M/D/W 等區塊監看
4. 到 `Tag/DIO 管理` 建立正式 Tag
5. 到 `手動讀寫` 測試必要點位
6. 到 `劇本控制` 建立自動控制流程
7. 到 `MySQL/配方` 建立資料庫與配方
8. 儲存 `.slmpproj` 專案檔
9. 使用 Runtime 載入專案檔長駐執行

## 6. PLC 連線

### 6.1 單台 PLC 快速連線

上方連線列輸入：

- `PLC IP`
- `Port`
- `系列`：`FX5U` 或 `Q/R/L`
- `幀`：`Binary` 或 `ASCII`
- `Ping`：現場封鎖 ICMP 時請不要勾選

按 `連線`。

### 6.2 多台 PLC 設定

到 `PLC 連線` 頁籤，可建立多台 PLC：

- 名稱：例如 `PLC1`、`PLC_IN`、`PLC_OUT`
- IP
- Port
- 系列
- 幀格式
- Ping
- 啟用

按 `加入/更新` 後，再按 `連線全部`。

### 6.3 狀態判讀

- `Connected`：已連線
- `Failed`：連線失敗
- `Disconnected`：監控中斷線，系統會嘗試重連
- `Idle`：尚未連線

## 7. 通訊診斷

`通訊診斷` 用於判斷問題是我方設定、對方 PLC 設定，還是網路問題。

操作方式：

1. 輸入 `IP`
2. 輸入 `Port`
3. 選擇 `系列`
4. 輸入測試位址，例如 `D0`
5. 設定 Timeout
6. 按 `開始診斷`

診斷項目：

- Ping 結果
- TCP Port 測試
- Connect 耗時
- SLMP Binary 測試
- SLMP ASCII 測試
- 原始送出 HEX
- 原始回應 HEX
- PLC EndCode 解釋
- 常見錯誤建議

判讀方式：

| 現象 | 可能原因 |
|---|---|
| Ping 不通、TCP 不通 | IP 錯、網段錯、防火牆、PLC 未啟用 Ethernet、線路問題 |
| Ping 不通、TCP 通 | 現場可能封鎖 ICMP，PLC 通訊仍可能正常 |
| TCP 通、Binary 成功 | PLC 通訊資料碼應使用 Binary |
| TCP 通、ASCII 成功 | PLC 通訊資料碼應使用 ASCII |
| TCP 通、兩種 SLMP 都無回應 | PLC Port 可能不是 SLMP、MC 協定未啟用、來源 IP 被限制 |
| 有 PLC EndCode | PLC 有收到封包，請查位址、點數、裝置、權限 |
| 有回應 HEX 但 UI 失敗 | 偏向本系統解析或幀格式判斷問題 |

## 8. IO LIST 監看

`IO LIST` 是類似 GX Works 的設備清單監看表，適合快速確認 X/Y/D/W/M 等連續區塊狀態。

### 8.1 建立監看區塊

可設定：

- PLC
- 裝置：例如 `X`、`Y`、`M`、`D`、`W`
- 起始：例如 `0`、`1000`、`20`
- 點數
- 名稱/說明

按 `加入區塊`，再按 `建立清單`。

### 8.2 預設區塊

按 `預設 X/Y/D/W` 會建立：

- `X0` 起始 32 點
- `Y0` 起始 32 點
- `M0` 起始 32 點
- `D0` 起始 20 點
- `W0` 起始 16 點

### 8.3 讀取與刷新

- `讀取一次`：單次讀取目前 IO LIST
- `開始監看`：依週期持續刷新
- `停止`：停止刷新
- `匯出 CSV`：匯出目前清單與狀態

顯示欄位：

- 區塊
- PLC
- 位址
- 型別
- 狀態/值
- DEC
- HEX
- Bit 明細
- Tag
- 說明
- 更新時間
- 品質

## 9. Tag / DIO 管理

`Tag/DIO 管理` 用於建立正式監控點。

欄位：

- PLC
- 名稱
- 位址
- 型別
- 字數
- 分類
- 可寫
- 說明

型別：

- `Bool`
- `Int16`
- `UInt16`
- `Int32`
- `Real`
- `Str`

按 `加入` 新增 Tag。按 `開始監控` 後，系統會依週期讀取並更新：

- 值
- 更新時間
- 品質

可用 `存檔...` 與 `載入...` 匯出/匯入 Tag CSV 或 JSON。

CSV 範例：

```csv
PlcName,Name,Address,Type,StringWords,Category,Writable,Description
PLC1,StartSignal,X0,Bool,8,DIO,false,Start input
PLC1,ReplySignal,Y0,Bool,8,DIO,true,Reply output
PLC1,MotorSpeed,D100,Int16,8,資料,true,Motor speed
```

## 10. 曲線圖

`曲線圖` 會在監控啟動後自動取樣數值型 Tag。

支援：

- Bool 以 0/1 顯示
- Int16、UInt16、Int32、Real 顯示數值曲線
- Str 不繪圖

操作：

- 設定視窗秒數
- 勾選 `暫停`
- 按 `清除`

## 11. 手動讀寫

`手動讀寫` 適合調機時快速讀寫多組點位。

欄位：

- PLC
- 記憶體：`D`、`M`、`X`、`Y`、`W` 等
- 編號
- Bit
- 實際位址
- 型別
- 值
- 結果

操作：

- `新增列`
- `移除列`
- `讀取選取`
- `寫入選取`
- `讀取全部`
- `寫入全部`

Bool 值可輸入：

- `ON` / `OFF`
- `1` / `0`
- `true` / `false`

注意：寫入 PLC 前請確認位址與設備安全狀態。

## 12. 劇本控制

`劇本控制` 用於建立自動控制流程。可用拖拉方式將節點放到畫布。

### 12.1 流程節點

- 開始
- 結束
- 分支
- 等待條件

### 12.2 PLC 節點

- 讀取
- 寫入
- 多點寫入
- 脈衝

### 12.3 邏輯節點

- AND
- OR
- 比較
- 邊緣觸發

### 12.4 資料節點

- 變數
- 計算
- 配方
- DB 記錄

變數可在後續節點使用：

```text
$lot
${count}
```

### 12.5 異常節點

- 超時
- 重試
- 告警

### 12.6 整合節點

- MQTT
- OPC UA
- HTTP

### 12.7 常見劇本範例

範例：收到 `StartSignal ON` 後回應 `ReplySignal ON`

1. 拖入 `開始`
2. 拖入 `條件` 或 `邊緣觸發`
3. 設定條件：`PLC1.StartSignal Bool ON`
4. 拖入 `寫入`
5. 設定寫入：`PLC1.ReplySignal Bool ON`
6. 拖入 `結束`
7. 按 `加入劇本`

範例：收到啟動後脈衝輸出

1. 條件：`PLC1.X0 Bool ON`
2. 脈衝：`PLC1.Y0 Bool ON`
3. 延遲：`300 ms`
4. 復歸值：`OFF`

範例：異常時重試與告警

1. 加入 `重試`
2. 設定次數，例如 `3`
3. 設定間隔，例如 `500 ms`
4. 加入 `超時`
5. 設定 timeout，例如 `5000 ms`
6. 加入 `告警`

### 12.8 模擬模式

勾選 `模擬模式，不寫入 PLC` 後，可驗證劇本流程而不實際寫入 PLC。

## 13. MySQL / 配方

`MySQL/配方` 用於資料庫設定、建表、測試連線與配方寫入。

欄位：

- Host
- Port
- User
- Password
- DB
- 啟用資料紀錄

操作：

- `測試連線`
- `建立/更新 DB`
- `手動表存配方`
- `配方寫入 PLC`

資料表：

- `tag_values`：Tag 值紀錄
- `scenario_runs`：劇本執行紀錄
- `audit_logs`：操作紀錄
- `recipe_items`：配方項目
- `recipe_runs`：Runtime 配方套用紀錄
- `alarm_events`：告警事件
- `scenario_data_logs`：劇本資料節點紀錄

本機測試範例：

```text
Host: 127.0.0.1
Port: 3306
User: root
Password: root
DB: slmp_studio_test
```

## 14. 原始報文

`原始報文` 頁籤可手動送出十六進位封包並查看回應。

用途：

- 驗證 PLC 是否有回應
- 比對 GX Works 或 Wireshark 抓到的封包
- 協定除錯

注意：原始報文不會自動檢查安全性，請確認封包內容。

## 15. Runtime Web Dashboard

Runtime 啟動後可用瀏覽器開啟：

```text
http://localhost:5055/
```

Dashboard 提供：

- PLC 狀態
- Live Tags
- Active Alarms
- Scenario Runs
- Manual Write
- Scenario Debugger / Simulator
- Gateway 狀態
- Recipe Apply
- Trend History
- Report Summary
- Diagnostics
- Maintenance Queue
- Deployment Check
- System Info
- API Docs
- Backup Export

## 16. 權限與稽核

專案啟用 Security 後，Web 控制 API 需要帶 `X-SLMP-Token`。

建議角色：

- `Viewer`：查看
- `Operator`：告警確認、基本操作
- `Engineer`：寫入、劇本除錯、配方
- `Admin`：備份、Gateway 控制、系統管理

所有重要操作會寫入 Audit Log。

## 17. 日常操作 SOP

### 17.1 開機

1. 確認 PLC、交換器、工控機已上電
2. 啟動 App 或 Runtime Service
3. 執行 `通訊診斷`
4. 檢查 `IO LIST`
5. 開始 Tag 監控
6. 檢查 Alarm Center
7. 確認 MySQL / Gateway 狀態

### 17.2 停機

1. 停止劇本或切換模擬模式
2. 停止 IO LIST 監看
3. 停止 Tag 監控
4. 儲存專案
5. 停止 Runtime Service

### 17.3 上線前檢查

1. PLC IP/Port/Frame 已確認
2. 通訊診斷通過
3. IO LIST 和實機動作一致
4. Tag 位址與型別驗證通過
5. 劇本模擬通過
6. 告警規則已測試
7. MySQL 建表成功
8. 權限 Token 已設定
9. Runtime 可正常啟動
10. 備份可匯出

## 18. 常見問題

### 18.1 Visual Studio 無法啟動

請確認啟動專案是 `SlmpStudio.App`，不是 `MitsubishiSlmp` 類別庫。

### 18.2 Ping 不通

若 TCP Port 測試成功，Ping 不通可能只是現場封鎖 ICMP，不一定影響 SLMP。

### 18.3 TCP Port 不通

請檢查：

- IP 是否正確
- Port 是否正確
- PLC Ethernet 設定
- 防火牆
- 網段/VLAN
- 線路與交換器

### 18.4 有 EndCode

代表 PLC 有收到並回應。請檢查：

- 位址是否存在
- 點數是否超出
- 軟元件是否支援
- 讀寫權限
- Binary/ASCII 是否與 PLC 設定一致

### 18.5 劇本沒有觸發

請檢查：

- Tag 是否正在監控
- PLC 欄位是否一致
- Trigger 位址是否正確
- 條件 ON/OFF 或比較值是否正確
- 邊緣觸發是否需要先 OFF 再 ON
- 劇本是否啟用

### 18.6 配方寫入失敗

請檢查：

- MySQL 連線
- `recipe_items` 是否有資料
- PLC / Tag / Address 是否正確
- 型別和值格式是否正確
- 目標 Tag 是否允許寫入

## 19. 安全注意事項

- 寫入 PLC 前請確認設備處於可安全操作狀態
- 配方寫入前請確認產品別與設備狀態
- 劇本正式啟用前請先用模擬模式測試
- Runtime 上線前請啟用 Security
- API Token 不要放在公開文件或程式碼中
- MySQL 密碼請依現場資安政策管理
- 重要專案檔請定期備份

