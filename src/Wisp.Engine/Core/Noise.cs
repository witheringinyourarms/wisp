using System.Numerics;

namespace Wisp.Engine.Core;

/// <summary>
/// 3D simplex noise (Gustavson) plus a divergence-free 2D curl field.
/// The third dimension is time, which gives smoothly evolving flow.
/// </summary>
public static class Noise
{
    private static readonly byte[] Perm = new byte[512];
    private static readonly sbyte[] Grad3 = { 1,1,0, -1,1,0, 1,-1,0, -1,-1,0, 1,0,1, -1,0,1, 1,0,-1, -1,0,-1, 0,1,1, 0,-1,1, 0,1,-1, 0,-1,-1 };

    static Noise()
    {
        var p = new byte[256];
        for (int i = 0; i < 256; i++) p[i] = (byte)i;
        var r = new Rng(1337);
        for (int i = 255; i > 0; i--) { int j = (int)(r.NextU() % (uint)(i + 1)); (p[i], p[j]) = (p[j], p[i]); }
        for (int i = 0; i < 512; i++) Perm[i] = p[i & 255];
    }

    private static int FastFloor(float x) => x >= 0 ? (int)x : (int)x - 1;

    private static float Dot(int gi, float x, float y, float z) => Grad3[gi * 3] * x + Grad3[gi * 3 + 1] * y + Grad3[gi * 3 + 2] * z;

    /// <summary>Simplex noise in roughly [-1,1].</summary>
    public static float Simplex(float x, float y, float z)
    {
        const float F3 = 1f / 3f, G3 = 1f / 6f;
        float s = (x + y + z) * F3;
        int i = FastFloor(x + s), j = FastFloor(y + s), k = FastFloor(z + s);
        float t = (i + j + k) * G3;
        float x0 = x - (i - t), y0 = y - (j - t), z0 = z - (k - t);
        int i1, j1, k1, i2, j2, k2;
        if (x0 >= y0)
        {
            if (y0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
            else if (x0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 0; k2 = 1; }
            else { i1 = 0; j1 = 0; k1 = 1; i2 = 1; j2 = 0; k2 = 1; }
        }
        else
        {
            if (y0 < z0) { i1 = 0; j1 = 0; k1 = 1; i2 = 0; j2 = 1; k2 = 1; }
            else if (x0 < z0) { i1 = 0; j1 = 1; k1 = 0; i2 = 0; j2 = 1; k2 = 1; }
            else { i1 = 0; j1 = 1; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
        }
        float x1 = x0 - i1 + G3, y1 = y0 - j1 + G3, z1 = z0 - k1 + G3;
        float x2 = x0 - i2 + 2f * G3, y2 = y0 - j2 + 2f * G3, z2 = z0 - k2 + 2f * G3;
        float x3 = x0 - 1f + 3f * G3, y3 = y0 - 1f + 3f * G3, z3 = z0 - 1f + 3f * G3;
        int ii = i & 255, jj = j & 255, kk = k & 255;
        float n = 0;
        float t0 = 0.6f - x0 * x0 - y0 * y0 - z0 * z0;
        if (t0 > 0) { t0 *= t0; n += t0 * t0 * Dot(Perm[ii + Perm[jj + Perm[kk]]] % 12, x0, y0, z0); }
        float t1 = 0.6f - x1 * x1 - y1 * y1 - z1 * z1;
        if (t1 > 0) { t1 *= t1; n += t1 * t1 * Dot(Perm[ii + i1 + Perm[jj + j1 + Perm[kk + k1]]] % 12, x1, y1, z1); }
        float t2 = 0.6f - x2 * x2 - y2 * y2 - z2 * z2;
        if (t2 > 0) { t2 *= t2; n += t2 * t2 * Dot(Perm[ii + i2 + Perm[jj + j2 + Perm[kk + k2]]] % 12, x2, y2, z2); }
        float t3 = 0.6f - x3 * x3 - y3 * y3 - z3 * z3;
        if (t3 > 0) { t3 *= t3; n += t3 * t3 * Dot(Perm[ii + 1 + Perm[jj + 1 + Perm[kk + 1]]] % 12, x3, y3, z3); }
        return 32f * n;
    }

    /// <summary>Divergence-free 2D flow from the curl of a noise potential. Output roughly unit scale.</summary>
    public static Vector2 Curl(float x, float y, float time)
    {
        const float e = 0.01f;
        float n1 = Simplex(x, y + e, time), n2 = Simplex(x, y - e, time);
        float n3 = Simplex(x + e, y, time), n4 = Simplex(x - e, y, time);
        return new Vector2((n1 - n2) / (2 * e), -(n3 - n4) / (2 * e)) * 0.25f;
    }
}
