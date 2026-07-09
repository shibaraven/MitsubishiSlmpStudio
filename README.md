# Mitsubishi SLMP Studio

透過乙太網路與三菱 PLC（FX5U / Q / R / L）通訊的 .NET 專案，使用 **SLMP / MC 協議 3E 幀**。
由舊的單檔測試程式重構為「驅動層 + 應用層」分離的乾淨架構。

## 專案結構

```
MitsubishiSlmpStudio.sln
└─ src/
   ├─ MitsubishiSlmp/          驅動層（類別庫，可獨立引用到你的專案）
   │  ├─ SlmpTypes.cs          列舉、例外、軟元件表、結果型別
   │  ├─ SlmpClient.cs         SLMP/MC 3E 通訊核心（讀/寫/隨機讀寫）
   │  ├─ PlcTag.cs             標籤（監控點）模型
   │  └─ PollingMonitor.cs     背景輪詢引擎（合併讀取、值變化事件、自動重連）
   ├─ SlmpStudio.App/          應用層（WinForms 測試/監控工具）
   │  ├─ Program.cs
   │  └─ MainForm.cs           UI 以程式碼建構（無 .Designer.cs）
   └─ SlmpStudio.Runtime/      長駐 Runtime + Web Dashboard + Alarm Center
```

## 環境需求

- Visual Studio 2022
- .NET Framework 4.8（VS 內建）；Runtime 會還原 MySQL 與 OPC Foundation NuGet 套件。

## 文件

- [使用說明書](docs/UserManual.md)：給現場操作、調機、維護與導入人員使用，包含啟動、PLC 連線、通訊診斷、IO LIST、Tag/DIO、劇本、MySQL/配方、Runtime Dashboard 與常見問題。
- [系統說明書](docs/SystemManual.md)：給系統整合、維護與商品化交付人員使用，包含架構、模組、資料模型、SLMP 通訊、Runtime、API、DB schema、Gateway、Store-and-forward、部署與維護。

## 建置與執行

1. 用 VS2022 開啟 `MitsubishiSlmpStudio.sln`
2. 將 `SlmpStudio.App` 設為啟動專案
3. F5 執行

Runtime / Web Dashboard：

```powershell
dotnet run --project src\SlmpStudio.Runtime\SlmpStudio.Runtime.csproj -- --demo
```

開啟 `http://localhost:5055/` 可看到 Web Dashboard。正式連 PLC 時改用專案檔：

```powershell
dotnet run --project src\SlmpStudio.Runtime\SlmpStudio.Runtime.csproj -- --project D:\path\cell.slmpproj --web http://localhost:5055/
```

Windows Service 安裝範例（需系統管理員 PowerShell，路徑請換成實際 build 輸出）：

```powershell
sc.exe create SlmpStudio.Runtime binPath= "\"D:\PG\MitsubishiSlmpStudio\src\SlmpStudio.Runtime\bin\Debug\net48\SlmpStudio.Runtime.exe\" --project \"D:\path\cell.slmpproj\" --web http://localhost:5055/" start= auto
sc.exe start SlmpStudio.Runtime
```

## 功能

- **即時監控**：新增多個標籤，設定週期後開始監控；字/雙字會合併成一次隨機讀（效率高），值變化才更新畫面，斷線自動重連。
- **手動讀寫**：依型別（Bool/Int16/UInt16/Int32/Real/Str）讀取或寫入任一位址。
- **原始報文**：手動送出十六進位報文並看回應，方便學習與除錯。
- **日誌**：連線、寫入、錯誤記錄。
- **現場連線防呆**：Ping 為可選，預設直接以 TCP 連線判斷；新增標籤時會檢查資料型別與軟元件是否相容。
- **Runtime Dashboard**：獨立背景 Runtime，可輪詢多 PLC、執行劇本、提供 Web Dashboard/API。
- **Alarm Center**：告警規則支援 Bool、等於/不等於、上下限、通訊品質異常；Web 可確認告警，MySQL 可記錄告警歷程。
- **Scenario Debugger / Simulator**：Web 可選劇本、覆寫觸發值，查看 Resolve/Read/Evaluate/Delay/Action 每一步；Simulator 只跑模擬，不寫 PLC。
- **Gateway**：Runtime 內建 MQTT Sparkplug B 與 OPC UA Server，可把目前 Tag 對外提供給上層系統。
- **Store-and-forward**：MySQL 或 MQTT 暫時失敗時會先落地排隊，連線恢復後自動補送。
- **Recipe / History / Report**：Web Dashboard 可從 MySQL 套用配方到 PLC、查詢趨勢歷史、查看報表摘要與告警升級。
- **角色權限與操作稽核**：Security 開啟後，Ack/Write/Debugger/Gateway 控制需帶 `X-SLMP-Token`，操作會寫入 Audit Log。

## 支援軟元件

位元：X Y M L F V B S SM SB DX DY TS TC SS SC CS CC
字：D W R ZR SD SW Z TN SN CN

> FX5U 的 X/Y 為八進位、Q/R/L 為十六進位；連線時選對「系列」即可自動套用。
> 要再增加軟元件，往 `DeviceTables` 加一筆後呼叫 `SlmpClient.RebuildNameIndex()`。

## 直接使用驅動層（不透過 UI）

```csharp
using MitsubishiSlmp;

var plc = new SlmpClient("192.168.1.4", 2050, PlcSeries.Fx5u);
// plc.Frame = FrameType.Ascii;   // 需要 ASCII 幀時

if (plc.Connect())
{
    short d0   = plc.ReadInt16("D0");
    bool  y10  = plc.ReadBool("Y10");
    plc.WriteReal("D100", 3.14f);

    // 一次讀多個不連續位址（字 + 雙字混合）
    var r = plc.RandomRead(new[] { "D0", "W1A" }, new[] { "D100", "R50" });
    int d100 = r.DWords["D100"];

    // 一次寫多個不連續位址
    plc.RandomWrite(
        new[] { new KeyValuePair<string, short>("D0", 100) },
        new[] { new KeyValuePair<string, int>("D100", 123456) });

    plc.Close();
}
```

讀取失敗會拋 `SlmpException`（含 PLC 結束碼），請自行 try/catch。

## PLC 端設定提醒

在 GX Works3 / GX Works2 開啟內建乙太網路的 **SLMP 連線**，通訊資料代碼設為
**二進位**（對應 `FrameType.Binary`）或 ASCII（對應 `FrameType.Ascii`），
埠號與程式一致（範例用 2050）。

若現場 VLAN / 防火牆封鎖 ICMP，請不要勾選 UI 上的 `Ping`；程式會直接用 TCP connect 判斷是否可連線。

## v2 新增功能

- **標籤表存檔/載入**：監控分頁的「存檔…／載入…」可將標籤表存成 CSV(可用 Excel 編輯)或 JSON。
- **即時曲線圖**：新增「曲線圖」分頁，監控時自動取樣數值型標籤並繪出趨勢(自繪，無 MSChart 相依)；可調時間視窗、暫停、清除。
- **區塊批次讀取**：輪詢引擎改用連續區塊批次讀(BlockPlanner)——把位址相近的標籤合併成一次成批讀，較逐點或隨機讀更省通訊次數。合併門檻可經 PollingMonitor 的 MergeGapWord/MaxBlockWord/MergeGapBit/MaxBlockBit 調整。

## v3 新增功能

- **DIO 位址彈性對應**：Bool 型別可使用位元元件(`X10`, `Y20`, `M0`)、字元件 bit(`D100.0`, `D100.15`)，也可使用整個字元件當 0/1 訊號(`D100`)。
- **劇本控制**：新增「劇本控制」分頁，可用拖拉式畫布建立「條件 → 延遲 → 寫入」流程，也可用表格管理多條規則；支援 ON/OFF/等於/變化、延遲與 JSON 存檔/載入。
- **專業化 UI**：重新整理表格、按鈕、頁籤與整體色彩，使監控與劇本設定更適合工程現場長時間使用。

## v4 新增功能

- **多 PLC Runtime**：`SlmpStudio.Runtime` 可讀取 `.slmpproj`，依 PLC 名稱建立多條 SLMP 連線與輪詢監控。
- **Web Dashboard**：內建 HTTP Dashboard，提供 PLC 狀態、Live Tags、劇本執行紀錄、Audit Log、Manual Write。
- **Alarm Center**：專案檔新增 `AlarmRules`，Runtime 會即時評估告警、顯示 Active Alarm、支援 Ack，並可寫入 MySQL `alarm_events`。
- **MySQL Runtime 記錄**：Runtime 啟動時會確認 `tag_values`、`scenario_runs`、`audit_logs`、`alarm_events` 資料表。

## v5 新增功能

- **劇本 Debugger / 模擬器**：Dashboard 新增 `Scenario Debugger`，可針對單一劇本輸入觸發值並檢查每個步驟；`Simulate` 會進入劇本模擬流程，不會寫入 PLC。
- **MQTT Sparkplug Gateway**：專案檔 `Gateways.MqttSparkplug` 可啟用 Sparkplug namespace (`spBv1.0/<group>/<verb>/<edge>`)；Runtime 會送 NBIRTH/DBIRTH、NDATA/DDATA、NDEATH/DDEATH，並可選擇接收 NCMD/DCMD 寫回 PLC。
- **OPC UA Server**：專案檔 `Gateways.OpcUa` 可保存 endpoint/namespace；Runtime 會啟動 OPC Foundation Server，節點路徑為 `Objects/SLMP/<PLC>/<Tag>`，支援 Browse/Read/Subscribe。
- **Store-and-forward**：專案檔 `StoreForward` 可設定本機 queue 目錄、重試間隔與批次量；DB 紀錄與 MQTT 發佈失敗會先寫入 JSONL queue，恢復後補送。
- **角色權限**：專案檔 `Security.Enabled=true` 後，控制 API 需帶 `X-SLMP-Token`；角色建議 `Viewer`、`Operator`、`Engineer`、`Admin`。

`.slmpproj` 設定片段：

```json
"Security": {
  "Enabled": true,
  "Users": [
    { "UserName": "op", "DisplayName": "Operator", "Role": "Operator", "ApiToken": "op-token", "Enabled": true },
    { "UserName": "eng", "DisplayName": "Engineer", "Role": "Engineer", "ApiToken": "eng-token", "Enabled": true }
  ]
},
"Gateways": {
  "MqttSparkplug": {
    "Enabled": true,
    "Host": "127.0.0.1",
    "Port": 1883,
    "ClientId": "SlmpStudioRuntime",
    "GroupId": "SLMP",
    "EdgeNodeId": "Runtime",
    "DeviceId": "",
    "AcceptCommands": true,
    "PublishIntervalMs": 1000
  },
  "OpcUa": {
    "Enabled": true,
    "EndpointUrl": "opc.tcp://localhost:4840/SlmpStudio",
    "NamespaceUri": "urn:slmpstudio:runtime"
  }
},
"StoreForward": {
  "Enabled": true,
  "Directory": "runtime-data\\store-forward",
  "RetryIntervalMs": 5000,
  "MaxDrainBatch": 200
}
```

## v6 新增功能

- **資料庫配方寫入 PLC**：Runtime Dashboard 新增 `Recipe Apply`，會讀取 MySQL `recipe_items`，逐筆寫入對應 PLC/Tag/Address，並把套用結果寫入 `recipe_runs`。
- **Trend History**：新增 `/api/history` 與 Dashboard `Trend History`，可查指定 PLC/Tag/Address 的歷史值；MySQL 無資料時會回退到 Runtime 近期記憶體樣本。
- **Report Summary**：新增 `/api/report/summary` 與 Dashboard `Report Summary`，彙整 PLC 連線、Tag 品質、Active Alarm、Scenario runs 與 store-forward queue。
- **Alarm Escalation**：未確認的 Critical / Warning / Info 告警超過門檻會在 Dashboard `Alarm Escalation` 顯示，並寫入 Audit/DB log。

配方表最小欄位：

```sql
INSERT INTO recipe_items
(recipe_name, plc_name, tag_name, address, data_type, value_text, string_words, sort_order)
VALUES
('ProductA', 'PLC_DEMO', 'MotorSpeed', 'D100', 'Int16', '1200', 8, 0),
('ProductA', 'PLC_DEMO', 'ReadySignal', 'M1', 'Bool', 'ON', 8, 1);
```

## v7 新增功能

- **Health Diagnostics**：Dashboard 新增健康診斷，會檢查 PLC 連線、Tag 品質、告警、MySQL、store-forward、Gateway、磁碟空間與 Security 狀態。
- **Maintenance Queue**：把需要現場處理的問題整理成維護清單，例如 PLC 斷線、Tag 品質異常、告警未處理、Gateway 停止、DB/MQTT queue pending、備份過期。
- **Runtime Backup Export**：新增 `/api/backup/export` 與 Dashboard `Backup Export`，可匯出 Runtime JSON 備份；MySQL 密碼與 API token 會遮罩。
- **System Info / API Docs**：新增 `/api/system` 與 `/api/docs`，Dashboard 可查看程序、主機、版本、路徑與可用 API 權限。
- **Deployment Check**：新增 `/api/deployment/check` 與 Dashboard `Deployment Check`，上線前可快速確認專案檔、PLC、Tag、劇本、告警、MySQL、Store-forward、Security、Gateway 與備份是否齊備。

新 API：

```text
GET  /api/diagnostics
GET  /api/maintenance
GET  /api/deployment/check
GET  /api/system
GET  /api/docs
POST /api/backup/export
```

## v8 新增功能

- **劇本積木擴充**：劇本控制左側新增 `開始`、`結束`、`分支`、`等待條件`、`讀取`、`寫入`、`多點寫入`、`脈衝`、`AND`、`OR`、`比較`、`邊緣觸發`。
- **進階劇本模型**：`ScenarioRule` 新增 AND/OR 條件、邊緣觸發、等待條件、多動作與脈衝輸出欄位，舊劇本仍可正常載入。
- **多點/脈衝執行**：Scenario Engine 可依序執行多筆 PLC 寫入；Pulse 會先寫入 ON/指定值，再依脈衝時間寫回 OFF/復歸值。
- **等待條件**：劇本觸發後可等待指定 PLC/Tag 條件成立，逾時會產生劇本錯誤。
- **劇本檔與專案檔保存**：`.json` 劇本檔與 `.slmpproj` 專案檔都會保存新節點對應的進階欄位。

## v9 新增功能

- **資料積木**：新增 `變數`、`計算`、`配方`、`DB記錄`。變數可用 `$name` 或 `${name}` 帶入後續動作；計算支援簡單運算式；配方可由 Runtime/App 套用 MySQL recipe；DB 記錄會寫入 `scenario_data_logs`。
- **異常積木**：新增 `超時`、`重試`、`告警`。劇本可設定整段執行 timeout、失敗重試次數/間隔，並在失敗時自動丟入 Alarm Center。
- **整合積木**：新增 `MQTT`、`OPC UA`、`HTTP`。HTTP 可直接呼叫外部 API；Runtime MQTT 使用專案 Gateway broker 設定並支援 store-forward；OPC UA 節點可映射回本系統 PLC/Tag 寫入。
- **Runtime 外部動作處理器**：Scenario Engine 新增 external action handler，讓 Recipe、DB、Alarm、MQTT、OPC UA 由 Runtime/App 按各自資源執行。
- **MySQL schema**：新增 `scenario_data_logs`，用於保存劇本資料節點的 key/value 紀錄。

標籤檔範例(CSV)：

```
Name,Address,Type,StringWords
溫度,D100,Real,8
啟動,Y10,Bool,8
批號,D200,Str,10
```
