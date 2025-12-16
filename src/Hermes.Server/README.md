# Hermes.Server（后端脚手架）

这是 **ASP.NET Core Web API（.NET 8）** 的后端项目，目前阶段只提供基础设施能力，不包含任何具体业务接口。

## 已包含的脚手架能力

- OpenAPI / Swagger：开发环境启用（`/swagger`）
- 统一日志：Serilog（Console + File），配置见 `appsettings*.json`
- 统一异常：`ProblemDetails`（RFC7807）
- 基础探活：`GET /health`
- 基本信息：`GET /info`

## 运行方式

- 直接运行：`dotnet run --project src/Hermes.Server --launch-profile http`
- 或指定环境：`ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/Hermes.Server`

启动后：
- Swagger UI：`http://localhost:5289/swagger`
- OpenAPI JSON：`http://localhost:5289/swagger/v1/swagger.json`

## 未来接入数据库（先占位）

等我们开始做业务时，这里会通过 `Hermes.Client.DbClient` 连接独立 `Hermes.DbWorker`，把 HermesDB 的能力以 HTTP API 的形式对外提供（但当前不会做任何业务相关实现）。
