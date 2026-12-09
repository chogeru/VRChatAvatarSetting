using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Splits painted neon lines out of a clothing texture so their colour can be changed freely in lilToon:
    ///  - Base   : the texture with the lines painted out (inpainted from the surrounding cloth)
    ///  - Mask   : clean anti-aliased line mask + an even glow halo (linear, R)
    ///  - Normal : tangent-space normal map (raised piping + cloth detail)
    /// Lines are detected by hue (green..cyan), saturation and value, so other prints (red/blue) are left alone.
    /// </summary>
    public static class KemoNeonLineTools
    {
        public class Result
        {
            public string basePath, maskPath, normalPath;
            public Color lineColor;      // average sRGB colour of the line cores in the source texture
            public float coverage;       // fraction of pixels that are line core
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

        public static Result Process(Texture2D src, string outPrefix, float hueMin = 0.22f, float hueMax = 0.55f,
            float coreLo = 0.45f, float coreHi = 0.65f, float holeLo = 0.22f, float glowRadiusPx = 6f, float glowStrength = 0.35f,
            bool anyHue = false, int upscale = 1)
        {
            int w = src.width * upscale, h = src.height * upscale, n = w * h;
            var px = KemoNeonQualityBaker.ReadPixels(src, w, h); // bilinear upscale through the GPU when upscale > 1

            // ---- detect
            var core = new float[n];
            var hole = new bool[n];
            Vector3 lineSum = Vector3.zero; float lineW = 0; int coreCount = 0;
            for (int i = 0; i < n; i++)
            {
                Color.RGBToHSV(px[i], out float hh, out float s, out float v);
                // the cloth itself is dark (V <= 0.2) with a green cast, the painted lines are bright green/cyan,
                // so lines are found by brightness inside the green..cyan hue band with real saturation
                float hueMask = anyHue ? 1f : Smooth(hueMin - 0.03f, hueMin, hh) * (1f - Smooth(hueMax, hueMax + 0.03f, hh));
                float satMask = anyHue ? 1f : Smooth(0.12f, 0.25f, s);
                core[i] = Smooth(coreLo, coreHi, v) * hueMask * satMask;
                hole[i] = v > holeLo && hueMask * satMask > 0.5f;
                if (core[i] > 0.9f) { lineSum += new Vector3(px[i].r, px[i].g, px[i].b); lineW++; }
                if (core[i] > 0.5f) coreCount++;
            }

            // ---- clean the line edges: blur 1px then re-threshold -> smooth anti-aliased contours
            var tmp = Blur(core, w, h, 1, 1);
            for (int i = 0; i < n; i++) core[i] = Smooth(0.35f, 0.65f, tmp[i]);

            // ---- even glow halo
            var glow = Blur(core, w, h, Mathf.Max(1, Mathf.RoundToInt(glowRadiusPx / 2f)), 3);
            var mask = new Color[n];
            for (int i = 0; i < n; i++)
            {
                float m = Mathf.Clamp01(core[i] + glow[i] * glowStrength * 2f);
                mask[i] = new Color(m, m, m, 1);
            }

            // ---- inpaint the base: fill line pixels from surrounding cloth (push-pull style iterative fill)
            var baseCol = (Color[])px.Clone();
            var known = new bool[n];
            for (int i = 0; i < n; i++) known[i] = !hole[i];
            // widen the hole by 2px so painted glow fringes are removed as well
            for (int it = 0; it < 2; it++)
            {
                var k2 = (bool[])known.Clone();
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int i = y * w + x; if (!known[i]) continue;
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        if (!known[ny * w + nx]) { k2[i] = false; }
                    }
                }
                known = k2;
            }
            var holeFinal = new bool[n]; for (int i = 0; i < n; i++) holeFinal[i] = !known[i];
            int remaining = 0; for (int i = 0; i < n; i++) if (!known[i]) remaining++;
            for (int pass = 0; pass < 512 && remaining > 0; pass++)
            {
                var next = (bool[])known.Clone();
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int i = y * w + x; if (known[i]) continue;
                    Color s = Color.clear; int c = 0;
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int j = ny * w + nx; if (!known[j]) continue; s += baseCol[j]; c++;
                    }
                    if (c > 0) { var a = baseCol[i].a; baseCol[i] = s / c; baseCol[i].a = a; next[i] = true; remaining--; }
                }
                known = next;
            }

            // smooth the filled area (the iterative fill leaves diamond-shaped propagation patterns)
            {
                var filled = holeFinal;
                var chans = new float[3][];
                for (int ch = 0; ch < 3; ch++) { chans[ch] = new float[n]; for (int i = 0; i < n; i++) chans[ch][i] = baseCol[i][ch]; }
                for (int ch = 0; ch < 3; ch++)
                {
                    var bl = Blur(chans[ch], w, h, 3, 2);
                    for (int i = 0; i < n; i++) if (filled[i]) { var c = baseCol[i]; c[ch] = bl[i]; baseCol[i] = c; }
                }
            }

            // ---- normal map: raised piping + high-passed cloth luminance
            var lum = new float[n];
            for (int i = 0; i < n; i++) lum[i] = baseCol[i].r * 0.299f + baseCol[i].g * 0.587f + baseCol[i].b * 0.114f;
            var lumLow = Blur(lum, w, h, 4, 2);
            var height = new float[n];
            for (int i = 0; i < n; i++) height[i] = core[i] * 1.0f + Mathf.Clamp(lum[i] - lumLow[i], -0.2f, 0.2f) * 2.0f;
            height = Blur(height, w, h, 1, 1);
            var nrm = new Color[n];
            float strengthN = 4f;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                float l = height[y * w + Mathf.Max(0, x - 1)], r = height[y * w + Mathf.Min(w - 1, x + 1)];
                float d = height[Mathf.Max(0, y - 1) * w + x], u = height[Mathf.Min(h - 1, y + 1) * w + x];
                var v3 = new Vector3((l - r) * strengthN, (d - u) * strengthN, 1f).normalized;
                nrm[y * w + x] = new Color(v3.x * 0.5f + 0.5f, v3.y * 0.5f + 0.5f, v3.z * 0.5f + 0.5f, 1);
            }

            var res = new Result
            {
                basePath = outPrefix + "_Base.png",
                maskPath = outPrefix + "_LineMask.png",
                normalPath = outPrefix + "_Normal.png",
                lineColor = lineW > 0 ? new Color(lineSum.x / lineW, lineSum.y / lineW, lineSum.z / lineW, 1) : Color.white,
                coverage = (float)coreCount / n,
            };
            KemoNeonQualityBaker.WritePng(res.basePath, baseCol, w, h, true);
            KemoNeonQualityBaker.WritePng(res.maskPath, mask, w, h, false);
            WriteNormal(res.normalPath, nrm, w, h);
            return res;
        }

        public static void WriteNormal(string assetPath, Color[] px, int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            t.SetPixels(px); t.Apply();
            File.WriteAllBytes(Path.GetFullPath(assetPath), t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            imp.textureType = TextureImporterType.NormalMap;
            imp.mipmapEnabled = true;
            imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.anisoLevel = 4;
            imp.SaveAndReimport();
        }

        /// <summary>Separable box blur, repeated passes (approximately gaussian).</summary>
        public static float[] Blur(float[] src, int w, int h, int radius, int passes)
        {
            var a = (float[])src.Clone(); var b = new float[a.Length];
            for (int p = 0; p < passes; p++)
            {
                for (int y = 0; y < h; y++)
                {
                    float acc = 0; int cnt = 0;
                    for (int x = -radius; x <= radius; x++) if (x >= 0 && x < w) { acc += a[y * w + x]; cnt++; }
                    for (int x = 0; x < w; x++)
                    {
                        b[y * w + x] = acc / cnt;
                        int xo = x - radius, xi = x + radius + 1;
                        if (xo >= 0) { acc -= a[y * w + xo]; cnt--; }
                        if (xi < w) { acc += a[y * w + xi]; cnt++; }
                    }
                }
                for (int x = 0; x < w; x++)
                {
                    float acc = 0; int cnt = 0;
                    for (int y = -radius; y <= radius; y++) if (y >= 0 && y < h) { acc += b[y * w + x]; cnt++; }
                    for (int y = 0; y < h; y++)
                    {
                        a[y * w + x] = acc / cnt;
                        int yo = y - radius, yi = y + radius + 1;
                        if (yo >= 0) { acc -= b[yo * w + x]; cnt--; }
                        if (yi < h) { acc += b[yi * w + x]; cnt++; }
                    }
                }
            }
            return a;
        }
    }
}
