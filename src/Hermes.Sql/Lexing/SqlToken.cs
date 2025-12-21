using Hermes.Core;

namespace Hermes.Sql
{
    /// <summary>SQL Token：类型 + 原始字面量 + 位置信息 +（可选）解析后的字面量值。</summary>
    public readonly record struct SqlToken(SqlTokenKind Kind, string Lexeme, int Line, int Column, DbValue? Literal = null);
}
