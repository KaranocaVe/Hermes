using Hermes.Core;
using Hermes.Sql;
using Xunit;

namespace Hermes.Sql.Tests
{
    /// <summary>
    /// SQL Lexer/Parser 的基础用例测试：关键 token、语法与运算符优先级。
    /// </summary>
    public sealed class SqlLexerParserTests
    {
        [Fact]
        public void Lexer_HandlesKeywordsNumbersStringsAndComments()
        {
            SqlLexer lexer = new("SELECT * FROM t WHERE id=1 AND v='a''b'; -- comment\n");
            List<SqlToken> tokens = lexer.Lex();

            SqlTokenKind[] kinds = tokens.Select(t => t.Kind).ToArray();
            Assert.Contains(SqlTokenKind.Select, kinds);
            Assert.Contains(SqlTokenKind.Star, kinds);
            Assert.Contains(SqlTokenKind.From, kinds);
            Assert.Contains(SqlTokenKind.Where, kinds);
            Assert.Contains(SqlTokenKind.And, kinds);
            Assert.Contains(SqlTokenKind.String, kinds);

            SqlToken str = tokens.First(t => t.Kind == SqlTokenKind.String);
            Assert.Equal("a'b", str.Literal!.Value.AsString());
        }

        [Fact]
        public void Parser_ParsesCreateTable()
        {
            SqlParser parser = new();
            IReadOnlyList<SqlStatement> stmts = parser.ParseScript("CREATE TABLE t (id INT NOT NULL, v STRING, PRIMARY KEY(id));");
            Assert.Single(stmts);

            CreateTableStatement ct = Assert.IsType<CreateTableStatement>(stmts[0]);
            Assert.Equal("t", ct.TableName, StringComparer.OrdinalIgnoreCase);
            Assert.Equal("id", ct.PrimaryKey, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(2, ct.Columns.Length);
            Assert.Equal(ColumnType.Int64, ct.Columns[0].Type);
            Assert.False(ct.Columns[0].Nullable);
            Assert.False(ct.IfNotExists);
        }

        [Fact]
        public void Parser_ParsesCreateTableIfNotExists()
        {
            SqlParser parser = new();
            IReadOnlyList<SqlStatement> stmts = parser.ParseScript("CREATE TABLE IF NOT EXISTS t (id INT NOT NULL, v STRING, PRIMARY KEY(id));");
            Assert.Single(stmts);

            CreateTableStatement ct = Assert.IsType<CreateTableStatement>(stmts[0]);
            Assert.True(ct.IfNotExists);
        }

        [Fact]
        public void Parser_ParsesCreateIndexIfNotExists()
        {
            SqlParser parser = new();
            IReadOnlyList<SqlStatement> stmts = parser.ParseScript("CREATE INDEX IF NOT EXISTS idx_t_v ON t (v);");
            Assert.Single(stmts);

            CreateIndexStatement ci = Assert.IsType<CreateIndexStatement>(stmts[0]);
            Assert.True(ci.IfNotExists);
        }

        [Fact]
        public void Parser_RespectsBooleanPrecedence()
        {
            SqlParser parser = new();
            IReadOnlyList<SqlStatement> stmts = parser.ParseScript("SELECT * FROM t WHERE a=1 OR b=2 AND c=3;");
            SelectStatement select = Assert.IsType<SelectStatement>(stmts[0]);

            SqlBinaryExpression root = Assert.IsType<SqlBinaryExpression>(select.Where);
            Assert.Equal(SqlBinaryOp.Or, root.Op);

            SqlBinaryExpression right = Assert.IsType<SqlBinaryExpression>(root.Right);
            Assert.Equal(SqlBinaryOp.And, right.Op);
        }
    }
}
