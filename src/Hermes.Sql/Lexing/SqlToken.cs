using Hermes.Core;

namespace Hermes.Sql;

public readonly record struct SqlToken(SqlTokenKind Kind, string Lexeme, int Line, int Column, DbValue? Literal = null);

