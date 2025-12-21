using Hermes.Core;

namespace Hermes.Sql
{
    /// <summary>
    /// SQL 解析器：DFA Lexer + LALR(1) 表驱动 Parser，输出 AST 语句列表。
    /// </summary>
    public sealed class SqlParser
    {
        private static readonly Lazy<LalrParser> ParserInstance = new(() => new LalrParser(LalrGenerator.Build(BuildGrammar())));

        /// <summary>
        /// 解析 SQL 脚本并返回 AST 语句列表。
        /// <para/>
        /// 解析流程：SqlLexer.Lex() -> LALR(1) Shift/Reduce -> AST。
        /// </summary>
        public IReadOnlyList<SqlStatement> ParseScript(string sql)
        {
            SqlLexer lexer = new(sql);
            List<SqlToken> tokens = lexer.Lex();
            object? result = ParserInstance.Value.Parse(tokens);
            return result as IReadOnlyList<SqlStatement> ?? Array.Empty<SqlStatement>();
        }

        private static Grammar BuildGrammar()
        {
            Symbol Script = Symbol.N("Script");
            Symbol SemiOpt = Symbol.N("SemiOpt");
            Symbol StmtList = Symbol.N("StmtList");
            Symbol Stmt = Symbol.N("Stmt");
            Symbol Statement = Symbol.N("Statement");

            Symbol CreateTable = Symbol.N("CreateTable");
            Symbol IfNotExistsOpt = Symbol.N("IfNotExistsOpt");
            Symbol ColumnDefList = Symbol.N("ColumnDefList");
            Symbol ColumnDef = Symbol.N("ColumnDef");
            Symbol NullabilityOpt = Symbol.N("NullabilityOpt");
            Symbol TypeName = Symbol.N("TypeName");
            Symbol PrimaryKeyClause = Symbol.N("PrimaryKeyClause");

            Symbol CreateIndex = Symbol.N("CreateIndex");
            Symbol UniqueOpt = Symbol.N("UniqueOpt");
            Symbol IndexNameOpt = Symbol.N("IndexNameOpt");

            Symbol Insert = Symbol.N("Insert");
            Symbol IdentList = Symbol.N("IdentList");
            Symbol ExprList = Symbol.N("ExprList");

            Symbol Update = Symbol.N("Update");
            Symbol AssignmentList = Symbol.N("AssignmentList");
            Symbol Assignment = Symbol.N("Assignment");

            Symbol Delete = Symbol.N("Delete");
            Symbol Select = Symbol.N("Select");
            Symbol SelectList = Symbol.N("SelectList");
            Symbol WhereOpt = Symbol.N("WhereOpt");
            Symbol OrderByOpt = Symbol.N("OrderByOpt");
            Symbol OrderByList = Symbol.N("OrderByList");
            Symbol OrderByItem = Symbol.N("OrderByItem");
            Symbol OrderDirOpt = Symbol.N("OrderDirOpt");
            Symbol LimitOpt = Symbol.N("LimitOpt");

            Symbol Expr = Symbol.N("Expr");
            Symbol OrExpr = Symbol.N("OrExpr");
            Symbol AndExpr = Symbol.N("AndExpr");
            Symbol NotExpr = Symbol.N("NotExpr");
            Symbol Comparison = Symbol.N("Comparison");
            Symbol Primary = Symbol.N("Primary");
            Symbol Literal = Symbol.N("Literal");
            Symbol CompareOp = Symbol.N("CompareOp");

            Grammar g = new(Script);

            Symbol tEof = Symbol.T(SqlTokenKind.Eof);
            Symbol tSemi = Symbol.T(SqlTokenKind.Semicolon);
            Symbol tComma = Symbol.T(SqlTokenKind.Comma);
            Symbol tLParen = Symbol.T(SqlTokenKind.LParen);
            Symbol tRParen = Symbol.T(SqlTokenKind.RParen);
            Symbol tStar = Symbol.T(SqlTokenKind.Star);
            Symbol tEq = Symbol.T(SqlTokenKind.Eq);
            Symbol tNeq = Symbol.T(SqlTokenKind.Neq);
            Symbol tLt = Symbol.T(SqlTokenKind.Lt);
            Symbol tLte = Symbol.T(SqlTokenKind.Lte);
            Symbol tGt = Symbol.T(SqlTokenKind.Gt);
            Symbol tGte = Symbol.T(SqlTokenKind.Gte);
            Symbol tPlus = Symbol.T(SqlTokenKind.Plus);
            Symbol tMinus = Symbol.T(SqlTokenKind.Minus);

            Symbol tId = Symbol.T(SqlTokenKind.Identifier);
            Symbol tNum = Symbol.T(SqlTokenKind.Number);
            Symbol tStr = Symbol.T(SqlTokenKind.String);

            Symbol K(SqlTokenKind k)
            {
                return Symbol.T(k);
            }

            g.Add(new Production(Script, new[]
            {
                SemiOpt, StmtList, tEof
            }, rhs => rhs[1]));

            g.Add(new Production(SemiOpt, Array.Empty<Symbol>(), _ => null));
            g.Add(new Production(SemiOpt, new[]
            {
                tSemi, SemiOpt
            }, _ => null));

            g.Add(new Production(StmtList, Array.Empty<Symbol>(), _ => new List<SqlStatement>()));
            g.Add(new Production(StmtList, new[]
            {
                StmtList, Stmt
            }, rhs =>
            {
                List<SqlStatement> list = (List<SqlStatement>)rhs[0]!;
                list.Add((SqlStatement)rhs[1]!);
                return list;
            }));

            g.Add(new Production(Stmt, new[]
            {
                Statement, SemiOpt
            }, rhs => rhs[0]));

            g.Add(new Production(Statement, new[]
            {
                CreateTable
            }, rhs => rhs[0]));
            g.Add(new Production(Statement, new[]
            {
                CreateIndex
            }, rhs => rhs[0]));
            g.Add(new Production(Statement, new[]
            {
                Insert
            }, rhs => rhs[0]));
            g.Add(new Production(Statement, new[]
            {
                Update
            }, rhs => rhs[0]));
            g.Add(new Production(Statement, new[]
            {
                Delete
            }, rhs => rhs[0]));
            g.Add(new Production(Statement, new[]
            {
                Select
            }, rhs => rhs[0]));
            g.Add(new Production(Statement, new[]
            {
                K(SqlTokenKind.Vacuum)
            }, _ => new VacuumStatement()));
            g.Add(new Production(Statement, new[]
            {
                K(SqlTokenKind.Snapshot)
            }, _ => new SnapshotStatement()));

            g.Add(new Production(IfNotExistsOpt, Array.Empty<Symbol>(), _ => false));
            g.Add(new Production(IfNotExistsOpt, new[]
            {
                K(SqlTokenKind.If), K(SqlTokenKind.Not), K(SqlTokenKind.Exists)
            }, _ => true));

            g.Add(new Production(CreateTable, new[]
            {
                K(SqlTokenKind.Create), K(SqlTokenKind.Table), IfNotExistsOpt, tId, tLParen, ColumnDefList, tComma, PrimaryKeyClause, tRParen
            }, rhs =>
            {
                bool ifNotExists = (bool)rhs[2]!;
                string table = Tok(rhs[3]).Lexeme;
                SqlColumnDefinition[] cols = ((List<SqlColumnDefinition>)rhs[5]!).ToArray();
                string pk = (string)rhs[7]!;
                return new CreateTableStatement(table, cols, pk, ifNotExists);
            }));
            g.Add(new Production(CreateTable, new[]
            {
                K(SqlTokenKind.Create), K(SqlTokenKind.Table), IfNotExistsOpt, tId, tLParen, ColumnDefList, PrimaryKeyClause, tRParen
            }, rhs =>
            {
                bool ifNotExists = (bool)rhs[2]!;
                string table = Tok(rhs[3]).Lexeme;
                SqlColumnDefinition[] cols = ((List<SqlColumnDefinition>)rhs[5]!).ToArray();
                string pk = (string)rhs[6]!;
                return new CreateTableStatement(table, cols, pk, ifNotExists);
            }));

            g.Add(new Production(PrimaryKeyClause, new[]
            {
                K(SqlTokenKind.Primary), K(SqlTokenKind.Key), tLParen, tId, tRParen
            }, rhs => Tok(rhs[3]).Lexeme));

            g.Add(new Production(ColumnDefList, new[]
            {
                ColumnDefList, tComma, ColumnDef
            }, rhs =>
            {
                List<SqlColumnDefinition> list = (List<SqlColumnDefinition>)rhs[0]!;
                list.Add((SqlColumnDefinition)rhs[2]!);
                return list;
            }));
            g.Add(new Production(ColumnDefList, new[]
            {
                ColumnDef
            }, rhs => new List<SqlColumnDefinition>
            {
                (SqlColumnDefinition)rhs[0]!
            }));

            g.Add(new Production(ColumnDef, new[]
            {
                tId, TypeName, NullabilityOpt
            }, rhs =>
            {
                string name = Tok(rhs[0]).Lexeme;
                ColumnType type = (ColumnType)rhs[1]!;
                bool nullable = (bool)rhs[2]!;
                return new SqlColumnDefinition(name, type, nullable);
            }));

            g.Add(new Production(NullabilityOpt, Array.Empty<Symbol>(), _ => true));
            g.Add(new Production(NullabilityOpt, new[]
            {
                K(SqlTokenKind.Not), K(SqlTokenKind.Null)
            }, _ => false));

            g.Add(new Production(TypeName, new[]
            {
                K(SqlTokenKind.Int)
            }, _ => ColumnType.Int64));
            g.Add(new Production(TypeName, new[]
            {
                K(SqlTokenKind.Double)
            }, _ => ColumnType.Double));
            g.Add(new Production(TypeName, new[]
            {
                K(SqlTokenKind.Bool)
            }, _ => ColumnType.Bool));
            g.Add(new Production(TypeName, new[]
            {
                K(SqlTokenKind.StringType)
            }, _ => ColumnType.String));
            g.Add(new Production(TypeName, new[]
            {
                K(SqlTokenKind.DateTime)
            }, _ => ColumnType.DateTime));

            g.Add(new Production(CreateIndex, new[]
            {
                K(SqlTokenKind.Create), UniqueOpt, K(SqlTokenKind.Index), IfNotExistsOpt, IndexNameOpt, K(SqlTokenKind.On), tId, tLParen, tId, tRParen
            }, rhs =>
            {
                bool unique = (bool)rhs[1]!;
                bool ifNotExists = (bool)rhs[3]!;
                string? indexName = rhs[4] as string;
                string table = Tok(rhs[6]).Lexeme;
                string column = Tok(rhs[8]).Lexeme;
                return new CreateIndexStatement(table, column, indexName, unique, ifNotExists);
            }));

            g.Add(new Production(UniqueOpt, Array.Empty<Symbol>(), _ => false));
            g.Add(new Production(UniqueOpt, new[]
            {
                K(SqlTokenKind.Unique)
            }, _ => true));

            g.Add(new Production(IndexNameOpt, Array.Empty<Symbol>(), _ => null));
            g.Add(new Production(IndexNameOpt, new[]
            {
                tId
            }, rhs => Tok(rhs[0]).Lexeme));

            g.Add(new Production(Insert, new[]
            {
                K(SqlTokenKind.Insert), K(SqlTokenKind.Into), tId, tLParen, IdentList, tRParen, K(SqlTokenKind.Values), tLParen, ExprList, tRParen
            }, rhs =>
            {
                string table = Tok(rhs[2]).Lexeme;
                string[] cols = ((List<string>)rhs[4]!).ToArray();
                SqlExpression[] values = ((List<SqlExpression>)rhs[8]!).ToArray();
                return new InsertStatement(table, cols, values);
            }));

            g.Add(new Production(IdentList, new[]
            {
                IdentList, tComma, tId
            }, rhs =>
            {
                List<string> list = (List<string>)rhs[0]!;
                list.Add(Tok(rhs[2]).Lexeme);
                return list;
            }));
            g.Add(new Production(IdentList, new[]
            {
                tId
            }, rhs => new List<string>
            {
                Tok(rhs[0]).Lexeme
            }));

            g.Add(new Production(ExprList, new[]
            {
                ExprList, tComma, Expr
            }, rhs =>
            {
                List<SqlExpression> list = (List<SqlExpression>)rhs[0]!;
                list.Add((SqlExpression)rhs[2]!);
                return list;
            }));
            g.Add(new Production(ExprList, new[]
            {
                Expr
            }, rhs => new List<SqlExpression>
            {
                (SqlExpression)rhs[0]!
            }));

            g.Add(new Production(Update, new[]
            {
                K(SqlTokenKind.Update), tId, K(SqlTokenKind.Set), AssignmentList, WhereOpt
            }, rhs =>
            {
                string table = Tok(rhs[1]).Lexeme;
                SqlAssignment[] assigns = ((List<SqlAssignment>)rhs[3]!).ToArray();
                SqlExpression? where = rhs[4] as SqlExpression;
                return new UpdateStatement(table, assigns, where);
            }));

            g.Add(new Production(AssignmentList, new[]
            {
                AssignmentList, tComma, Assignment
            }, rhs =>
            {
                List<SqlAssignment> list = (List<SqlAssignment>)rhs[0]!;
                list.Add((SqlAssignment)rhs[2]!);
                return list;
            }));
            g.Add(new Production(AssignmentList, new[]
            {
                Assignment
            }, rhs => new List<SqlAssignment>
            {
                (SqlAssignment)rhs[0]!
            }));

            g.Add(new Production(Assignment, new[]
            {
                tId, tEq, Expr
            }, rhs => new SqlAssignment(Tok(rhs[0]).Lexeme, (SqlExpression)rhs[2]!)));

            g.Add(new Production(Delete, new[]
            {
                K(SqlTokenKind.Delete), K(SqlTokenKind.From), tId, WhereOpt
            }, rhs =>
            {
                string table = Tok(rhs[2]).Lexeme;
                SqlExpression? where = rhs[3] as SqlExpression;
                return new DeleteStatement(table, where);
            }));

            g.Add(new Production(Select, new[]
            {
                K(SqlTokenKind.Select), SelectList, K(SqlTokenKind.From), tId, WhereOpt, OrderByOpt, LimitOpt
            }, rhs =>
            {
                string[]? cols = rhs[1] as string[];
                string table = Tok(rhs[3]).Lexeme;
                SqlExpression? where = rhs[4] as SqlExpression;
                OrderByClause[] orderBy = (OrderByClause[])rhs[5]!;
                int? limit = rhs[6] is int i ? i : (int?)null;
                return new SelectStatement(table, cols, where, orderBy, limit);
            }));

            g.Add(new Production(SelectList, new[]
            {
                tStar
            }, _ => null));
            g.Add(new Production(SelectList, new[]
            {
                IdentList
            }, rhs => ((List<string>)rhs[0]!).ToArray()));

            g.Add(new Production(WhereOpt, Array.Empty<Symbol>(), _ => null));
            g.Add(new Production(WhereOpt, new[]
            {
                K(SqlTokenKind.Where), Expr
            }, rhs => rhs[1]));

            g.Add(new Production(OrderByOpt, Array.Empty<Symbol>(), _ => Array.Empty<OrderByClause>()));
            g.Add(new Production(OrderByOpt, new[]
            {
                K(SqlTokenKind.Order), K(SqlTokenKind.By), OrderByList
            }, rhs => ((List<OrderByClause>)rhs[2]!).ToArray()));

            g.Add(new Production(OrderByList, new[]
            {
                OrderByList, tComma, OrderByItem
            }, rhs =>
            {
                List<OrderByClause> list = (List<OrderByClause>)rhs[0]!;
                list.Add((OrderByClause)rhs[2]!);
                return list;
            }));
            g.Add(new Production(OrderByList, new[]
            {
                OrderByItem
            }, rhs => new List<OrderByClause>
            {
                (OrderByClause)rhs[0]!
            }));

            g.Add(new Production(OrderByItem, new[]
            {
                tId, OrderDirOpt
            }, rhs =>
            {
                string col = Tok(rhs[0]).Lexeme;
                bool desc = (bool)rhs[1]!;
                return new OrderByClause(col, desc);
            }));

            g.Add(new Production(OrderDirOpt, Array.Empty<Symbol>(), _ => false));
            g.Add(new Production(OrderDirOpt, new[]
            {
                K(SqlTokenKind.Asc)
            }, _ => false));
            g.Add(new Production(OrderDirOpt, new[]
            {
                K(SqlTokenKind.Desc)
            }, _ => true));

            g.Add(new Production(LimitOpt, Array.Empty<Symbol>(), _ => null));
            g.Add(new Production(LimitOpt, new[]
            {
                K(SqlTokenKind.Limit), tNum
            }, rhs =>
            {
                SqlToken token = Tok(rhs[1]);
                if (token.Literal is null)
                {
                    return null;
                }

                DbValue lit = token.Literal.Value;
                if (lit.Kind != DbValueKind.Int64)
                {
                    throw new SqlParseException("LIMIT expects an integer", token);
                }

                long l = lit.AsInt64();
                if (l < 0 || l > int.MaxValue)
                {
                    throw new SqlParseException("LIMIT out of range", token);
                }

                return (int)l;
            }));

            g.Add(new Production(Expr, new[]
            {
                OrExpr
            }, rhs => rhs[0]));

            g.Add(new Production(OrExpr, new[]
            {
                OrExpr, K(SqlTokenKind.Or), AndExpr
            }, rhs => new SqlBinaryExpression(SqlBinaryOp.Or, (SqlExpression)rhs[0]!, (SqlExpression)rhs[2]!)));
            g.Add(new Production(OrExpr, new[]
            {
                AndExpr
            }, rhs => rhs[0]));

            g.Add(new Production(AndExpr, new[]
            {
                AndExpr, K(SqlTokenKind.And), NotExpr
            }, rhs => new SqlBinaryExpression(SqlBinaryOp.And, (SqlExpression)rhs[0]!, (SqlExpression)rhs[2]!)));
            g.Add(new Production(AndExpr, new[]
            {
                NotExpr
            }, rhs => rhs[0]));

            g.Add(new Production(NotExpr, new[]
            {
                K(SqlTokenKind.Not), NotExpr
            }, rhs => new SqlUnaryExpression(SqlUnaryOp.Not, (SqlExpression)rhs[1]!)));
            g.Add(new Production(NotExpr, new[]
            {
                Comparison
            }, rhs => rhs[0]));

            g.Add(new Production(Comparison, new[]
            {
                Primary, CompareOp, Primary
            }, rhs => new SqlBinaryExpression((SqlBinaryOp)rhs[1]!, (SqlExpression)rhs[0]!, (SqlExpression)rhs[2]!)));
            g.Add(new Production(Comparison, new[]
            {
                Primary
            }, rhs => rhs[0]));

            g.Add(new Production(CompareOp, new[]
            {
                tEq
            }, _ => SqlBinaryOp.Eq));
            g.Add(new Production(CompareOp, new[]
            {
                tNeq
            }, _ => SqlBinaryOp.Neq));
            g.Add(new Production(CompareOp, new[]
            {
                tLt
            }, _ => SqlBinaryOp.Lt));
            g.Add(new Production(CompareOp, new[]
            {
                tLte
            }, _ => SqlBinaryOp.Lte));
            g.Add(new Production(CompareOp, new[]
            {
                tGt
            }, _ => SqlBinaryOp.Gt));
            g.Add(new Production(CompareOp, new[]
            {
                tGte
            }, _ => SqlBinaryOp.Gte));

            g.Add(new Production(Primary, new[]
            {
                tLParen, Expr, tRParen
            }, rhs => rhs[1]));
            g.Add(new Production(Primary, new[]
            {
                tPlus, Primary
            }, rhs => new SqlUnaryExpression(SqlUnaryOp.Plus, (SqlExpression)rhs[1]!)));
            g.Add(new Production(Primary, new[]
            {
                tMinus, Primary
            }, rhs => new SqlUnaryExpression(SqlUnaryOp.Negate, (SqlExpression)rhs[1]!)));
            g.Add(new Production(Primary, new[]
            {
                Literal
            }, rhs => rhs[0]));
            g.Add(new Production(Primary, new[]
            {
                tId
            }, rhs => new SqlIdentifierExpression(Tok(rhs[0]).Lexeme)));

            g.Add(new Production(Literal, new[]
            {
                tNum
            }, rhs => new SqlLiteralExpression(Tok(rhs[0]).Literal!.Value)));
            g.Add(new Production(Literal, new[]
            {
                tStr
            }, rhs => new SqlLiteralExpression(Tok(rhs[0]).Literal!.Value)));
            g.Add(new Production(Literal, new[]
            {
                K(SqlTokenKind.Null)
            }, rhs => new SqlLiteralExpression(Tok(rhs[0]).Literal!.Value)));
            g.Add(new Production(Literal, new[]
            {
                K(SqlTokenKind.True)
            }, rhs => new SqlLiteralExpression(Tok(rhs[0]).Literal!.Value)));
            g.Add(new Production(Literal, new[]
            {
                K(SqlTokenKind.False)
            }, rhs => new SqlLiteralExpression(Tok(rhs[0]).Literal!.Value)));

            return g;

            static SqlToken Tok(object? o)
            {
                return o is SqlToken t ? t : throw new InvalidOperationException("Expected token.");
            }
        }
    }
}
