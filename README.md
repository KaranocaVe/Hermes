# Hermes

> 事件驱动的物流仿真沙盘（Web HUD） + 后端 API/SSE + 自研 HermesDB（SQL）

<p align="center">
  <img alt="Hermes 沙盘" src="docs/screenshots/01-sandbox-loaded.png" width="960" />
</p>

Hermes 是一个全栈“物流沙盘”项目：在地图上跑仿真时钟、车辆/运单状态持续演进；你可以注入事件（封路/限速/加单等）并实时看到路线重算；同时用沙盘页内置的 SQL 控制台直接查询数据，解释系统为什么这么决策。

## Screenshots

<p align="center">
  <img alt="沙盘态势（场景已加载）" src="docs/screenshots/01-sandbox-loaded.png" width="48%" />
  <img alt="HUD 面板（实体/操作/时间线）" src="docs/screenshots/02-hud-panels-open.png" width="48%" />
</p>
<p align="center">
  <img alt="SQL 控制台（Drawer）" src="docs/screenshots/03-sql-drawer.png" width="48%" />
  <img alt="快照与时间旅行" src="docs/screenshots/04-snapshot-created.png" width="48%" />
</p>

## What’s Inside

- **HermesDB**：自研 SQL 引擎/存储与多进程访问（DbWorker 独占 DB 文件，客户端通过 NamedPipe 访问；类型：`INT / DOUBLE / BOOL / STRING / DATETIME`，DATETIME=Unix 毫秒）
- **Hermes.Server**：ASP.NET Core Web API（场景/沙盘/事件/快照/回放/SQL），SSE 推送状态
- **Hermes.Web**：React HUD（HeroUI + MapLibre），全屏地图 + 浮层面板/抽屉/弹层交互

## Quick Demo

1. 启动服务（下面任选一种方式）
2. 打开 `http://localhost:5173`（或 Docker 的 `http://localhost:8080`）
3. 进入沙盘页，加载一个场景/剧本
4. 点击开始，观察车辆移动与事件流
5. 触发一个事件（封路/限速等），观察路线重算
6. 打开 SQL Drawer，执行查询查看 items/events/... 验证系统决策

## Architecture

组件关系：

<p align="center">
  <a href="architecture.pdf">
    <img alt="Hermes 架构图" src="docs/screenshots/05-architecture.png" width="960" />
  </a>
</p>

更完整的讲解：`docs/架构总览.md`。

## Run Locally

### 0) 环境准备

- .NET SDK 8
- Node.js（CI 使用 22；本地建议 `>= 22`）
- Docker（可选，用于干净环境一键演示）
- Python 3（可选，用于下载真实 OSM 路网：`scripts/osm/download_roads.py`）

### 1) 一键启停

> `scripts/*.sh` 为 bash 脚本；Windows 建议走下面的“手动启动（3 个终端）”。

首次运行（安装前端依赖）：

```bash
npm -C web install
```

开发模式（Debug + Vite dev）：

```bash
chmod +x ./scripts/dev.sh
./scripts/dev.sh start
```

- Web（Vite）：`http://localhost:5173`
- Swagger：`http://localhost:5289/swagger`

停止：

```bash
./scripts/dev.sh stop
```

生产模式（Release publish + Vite preview，可选）：

```bash
chmod +x ./scripts/prod.sh
./scripts/prod.sh start
```

- Web：`http://localhost:8080`
- API：`http://localhost:5289/health`（Production 默认不启用 Swagger）

### 2) 手动启动

```bash
# 1) DbWorker（独占 DB 文件）
dotnet run --project src/Hermes.DbWorker -- --db ./hermes.db --pipe hermesdb

# 2) 后端 API
dotnet run --project src/Hermes.Server

# 3) 前端
cd web && npm install && npm run dev
```

### 3) Docker Compose

```bash
docker compose up --build
```

- Web：`http://localhost:8080`
- API：`http://localhost:5289/swagger`

> Docker 默认使用内置小路网（稳定可跑）；替换为真实路网见 `docs/路网数据.md`。

## Tests / Verification

```bash
chmod +x ./scripts/verify-all.sh
./scripts/verify-all.sh
```

也可单跑：

- 后端单测：`dotnet test Hermes.sln -c Release`
- 仅跑前端 e2e（会自动拉起后端与独立 e2e DB）：`cd web && npm run e2e:full`

## 目录结构

- `Hermes.sln`：主 .NET 解决方案
- `src/`：后端与 HermesDB 底座（Storage/SQL/Protocol/Client/DbWorker/Server）
- `tests/`：xUnit 单元/集成测试（Storage/SQL/Worker/Server）
- `web/`：React HUD（HeroUI + MapLibre；`vitest` + `playwright`）
- `docs/`：文档集（从 `docs/README.md` 进入）
- `scripts/`：启动与验收脚本（`dev.sh`、`prod.sh`、`verify-all.sh`、OSM 下载脚本）

说明：`RoadNet/` 仅作为参考实现（真实路网获取 + MapLibre 2D/3D 验证），不作为最终交付前端。

## Docs

- 文档索引（从这里开始）：`docs/README.md`
- 开发指南（调试/日志/常见问题）：`docs/开发指南.md`
- 接口契约（Server ↔ Web）：`docs/接口契约.md`
- 路网数据：`docs/路网数据.md`
- 业务总体设计：`业务计划.md`
- 前端设计：`web/前端设计.md`

## License

MIT（见 `LICENSE`）。
