namespace Hermes.Server.Scenarios
{
    /// <summary>
    /// 场景目录：提供可用场景清单与按 id 查找能力。
    /// </summary>
    public interface IScenarioCatalog
    {
        /// <summary>列出所有场景定义。</summary>
        IReadOnlyList<ScenarioDefinition> List();

        /// <summary>按 id 获取场景定义；不存在返回 null。</summary>
        ScenarioDefinition? Get(int id);
    }
}
