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

## 开发约定

- RoadNet 仅作为参考实现（地图叠加/交互思路），不作为最终交付前端。
- 坐标系统一 WGS84（配合 OSM/Carto 矢量底图）。
