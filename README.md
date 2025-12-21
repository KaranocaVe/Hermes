# Hermes
智慧物流质询系统（实验 4 主线） + HermesDB（实验 2+3 底座）

定位：用真实路网做一个可演示的“物流沙盘”——车辆会动、事件可注入、路线可重算、数据可用 SQL 现场查询。

## 快速开始

推荐使用脚本一键启停（DbWorker + Server + Web）：
- 启动：`./scripts/dev.sh start`（首次执行前可能需要 `chmod +x ./scripts/dev.sh`）
- 停止：`./scripts/dev.sh stop`

手动启动（3 个终端）：
1) DbWorker：`dotnet run --project src/Hermes.DbWorker -- --db ./hermes.db --pipe hermesdb`
2) 后端 API：`dotnet run --project src/Hermes.Server`
3) 前端：`cd web && npm install && npm run dev`

Docker Compose（可选，一键起前后端）：
- 启动：`docker compose up --build`
- Web：`http://localhost:8080`
- API：`http://localhost:5289/swagger`
- 停止：`docker compose down`

## 一键验收（推荐）

- 全链路验收（后端 + 前端 build + e2e）：`./scripts/verify-all.sh`
  - 首次执行前可能需要：`chmod +x ./scripts/verify-all.sh`
- 后端单测（单跑）：`dotnet test Hermes.sln -c Release`

## 文档

- 从这里开始：`docs/README.md`（文档索引与阅读路径）
- 演示脚本：`docs/答辩速查.md`
- 架构总览：`docs/架构总览.md`
- 开发指南（调试/日志/常见问题）：`docs/开发指南.md`
- 接口契约：`docs/接口契约.md`

## 关键约定（全仓统一口径）

- 坐标系：WGS84（`lng/lat`）
- BBox：`[south, west, north, east]`
- 时间：Unix 毫秒（字段后缀 `Ms`）
- HermesDB SQL 类型：`INT / DOUBLE / BOOL / STRING / DATETIME`（DATETIME=Unix 毫秒）

## 其它入口（按需）

- 后端说明：`src/Hermes.Server/README.md`
- 前端说明：`web/README.md`、`web/前端设计.md`
- 课程要求原文（不改）：`软件技术基础综合课程设计内容及要求.md`
