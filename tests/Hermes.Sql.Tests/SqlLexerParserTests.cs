using Hermes.Core;
using Hermes.Sql;
using Xunit;

namespace Hermes.Sql.Tests;

public sealed class SqlLexerParserTests
{
    [Fact]
    public void Lexer_HandlesKeywordsNumbersStringsAndComments()
    {
        var lexer = new SqlLexer("SELECT * FROM t WHERE id=1 AND v='a''b'; -- comment\n");
        var tokens = lexer.Lex();

        var kinds = tokens.Select(t => t.Kind).ToArray();
        Assert.Contains(SqlTokenKind.Select, kinds);
        Assert.Contains(SqlTokenKind.Star, kinds);
        Assert.Contains(SqlTokenKind.From, kinds);
        Assert.Contains(SqlTokenKind.Where, kinds);
        Assert.Contains(SqlTokenKind.And, kinds);
        Assert.Contains(SqlTokenKind.String, kinds);

        var str = tokens.First(t => t.Kind == SqlTokenKind.String);
        Assert.Equal("a'b", str.Literal!.Value.AsString());
    }

    [Fact]
    public void Parser_ParsesCreateTable()
    {
        var parser = new SqlParser();
        var stmts = parser.ParseScript("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));");
        Assert.Single(stmts);

        var ct = Assert.IsType<CreateTableStatement>(stmts[0]);
        Assert.Equal("t", ct.TableName, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("id", ct.PrimaryKey, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2, ct.Columns.Length);
        Assert.Equal(ColumnType.Int64, ct.Columns[0].Type);
        Assert.False(ct.Columns[0].Nullable);
    }

    [Fact]
    public void Parser_RespectsBooleanPrecedence()
    {
        var parser = new SqlParser();
        var stmts = parser.ParseScript("SELECT * FROM t WHERE a=1 OR b=2 AND c=3;");
        var select = Assert.IsType<SelectStatement>(stmts[0]);

        var root = Assert.IsType<SqlBinaryExpression>(select.Where);
        Assert.Equal(SqlBinaryOp.Or, root.Op);

        var right = Assert.IsType<SqlBinaryExpression>(root.Right);
        Assert.Equal(SqlBinaryOp.And, right.Op);
    }
}
