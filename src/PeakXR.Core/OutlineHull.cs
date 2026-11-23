using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The shell of an inverted-hull outline: a copy of a mesh with every vertex pushed out along its normal, drawn
/// back faces only, so it shows as a line around the silhouette of the mesh in front of it.
/// </summary>
public static class OutlineHull
{
    /// <summary>Writes each of <paramref name="positions"/> moved <paramref name="distance"/> along the mean normal
    /// of every vertex at that same position. A hard edge stores its corner once per face with a normal each; pushed
    /// along their own normals the copies part and the shell cracks open there.</summary>
    public static void Inflate(
        IReadOnlyList<Vector3> positions,
        IReadOnlyList<Vector3> normals,
        float distance,
        Vector3[] into
    )
    {
        var sum = new Dictionary<Vector3, Vector3>(positions.Count);
        for (int i = 0; i < positions.Count; i++)
        {
            sum.TryGetValue(positions[i], out var n);
            sum[positions[i]] = n + normals[i];
        }
        for (int i = 0; i < positions.Count; i++)
        {
            var n = sum[positions[i]];
            float length = n.Length();
            // Opposed normals cancel: the vertex stays, better than a push in a rounding error's direction.
            into[i] = length > 1e-6f ? positions[i] + n * (distance / length) : positions[i];
        }
    }
}

/// <summary>A vertex's four strongest bone weights, largest first, as a skinned mesh stores them. Fed the weights of
/// the bones that matter one at a time; <see cref="Close"/> gives what is left of 1 to one stand-in bone for all the
/// others.</summary>
public struct Skin4
{
    public int Bone0 { get; private set; }
    public int Bone1 { get; private set; }
    public int Bone2 { get; private set; }
    public int Bone3 { get; private set; }
    public float Weight0 { get; private set; }
    public float Weight1 { get; private set; }
    public float Weight2 { get; private set; }
    public float Weight3 { get; private set; }

    /// <summary>Sum of every weight added, kept or not.</summary>
    public float Total { get; private set; }

    public void Add(int bone, float weight)
    {
        Total += weight;
        Insert(bone, weight);
    }

    /// <summary>Gives the weight not added to <paramref name="rest"/> and scales the kept four to sum to 1.</summary>
    public void Close(int rest)
    {
        if (Total < 0.999f)
            Insert(rest, 1f - Total);
        float sum = Weight0 + Weight1 + Weight2 + Weight3;
        if (sum <= 0f)
            return;
        Weight0 /= sum;
        Weight1 /= sum;
        Weight2 /= sum;
        Weight3 /= sum;
    }

    private void Insert(int bone, float weight)
    {
        if (weight > Weight0)
        {
            (Bone3, Weight3) = (Bone2, Weight2);
            (Bone2, Weight2) = (Bone1, Weight1);
            (Bone1, Weight1) = (Bone0, Weight0);
            (Bone0, Weight0) = (bone, weight);
        }
        else if (weight > Weight1)
        {
            (Bone3, Weight3) = (Bone2, Weight2);
            (Bone2, Weight2) = (Bone1, Weight1);
            (Bone1, Weight1) = (bone, weight);
        }
        else if (weight > Weight2)
        {
            (Bone3, Weight3) = (Bone2, Weight2);
            (Bone2, Weight2) = (bone, weight);
        }
        else if (weight > Weight3)
            (Bone3, Weight3) = (bone, weight);
    }
}
