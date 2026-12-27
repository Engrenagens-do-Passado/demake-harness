namespace helengine.demake.unreal3.conversion;

public enum Axis { X = 1, Y = 2, Z = 3, NegativeX = -1, NegativeY = -2, NegativeZ = -3 }
public enum TriangleOrder { Source, Reversed }
public enum ExtraUvEncoding { RequireHalf, AllowNativeFloat }

/// <summary>Explicit game choices. The material function receives (source section, signed material reference).</summary>
public sealed record MeshRules(Axis X, Axis Y, Axis Z, TriangleOrder Order, ExtraUvEncoding ExtraUv,
    Func<int, int, string> MaterialSlot)
{
    internal bool ValidateAndGetReflection()
    {
        if (!Enum.IsDefined(X) || !Enum.IsDefined(Y) || !Enum.IsDefined(Z) ||
            !Enum.IsDefined(Order) || !Enum.IsDefined(ExtraUv) || MaterialSlot == null)
            throw new InvalidDataException("Incomplete mesh rules.");
        int a = Math.Abs((int)X), b = Math.Abs((int)Y), c = Math.Abs((int)Z);
        if (a == b || b == c || c == a) throw new InvalidDataException("An axis may occur only once.");
        // The permutation parity and all axis reflections contribute to the tangent basis sign.
        return (a > b) ^ (a > c) ^ (b > c) ^ ((int)X * (int)Y * (int)Z < 0);
    }

    internal string Slot(int index, int material)
    {
        string name = MaterialSlot(index, material);
        if (string.IsNullOrWhiteSpace(name) || name.Contains('\0')) throw new InvalidDataException("Empty or invalid material slot.");
        return name;
    }

    internal static float Map(Axis axis, float x, float y, float z) => axis switch
    {
        Axis.X => x, Axis.Y => y, Axis.Z => z, Axis.NegativeX => -x, Axis.NegativeY => -y, Axis.NegativeZ => -z,
        _ => throw new InvalidDataException("Unknown axis.")
    };

    internal static byte Map(Axis axis, ReadOnlySpan<byte> unorm)
    {
        int signed = (int)axis;
        byte value = unorm[Math.Abs(signed) - 1];
        return signed < 0 ? (byte)(255 - value) : value;
    }
}
