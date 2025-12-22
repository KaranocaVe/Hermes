# Hermes.Server（后端 API）

这是 **ASP.NET Core Web API（.NET 8）** 的后端项目。

定位：作为“实验四主线”的业务后端，通过 `Hermes.Client.DbClient` 连接独立 `Hermes.DbWorker`，把 HermesDB（实验 2+3）的能力以
HTTP API 的形式对外提供，并承载沙盘仿真、事件注入、快照/回放与导演模式等能力。

## 已包含能力（当前可用）

- Scenario 管理：`/api/scenarios`
- 沙盘仿真：`/api/sandbox`（`start/pause/step/speed/snapshot/stream(SSE)`）
- 事件卡：`/api/network-events`（`trigger/deactivate/box/road-closure`）
- SQL 抽屉后端：`/api/sql`
- 数据库管理/诊断：`/api/db`（tables/schema/status/frames）+ `/api/admin/logs`（日志尾部）
- 快照：`/api/sandbox/snapshots`（`create/list/get/restore/delete`）
- 回放：`/api/replay/*`
- 导演模式：`/api/demo`
- OpenAPI / Swagger：开发环境启用（`/swagger`）
- 统一日志：Serilog（Console + File），配置见 `appsettings*.json`
- 统一异常：`ProblemDetails`（RFC7807）+ `HermesApiExceptionHandler`（常见异常→中文 4xx/5xx）
- 基础探活：`GET /health`
- 基本信息：`GET /info`

## 路网数据（GeoJSON）

- 内置剧本默认路网路径：`data/roads/chengdu_roads_wgs84.geojson`
- 若不存在，会自动回退到：
    - `Assets/roads/chengdu_roads_wgs84.geojson`（publish/docker 输出目录）
    - `src/Hermes.Server/Assets/roads/chengdu_roads_wgs84.geojson`（源码目录）
- 下载真实 OSM 路网：见 `docs/路网数据.md`（脚本：`scripts/osm/download_roads.py`）

## 运行方式

- 直接运行：`dotnet run --project src/Hermes.Server --launch-profile http`
- 或指定环境：`ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/Hermes.Server`

启动后：

- Swagger UI：`http://localhost:5289/swagger`
- OpenAPI JSON：`http://localhost:5289/swagger/v1/swagger.json`

## 相关文档

- 架构总览：`docs/架构总览.md`
- 开发指南：`docs/开发指南.md`
- 演示脚本（内部）：`docs/_internal/答辩速查.md`
- 接口契约（Server ↔ Web）：`docs/接口契约.md`
- 路网数据（GeoJSON + OSM 下载）：`docs/路网数据.md`
- 测试与演示（内部）：`docs/_internal/测试与演示.md`
