using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace Hermes.Server.Controllers
{
    /// <summary>日志查看接口（供 Web 管理页面使用）。</summary>
    [ApiController, Route("api/admin/logs")]
    public sealed class AdminLogsController : ControllerBase
    {
        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".log",
            ".out",
            ".jsonl"
        };

        private readonly IHostEnvironment _env;

        public AdminLogsController(IHostEnvironment env)
        {
            _env = env ?? throw new ArgumentNullException(nameof(env));
        }

        public sealed record LogFileDto(string Source, string Name, long SizeBytes, DateTimeOffset LastWriteTimeUtc);

        public sealed record LogTailDto(string Source, string Name, int Lines, string Content);

        /// <summary>列出可读的日志文件。</summary>
        [HttpGet("files")]
        public ActionResult<IReadOnlyList<LogFileDto>> ListFiles()
        {
            IReadOnlyList<(string Source, string Dir)> dirs = GetLogDirectories();
            List<LogFileDto> result = new();

            foreach ((string source, string dir) in dirs)
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (string path in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(path);
                    if (!AllowedExtensions.Contains(ext))
                    {
                        continue;
                    }

                    FileInfo fi = new(path);
                    result.Add(new LogFileDto(source, fi.Name, fi.Length, fi.LastWriteTimeUtc));
                }
            }

            return Ok(result
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .ThenBy(x => x.Source, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray());
        }

        /// <summary>读取日志尾部（默认 200 行）。</summary>
        [HttpGet("tail")]
        public ActionResult<LogTailDto> Tail([FromQuery] string source, [FromQuery] string name, [FromQuery] int? lines)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(name))
            {
                return Problem(title: "请求错误", detail: "必须提供 source 与 name。", statusCode: StatusCodes.Status400BadRequest);
            }

            if (ContainsPathSeparator(name))
            {
                return Problem(title: "请求错误", detail: "非法的 name。", statusCode: StatusCodes.Status400BadRequest);
            }

            string ext = Path.GetExtension(name);
            if (!AllowedExtensions.Contains(ext))
            {
                return Problem(title: "请求错误", detail: "不支持的日志文件类型。", statusCode: StatusCodes.Status400BadRequest);
            }

            int safeLines = lines ?? 200;
            safeLines = Math.Clamp(safeLines, 1, 2000);

            IReadOnlyList<(string Source, string Dir)> dirs = GetLogDirectories();
            string? dir = dirs.FirstOrDefault(x => string.Equals(x.Source, source, StringComparison.OrdinalIgnoreCase)).Dir;
            if (dir is null)
            {
                return NotFound(new
                {
                    message = $"未知日志源：{source}"
                });
            }

            string full = Path.GetFullPath(Path.Combine(dir, name));
            if (!IsUnderDirectory(full, dir))
            {
                return Problem(title: "请求错误", detail: "非法的日志路径。", statusCode: StatusCodes.Status400BadRequest);
            }

            if (!System.IO.File.Exists(full))
            {
                return NotFound(new
                {
                    message = "日志文件不存在。"
                });
            }

            string content;
            try
            {
                content = ReadLastLines(full, safeLines);
            }
            catch (Exception ex)
            {
                return Problem(title: "读取失败", detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }

            return Ok(new LogTailDto(source, name, safeLines, content));
        }

        private IReadOnlyList<(string Source, string Dir)> GetLogDirectories()
        {
            List<(string Source, string Dir)> dirs = new();

            string? envDir = Environment.GetEnvironmentVariable("HERMES_LOG_DIR");
            if (!string.IsNullOrWhiteSpace(envDir))
            {
                dirs.Add(("custom", Path.GetFullPath(envDir)));
            }

            // 当前服务的内容根（开发：src/Hermes.Server；Docker：通常是 /app 或 /app/Hermes.Server）。
            dirs.Add(("server", Path.GetFullPath(Path.Combine(_env.ContentRootPath, "logs"))));

            // 常见：dev.sh 的 root/logs，或 docker compose 挂载到 /app/logs。
            dirs.Add(("shared", Path.GetFullPath(Path.Combine(_env.ContentRootPath, "..", "logs"))));

            // 兜底：基于应用基目录再扫一遍（某些发布/运行方式下 ContentRootPath 与 BaseDirectory 不一致）。
            dirs.Add(("base", Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "logs"))));
            dirs.Add(("base-shared", Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "logs"))));

            // 去重（同一路径只保留第一个 source，按上面的优先级）。
            return dirs
                .Where(x => !string.IsNullOrWhiteSpace(x.Dir))
                .DistinctBy(x => x.Dir, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static bool ContainsPathSeparator(string name)
        {
            return name.Contains(Path.DirectorySeparatorChar) || name.Contains(Path.AltDirectorySeparatorChar);
        }

        private static bool IsUnderDirectory(string fullPath, string dir)
        {
            string root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(fullPath);
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private static string ReadLastLines(string path, int maxLines)
        {
            Queue<string> buffer = new();

            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using StreamReader sr = new(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024, leaveOpen: false);

            while (!sr.EndOfStream)
            {
                string? line = sr.ReadLine();
                if (line is null)
                {
                    break;
                }

                buffer.Enqueue(line);
                while (buffer.Count > maxLines)
                {
                    buffer.Dequeue();
                }
            }

            return string.Join('\n', buffer);
        }
    }
}
