# Mitsubishi SLMP Studio 系統說明書

版本日期：2026-07-03  
適用對象：系統整合商、軟體工程師、電控工程師、維護工程師、商品化交付人員

## 1. 系統定位

Mitsubishi SLMP Studio 是一套以三菱 SLMP / MC Protocol 3E 為核心的工業通訊平台。系統分為三個主要層次：

- 驅動層：負責 SLMP/MC 3E 封包、位址解析、讀寫、批次讀取、錯誤碼處理
- 桌面 App：提供 WinForms 工程工具、診斷、Tag/DIO、IO LIST、劇本、MySQL/配方
- Runtime：提供長駐服務、Web Dashboard、Alarm Center、Gateway、DB 紀錄、Store-and-forward

系統目標：

- 讓工程師能快速判斷 PLC 通訊問題
- 讓 DIO/Tag 對應可視化
- 讓自動控制流程可用劇本方式配置
- 讓資料紀錄、告警、配方、Gateway 可整合為商品級功能

## 2. 專案結構

```text
MitsubishiSlmpStudio.sln
src/
  MitsubishiSlmp/
    SlmpTypes.cs
    SlmpClient.cs
    PlcProfile.cs
    PlcTag.cs
    PollingMonitor.cs
    BlockPlanner.cs
    ScenarioRule.cs
    ScenarioEngine.cs
    ScenarioStore.cs
    ScenarioValidator.cs
    AlarmRule.cs
    AlarmCenter.cs
    ProjectStore.cs
    StudioProject.cs
    TagStore.cs
  SlmpStudio.App/
    Program.cs
    MainForm.cs
    ScenarioCanvas.cs
    TrendChart.cs
    MySqlDataRecorder.cs
    UiChrome.cs
  SlmpStudio.Runtime/
    Program.cs
    RuntimeOptions.cs
    RuntimeHost.cs
    DashboardServer.cs
    RuntimeMySqlRecorder.cs
    RuntimeDataModels.cs
    GatewayModules.cs
    StoreForwardQueue.cs
    AccessControl.cs
    DemoProjectFactory.cs
tests/
  MitsubishiSlmp.Tests/
docs/
  UserManual.md
  SystemManual.md
```

## 3. 架構圖

```mermaid
flowchart LR
  PLC["Mitsubishi PLC<br>FX5U / Q / L / iQ-R"] <--> SLMP["MitsubishiSlmp<br>SLMP/MC 3E Driver"]
  SLMP --> APP["SlmpStudio.App<br>WinForms Engineering Tool"]
  SLMP --> RT["SlmpStudio.Runtime<br>Long-running Service"]
  APP --> PROJ[".slmpproj<br>Project File"]
  RT --> PROJ
  RT --> WEB["Web Dashboard / API"]
  RT --> DB["MySQL"]
  RT --> MQTT["MQTT Sparkplug"]
  RT --> OPC["OPC UA Server"]
  RT --> SF["Store-and-forward<br>JSONL Queue"]
```

## 4. 核心模組說明

### 4.1 MitsubishiSlmp

此專案是可獨立引用的類別庫。

主要類別：

- `SlmpClient`：SLMP/MC 3E 通訊核心
- `DeviceTables`：軟元件代碼表
- `PlcProfile` / `PlcProfileCatalog`：PLC 系列與位址範圍驗證
- `PlcTag`：Tag 模型
- `PollingMonitor`：背景輪詢引擎
- `BlockPlanner`：將相近位址合併成連續讀取區塊
- `ScenarioRule` / `ScenarioEngine`：劇本模型與執行引擎
- `ScenarioValidator`：Tag/劇本驗證
- `AlarmRule` / `AlarmCenter`：告警規則與狀態中心
- `ProjectStore`：`.slmpproj` 儲存/載入
- `TagStore` / `ScenarioStore`：CSV/JSON 儲存

### 4.2 SlmpStudio.App

桌面工程工具，使用 WinForms，UI 主要由 `MainForm.cs` 程式化建立。

頁籤：

- `PLC 連線`
- `通訊診斷`
- `IO LIST`
- `Tag/DIO 管理`
- `曲線圖`
- `劇本控制`
- `手動讀寫`
- `MySQL/配方`
- `原始報文`

### 4.3 SlmpStudio.Runtime

長駐 Runtime，適合部署在工控機或伺服器。

主要功能：

- 載入 `.slmpproj`
- 建立多 PLC 連線
- 啟動 PollingMonitor
- 執行 ScenarioEngine
- 評估 AlarmCenter
- 寫入 MySQL
- 啟動 Web Dashboard / API
- 啟動 MQTT Sparkplug Gateway
- 啟動 OPC UA Server
- Store-and-forward 補送失敗資料
- 支援 Windows Service

## 5. 通訊層設計

### 5.1 協定

使用 Mitsubishi SLMP / MC Protocol 3E 幀。

支援：

- Binary frame
- ASCII frame
- Word read/write
- Bit read/write
- Random read/write
- Raw HEX send
- Diagnostic read with raw request/response

### 5.2 位址解析

`SlmpClient.ParseAddress` 會依軟元件名稱解析位址。

範例：

- `D100`
- `M0`
- `X10`
- `Y20`
- `W1A`
- `ZR100`

`ParseBoolAddress` 額外支援：

- 位元元件：`X0`、`Y0`、`M100`
- 字元件 bit：`D100.0`、`D100.15`
- 整個字元件作為 Bool：`D100`

### 5.3 PLC Profile

`PlcProfileCatalog` 目前提供：

- `FX5U`
- `Q/R/L`

差異：

- FX5U 的 `X/Y` 使用八進位
- Q/R/L/iQ-R 的 `X/Y` 使用十六進位
- 各軟元件的最大範圍不同

### 5.4 EndCode

`SlmpException` 會保存 PLC EndCode。

常見 EndCode：

| EndCode | 說明 |
|---|---|
| `0x0000` | 正常完成 |
| `0xC059` | 指令/子指令錯誤 |
| `0xC05C` | 請求內容錯誤 |
| `0xC061` | 請求資料長不符 |
| `0xC050` | ASCII/Binary 設定不符 |
| `0xC051` 到 `0xC054` | 讀寫點數超出範圍 |
| `0xC056` | 超出元件範圍 |

## 6. 輪詢與效能

`PollingMonitor` 使用背景 Thread 執行。

流程：

1. KeepAlive 檢查連線
2. 依 PLC 分組 Tag
3. `BlockPlanner` 合併相鄰位址
4. 位元區塊使用 `ReadBoolArray`
5. 字區塊使用 `ReadUInt16Array`
6. 字串獨立讀取
7. 只有值變更或品質變更才觸發 `TagChanged`

可調參數：

- `IntervalMs`
- `MergeGapWord`
- `MaxBlockWord`
- `MergeGapBit`
- `MaxBlockBit`

## 7. 專案檔模型

`.slmpproj` 由 `StudioProject` 表示。

主要區塊：

- `ProjectName`
- `ProfileId`
- `Connection`
- `Connections`
- `Tags`
- `ScenarioRules`
- `AlarmRules`
- `ManualPoints`
- `IoListBlocks`
- `MySql`
- `Security`
- `Gateways`
- `StoreForward`

### 7.1 PLC Connection

欄位：

- `Name`
- `Ip`
- `Port`
- `Series`
- `Frame`
- `UsePingBeforeConnect`
- `Enabled`

### 7.2 Tag

欄位：

- `PlcName`
- `Name`
- `Address`
- `Type`
- `StringWords`
- `Category`
- `Writable`
- `Description`

### 7.3 IO LIST Block

欄位：

- `Enabled`
- `PlcName`
- `Device`
- `Start`
- `Count`
- `Title`

### 7.4 Manual Point

欄位：

- `PlcName`
- `Device`
- `Number`
- `Bit`
- `Type`
- `Value`

## 8. 劇本系統

### 8.1 ScenarioRule

主要欄位：

- `Enabled`
- `Name`
- `TriggerPlcName`
- `TriggerAddress`
- `TriggerType`
- `TriggerMode`
- `TriggerValue`
- `ActionPlcName`
- `ActionAddress`
- `ActionType`
- `ActionValue`
- `DelayMs`
- `LogicOperator`
- `EdgeMode`
- `WaitCondition`
- `WaitTimeoutMs`
- `ExecutionTimeoutMs`
- `RetryCount`
- `RetryDelayMs`
- `RaiseAlarmOnError`
- `ErrorAlarmMessage`
- `Conditions`
- `Actions`

### 8.2 條件能力

- ON
- OFF
- Equals
- NotEquals
- AnyChange
- AND
- OR
- Edge Rising
- Edge Falling
- Wait Condition

### 8.3 動作能力

PLC 動作：

- Write
- Pulse
- Multi write

資料動作：

- SetVariable
- Calculate
- ApplyRecipe
- DbRecord

異常動作：

- Execution timeout
- Retry
- RaiseAlarm

整合動作：

- MqttPublish
- OpcUaWrite
- HttpRequest

### 8.4 Runtime External Action

`ScenarioEngine` 透過 `ExternalActionHandler` 將外部資源委派給 App 或 Runtime。

Runtime 支援：

- Recipe 套用
- DB 記錄
- Alarm Center
- MQTT Publish
- OPC UA mapped write
- HTTP request 由 Engine 直接執行

注意：目前 OPC UA 劇本寫入是映射本 Runtime 管理的 PLC/Tag path，不是任意外部 OPC UA Server client 寫入。

## 9. Alarm Center

告警模型：

- `AlarmRule`
- `AlarmEvent`
- `AlarmCenter`

條件模式：

- On
- Off
- Equals
- NotEquals
- GreaterThan
- GreaterOrEqual
- LessThan
- LessOrEqual
- BadQuality

嚴重度：

- Info
- Warning
- Critical

狀態：

- Active
- Cleared
- Acknowledged

Runtime 會在 Tag 更新時評估告警，Dashboard 可 Ack，MySQL 可紀錄告警事件。

## 10. MySQL 資料庫

App 與 Runtime 都可建立/更新 schema。

主要資料表：

| Table | 用途 |
|---|---|
| `tag_values` | Tag 值歷史 |
| `scenario_runs` | 劇本執行紀錄 |
| `audit_logs` | 操作稽核 |
| `alarm_events` | 告警事件 |
| `recipe_items` | 配方項目 |
| `recipe_runs` | 配方套用紀錄 |
| `scenario_data_logs` | 劇本資料節點紀錄 |

### 10.1 recipe_items

主要欄位：

- `recipe_name`
- `plc_name`
- `tag_name`
- `address`
- `data_type`
- `value_text`
- `string_words`
- `sort_order`

範例：

```sql
INSERT INTO recipe_items
(recipe_name, plc_name, tag_name, address, data_type, value_text, string_words, sort_order)
VALUES
('ProductA', 'PLC1', 'MotorSpeed', 'D100', 'Int16', '1200', 8, 0),
('ProductA', 'PLC1', 'ReplySignal', 'Y0', 'Bool', 'ON', 8, 1);
```

## 11. Runtime 生命週期

`RuntimeHost.Start()` 流程：

1. 載入專案或建立 Demo Project
2. 建立 AccessControl
3. 建立 StoreForwardQueue
4. 建立 MySQL schema
5. 初始化 PLC 狀態與 Tag 狀態
6. 設定 AlarmCenter
7. 建立 ScenarioEngine
8. 啟動 MQTT Gateway
9. 啟動 OPC UA Gateway
10. 啟動 Store-forward loop
11. 啟動 Alarm escalation loop
12. 啟動 DashboardServer
13. Demo 模式啟動 demo loop
14. 正式模式啟動 PLC monitors

`RuntimeHost.Stop()` 流程：

1. 停止 Dashboard
2. 停止 demo loop
3. 停止 monitors
4. 關閉 PLC clients
5. 停止 MQTT / OPC UA gateways
6. 停止 store-forward / escalation thread
7. 寫入 stopped log

## 12. Web Dashboard / API

預設 URL：

```text
http://localhost:5055/
```

API：

| Method | Endpoint | 權限 | 用途 |
|---|---|---|---|
| GET | `/api/state` | Public | Dashboard 狀態 |
| POST | `/api/alarms/ack` | AcknowledgeAlarm | 確認告警 |
| POST | `/api/write` | WriteTag | 寫入 Tag 或直接位址 |
| POST | `/api/scenario/debug` | ScenarioDebug | 劇本 Debug |
| POST | `/api/scenario/simulate` | ScenarioDebug | 劇本模擬 |
| POST | `/api/gateways/restart` | GatewayControl | 重啟 Gateway |
| GET | `/api/recipes` | View | 配方清單 |
| POST | `/api/recipes/apply` | WriteTag | 套用配方 |
| GET | `/api/history` | View | 查詢歷史資料 |
| GET | `/api/report/summary` | View | 報表摘要 |
| GET | `/api/system` | View | 系統資訊 |
| GET | `/api/diagnostics` | View | Runtime 健康診斷 |
| GET | `/api/maintenance` | View | 維護清單 |
| GET | `/api/deployment/check` | View | 上線檢查 |
| POST | `/api/backup/export` | Admin | 匯出備份 |
| GET | `/api/docs` | View | API 文件 |

Security 啟用後，需在 Header 帶入：

```text
X-SLMP-Token: <token>
```

## 13. Gateway

### 13.1 MQTT Sparkplug

設定位置：

```json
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
  }
}
```

功能：

- NBIRTH / DBIRTH
- NDATA / DDATA
- NDEATH / DDEATH
- 可選擇接受 NCMD / DCMD 寫回 PLC
- 發佈失敗可進 Store-and-forward

### 13.2 OPC UA Server

設定位置：

```json
"OpcUa": {
  "Enabled": true,
  "EndpointUrl": "opc.tcp://localhost:4840/SlmpStudio",
  "NamespaceUri": "urn:slmpstudio:runtime"
}
```

節點路徑：

```text
Objects/SLMP/<PLC>/<Tag>
```

支援：

- Browse
- Read
- Subscribe

## 14. Store-and-forward

用途：當 MySQL 或 MQTT 暫時失敗時，先將資料落地排隊，恢復後補送。

設定：

```json
"StoreForward": {
  "Enabled": true,
  "Directory": "runtime-data\\store-forward",
  "RetryIntervalMs": 5000,
  "MaxDrainBatch": 200
}
```

資料格式：JSONL queue。

適用資料：

- DB tag_values
- DB scenario_runs
- DB alarm_events
- DB audit_logs
- DB recipe_runs
- DB scenario_data_logs
- MQTT publish

## 15. 安全與權限

Security 設定：

```json
"Security": {
  "Enabled": true,
  "Users": [
    {
      "UserName": "engineer",
      "DisplayName": "Engineer",
      "Role": "Engineer",
      "ApiToken": "eng-token",
      "Enabled": true
    }
  ]
}
```

建議角色：

- `Viewer`
- `Operator`
- `Engineer`
- `Admin`

建議：

- 正式部署必須啟用 Security
- Token 不應硬編碼在前端外部文件
- Runtime Service 帳號應限制最小權限
- MySQL 帳號應使用專用帳號，不建議正式環境使用 root
- Dashboard Port 應限制內網或搭配反向代理驗證

## 16. 通訊診斷設計

App 的 `通訊診斷` 頁籤執行順序：

1. Ping
2. TCP Port probe
3. Binary connect
4. Binary SLMP read UInt16
5. ASCII connect
6. ASCII SLMP read UInt16
7. 顯示 raw request HEX
8. 顯示 raw response HEX
9. 顯示 EndCode
10. 產生建議

判斷原則：

- TCP 不通：優先判斷網路、Port、PLC Ethernet、防火牆
- TCP 通但 SLMP 無回應：檢查 SLMP/MC 啟用、幀格式、允許來源 IP
- 有 EndCode：代表 PLC 有收到，檢查位址、點數、裝置、權限
- 有 response HEX 但解析失敗：偏向系統解析問題
- Binary 或 ASCII 任一成功：使用成功的 Frame

## 17. 部署建議

### 17.1 工程站

使用 `SlmpStudio.App`：

- 建專案
- 設定 PLC
- 通訊診斷
- IO LIST 對點
- Tag/DIO 建表
- 劇本測試
- 配方測試
- 儲存 `.slmpproj`

### 17.2 現場 Runtime

使用 `SlmpStudio.Runtime`：

- Windows Service 長駐
- 載入 `.slmpproj`
- Web Dashboard
- MySQL 紀錄
- Gateway 對上層
- Store-and-forward

### 17.3 上線檢查

1. `dotnet build` 成功
2. `dotnet test` 通過
3. App 通訊診斷通過
4. IO LIST 與現場 I/O 一致
5. Tag 驗證通過
6. 劇本模擬通過
7. MySQL 建表成功
8. Security 啟用
9. Runtime 可用專案檔啟動
10. Dashboard `/api/deployment/check` 通過
11. 備份匯出成功

## 18. 測試

建置：

```powershell
dotnet build MitsubishiSlmpStudio.sln
```

測試：

```powershell
dotnet test MitsubishiSlmpStudio.sln --no-build
```

目前測試涵蓋：

- 位址驗證
- SLMP 輸入驗證
- 字串寫入
- BlockPlanner
- TagStore
- ProjectStore
- ScenarioStore
- ScenarioValidator
- AlarmCenter

## 19. 維護與備份

建議備份：

- `.slmpproj`
- MySQL database
- Runtime `runtime-data`
- Store-forward queue
- OPC UA certificate folder
- Windows Service 設定

Dashboard 提供：

- Backup Export
- System Info
- Diagnostics
- Maintenance Queue
- Deployment Check

## 20. 已知邊界

- OPC UA Gateway 目前主要作為 Runtime OPC UA Server，並支援劇本對本系統映射節點寫入
- 劇本 HTTP request 使用 Engine 直接執行，需確認現場網路與 API timeout
- MQTT Sparkplug 需現場 Broker 支援，且 Topic/Command 權限需由現場資安控管
- 大量 Tag 高頻輪詢時需依 PLC 負載調整輪詢週期與 block 合併參數
- 正式環境建議使用專用 MySQL 帳號，不使用 root

## 21. 商品化強化建議

已具備商品化核心能力。後續若要包裝為正式產品，建議優先補強：

- 安裝程式與版本升級機制
- 授權 License
- 專案檔加密或敏感欄位加密
- 使用者管理 UI
- Runtime service manager UI
- 設備模板與匯入精靈
- 報表匯出 PDF/Excel
- 更完整的備份還原 UI
- 多語系
- 自動化 E2E 測試
- 現場上線 checklist 報告

