# Hermes 仓库协作指南（给 Codex/Agent）

> 目标：优先保证“实验四一体化系统”的闭环可演示性；在不牺牲清晰度的前提下做得有技术含量。

## 1) 仓库结构与定位

- `Hermes.sln`：主 .NET 解决方案（HermesDB + 后端 API）
- `src/Hermes.*`：后端与底座（Storage/SQL/Protocol/Client/DbWorker/Server）
- `tests/*`：xUnit 单元/集成测试（目前覆盖 Storage/SQL/Worker）
- `web/`：前端 React（Hermes.Web，前后端分离；沉浸式 HUD UI 形态）
- `RoadNet/`：纯参考/验证项目（真实路网获取 + MapLibre 2D/3D；不作为最终交付，不要把它当成主前端）
- `业务计划.md`：业务与前后端设计稿（实现前先更新这里）
- `web/前端设计.md`：前端页面/组件/测试计划（实现前先更新这里）

## 2) 关键技术约束（避免走偏）

- 业务地图统一使用 **WGS84 + OSM/Carto 矢量底图**；不要把 GCJ-02 当成必做项。
- HermesDB 的 SQL 类型：`INT / DOUBLE / BOOL / STRING / DATETIME`（DATETIME=Unix 毫秒）。
- “实验四”是主线：实验 1/2/3 作为底层模块集成，不做三个独立项目。
- 前端 UI 组件与主题：优先使用 HeroUI（`@heroui/react@beta` + `@heroui/styles@beta`）。
- 前端 UI 形态：全屏地图为主舞台，所有操作用浮动面板/抽屉/弹层（不做传统 Header/Nav）。
- SQL 控制台：不做独立页面，作为 Drawer（抽屉）嵌在沙盘页中。

## 3) 开发习惯与代码风格

- C#：保持现有风格（命名语义化、避免一字母变量、关键逻辑写清楚异常信息）。
- 小步提交：优先做可运行的最小闭环，再加“牛逼”特性（3D/回放/框选事件）。
- RoadNet 只当“参考实现”：尽量复制最小的地图层/交互封装，不要依赖它的工程结构与依赖树。

## 4) 测试策略（这仓库默认“先写测试再上功能”）

- 新增核心逻辑（路网构图/吸附、最短路权重、事件叠加、仿真 tick）应优先加 **单元测试**：
  - 测试要可复现（固定随机种子、显式时间、避免依赖网络）。
  - 并发/进程类测试必须带超时与 CancellationToken，避免卡死。
- API/端到端特性用 **少量集成测试** 覆盖关键链路（能跑通即可，避免脆弱 UI 测试泛滥）。
- 前端测试保持克制：组件/工具函数用 `vitest`，关键链路用少量 `playwright` e2e（载入剧本→开始→触发事件→看到 reroute）。
- e2e 用例优先覆盖“快照创建→制造变化→恢复快照”（时间旅行），保证演示稳定可复现。

常用命令：

- 跑 .NET 测试：`dotnet test Hermes.sln -c Release`
- 运行 DbWorker：`dotnet run --project src/Hermes.DbWorker -- --db ./hermes.db --pipe hermesdb`
- 运行后端 API：`dotnet run --project src/Hermes.Server`
- 前端（React）：`cd web && npm run dev`（前端初始化后）
- RoadNet（仅参考/验证）：`cd RoadNet && npm run dev`
