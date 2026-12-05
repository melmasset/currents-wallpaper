namespace CurrentsWallpaper;

/// <summary>
/// Velocity field of the liquid on the cover, in image coordinates (u, v in 0..1).
/// - Uniform current along the grooves (top-left → bottom-right).
/// - Potential flow around the sphere (fluid parts in front of it and closes up behind it).
/// - Turbulent wake behind the sphere: travelling meanders that decay downstream.
/// Constants are tuned for the original square cover.
/// </summary>
internal static class FlowField
{
    // Flow direction, along the grooves (follows the red line).
    public const float Dx = 0.633f, Dy = 0.774f;
    // Sphere, in uv.
    /// <summary>Sphere as measured on the 1200×1200 cover (uv).</summary>
    public const float SphereX = 0.534f, SphereY = 0.643f, SphereR = 0.114f;
    // Frozen area: enlarged a little so no part of the sphere is ever advected.
    private const float Cx = SphereX, Cy = SphereY, R = SphereR * 1.12f;
    /// <summary>Boundary layer: the fluid slows to a stop over this distance from the sphere's surface.</summary>
    private const float Boundary = 0.035f;
    /// <summary>Vanishing point of the grooves (uv), set from the cover's measurement.</summary>
    public static float VanishU = -1.42f, VanishV = -1.56f;

    public static bool InsideSphere(float u, float v)
    {
        float x = u - Cx, y = v - Cy;
        return x * x + y * y < R * R;
    }

    /// <summary>Moves a point that falls inside the sphere onto its surface, so fluid never "picks up" sphere pixels.</summary>
    public static void PushOutOfSphere(ref float u, ref float v)
    {
        float x = u - Cx, y = v - Cy, d2 = x * x + y * y;
        const float edge = R * 1.02f;
        if (d2 >= edge * edge) return;
        float d = MathF.Max(MathF.Sqrt(d2), 1e-5f);
        u = Cx + x / d * edge;
        v = Cy + y / d * edge;
    }

    /// <summary>Velocity at (u, v) and time t, in "current units" (1 = free-stream speed).</summary>
    public static (float vx, float vy) Velocity(float u, float v, float t)
    {
        float px = u - Cx, py = v - Cy;
        // Flow frame: x along the current, y across it.
        float x = px * Dx + py * Dy;
        float y = -px * Dy + py * Dx;
        float r2 = x * x + y * y;
        if (r2 < R * R) return (0, 0);

        // Potential flow around a cylinder of radius R.
        float r4 = r2 * r2, R2 = R * R;
        float ux = 1f - R2 * (x * x - y * y) / r4;
        float uy = -2f * R2 * x * y / r4;

        // Turbulent wake: only behind the sphere, about its width, fading downstream.
        // Near its surface the fluid sticks to it (no-slip), so the sphere's outline never shimmers.
        float stick = Smooth((MathF.Sqrt(r2) - R) / Boundary);
        ux *= stick; uy *= stick;
        float fx = ux * Dx - uy * Dy, fy = ux * Dy + uy * Dx;

        // Wake: behind the sphere the fluid follows the red-orange trail (which bends downwards),
        // with travelling meanders across it that are strongest on its axis.
        if (x > 0)
        {
            var (s, tx, ty, along) = NearestOnTrail(u, v);
            float width = TrailWidthAt(v);
            float wt = MathF.Exp(-(s / width) * (s / width)) * Smooth(x / R) * stick;
            float core = MathF.Exp(-(s / (0.6f * width)) * (s / (0.6f * width)));
            float meander = 0.9f * core * MathF.Sin(along * 45f - t * 2.4f + MathF.Sin(s * 60f + t * 0.7f) * 1.2f);
            float wx = 0.8f * tx - meander * ty, wy = 0.8f * ty + meander * tx;
            fx += (wx - fx) * wt; fy += (wy - fy) * wt;
        }

        // Outside the red stream nothing moves: those cells keep exactly the same character every frame.
        float active = Activity(u, v);
        return (fx * active, fy * active);
    }

    /// <summary>Trail half-width: it widens as it goes down.</summary>
    public static float TrailWidthAt(float v) => TrailWidth * (1 + 0.8f * Smooth((v - 0.7f) / 0.3f));

    /// <summary>Signed distance to the trail, its unit tangent there, and arc length along it.</summary>
    private static (float s, float tx, float ty, float along) NearestOnTrail(float u, float v)
    {
        float best = float.MaxValue, bs = 0, btx = Dx, bty = Dy, bAlong = 0, acc = 0;
        for (int i = 0; i + 1 < Trail.Length; i++)
        {
            float ax = Trail[i].u, ay = Trail[i].v, bx = Trail[i + 1].u - ax, by = Trail[i + 1].v - ay;
            float len = MathF.Sqrt(bx * bx + by * by);
            float k = Math.Clamp(((u - ax) * bx + (v - ay) * by) / (len * len), 0f, 1f);
            float dx = u - ax - k * bx, dy = v - ay - k * by, d2 = dx * dx + dy * dy;
            if (d2 < best)
            {
                best = d2; btx = bx / len; bty = by / len;
                bs = dx * -bty + dy * btx; bAlong = acc + k * len;
            }
            acc += len;
        }
        return (bs, btx, bty, bAlong);
    }

    // The moving fluid is the red stream only: the red line upstream, around the sphere, and its trail behind.
    private static readonly (float u, float v)[] RedLine = [(-0.064f, -0.1f), (0.465f, 0.535f)];
    private static readonly (float u, float v)[] Trail =
        [(0.62f, 0.62f), (0.675f, 0.665f), (0.70f, 0.74f), (0.74f, 0.83f), (0.77f, 0.93f), (0.78f, 1.05f)];
    private const float RedWidth = 0.035f, TrailWidth = 0.06f;

    /// <summary>1 inside the red stream (line, sphere surroundings, trail), fading to 0 elsewhere: the rest is still.</summary>
    private static float Activity(float u, float v)
    {
        float a = 1 - Smooth(PolylineDistance(RedLine, u, v) / RedWidth);
        float d = MathF.Sqrt((u - Cx) * (u - Cx) + (v - Cy) * (v - Cy));
        a = MathF.Max(a, 1 - Smooth((d - 1.25f * R) / (0.5f * R)));
        a = MathF.Max(a, 1 - Smooth(PolylineDistance(Trail, u, v) / TrailWidthAt(v)));
        return a;
    }

    /// <summary>Distance (uv) to the disturbed part: the sphere's surface or its trail.</summary>
    public static float WakeDistance(float u, float v) =>
        MathF.Min(MathF.Max(0, MathF.Sqrt((u - Cx) * (u - Cx) + (v - Cy) * (v - Cy)) - R), PolylineDistance(Trail, u, v));

    public static float RedLineDistance(float u, float v) => PolylineDistance(RedLine, u, v);

    private static float PolylineDistance((float u, float v)[] p, float u, float v)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < p.Length; i++)
        {
            float ax = p[i].u, ay = p[i].v, bx = p[i + 1].u - ax, by = p[i + 1].v - ay;
            float t = Math.Clamp(((u - ax) * bx + (v - ay) * by) / (bx * bx + by * by), 0f, 1f);
            float dx = u - ax - t * bx, dy = v - ay - t * by;
            best = MathF.Min(best, dx * dx + dy * dy);
        }
        return MathF.Sqrt(best);
    }

    private static float Smooth(float s)
    {
        s = Math.Clamp(s, 0f, 1f);
        return s * s * (3f - 2f * s);
    }
}
