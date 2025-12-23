namespace Hermes.Server.Road
{
    /// <summary>
    /// 内存态路网图：节点坐标 + 邻接表，并提供最近节点查询能力（用于吸附与路由）。
    /// </summary>
    public sealed class RoadGraph
    {
        private readonly GeoPoint[] _nodes;
        private readonly RoadEdge[][] _adjacency;
        private readonly RoadGridIndex _grid;

        public RoadGraph(GeoPoint[] nodes, RoadEdge[][] adjacency, RoadGridIndex grid)
        {
            _nodes = nodes ?? throw new ArgumentNullException(nameof(nodes));
            _adjacency = adjacency ?? throw new ArgumentNullException(nameof(adjacency));
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            if (_adjacency.Length != _nodes.Length)
            {
                throw new ArgumentException("Adjacency length must match nodes length.", nameof(adjacency));
            }
        }

        /// <summary>节点数量。</summary>
        public int NodeCount
        {
            get => _nodes.Length;
        }

        /// <summary>边数量（邻接表总长度）。</summary>
        public int EdgeCount
        {
            get => _adjacency.Sum(x => x.Length);
        }

        /// <summary>按 nodeId 获取节点坐标。</summary>
        public GeoPoint GetNode(int nodeId)
        {
            return _nodes[nodeId];
        }

        /// <summary>获取指定节点的出边集合（只读视图）。</summary>
        public ReadOnlySpan<RoadEdge> GetOutgoingEdges(int nodeId)
        {
            return _adjacency[nodeId];
        }

        /// <summary>
        /// 在给定点附近查找最近的路网节点（用于吸附）；找不到返回负数。
        /// </summary>
        public int FindNearestNode(in GeoPoint point, double maxSearchRadiusMeters = 800.0)
        {
            return _grid.FindNearestNode(_nodes, point, maxSearchRadiusMeters);
        }
    }
}
