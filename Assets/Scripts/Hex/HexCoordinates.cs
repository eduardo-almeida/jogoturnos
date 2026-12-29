using System;
using UnityEngine;

[Serializable]
public struct HexCoordinates : IEquatable<HexCoordinates>
{
    private static readonly HexCoordinates[] Directions =
    {
        new HexCoordinates(0, 1),
        new HexCoordinates(-1, 1),
        new HexCoordinates(-1, 0),
        new HexCoordinates(0, -1),
        new HexCoordinates(1, -1),
        new HexCoordinates(1, 0)
    };

    public int q;
    public int r;

    public HexCoordinates(int q, int r)
    {
        this.q = q;
        this.r = r;
    }

    public int S => -q - r;

    public int DistanceTo(HexCoordinates other)
    {
        return (Mathf.Abs(q - other.q) + Mathf.Abs(r - other.r) + Mathf.Abs(S - other.S)) / 2;
    }

    public HexCoordinates GetNeighbor(int direction)
    {
        HexCoordinates offset = Directions[(direction % Directions.Length + Directions.Length) % Directions.Length];
        return this + offset;
    }

    public Vector3 ToWorldPosition(float radius)
    {
        return new Vector3(
            Mathf.Sqrt(3f) * radius * (q + r * 0.5f),
            0f,
            1.5f * radius * r
        );
    }

    public static HexCoordinates FromWorldPosition(Vector3 position, float radius)
    {
        float fractionalR = position.z / (1.5f * radius);
        float fractionalQ = position.x / (Mathf.Sqrt(3f) * radius) - fractionalR * 0.5f;
        float fractionalS = -fractionalQ - fractionalR;

        int roundedQ = Mathf.RoundToInt(fractionalQ);
        int roundedR = Mathf.RoundToInt(fractionalR);
        int roundedS = Mathf.RoundToInt(fractionalS);

        float qDifference = Mathf.Abs(roundedQ - fractionalQ);
        float rDifference = Mathf.Abs(roundedR - fractionalR);
        float sDifference = Mathf.Abs(roundedS - fractionalS);

        if (qDifference > rDifference && qDifference > sDifference)
            roundedQ = -roundedR - roundedS;
        else if (rDifference > sDifference)
            roundedR = -roundedQ - roundedS;

        return new HexCoordinates(roundedQ, roundedR);
    }

    public bool Equals(HexCoordinates other)
    {
        return q == other.q && r == other.r;
    }

    public override bool Equals(object obj)
    {
        return obj is HexCoordinates other && Equals(other);
    }

    public override int GetHashCode()
    {
        unchecked
        {
            return (q * 397) ^ r;
        }
    }

    public override string ToString()
    {
        return "(" + q + ", " + r + ", " + S + ")";
    }

    public static HexCoordinates operator +(HexCoordinates a, HexCoordinates b)
    {
        return new HexCoordinates(a.q + b.q, a.r + b.r);
    }

    public static HexCoordinates operator -(HexCoordinates a, HexCoordinates b)
    {
        return new HexCoordinates(a.q - b.q, a.r - b.r);
    }

    public static bool operator ==(HexCoordinates a, HexCoordinates b)
    {
        return a.Equals(b);
    }

    public static bool operator !=(HexCoordinates a, HexCoordinates b)
    {
        return !a.Equals(b);
    }
}
