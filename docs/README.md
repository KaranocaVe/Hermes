# Hermes 文档（从这里开始）

`docs/` 目录用于存放**读者向**文档：架构、接口契约、开发指南与数据约定等。  
课程答辩/验收与个人备忘材料统一放在 `docs/_internal/`。

## 1) 阅读路径

### 1.1 读者 / 使用者

1. `README.md`：启动与验收入口
2. `docs/架构总览.md`：模块划分与数据流（DbWorker ↔ Server ↔ Web）
3. `docs/接口契约.md`：Server ↔ Web 的 API 与 DTO（联调口径）
4. `docs/路网数据.md`：GeoJSON 路网来源、格式约定与加载策略

### 1.2 开发者

1. `docs/开发指南.md`：本地/Docker/调试与常见问题
2. `docs/接口契约.md`：接口字段与错误口径
3. `docs/架构总览.md`：关键边界与约束

### 1.3 前端（HUD）

1. `web/README.md`：前端启动与测试命令
2. `web/前端设计.md`：页面/组件/测试计划
3. `docs/接口契约.md`：接口与 DTO 字段对齐

## 2) 文档地图

- 系统入口：`README.md`
- 架构总览：`docs/架构总览.md`
- 接口契约：`docs/接口契约.md`
- 开发指南：`docs/开发指南.md`
- 路网数据：`docs/路网数据.md`
- 内部资料（答辩/验收/自用）：`docs/_internal/README.md`
- 业务与沙盘设计：`业务计划.md`
- 前端设计：`web/前端设计.md`
- 课程要求（原文，不改）：`软件技术基础综合课程设计内容及要求.md`

## 3) 全局约定（统一口径）

- 坐标系：WGS84（`lng/lat`）
- BBox：`[south, west, north, east]`
- 时间：Unix 毫秒（字段名后缀 `Ms`）
- HermesDB SQL 类型：`INT / DOUBLE / BOOL / STRING / DATETIME`（DATETIME=Unix 毫秒）
- 前端 UI 形态：全屏地图为主舞台；SQL 控制台以 Drawer 形式嵌入沙盘页

## 4) 维护规则

- 启动方式/验收命令/关键接口变更：同步更新 `README.md` 与相关文档入口
- 前后端字段变更：同步更新 `docs/接口契约.md`
- 文档以可复现为准：命令可直接复制运行，默认值与兜底路径明确
