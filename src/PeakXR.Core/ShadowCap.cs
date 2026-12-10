namespace PeakXR.Core;

/// <summary>
/// A VR cap on one of the game's shadow values (cascade count, map resolution, soft-shadow quality): zero or less keeps
/// the game's value, and a cap never raises it, so the game's own lower settings still win (#6).
/// </summary>
public static class ShadowCap
{
    public static int Apply(int game, int cap) => cap <= 0 ? game : System.Math.Min(game, cap);
}
