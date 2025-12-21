# Hermes
智慧物流质询系统（实验 4 主线）+ HermesDB（实验 2+3 底座）

## 当前进度（数据库先行）

- HermesDB：单文件多表存储（WAL+CRC+批提交）、二级索引、快照与 Vacuum
- SQL：DFA Lexer + LALR(1) Parser + Executor（对接 HermesDB）
- 进程形态：独立 `Hermes.DbWorker`（NamedPipe IPC + 有界 Channel 生产者-消费者）
- 测试：Storage/SQL/Worker 全套单元与集成测试

## 快速开始

- 运行 DbWorker：`dotnet run --project src/Hermes.DbWorker -- --db ./hermes.db --pipe hermesdb`
- 运行后端 API：`HermesDb__PipeName=hermesdb dotnet run --project src/Hermes.Server`
- 运行前端：`cd web && npm install && npm run dev`
- 一键启停（DbWorker + Server + Web）：
  - 启动：`./scripts/dev.sh start`（首次执行前可能需要 `chmod +x ./scripts/dev.sh`）
  - 停止：`./scripts/dev.sh stop`
- Dump DB 帧：`dotnet run --project src/Hermes.DbWorker -- dump --db ./hermes.db`
- 跑测试：`dotnet test Hermes.sln -c Release`

## 一键验收（推荐）

- 全链路验收（后端 + 前端 build + e2e）：`./scripts/verify-all.sh`
  - 首次执行前可能需要：`chmod +x ./scripts/verify-all.sh`

## 日志

- 日志框架：Serilog（Console/File sinks）
- 日志级别：`--log-level Debug`（可选：`Trace|Debug|Information|Warning|Error|Critical`）
- JSON 日志：`--log-json`
- 输出到文件：`--log-file ./logs/hermes-dbworker.log`
- 环境变量：`HERMES_LOG_LEVEL=Debug`、`HERMES_LOG_JSON=1`
  - 文件：`HERMES_LOG_FILE=./logs/hermes-dbworker.log`

## 文档

- 项目总体方案：`项目计划.md`
- 数据库详细方案：`数据库实现方案.md`
- 业务与沙盘设计：`业务计划.md`
- 后端开工顺序：`docs/后端开工清单.md`
- 接口契约（前后端对齐）：`docs/接口契约.md`
- 路网数据（GeoJSON + OSM 下载）：`docs/路网数据.md`
- 测试与演示：`docs/测试与演示.md`
- 代码导读（HermesDB）：`docs/代码导读.md`

## 前后端（脚手架/预留）

- 后端：`src/Hermes.Server/README.md`
- 前端：`web/README.md`、`web/前端设计.md`
