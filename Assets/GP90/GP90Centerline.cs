using System.Collections.Generic;
using UnityEngine;

namespace GP90
{
    /// <summary>
    /// Traces the middle of the road around a track by "walking" along the road collider:
    /// at each step it looks ahead in a fan of directions, keeps the one with the most road on both
    /// sides, and re-centres between the road edges. Works on any closed circuit, including ones that
    /// cross over themselves, because it only ever looks at the road near its own height.
    /// </summary>
    public static class GP90Centerline
    {
        private static bool Ground(Collider road, Vector3 p, float refY, float s, out Vector3 hit)
        {
            RaycastHit h;
            var ray = new Ray(new Vector3(p.x, refY + 3f * s, p.z), Vector3.down);
            if (road.Raycast(ray, out h, 9f * s)) { hit = h.point; return true; }
            hit = p;
            return false;
        }

        private static float EdgeDistance(Collider road, Vector3 from, Vector3 side, float max, float step, float s)
        {
            float y = from.y, d = 0f;
            while (d < max)
            {
                d += step;
                Vector3 h;
                if (!Ground(road, from + side * d, y, s, out h)) return d - step;
                y = h.y;
            }
            return max;
        }

        /// <summary>
        /// Uses a hand-drawn closed line instead of tracing: turned to run the way the track is driven, started
        /// a little way past the start point (like the traced line), evenly spaced and put on the road.
        /// </summary>
        public static List<Vector3> FromLine(Collider road, IList<Vector3> drawn, Vector3 start, Vector3 direction, float s, out List<float> halfWidths)
        {
            halfWidths = new List<float>();
            var raw = new List<Vector3>(drawn);
            var line = new List<Vector3>();
            if (raw.Count < 4) return line;
            int n = raw.Count, near = 0;
            for (int i = 1; i < n; i++)
                if ((raw[i] - start).sqrMagnitude < (raw[near] - start).sqrMagnitude) near = i;
            Vector3 along = raw[(near + 1) % n] - raw[(near - 1 + n) % n];
            if (Vector3.Dot(new Vector3(along.x, 0f, along.z), direction) < 0f) { raw.Reverse(); near = n - 1 - near; }
            var r = new List<Vector3>(n);
            for (int i = 0; i < n; i++) r.Add(raw[(near + i) % n]);

            var cumulative = new float[n + 1];
            for (int i = 0; i < n; i++) cumulative[i + 1] = cumulative[i] + Vector3.Distance(r[i], r[(i + 1) % n]);
            float total = cumulative[n];
            int count = Mathf.Max(12, Mathf.RoundToInt(total / (22f * s)));
            float offset = 80f * s;
            int seg = 0;
            for (int k = 0; k < count; k++)
            {
                float d = (offset + total * k / count) % total;
                if (k == 0 || d < cumulative[seg]) seg = 0;
                while (seg < n - 1 && cumulative[seg + 1] < d) seg++;
                float t = Mathf.InverseLerp(cumulative[seg], cumulative[seg + 1], d);
                Vector3 p = Vector3.Lerp(r[seg], r[(seg + 1) % n], t);
                RaycastHit h;
                if (road.Raycast(new Ray(p + Vector3.up * 20f * s, Vector3.down), out h, 40f * s)) p = h.point;
                line.Add(p);
            }
            for (int k = 0; k < count; k++)
            {
                Vector3 dir = line[(k + 1) % count] - line[(k - 1 + count) % count];
                dir.y = 0f;
                Vector3 right = Vector3.Cross(Vector3.up, dir.normalized);
                float cap = 8f * s;
                float l = Mathf.Min(EdgeDistance(road, line[k], -right, 24f * s, 1.5f * s, s), cap);
                float rr = Mathf.Min(EdgeDistance(road, line[k], right, 24f * s, 1.5f * s, s), cap);
                halfWidths.Add((l + rr) * 0.5f);
            }
            return line;
        }

        public static List<Vector3> Trace(Collider road, Vector3 start, Vector3 direction, float s, out List<float> halfWidths, out bool closed)
        {
            var raw = new List<Vector3>();
            var rawWidth = new List<float>();
            halfWidths = new List<float>();
            closed = false;
            if (road == null) return raw;

            RaycastHit first;
            if (!road.Raycast(new Ray(start + Vector3.up * 60f * s, Vector3.down), out first, 400f * s)) return raw;
            Vector3 pos = first.point;
            Vector3 dir = new Vector3(direction.x, 0f, direction.z).normalized;
            float step = 8f * s, travelled = 0f;
            raw.Add(pos);
            rawWidth.Add(6f * s);

            for (int i = 0; i < 6000; i++)
            {
                float best = float.NegativeInfinity, bestL = 0f, bestR = 0f;
                Vector3 bestHit = pos, bestDir = dir;
                for (int a = -70; a <= 70; a += 10)
                {
                    Vector3 d = Quaternion.AngleAxis(a, Vector3.up) * dir;
                    Vector3 h;
                    if (!Ground(road, pos + d * step, pos.y, s, out h)) continue;
                    Vector3 right = Vector3.Cross(Vector3.up, d);
                    float l = EdgeDistance(road, h, -right, 24f * s, 1.5f * s, s);
                    float r = EdgeDistance(road, h, right, 24f * s, 1.5f * s, s);
                    // any direction with a safe margin on both sides is good enough; among those prefer straight on.
                    // (Chasing the widest spot would wander off into paddocks and run-off areas.)
                    float score = Mathf.Min(Mathf.Min(l, r), 3f * s) - Mathf.Abs(a) * 0.05f * s;
                    if (score > best) { best = score; bestHit = h; bestDir = d; bestL = l; bestR = r; }
                }
                if (i < 4 || float.IsNegativeInfinity(best))
                    Debug.Log("[GP90] trace step " + i + " pos=" + pos.ToString("0.0") + " dir=" + dir.ToString("0.00") + " best=" + best.ToString("0.0") + " L=" + bestL.ToString("0.0") + " R=" + bestR.ToString("0.0")
                              + " roadBounds=" + road.bounds.min.ToString("0") + ".." + road.bounds.max.ToString("0") + " travelled=" + travelled.ToString("0"));
                if (float.IsNegativeInfinity(best)) break; // ran off the road

                Vector3 bestRight = Vector3.Cross(Vector3.up, bestDir);
                // re-centre between the edges, but treat anything beyond a normal half-width as "open" so a
                // paddock or run-off beside the track cannot drag the line sideways
                float cap = 8f * s;
                bestL = Mathf.Min(bestL, cap);
                bestR = Mathf.Min(bestR, cap);
                Vector3 centre = bestHit + bestRight * Mathf.Clamp((bestR - bestL) * 0.5f, -step * 0.35f, step * 0.35f);
                Vector3 snapped;
                if (Ground(road, centre, bestHit.y, s, out snapped)) centre = snapped; else centre = bestHit;

                Vector3 newDir = centre - pos;
                newDir.y = 0f;
                if (newDir.sqrMagnitude < 0.01f || Vector3.Dot(newDir.normalized, dir) < 0.2f) newDir = bestDir;
                travelled += Vector3.Distance(centre, pos);
                pos = centre;
                dir = (dir * 0.4f + newDir.normalized * 0.6f).normalized; // a little inertia keeps the heading steady
                raw.Add(pos);
                rawWidth.Add((bestL + bestR) * 0.5f);

                if (travelled > 60f * step && Vector3.Distance(pos, raw[0]) < step * 1.5f && Mathf.Abs(pos.y - raw[0].y) < 4f * s)
                {
                    closed = true;
                    raw.RemoveAt(raw.Count - 1);
                    rawWidth.RemoveAt(rawWidth.Count - 1);
                    break;
                }
            }
            if (raw.Count < 8) return raw;

            // even spacing, starting a little way down the straight so the grid sits on the straight
            int n = raw.Count;
            var cumulative = new float[n + 1];
            for (int i = 0; i < n; i++) cumulative[i + 1] = cumulative[i] + Vector3.Distance(raw[i], raw[(i + 1) % n]);
            float total = cumulative[n];
            int count = Mathf.Max(12, Mathf.RoundToInt(total / (22f * s)));
            float offset = 80f * s;
            var line = new List<Vector3>(count);
            int seg = 0;
            for (int k = 0; k < count; k++)
            {
                float d = (offset + total * k / count) % total;
                if (k == 0 || d < cumulative[seg]) seg = 0;
                while (seg < n - 1 && cumulative[seg + 1] < d) seg++;
                float t = Mathf.InverseLerp(cumulative[seg], cumulative[seg + 1], d);
                line.Add(Vector3.Lerp(raw[seg], raw[(seg + 1) % n], t));
                halfWidths.Add(Mathf.Lerp(rawWidth[seg], rawWidth[(seg + 1) % n], t));
            }

            // light smoothing, then back onto the road surface
            for (int pass = 0; pass < 2; pass++)
            {
                var smooth = new List<Vector3>(count);
                for (int k = 0; k < count; k++)
                    smooth.Add(line[(k - 1 + count) % count] * 0.25f + line[k] * 0.5f + line[(k + 1) % count] * 0.25f);
                line = smooth;
            }
            for (int k = 0; k < count; k++)
            {
                Vector3 h;
                if (Ground(road, line[k], line[k].y, s, out h)) line[k] = h;
            }
            return line;
        }
    }
}
