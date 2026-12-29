using System;

public enum HexTerrainType
{
    DeepWater,
    Shore,
    Grassland,
    Forest,
    Desert,
    Mountain,
    Snow
}

[Serializable]
public sealed class HexCellData
{
    public int q;
    public int r;
    public int elevation;
    public float moisture;
    public HexTerrainType terrain;
    public int roadEdges;
    public int riverEdges;
    public bool explored;
    public bool visible;

    public HexCoordinates Coordinates => new HexCoordinates(q, r);

    public bool HasRoad(int direction)
    {
        return (roadEdges & (1 << direction)) != 0;
    }

    public bool HasRiver(int direction)
    {
        return (riverEdges & (1 << direction)) != 0;
    }

    public void SetRoad(int direction, bool value)
    {
        SetEdge(ref roadEdges, direction, value);
    }

    public void SetRiver(int direction, bool value)
    {
        SetEdge(ref riverEdges, direction, value);
    }

    private static void SetEdge(ref int mask, int direction, bool value)
    {
        int bit = 1 << direction;
        if (value)
            mask |= bit;
        else
            mask &= ~bit;
    }
}
