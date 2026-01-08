# Hermes

> 实验四一体化系统：物流沙盘（HUD） + 业务后端（API/SSE） + 自研 HermesDB（实验 2+3）

Hermes 的目标是做一个**可演示、可回归**的“物流沙盘”：

- 用真实路网（GeoJSON / OSM）构图与算路
- 车辆在地图上动（仿真时钟：开始/暂停/倍速/单步）
- 事件可注入（封路/限速/加单）→ 受影响运单实时重算路线
- 关键数据可用 SQL 查询（SQL 控制台以 Drawer 形式嵌在沙盘页）

**演示闭环（建议顺序）**

1. 载入剧本（推荐：成都-暴雨夜；可选：成都-演唱会散场 / 成都-地震救援）
2. 开始仿真：车辆移动 + 状态事件流增长
3. 触发事件卡：封路/限速 → 路线重算可见
4. 打开 SQL Drawer：查询 items/events/... 解释系统决策
5. 快照/恢复（可选）：时间旅行，保证演示可复现

内置剧本（可复现）：

- `#1` 成都-暴雨夜
- `#2` 成都-演唱会散场
- `#3` 成都-地震救援

## 架构概览

- `Hermes.DbWorker`：HermesDB 独立进程（独占 DB 文件；多客户端通过 NamedPipe 访问）
- `Hermes.Server`：ASP.NET Core Web API（场景/沙盘/事件/快照/回放/SQL；SSE 推送快照）
- `web/`：React HUD（HeroUI + MapLibre；全屏地图 + 浮层面板/抽屉/弹层）

更完整的讲解见 `docs/架构总览.md`。

## 快速开始

### 0) 环境准备

- .NET SDK 8
- Node.js（CI 使用 22；本地建议 `>= 22`）
- Docker（可选，用于干净环境一键演示）
- Python 3（可选，用于下载真实 OSM 路网：`scripts/osm/download_roads.py`）

### 1) 本机一键启停（推荐）

首次运行（安装前端依赖）：

- `npm -C web install`

开发模式（Debug + Vite dev）：

- 启动：`chmod +x ./scripts/dev.sh && ./scripts/dev.sh start`
- 停止：`./scripts/dev.sh stop`
- 打开：Web（Vite）`http://localhost:5173`；Swagger `http://localhost:5289/swagger`

生产模式（Release publish + Vite preview，可选）：

- 启动：`chmod +x ./scripts/prod.sh && ./scripts/prod.sh start`
- 停止：`./scripts/prod.sh stop`
- 打开：Web `http://localhost:8080`；API `http://localhost:5289/health`（Production 环境默认不启用 Swagger）

### 2) 手动启动（3 个终端）

1) DbWorker：`dotnet run --project src/Hermes.DbWorker -- --db ./hermes.db --pipe hermesdb`  
2) 后端 API：`dotnet run --project src/Hermes.Server`  
3) 前端：`cd web && npm install && npm run dev`  

### 3) Docker Compose（可选）

- 启动：`docker compose up --build`
- Web：`http://localhost:8080`
- API：`http://localhost:5289/swagger`
- 停止：`docker compose down`

> Docker 默认使用内置小路网（稳定可跑）；替换为真实路网见 `docs/路网数据.md`。

## 一键验收（推荐）

- 全链路验收（.NET tests + web unit + web build + e2e）：`chmod +x ./scripts/verify-all.sh && ./scripts/verify-all.sh`
- 后端单测（单跑）：`dotnet test Hermes.sln -c Release`
- 仅跑前端 e2e（会自动拉起后端与独立 e2e DB）：`cd web && npm run e2e:full`

CI 对齐：`.github/workflows/ci.yml`。

## 目录结构

- `Hermes.sln`：主 .NET 解决方案
- `src/`：后端与 HermesDB 底座（Storage/SQL/Protocol/Client/DbWorker/Server）
- `tests/`：xUnit 单元/集成测试（Storage/SQL/Worker/Server）
- `web/`：React HUD（HeroUI + MapLibre；`vitest` + `playwright`）
- `docs/`：文档集（从 `docs/README.md` 进入）
- `scripts/`：启动与验收脚本（`dev.sh`、`prod.sh`、`verify-all.sh`、OSM 下载脚本）

说明：RoadNet 仅作为参考实现思路（真实路网获取 + MapLibre 2D/3D 验证），不作为最终交付前端。

## 关键约定（全仓统一口径）

- 坐标系：WGS84（`lng/lat`）
- BBox：`[south, west, north, east]`
- 时间：Unix 毫秒（字段后缀 `Ms`）
- HermesDB SQL 类型：`INT / DOUBLE / BOOL / STRING / DATETIME`（DATETIME=Unix 毫秒）

## 文档入口

- 文档索引（从这里开始）：`docs/README.md`
- 开发指南（调试/日志/常见问题）：`docs/开发指南.md`
- 接口契约（Server ↔ Web）：`docs/接口契约.md`
- 路网数据：`docs/路网数据.md`
- 业务总体设计：`业务计划.md`
- 前端设计：`web/前端设计.md`
- 内部资料（答辩/验收/自用）：`docs/_internal/README.md`

## 其它入口（按需）

- 后端说明：`src/Hermes.Server/README.md`
- 前端说明：`web/README.md`
- 课程要求原文（不改）：`软件技术基础综合课程设计内容及要求.md`

## License

MIT（见 `LICENSE`）。
