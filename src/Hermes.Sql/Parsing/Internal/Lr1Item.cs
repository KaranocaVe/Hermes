namespace Hermes.Sql;

internal readonly record struct Lr1Item(int ProductionIndex, int Dot, SqlTokenKind Lookahead);

internal readonly record struct CoreItem(int ProductionIndex, int Dot);

