using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Bakes per-material ambient occlusion maps from the avatar's own meshes and
    /// writes skin-tone corrected textures. Everything is driven from mesh data so the
    /// results line up with the UV layout exactly.
    /// </summary>
    public static class KemoNeonQualityBaker
    {
        // ---------------------------------------------------------------- texture IO

        public static Color[] ReadPixels(Texture tex, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(tex, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = t.GetPixels();
            Object.DestroyImmediate(t);
            return px;
        }

        public static void WritePng(string assetPath, Color[] px, int w, int h, bool sRGB)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, !sRGB);
            t.SetPixels(px);
            t.Apply();
            File.WriteAllBytes(Path.GetFullPath(assetPath), t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            imp.sRGBTexture = sRGB;
            imp.mipmapEnabled = true;
            imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.alphaSource = sRGB ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            imp.SaveAndReimport();
        }

        // ---------------------------------------------------------------- rasterizer

        /// <summary>Rasterizes a per-vertex attribute into UV space. Uncovered texels keep covered=false.</summary>
        public static void Rasterize(Vector2[] uv, int[] tris, Vector4[] attr, int w, int h, Vector4[] outAttr, bool[] covered)
        {
            for (int t = 0; t < tris.Length; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                Vector2 p0 = new Vector2(uv[i0].x * w - 0.5f, uv[i0].y * h - 0.5f);
                Vector2 p1 = new Vector2(uv[i1].x * w - 0.5f, uv[i1].y * h - 0.5f);
                Vector2 p2 = new Vector2(uv[i2].x * w - 0.5f, uv[i2].y * h - 0.5f);
                float area = (p1.x - p0.x) * (p2.y - p0.y) - (p2.x - p0.x) * (p1.y - p0.y);
                if (Mathf.Abs(area) < 1e-8f) continue;
                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x))));
                int maxX = Mathf.Min(w - 1, Mathf.CeilToInt(Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x))));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p0.y, Mathf.Min(p1.y, p2.y))));
                int maxY = Mathf.Min(h - 1, Mathf.CeilToInt(Mathf.Max(p0.y, Mathf.Max(p1.y, p2.y))));
                const float eps = -0.02f;
                for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    float w0 = ((p1.x - x) * (p2.y - y) - (p2.x - x) * (p1.y - y)) / area;
                    float w1 = ((p2.x - x) * (p0.y - y) - (p0.x - x) * (p2.y - y)) / area;
                    float w2 = 1f - w0 - w1;
                    if (w0 < eps || w1 < eps || w2 < eps) continue;
                    int idx = y * w + x;
                    outAttr[idx] = attr[i0] * w0 + attr[i1] * w1 + attr[i2] * w2;
                    covered[idx] = true;
                }
            }
        }

        /// <summary>Grows covered texels outward so mip maps and bilinear filtering never pull in empty space.</summary>
        public static void Dilate(Vector4[] data, bool[] covered, int w, int h, int passes)
        {
            var next = (bool[])covered.Clone();
            for (int p = 0; p < passes; p++)
            {
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int idx = y * w + x;
                    if (covered[idx]) continue;
                    Vector4 sum = Vector4.zero; int n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int ni = ny * w + nx;
                        if (!covered[ni]) continue;
                        sum += data[ni]; n++;
                    }
                    if (n > 0) { data[idx] = sum / n; next[idx] = true; }
                }
                Array.Copy(next, covered, covered.Length);
            }
        }

        /// <summary>Separable box blur restricted to covered texels (approximates a gaussian after 2 passes).</summary>
        public static void BlurChannel(float[] v, bool[] covered, int w, int h, int radius, int passes)
        {
            var tmp = new float[v.Length];
            for (int p = 0; p < passes; p++)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int idx = y * w + x;
                        if (!covered[idx]) { tmp[idx] = v[idx]; continue; }
                        float s = 0; int n = 0;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int nx = pass == 0 ? x + k : x, ny = pass == 0 ? y : y + k;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            int ni = ny * w + nx;
                            if (!covered[ni]) continue;
                            s += v[ni]; n++;
                        }
                        tmp[idx] = s / n;
                    }
                    Array.Copy(tmp, v, v.Length);
                }
            }
        }

        // ---------------------------------------------------------------- world-space mesh helpers

        public class WorldMesh
        {
            public SkinnedMeshRenderer smr;
            public Vector3[] pos;
            public Vector3[] nrm;
            public Vector2[] uv;
        }

        public static WorldMesh Bake(SkinnedMeshRenderer smr)
        {
            var m = new Mesh();
            smr.BakeMesh(m, true);
            var wm = new WorldMesh { smr = smr, pos = m.vertices, nrm = m.normals, uv = smr.sharedMesh.uv };
            var l2w = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
            for (int i = 0; i < wm.pos.Length; i++)
            {
                wm.pos[i] = l2w.MultiplyPoint3x4(wm.pos[i]);
                wm.nrm[i] = l2w.MultiplyVector(wm.nrm[i]).normalized;
            }
            Object.DestroyImmediate(m);
            return wm;
        }

        // ---------------------------------------------------------------- ambient occlusion

        static Vector3[] HemisphereSamples(int n)
        {
            // cosine-weighted directions around +Z (fibonacci spiral)
            var dirs = new Vector3[n];
            float golden = Mathf.PI * (3f - Mathf.Sqrt(5f));
            for (int i = 0; i < n; i++)
            {
                float r = Mathf.Sqrt((i + 0.5f) / n);
                float phi = i * golden;
                dirs[i] = new Vector3(r * Mathf.Cos(phi), r * Mathf.Sin(phi), Mathf.Sqrt(Mathf.Max(0, 1 - r * r)));
            }
            return dirs;
        }

        /// <summary>
        /// Computes per-vertex AO (1 = open, 0 = fully occluded) for every vertex of target
        /// using all occluder meshes as ray targets.
        /// </summary>
        public static float[] VertexAO(WorldMesh target, IList<WorldMesh> occluders, IList<int[]> occluderTris, int samples, float maxDist)
        {
            var temp = new List<GameObject>();
            bool prevBack = Physics.queriesHitBackfaces;
            try
            {
                for (int o = 0; o < occluders.Count; o++)
                {
                    var g = new GameObject("__ao_occluder") { hideFlags = HideFlags.HideAndDontSave };
                    var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                    mesh.vertices = occluders[o].pos;
                    mesh.triangles = occluderTris[o];
                    var mc = g.AddComponent<MeshCollider>();
                    mc.sharedMesh = mesh;
                    temp.Add(g);
                }
                Physics.SyncTransforms();
                Physics.queriesHitBackfaces = true;

                var dirs = HemisphereSamples(samples);
                var ao = new float[target.pos.Length];
                for (int i = 0; i < target.pos.Length; i++)
                {
                    var n = target.nrm[i];
                    var rot = Quaternion.FromToRotation(Vector3.forward, n);
                    var origin = target.pos[i] + n * 0.0025f;
                    float occ = 0;
                    for (int s = 0; s < dirs.Length; s++)
                    {
                        if (Physics.Raycast(origin, rot * dirs[s], out var hit, maxDist))
                        {
                            float f = 1f - hit.distance / maxDist;
                            occ += f * f;
                        }
                    }
                    ao[i] = 1f - occ / samples;
                }
                return ao;
            }
            finally
            {
                Physics.queriesHitBackfaces = prevBack;
                foreach (var g in temp)
                {
                    var mc = g.GetComponent<MeshCollider>();
                    if (mc != null && mc.sharedMesh != null) Object.DestroyImmediate(mc.sharedMesh);
                    Object.DestroyImmediate(g);
                }
            }
        }

        /// <summary>Rasterizes per-vertex AO for one submesh into a texture, blurs and saves it as a linear PNG.</summary>
        public static string WriteAOTexture(WorldMesh wm, int submesh, float[] vertexAO, int size, float contrast, string assetPath)
        {
            int[] tris = wm.smr.sharedMesh.GetTriangles(submesh);
            var attr = new Vector4[wm.pos.Length];
            for (int i = 0; i < attr.Length; i++) attr[i] = new Vector4(vertexAO[i], 0, 0, 0);
            var data = new Vector4[size * size];
            var cov = new bool[size * size];
            for (int i = 0; i < data.Length; i++) data[i] = Vector4.one;
            Rasterize(wm.uv, tris, attr, size, size, data, cov);
            var covCopy = (bool[])cov.Clone();
            var v = new float[data.Length];
            for (int i = 0; i < v.Length; i++) v[i] = cov[i] ? data[i].x : 1f;
            BlurChannel(v, covCopy, size, size, Mathf.Max(1, size / 512), 2);
            for (int i = 0; i < v.Length; i++) data[i].x = v[i];
            Dilate(data, cov, size, size, 8);
            var px = new Color[data.Length];
            for (int i = 0; i < px.Length; i++)
            {
                float a = cov[i] ? Mathf.Clamp01(Mathf.Pow(Mathf.Clamp01(data[i].x), contrast)) : 1f;
                px[i] = new Color(a, a, a, 1);
            }
            WritePng(assetPath, px, size, size, false);
            return assetPath;
        }

        // ---------------------------------------------------------------- skin tone

        /// <summary>
        /// Writes a copy of srcTex where texels belonging to the given submesh are multiplied by a gain that
        /// fades from neckGain (at/below seamY) to globalGain (above seamY + fade) based on world height.
        /// </summary>
        public static string WriteToneCorrected(Texture srcTex, WorldMesh wm, int submesh, float seamY, float fade,
            Vector3 neckGain, Vector3 globalGain, string assetPath)
        {
            int w = srcTex.width, h = srcTex.height;
            var src = ReadPixels(srcTex, w, h);
            int[] tris = wm.smr.sharedMesh.GetTriangles(submesh);
            var attr = new Vector4[wm.pos.Length];
            for (int i = 0; i < attr.Length; i++) attr[i] = new Vector4(wm.pos[i].y, 0, 0, 0);
            var ys = new Vector4[w * h];
            var cov = new bool[w * h];
            Rasterize(wm.uv, tris, attr, w, h, ys, cov);
            Dilate(ys, cov, w, h, 6);
            var dst = new Color[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                var c = src[i];
                Vector3 g = globalGain;
                if (cov[i])
                {
                    float t = Mathf.SmoothStep(0, 1, Mathf.Clamp01((ys[i].x - seamY) / fade));
                    g = Vector3.Lerp(neckGain, globalGain, t);
                }
                dst[i] = new Color(Mathf.Clamp01(c.r * g.x), Mathf.Clamp01(c.g * g.y), Mathf.Clamp01(c.b * g.z), c.a);
            }
            WritePng(assetPath, dst, w, h, true);
            return assetPath;
        }

        /// <summary>Average sRGB colour of texels covered by a submesh, optionally limited to vertices in a height band.</summary>
        public static Color AverageColor(Texture tex, WorldMesh wm, int submesh, float minY, float maxY, int size)
        {
            var px = ReadPixels(tex, size, size);
            int[] tris = wm.smr.sharedMesh.GetTriangles(submesh);
            var attr = new Vector4[wm.pos.Length];
            for (int i = 0; i < attr.Length; i++) attr[i] = new Vector4(wm.pos[i].y, 0, 0, 0);
            var ys = new Vector4[size * size];
            var cov = new bool[size * size];
            Rasterize(wm.uv, tris, attr, size, size, ys, cov);
            Vector3 sum = Vector3.zero; int n = 0;
            for (int i = 0; i < px.Length; i++)
            {
                if (!cov[i] || ys[i].x < minY || ys[i].x > maxY || px[i].a < 0.5f) continue;
                sum += new Vector3(px[i].r, px[i].g, px[i].b); n++;
            }
            if (n == 0) return Color.clear;
            sum /= n;
            return new Color(sum.x, sum.y, sum.z, n);
        }
    }
}
