# web/（Hermes.Web 前端）

前后端分离：后端在 `src/`（.NET），前端在 `web/`（React）。

## 设计文档

- 前端架构与页面设计：`web/前端设计.md`
- 业务总体设计（沙盘）：`业务计划.md`

## 计划功能（MVP）

- 沙盘态势页：路网 + 站点 + 路线 + 车辆移动 + 事件卡触发
- 运单/状态查询：时间线 + 地图定位
- SQL 控制台：沙盘页内抽屉（Drawer）执行 SQL 并渲染结果表格

## UI 与测试

- UI：HeroUI（`@heroui/react@beta` + `@heroui/styles@beta`）
- e2e：Playwright（关键链路必测）

## 开发命令

在 `web/` 目录：

- 安装依赖：`npm install`
- 启动前端：`npm run dev`
    - 默认把 `/api/*` 代理到 `http://localhost:5289`（后端 `Hermes.Server`）
    - 可通过环境变量覆盖：`HERMES_BACKEND_URL=http://localhost:5289 npm run dev`
- 单测：`npm test`
- e2e：`npm run e2e:install`（首次安装浏览器）→ `npm run e2e`
- 报告截图（Playwright，4K PNG）：`npm run screenshots:full`
    - 输出目录：`artifacts/report-screenshots/<timestamp>/screenshots`
    - 清单：`artifacts/report-screenshots/<timestamp>/index.md` + `manifest.json`
    - 常用参数：
      `HERMES_SCREENSHOT_WIDTH=1920 HERMES_SCREENSHOT_HEIGHT=1080 HERMES_SCREENSHOT_DPR=2 HERMES_SCREENSHOT_HEADED=1`
    - 底图：默认 Carto Dark Matter；可用 `VITE_MAP_STYLE_URL=<url>` 覆盖，或用 `HERMES_SCREENSHOT_BLANK_MAP=1` 强制空白底图（离线用）
    - 默认隐藏 React Query Devtools：可用 `VITE_REACT_QUERY_DEVTOOLS=on` 打开
    - 若后端已在运行：`HERMES_BACKEND_URL=http://localhost:5289 npm run screenshots`（仅启动前端并截图）

后端需要另起终端：

- DbWorker：`dotnet run --project src/Hermes.DbWorker -- --db ./hermes.db --pipe hermesdb`
- Server：`dotnet run --project src/Hermes.Server`

## 开发约定

- RoadNet 仅作为参考实现（地图叠加/交互思路），不作为最终交付前端。
- 坐标系统一 WGS84（配合 OSM/Carto 矢量底图）。
