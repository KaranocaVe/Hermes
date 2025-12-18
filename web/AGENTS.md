# Hermes.Web（React）协作提示（给 Codex/Agent）

> 范围：`web/` 目录。

## 1) 目标与形态

- 前端是沉浸式 HUD：全屏地图为主舞台，所有操作用浮动面板/抽屉/弹层覆盖在地图上（不做传统 Header/Nav）。
- SQL 控制台必须是 Drawer（抽屉），不做独立页面。
- `RoadNet/` 只作为参考：不要在 `web/` 里引用它的文档；需要的代码直接拷贝/重写进 `web/`，确保未来删除 `RoadNet/` 不影响主前端。

## 2) 依赖策略

- UI 主题与组件：优先使用 HeroUI（`@heroui/react@beta` + `@heroui/styles@beta`）。
- 轮子优先用成熟库：路由/请求/状态/表单/地图/测试都不要自造。
- 装包用 `npm install <pkg>` 让 npm 选最新版（除非明确需要 tag，比如 `@beta`）；保留 `package-lock.json` 便于复现。

## 3) 工程与质量

- 目录分层：`app/`（入口/路由/Provider）→ `pages/`（页面编排）→ `features/`（业务模块）→ `shared/`（通用能力）。
- 测试：`vitest`（工具/组件）+ `playwright`（关键链路）；e2e 优先覆盖“加载剧本→开始→触发事件→重算可见→创建快照→制造变化→恢复快照”。

