using System.Reflection;
using System.Text.Json;
using Hermes.Protocol;
using Hermes.Server.Demo;
using Hermes.Server.Db;
using Hermes.Server.Infrastructure;
using Hermes.Server.Road;
using Hermes.Server.Scenarios;
using Hermes.Server.Sandbox;
using Microsoft.OpenApi.Models;
using Microsoft.AspNetCore.ResponseCompression;
using Serilog;

namespace Hermes.Server
{
    /// <summary>
    /// Hermes.Server：实验四一体化系统的后端 API 入口（沙盘仿真 + 事件注入 + SQL 抽屉 + SSE 推送）。
    /// </summary>
    public class Program
    {
        public static void Main(string[] args)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

            // 日志：统一使用 Serilog，并从配置文件（appsettings*.json）读取配置。
            builder.Host.UseSerilog((context, services, configuration) =>
            {
                configuration
                    .ReadFrom.Configuration(context.Configuration)
                    .ReadFrom.Services(services)
                    .Enrich.FromLogContext();
            });

            // --- 服务注册 ---
            builder.Services.AddProblemDetails();
            builder.Services.AddExceptionHandler<HermesApiExceptionHandler>();
            builder.Services.AddControllers().AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.Converters.Add(new DbValueJsonConverter());
            });
            builder.Services.AddCors(options =>
            {
                options.AddDefaultPolicy(policy =>
                {
                    policy
                        .AllowAnyHeader()
                        .AllowAnyMethod()
                        .AllowCredentials()
                        .SetIsOriginAllowed(_ => true);
                });
            });
            builder.Services.AddHealthChecks();
            builder.Services.AddResponseCompression(options =>
            {
                options.EnableForHttps = true;
                options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[]
                {
                    "application/geo+json"
                });
            });
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo
                {
                    Title = "Hermes 后端 API",
                    Version = "v1",
                    Description = "Hermes 后端 API（实验四一体化系统：沙盘仿真/事件/SQL/SSE）。"
                });

                string? xmlPath = GetXmlCommentsPath();
                if (xmlPath is not null)
                {
                    options.IncludeXmlComments(xmlPath);
                }
            });

            builder.Services.Configure<HermesDbOptions>(builder.Configuration.GetSection("HermesDb"));
            builder.Services.AddSingleton<IHermesDbSession, HermesDbSession>();
            builder.Services.AddSingleton<IScenarioCatalog, BuiltInScenarioCatalog>();
            builder.Services.AddSingleton<ScenarioManager>();
            builder.Services.AddSingleton<RoadGraphBuilder>();
            builder.Services.AddSingleton<RoadGraphStore>();
            builder.Services.AddSingleton<RoadRoutingService>();
            builder.Services.AddSingleton<AirRouter>();
            builder.Services.AddSingleton<SandboxStreamHub>();
            builder.Services.AddSingleton<SandboxDbWriter>();
            builder.Services.AddHostedService(sp => sp.GetRequiredService<SandboxDbWriter>());
            builder.Services.AddSingleton<SandboxRuntime>();
            builder.Services.AddSingleton<SandboxDemoDirector>();

            WebApplication app = builder.Build();

            // --- 中间件管线（基础设施） ---
            app.UseSerilogRequestLogging();

            // 统一异常输出为 RFC7807 Problem Details。
            app.UseExceptionHandler();
            app.UseResponseCompression();

            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI();
            }

            if (!app.Environment.IsDevelopment())
            {
                app.UseHttpsRedirection();
            }
            app.UseCors();
            app.UseAuthorization();

            // 基础探活：不属于业务，只用于部署/联调。
            app.MapGet("/health", () => Results.Ok(new
                {
                    status = "ok"
                }))
                .WithName("Health")
                .WithTags("基础设施")
                .WithOpenApi();

            // 基本信息：便于确认版本/环境。
            app.MapGet("/info", () =>
                    Results.Ok(new
                    {
                        name = "Hermes.Server",
                        version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown",
                        environment = app.Environment.EnvironmentName
                    }))
                .WithName("Info")
                .WithTags("基础设施")
                .WithOpenApi();

            app.MapControllers();
            app.Run();

            static string? GetXmlCommentsPath()
            {
                string? assemblyName = Assembly.GetExecutingAssembly().GetName().Name;
                if (string.IsNullOrWhiteSpace(assemblyName))
                {
                    return null;
                }

                string xmlFile = $"{assemblyName}.xml";
                string xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
                return File.Exists(xmlPath) ? xmlPath : null;
            }
        }
    }
}
