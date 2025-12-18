namespace Hermes.Server.Road;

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

    public int NodeCount => _nodes.Length;

    public int EdgeCount => _adjacency.Sum(x => x.Length);

    public GeoPoint GetNode(int nodeId) => _nodes[nodeId];

    public ReadOnlySpan<RoadEdge> GetOutgoingEdges(int nodeId) => _adjacency[nodeId];

    public int FindNearestNode(in GeoPoint point, double maxSearchRadiusMeters = 800.0)
        => _grid.FindNearestNode(_nodes, point, maxSearchRadiusMeters);
}

