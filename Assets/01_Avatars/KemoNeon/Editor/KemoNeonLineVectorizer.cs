using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Re-draws painted lines with a constant thickness measured on the 3D surface (metres), so lines no longer
    /// wobble in width and are not stretched where the UV layout is stretched (armpits, folds).
    ///  1. detect line cores in the source texture (same rules as KemoNeonLineTools)
    ///  2. thin them to 1px centre lines (Zhang-Suen)
    ///  3. for every output texel, find the world-space distance to the nearest centre line point
    ///  4. render core (anti-aliased by the texel's world size) + an even glow
    /// </summary>
    public static class KemoNeonLineVectorizer
    {
        public class Options
        {
            public int submesh;
            public int srcRes;             // resolution used for detection / skeleton
            public int outRes;             // resolution of the written mask
            public float widthMeters = 0;  // 0 = measure from the painted lines (median)
            public float widthScale = 1f;
            public float glowMeters = 0.004f;
            public float glowStrength = 0.30f;
            public bool anyHue = false;
            public int minComponentPx = 12;
            // optional: only keep pixels darker than this (for a "thin/dim line" pass) and away from bright lines
            public float coreMax = 2f;
            public float excludeBrightLo = 2f;
            public int excludeBrightPx = 0;
            public float smoothMeters = 0.006f;   // gaussian sigma along the line for straightening wobble
            public float hueMin = 0.22f, hueMax = 0.55f, coreLo = 0.45f, coreHi = 0.65f;
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

        public static string Build(SkinnedMeshRenderer smr, Texture2D src, Options o, string maskPath, string normalPath)
        {
            var wm = KemoNeonQualityBaker.Bake(smr);
            var tris = smr.sharedMesh.GetTriangles(o.submesh);

            // ---- 1. detection
            int S = o.srcRes;
            var px = KemoNeonQualityBaker.ReadPixels(src, S, S);
            var bin = new bool[S * S];
            for (int i = 0; i < bin.Length; i++)
            {
                Color.RGBToHSV(px[i], out float hh, out float s, out float v);
                float hueMask = o.anyHue ? 1f : Smooth(o.hueMin - 0.03f, o.hueMin, hh) * (1f - Smooth(o.hueMax, o.hueMax + 0.03f, hh));
                float satMask = o.anyHue ? 1f : Smooth(0.12f, 0.25f, s);
                bin[i] = Smooth(o.coreLo, o.coreHi, v) * hueMask * satMask > 0.5f && v < o.coreMax;
            }
            if (o.excludeBrightPx > 0)
            {
                // drop dim pixels that are just the glow ramp of a bright line
                var bright = new bool[S * S];
                for (int i = 0; i < bright.Length; i++) { Color.RGBToHSV(px[i], out _, out _, out float v2); bright[i] = v2 >= o.excludeBrightLo; }
                for (int it = 0; it < o.excludeBrightPx; it++)
                {
                    var nb = (bool[])bright.Clone();
                    for (int y = 1; y < S - 1; y++) for (int x = 1; x < S - 1; x++) { int i = y * S + x; if (!bright[i] && (bright[i - 1] || bright[i + 1] || bright[i - S] || bright[i + S])) nb[i] = true; }
                    bright = nb;
                }
                for (int i = 0; i < bin.Length; i++) if (bright[i]) bin[i] = false;
            }

            // world position per source texel
            var attr = new Vector4[wm.pos.Length];
            for (int i = 0; i < attr.Length; i++) attr[i] = new Vector4(wm.pos[i].x, wm.pos[i].y, wm.pos[i].z, 1);
            var P = new Vector4[S * S]; var cov = new bool[S * S];
            KemoNeonQualityBaker.Rasterize(wm.uv, tris, attr, S, S, P, cov);
            for (int i = 0; i < bin.Length; i++) bin[i] &= cov[i];

            // ---- 2. distance transform (px) for thickness, then thinning
            var dt = DistanceTransform(bin, S, S);
            var skel = (bool[])bin.Clone();
            ZhangSuen(skel, S, S);

            // texel world size at source res
            float TexelWorld(Vector4[] PP, bool[] cc, int res, int x, int y)
            {
                int i = y * res + x; float sum = 0; int n = 0;
                if (x + 1 < res && cc[i + 1]) { sum += Vector3.Distance(PP[i], PP[i + 1]); n++; }
                if (y + 1 < res && cc[i + res]) { sum += Vector3.Distance(PP[i], PP[i + res]); n++; }
                if (x > 0 && cc[i - 1]) { sum += Vector3.Distance(PP[i], PP[i - 1]); n++; }
                if (y > 0 && cc[i - res]) { sum += Vector3.Distance(PP[i], PP[i - res]); n++; }
                return n > 0 ? sum / n : 0;
            }

            // drop tiny skeleton fragments (spurs of the hand-painted strokes, specks)
            {
                var seen = new bool[S * S]; var stack = new Stack<int>(); var comp = new List<int>();
                for (int s0 = 0; s0 < skel.Length; s0++)
                {
                    if (!skel[s0] || seen[s0]) continue;
                    comp.Clear(); stack.Push(s0); seen[s0] = true;
                    while (stack.Count > 0)
                    {
                        int c = stack.Pop(); comp.Add(c); int cx = c % S, cy = c / S;
                        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = cx + dx, ny = cy + dy; if (nx < 0 || ny < 0 || nx >= S || ny >= S) continue;
                            int j = ny * S + nx; if (skel[j] && !seen[j]) { seen[j] = true; stack.Push(j); }
                        }
                    }
                    if (comp.Count < o.minComponentPx) foreach (var c in comp) skel[c] = false;
                }
            }

            var widths = new List<float>();
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                int i = y * S + x; if (!skel[i]) continue;
                float tw = TexelWorld(P, cov, S, x, y);
                if (tw <= 0 || tw > 0.01f) continue;
                widths.Add(dt[i] * 2f * tw);
            }
            if (widths.Count == 0) return "no lines";
            widths.Sort();
            float width = o.widthMeters > 0 ? o.widthMeters : widths[widths.Count / 2] * o.widthScale;

            // ---- trace the skeleton into chains and smooth each chain along its arc length (removes hand-drawn
            //      wobble and pixel staircase), then densify so stretched UV areas do not turn into dots
            var pts = new List<Vector3>(); var ptsUV = new List<Vector2>();
            float maxStep = width * 0.25f;
            int Degree(int i)
            {
                int x = i % S, y = i / S, d = 0;
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue; int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= S || ny >= S) continue; if (skel[ny * S + nx]) d++;
                }
                return d;
            }
            var visitedEdge = new HashSet<long>();
            long EK(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            var chains = new List<List<int>>();
            void Walk(int start, int next)
            {
                var chain = new List<int> { start };
                int prev = start, cur = next;
                visitedEdge.Add(EK(prev, cur));
                while (true)
                {
                    chain.Add(cur);
                    if (Degree(cur) != 2) break;
                    int nxt = -1; int x = cur % S, y = cur / S;
                    for (int dy = -1; dy <= 1 && nxt < 0; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue; int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= S || ny >= S) continue; int j = ny * S + nx;
                        if (!skel[j] || j == prev || visitedEdge.Contains(EK(cur, j))) continue; nxt = j; break;
                    }
                    if (nxt < 0) break;
                    visitedEdge.Add(EK(cur, nxt)); prev = cur; cur = nxt;
                    if (cur == start) { chain.Add(cur); break; }
                }
                chains.Add(chain);
            }
            for (int pass = 0; pass < 2; pass++) // pass 0: from endpoints/junctions, pass 1: closed loops
                for (int i = 0; i < skel.Length; i++)
                {
                    if (!skel[i]) continue; int deg = Degree(i);
                    if (pass == 0 && deg == 2) continue;
                    int x = i % S, y = i / S;
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue; int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= S || ny >= S) continue; int j = ny * S + nx;
                        if (skel[j] && !visitedEdge.Contains(EK(i, j))) Walk(i, j);
                    }
                }

            foreach (var chain in chains)
            {
                // split at seams / jumps between UV islands
                var parts = new List<List<int>>(); var curPart = new List<int>();
                for (int k = 0; k < chain.Count; k++)
                {
                    int i = chain[k];
                    if (!cov[i]) { if (curPart.Count > 1) parts.Add(curPart); curPart = new List<int>(); continue; }
                    if (curPart.Count > 0 && Vector3.Distance(P[curPart[curPart.Count - 1]], P[i]) > 0.01f) { if (curPart.Count > 1) parts.Add(curPart); curPart = new List<int>(); }
                    curPart.Add(i);
                }
                if (curPart.Count > 1) parts.Add(curPart);

                foreach (var part in parts)
                {
                    int n = part.Count;
                    var wp = new Vector3[n]; var up = new Vector2[n]; var arc = new float[n];
                    for (int k = 0; k < n; k++)
                    {
                        wp[k] = P[part[k]]; up[k] = new Vector2((part[k] % S + 0.5f) / S, (part[k] / S + 0.5f) / S);
                        if (k > 0) arc[k] = arc[k - 1] + Vector3.Distance(wp[k], wp[k - 1]);
                    }
                    // gaussian smoothing along arc length; endpoints (junctions/ends) stay fixed
                    float sigma = o.smoothMeters;
                    var sp = new Vector3[n]; var su = new Vector2[n];
                    for (int k = 0; k < n; k++)
                    {
                        if (k == 0 || k == n - 1) { sp[k] = wp[k]; su[k] = up[k]; continue; }
                        float reachS = Mathf.Min(sigma * 2.5f, Mathf.Min(arc[k], arc[n - 1] - arc[k])); // symmetric window keeps ends anchored
                        Vector3 aw = Vector3.zero; Vector2 au = Vector2.zero; float ws = 0;
                        for (int q = k; q >= 0 && arc[k] - arc[q] <= reachS; q--) { float g = Mathf.Exp(-0.5f * Mathf.Pow((arc[k] - arc[q]) / sigma, 2)); aw += wp[q] * g; au += up[q] * g; ws += g; }
                        for (int q = k + 1; q < n && arc[q] - arc[k] <= reachS; q++) { float g = Mathf.Exp(-0.5f * Mathf.Pow((arc[q] - arc[k]) / sigma, 2)); aw += wp[q] * g; au += up[q] * g; ws += g; }
                        sp[k] = aw / ws; su[k] = au / ws;
                    }
                    for (int k = 0; k < n; k++)
                    {
                        pts.Add(sp[k]); ptsUV.Add(su[k]);
                        if (k == n - 1) continue;
                        float L = Vector3.Distance(sp[k], sp[k + 1]);
                        int m = Mathf.CeilToInt(L / maxStep);
                        for (int s = 1; s < m; s++) { float t = (float)s / m; pts.Add(Vector3.Lerp(sp[k], sp[k + 1], t)); ptsUV.Add(Vector2.Lerp(su[k], su[k + 1], t)); }
                    }
                }
            }

            // ---- 3. splat world distances into the output texture
            int R = o.outRes;
            var PO = new Vector4[R * R]; var covO = new bool[R * R];
            KemoNeonQualityBaker.Rasterize(wm.uv, tris, attr, R, R, PO, covO);
            var dist = new float[R * R]; for (int i = 0; i < dist.Length; i++) dist[i] = float.MaxValue;
            float reach = width * 0.5f + o.glowMeters * 2.5f;
            for (int k = 0; k < pts.Count; k++)
            {
                int cx = Mathf.Clamp((int)(ptsUV[k].x * R), 0, R - 1), cy = Mathf.Clamp((int)(ptsUV[k].y * R), 0, R - 1);
                float tw = TexelWorld(PO, covO, R, cx, cy); if (tw <= 0) tw = 0.0005f;
                int rad = Mathf.Clamp(Mathf.CeilToInt(reach / tw) + 1, 1, 64);
                for (int y = Mathf.Max(0, cy - rad); y <= Mathf.Min(R - 1, cy + rad); y++)
                    for (int x = Mathf.Max(0, cx - rad); x <= Mathf.Min(R - 1, cx + rad); x++)
                    {
                        int i = y * R + x; if (!covO[i]) continue;
                        float d = Vector3.Distance(PO[i], pts[k]);
                        if (d < dist[i]) dist[i] = d;
                    }
            }

            // ---- 4. render
            var mask = new Color[R * R];
            var height = new float[R * R];
            float half = width * 0.5f;
            for (int y = 0; y < R; y++) for (int x = 0; x < R; x++)
            {
                int i = y * R + x;
                float d = dist[i]; if (d == float.MaxValue) { mask[i] = Color.black; continue; }
                float tw = Mathf.Max(TexelWorld(PO, covO, R, x, y), 1e-5f);
                float aa = tw * 0.75f;
                float core = 1f - Smooth(half - aa, half + aa, d);
                float glow = Mathf.Exp(-(d / o.glowMeters) * (d / o.glowMeters)) * o.glowStrength;
                float m = Mathf.Clamp01(Mathf.Max(core, glow));
                mask[i] = new Color(m, m, m, 1);
                height[i] = d < half ? Mathf.Sqrt(1f - (d / half) * (d / half)) : 0f; // rounded piping profile
            }
            // dilate mask a few px into uncovered space so bilinear/mips do not darken edges
            var dil = new Vector4[R * R]; var dc = (bool[])covO.Clone();
            for (int i = 0; i < dil.Length; i++) dil[i] = mask[i];
            KemoNeonQualityBaker.Dilate(dil, dc, R, R, 4);
            for (int i = 0; i < dil.Length; i++) mask[i] = (Color)dil[i];

            KemoNeonQualityBaker.WritePng(maskPath, mask, R, R, false);
            var imp = (TextureImporter)AssetImporter.GetAtPath(maskPath);
            imp.anisoLevel = 8; imp.filterMode = FilterMode.Trilinear; imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();

            if (!string.IsNullOrEmpty(normalPath))
            {
                // normal at half the mask resolution (max 2048), gentle so shading does not alias
                int NR = Mathf.Min(R, 2048); int step = R / NR;
                var hN = new float[NR * NR];
                for (int y = 0; y < NR; y++) for (int x = 0; x < NR; x++) { float s2 = 0; for (int dy = 0; dy < step; dy++) for (int dx = 0; dx < step; dx++) s2 += height[(y * step + dy) * R + x * step + dx]; hN[y * NR + x] = s2 / (step * step); }
                hN = KemoNeonLineTools.Blur(hN, NR, NR, 1, 2);
                var nrm = new Color[NR * NR]; float str = 2.0f;
                for (int y = 0; y < NR; y++) for (int x = 0; x < NR; x++)
                {
                    float l = hN[y * NR + Mathf.Max(0, x - 1)], r = hN[y * NR + Mathf.Min(NR - 1, x + 1)];
                    float d = hN[Mathf.Max(0, y - 1) * NR + x], u = hN[Mathf.Min(NR - 1, y + 1) * NR + x];
                    var v3 = new Vector3((l - r) * str, (d - u) * str, 1f).normalized;
                    nrm[y * NR + x] = new Color(v3.x * 0.5f + 0.5f, v3.y * 0.5f + 0.5f, v3.z * 0.5f + 0.5f, 1);
                }
                KemoNeonLineTools.WriteNormal(normalPath, nrm, NR, NR);
            }
            return $"skeletonPts={pts.Count} width={width * 1000:F2}mm (p25={widths[widths.Count / 4] * 1000:F2} p75={widths[widths.Count * 3 / 4] * 1000:F2})";
        }

        // two-pass chamfer distance transform (distance from a line pixel to the nearest non-line pixel, in px)
        static float[] DistanceTransform(bool[] fg, int w, int h)
        {
            var d = new float[w * h];
            const float INF = 1e6f, D1 = 1f, D2 = 1.4142f;
            for (int i = 0; i < d.Length; i++) d[i] = fg[i] ? INF : 0;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x; if (d[i] == 0) continue;
                if (x > 0) d[i] = Mathf.Min(d[i], d[i - 1] + D1);
                if (y > 0) d[i] = Mathf.Min(d[i], d[i - w] + D1);
                if (x > 0 && y > 0) d[i] = Mathf.Min(d[i], d[i - w - 1] + D2);
                if (x < w - 1 && y > 0) d[i] = Mathf.Min(d[i], d[i - w + 1] + D2);
            }
            for (int y = h - 1; y >= 0; y--) for (int x = w - 1; x >= 0; x--)
            {
                int i = y * w + x; if (d[i] == 0) continue;
                if (x < w - 1) d[i] = Mathf.Min(d[i], d[i + 1] + D1);
                if (y < h - 1) d[i] = Mathf.Min(d[i], d[i + w] + D1);
                if (x < w - 1 && y < h - 1) d[i] = Mathf.Min(d[i], d[i + w + 1] + D2);
                if (x > 0 && y < h - 1) d[i] = Mathf.Min(d[i], d[i + w - 1] + D2);
            }
            return d;
        }

        static void ZhangSuen(bool[] img, int w, int h)
        {
            var del = new List<int>();
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int step = 0; step < 2; step++)
                {
                    del.Clear();
                    for (int y = 1; y < h - 1; y++) for (int x = 1; x < w - 1; x++)
                    {
                        int i = y * w + x; if (!img[i]) continue;
                        bool p2 = img[i - w], p3 = img[i - w + 1], p4 = img[i + 1], p5 = img[i + w + 1], p6 = img[i + w], p7 = img[i + w - 1], p8 = img[i - 1], p9 = img[i - w - 1];
                        int B = (p2 ? 1 : 0) + (p3 ? 1 : 0) + (p4 ? 1 : 0) + (p5 ? 1 : 0) + (p6 ? 1 : 0) + (p7 ? 1 : 0) + (p8 ? 1 : 0) + (p9 ? 1 : 0);
                        if (B < 2 || B > 6) continue;
                        int A = (!p2 && p3 ? 1 : 0) + (!p3 && p4 ? 1 : 0) + (!p4 && p5 ? 1 : 0) + (!p5 && p6 ? 1 : 0) + (!p6 && p7 ? 1 : 0) + (!p7 && p8 ? 1 : 0) + (!p8 && p9 ? 1 : 0) + (!p9 && p2 ? 1 : 0);
                        if (A != 1) continue;
                        if (step == 0) { if (p2 && p4 && p6) continue; if (p4 && p6 && p8) continue; }
                        else { if (p2 && p4 && p8) continue; if (p2 && p6 && p8) continue; }
                        del.Add(i);
                    }
                    foreach (var i in del) img[i] = false;
                    if (del.Count > 0) changed = true;
                }
            }
        }
    }
}
