namespace Hermes.Server.Road
{
    /// <summary>
    /// 地理坐标点（WGS84，经纬度）。
    /// </summary>
    public readonly record struct GeoPoint(double Lng, double Lat);
}
