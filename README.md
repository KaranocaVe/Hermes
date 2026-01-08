# Hermes

> “实验四一体化系统”：物流沙盘（HUD） × 事件注入 × 实时重算 × 自研 HermesDB（实验 2+3）

<p align="center">
  <img alt="Hermes 沙盘" src="docs/screenshots/01-sandbox-loaded.png" width="960" />
</p>

Hermes 的目标不是做一个“能跑的 Demo”，而是做一个**可演示、可回归**的物流沙盘系统：你可以加载剧本、启动仿真、注入事件并看到路线重算，再用 SQL 抽屉把系统决策解释清楚。

## Screenshots

<p align="center">
  <img alt="沙盘态势（场景已加载）" src="docs/screenshots/01-sandbox-loaded.png" width="48%" />
  <img alt="HUD 面板（实体/操作/时间线）" src="docs/screenshots/02-hud-panels-open.png" width="48%" />
</p>
<p align="center">
  <img alt="SQL 控制台（Drawer）" src="docs/screenshots/03-sql-drawer.png" width="48%" />
  <img alt="快照与时间旅行" src="docs/screenshots/04-snapshot-created.png" width="48%" />
</p>

## 你能在沙盘里做什么

- **真实路网**：基于 OSM/GeoJSON 构图与算路（全仓统一 WGS84）
- **仿真时钟**：开始/暂停/倍速/单步；车辆在地图上持续移动
- **事件注入**：封路/限速/加单等事件触发 → 受影响运单实时重算路线并可视化
- **SQL 抽屉**：沙盘页内的 Drawer 执行 SQL，直接查询 items/events/... 解释系统决策
- **快照/恢复**：时间旅行保证演示稳定可复现（“制造变化 → 恢复原状”）

## 演示闭环（推荐顺序）

1. 载入剧本（例如：成都-暴雨夜）
2. 点击开始：车辆移动 + 状态事件流增长
3. 触发事件卡：封路/限速 → 路线重算立刻可见
4. 打开 SQL Drawer：查询 items/events/... 解释“为什么这么走”
5. 创建快照 → 制造变化 → 恢复快照（时间旅行，强演示点）

## 架构一眼懂

- `Hermes.DbWorker`：HermesDB 独立进程（独占 DB 文件；多客户端通过 NamedPipe 访问）
- `Hermes.Server`：ASP.NET Core Web API（场景/沙盘/事件/快照/回放/SQL；SSE 推送）
- `web/`：React HUD（HeroUI + MapLibre；全屏地图 + 浮层面板/抽屉/弹层）

更完整的讲解：`docs/架构总览.md`。

## 快速开始

### 0) 环境准备

- .NET SDK 8
- Node.js（CI 使用 22；本地建议 `>= 22`）
- Docker（可选，用于干净环境一键演示）
- Python 3（可选，用于下载真实 OSM 路网：`scripts/osm/download_roads.py`）

### 1) 一键启停（推荐）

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

### 2) 手动启动（3 个终端）

```bash
# 1) DbWorker（独占 DB 文件）
dotnet run --project src/Hermes.DbWorker -- --db ./hermes.db --pipe hermesdb

# 2) 后端 API
dotnet run --project src/Hermes.Server

# 3) 前端
cd web && npm install && npm run dev
```

### 3) Docker Compose（可选）

```bash
docker compose up --build
```

- Web：`http://localhost:8080`
- API：`http://localhost:5289/swagger`

> Docker 默认使用内置小路网（稳定可跑）；替换为真实路网见 `docs/路网数据.md`。

## 一键验收（推荐）

```bash
chmod +x ./scripts/verify-all.sh
./scripts/verify-all.sh
```

也可单跑：

- 后端单测：`dotnet test Hermes.sln -c Release`
- 仅跑前端 e2e（会自动拉起后端与独立 e2e DB）：`cd web && npm run e2e:full`

## 关键约定（全仓统一口径）

- 坐标系：WGS84（`lng/lat`）
- BBox：`[south, west, north, east]`
- 时间：Unix 毫秒（字段后缀 `Ms`）
- HermesDB SQL 类型：`INT / DOUBLE / BOOL / STRING / DATETIME`（DATETIME=Unix 毫秒）

## 目录结构

- `Hermes.sln`：主 .NET 解决方案
- `src/`：后端与 HermesDB 底座（Storage/SQL/Protocol/Client/DbWorker/Server）
- `tests/`：xUnit 单元/集成测试（Storage/SQL/Worker/Server）
- `web/`：React HUD（HeroUI + MapLibre；`vitest` + `playwright`）
- `docs/`：文档集（从 `docs/README.md` 进入）
- `scripts/`：启动与验收脚本（`dev.sh`、`prod.sh`、`verify-all.sh`、OSM 下载脚本）

说明：`RoadNet/` 仅作为参考实现（真实路网获取 + MapLibre 2D/3D 验证），不作为最终交付前端。

## 文档入口

- 文档索引（从这里开始）：`docs/README.md`
- 开发指南（调试/日志/常见问题）：`docs/开发指南.md`
- 接口契约（Server ↔ Web）：`docs/接口契约.md`
- 路网数据：`docs/路网数据.md`
- 业务总体设计：`业务计划.md`
- 前端设计：`web/前端设计.md`
- 内部资料（答辩/验收/自用）：`docs/_internal/README.md`

## 生成截图（用于报告/README）

项目内置 Playwright 截图脚本，会自动拉起后端并导出一组“报告级 PNG”：

```bash
cd web
npm run screenshots:full
```

输出目录（示例）：`artifacts/report-screenshots/<timestamp>/screenshots`。

## License

MIT（见 `LICENSE`）。
