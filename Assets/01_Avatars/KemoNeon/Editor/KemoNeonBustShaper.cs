using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Re-shapes the bust of a VRoid body mesh after a reference avatar.
    /// 1. Subdivides the bust region (midpoint subdivision, attributes interpolated) so the shape can be represented.
    /// 2. For every vertex, measures the reference avatar's surface with ray casts (scaled by shoulder width) and
    ///    writes the difference in "bust height above torso" as a blend shape. All clothing layers get the same
    ///    offset, so layer thickness is preserved.
    /// </summary>
    public static class KemoNeonBustShaper
    {
        public class Settings
        {
            public float scale = 0.174f / 0.178f;   // reference shoulder / target shoulder
            public float targetBustY = 1.113f;      // target bust centre height
            public float refBustY = 0.980f;         // reference bust centre height
            public float topY = 1.200f;             // torso baseline rows (target space); fade band stays above the bust top (~1.149)
            public float bottomY = 1.040f;
            public float innerX = 0.092f;           // horizontal fade (|x|); reference bust reaches ~0.091 in target space
            public float outerX = 0.118f;
            public float regionMinY = 1.02f, regionMaxY = 1.215f, regionMaxX = 0.125f, regionMinZ = 0.015f;
            public int smoothIterations = 3;
            public float innerLayerGap = 0.002f;    // inner layers are kept this far below the deformed outer layer
            public int subdivLevels = 2;
            public int[] submeshes = { 0, 2, 6, 7 };
            public int surfaceSubmesh = 6;          // outermost layer used to measure the target's current shape
            public float layerDepth = 0.045f;       // vertices deeper than this below the surface are left alone
        }

        // ------------------------------------------------------------------ subdivision

        struct VData
        {
            public Vector3 pos, nrm; public Vector4 tan; public Vector2 uv, uv2; public Color col; public BoneWeight bw;
        }

        static BoneWeight Mix(BoneWeight a, BoneWeight b)
        {
            var d = new Dictionary<int, float>();
            void Add(int i, float w) { if (w <= 0) return; d.TryGetValue(i, out var o); d[i] = o + w * 0.5f; }
            Add(a.boneIndex0, a.weight0); Add(a.boneIndex1, a.weight1); Add(a.boneIndex2, a.weight2); Add(a.boneIndex3, a.weight3);
            Add(b.boneIndex0, b.weight0); Add(b.boneIndex1, b.weight1); Add(b.boneIndex2, b.weight2); Add(b.boneIndex3, b.weight3);
            var top = d.OrderByDescending(kv => kv.Value).Take(4).ToList();
            float sum = top.Sum(kv => kv.Value);
            var r = new BoneWeight();
            for (int i = 0; i < top.Count; i++)
            {
                float w = top[i].Value / sum;
                switch (i)
                {
                    case 0: r.boneIndex0 = top[i].Key; r.weight0 = w; break;
                    case 1: r.boneIndex1 = top[i].Key; r.weight1 = w; break;
                    case 2: r.boneIndex2 = top[i].Key; r.weight2 = w; break;
                    case 3: r.boneIndex3 = top[i].Key; r.weight3 = w; break;
                }
            }
            return r;
        }

        static VData Mid(VData a, VData b)
        {
            return new VData
            {
                pos = (a.pos + b.pos) * 0.5f,
                nrm = (a.nrm + b.nrm).normalized,
                tan = (a.tan + b.tan) * 0.5f,
                uv = (a.uv + b.uv) * 0.5f,
                uv2 = (a.uv2 + b.uv2) * 0.5f,
                col = (a.col + b.col) * 0.5f,
                bw = Mix(a.bw, b.bw),
            };
        }

        /// <summary>Returns a new mesh where triangles of the given submeshes whose centroid is inside the region are split 4-way, levels times.</summary>
        public static Mesh SubdivideRegion(Mesh src, Settings s)
        {
            var verts = new List<VData>();
            var p = src.vertices; var n = src.normals; var t = src.tangents; var uv = src.uv; var uv2 = src.uv2; var col = src.colors; var bw = src.boneWeights;
            bool hasT = t != null && t.Length == p.Length, hasUv2 = uv2 != null && uv2.Length == p.Length, hasCol = col != null && col.Length == p.Length;
            for (int i = 0; i < p.Length; i++)
                verts.Add(new VData { pos = p[i], nrm = n[i], tan = hasT ? t[i] : Vector4.zero, uv = uv[i], uv2 = hasUv2 ? uv2[i] : Vector2.zero, col = hasCol ? col[i] : Color.white, bw = bw[i] });

            var subTris = new List<int>[src.subMeshCount];
            for (int sm = 0; sm < src.subMeshCount; sm++) subTris[sm] = new List<int>(src.GetTriangles(sm));

            bool InRegion(Vector3 c) => Mathf.Abs(c.x) < s.regionMaxX && c.y > s.regionMinY && c.y < s.regionMaxY && c.z > s.regionMinZ;

            for (int level = 0; level < s.subdivLevels; level++)
            {
                var edgeMid = new Dictionary<long, int>();
                int MidIndex(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (edgeMid.TryGetValue(key, out int m)) return m;
                    verts.Add(Mid(verts[a], verts[b]));
                    m = verts.Count - 1; edgeMid[key] = m; return m;
                }
                foreach (int sm in s.submeshes)
                {
                    if (sm >= src.subMeshCount) continue;
                    var tris = subTris[sm]; var outTris = new List<int>(tris.Count * 2);
                    for (int i = 0; i < tris.Count; i += 3)
                    {
                        int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                        var cen = (verts[a].pos + verts[b].pos + verts[c].pos) / 3f;
                        if (!InRegion(cen)) { outTris.Add(a); outTris.Add(b); outTris.Add(c); continue; }
                        int ab = MidIndex(a, b), bc = MidIndex(b, c), ca = MidIndex(c, a);
                        outTris.AddRange(new[] { a, ab, ca, ab, b, bc, ca, bc, c, ab, bc, ca });
                    }
                    subTris[sm] = outTris;
                }
            }

            var mesh = new Mesh { name = src.name + "_subdiv", indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            mesh.SetVertices(verts.Select(v => v.pos).ToList());
            mesh.SetNormals(verts.Select(v => v.nrm).ToList());
            if (hasT) mesh.SetTangents(verts.Select(v => v.tan).ToList());
            mesh.SetUVs(0, verts.Select(v => v.uv).ToList());
            if (hasUv2) mesh.SetUVs(1, verts.Select(v => v.uv2).ToList());
            if (hasCol) mesh.SetColors(verts.Select(v => v.col).ToList());
            mesh.boneWeights = verts.Select(v => v.bw).ToArray();
            mesh.bindposes = src.bindposes;
            mesh.subMeshCount = src.subMeshCount;
            for (int sm = 0; sm < src.subMeshCount; sm++) mesh.SetTriangles(subTris[sm], sm, false);
            mesh.RecalculateBounds();
            if (src.blendShapeCount > 0) Debug.LogWarning("[KemoNeonBustShaper] source blend shapes are dropped by subdivision");
            return mesh;
        }

        // ------------------------------------------------------------------ shape transfer

        static MeshCollider TempCollider(Vector3[] worldPos, int[] tris, List<GameObject> keep)
        {
            var g = new GameObject("__bust_ref") { hideFlags = HideFlags.HideAndDontSave };
            var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = worldPos, triangles = tris };
            var mc = g.AddComponent<MeshCollider>(); mc.sharedMesh = m; keep.Add(g);
            return mc;
        }

        static float Hit(MeshCollider c, float x, float y)
        {
            return c.Raycast(new Ray(new Vector3(x, y, 1f), Vector3.back), out var h, 2f) ? h.point.z : float.NaN;
        }

        /// <summary>
        /// Builds a blend shape on mesh (already assigned to target) that makes the bust match the reference.
        /// Positions are taken in avatar space; the body renderer must sit at the avatar origin without rotation/scale.
        /// </summary>
        public static string AddBustShape(SkinnedMeshRenderer target, SkinnedMeshRenderer reference, Transform referenceRoot, Settings s, string shapeName, float extraScale)
        {
            var keep = new List<GameObject>();
            try
            {
                var mesh = target.sharedMesh;
                var v = mesh.vertices;

                // surfaces: target's outer layer (current shape) and the reference body
                var tw = KemoNeonQualityBaker.Bake(target);
                var tSurf = TempCollider(tw.pos, mesh.GetTriangles(s.surfaceSubmesh), keep);
                var rw = KemoNeonQualityBaker.Bake(reference);
                var rSurf = TempCollider(rw.pos, reference.sharedMesh.triangles, keep);
                Physics.SyncTransforms();

                float RefZ(float x, float y)
                {
                    float xr = referenceRoot.position.x + x * s.scale, yr = s.refBustY + (y - s.targetBustY) * s.scale;
                    float z = Hit(rSurf, xr, yr);
                    return float.IsNaN(z) ? float.NaN : (z - referenceRoot.position.z) / s.scale;
                }
                float TgtZ(float x, float y) => Hit(tSurf, x, y);

                var cache = new Dictionary<int, (float kt, float kb, float rt, float rb)>();
                (float, float, float, float) Columns(float x)
                {
                    int key = Mathf.RoundToInt(x * 2000f); // 0.5mm buckets
                    if (cache.TryGetValue(key, out var c)) return c;
                    float xq = key / 2000f;
                    c = (TgtZ(xq, s.topY), TgtZ(xq, s.bottomY), RefZ(xq, s.topY), RefZ(xq, s.bottomY));
                    cache[key] = c; return c;
                }

                var affect = new bool[v.Length];
                foreach (int sm in s.submeshes) if (sm < mesh.subMeshCount) foreach (int i in mesh.GetTriangles(sm)) affect[i] = true;

                var delta = new Vector3[v.Length];
                int moved = 0; float maxD = 0, minD = 0;
                for (int i = 0; i < v.Length; i++)
                {
                    if (!affect[i]) continue;
                    var p = v[i];
                    if (p.z < s.regionMinZ || p.y < s.bottomY || p.y > s.topY || Mathf.Abs(p.x) > s.outerX) continue;
                    float zt = TgtZ(p.x, p.y);
                    if (float.IsNaN(zt) || p.z < zt - s.layerDepth) continue;
                    float zr = RefZ(p.x, p.y);
                    var (kt, kb, rt, rb) = Columns(p.x);
                    if (float.IsNaN(zr) || float.IsNaN(kt) || float.IsNaN(kb) || float.IsNaN(rt) || float.IsNaN(rb)) continue;
                    float tt = Mathf.InverseLerp(s.topY, s.bottomY, p.y);
                    float bustR = zr - Mathf.Lerp(rt, rb, tt);
                    float bustT = zt - Mathf.Lerp(kt, kb, tt);
                    float mx = 1f - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(s.innerX, s.outerX, Mathf.Abs(p.x)));
                    // plateau mask: full strength over the bust, fades only in the outer 15% of the band
                    float my = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0f, 0.15f, tt)) * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1f, 0.85f, tt));
                    float d = Mathf.Max(-0.004f, bustR * extraScale - bustT) * mx * my;
                    if (Mathf.Abs(d) < 1e-5f) continue;
                    delta[i] = new Vector3(0, 0, d);
                    moved++; maxD = Mathf.Max(maxD, d); minD = Mathf.Min(minD, d);
                }

                // vertices that share a position (UV seams) must move together
                var byPos = new Dictionary<Vector3, List<int>>();
                for (int i = 0; i < v.Length; i++) { if (!affect[i]) continue; if (!byPos.TryGetValue(v[i], out var l)) byPos[v[i]] = l = new List<int>(); l.Add(i); }
                void WeldDeltas()
                {
                    foreach (var l in byPos.Values)
                    {
                        if (l.Count < 2) continue;
                        Vector3 avg = Vector3.zero; foreach (var i in l) avg += delta[i]; avg /= l.Count;
                        foreach (var i in l) delta[i] = avg;
                    }
                }
                WeldDeltas();

                // light laplacian smoothing of the offset field along each layer's surface (removes leftover fold ridges)
                var nbr = new Dictionary<int, HashSet<int>>();
                foreach (int sm in s.submeshes)
                {
                    if (sm >= mesh.subMeshCount) continue;
                    var tr = mesh.GetTriangles(sm);
                    for (int k = 0; k < tr.Length; k += 3)
                        for (int e = 0; e < 3; e++)
                        {
                            int a = tr[k + e], b = tr[k + (e + 1) % 3];
                            if (!nbr.TryGetValue(a, out var na0)) nbr[a] = na0 = new HashSet<int>(); na0.Add(b);
                            if (!nbr.TryGetValue(b, out var nb0)) nbr[b] = nb0 = new HashSet<int>(); nb0.Add(a);
                        }
                }
                for (int it = 0; it < s.smoothIterations; it++)
                {
                    var next = (Vector3[])delta.Clone();
                    foreach (var kv in nbr)
                    {
                        int i = kv.Key; if (delta[i] == Vector3.zero) continue;
                        Vector3 avg = Vector3.zero; foreach (var j in kv.Value) avg += delta[j]; avg /= kv.Value.Count;
                        next[i] = Vector3.Lerp(delta[i], avg, 0.5f);
                    }
                    delta = next;
                    WeldDeltas();
                }

                // keep inner layers under the deformed outer layer
                var outerTris = mesh.GetTriangles(s.surfaceSubmesh);
                var outerSet = new HashSet<int>(outerTris);
                var deformedWorld = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) deformedWorld[i] = tw.pos[i] + delta[i];
                var dSurf = TempCollider(deformedWorld, outerTris, keep);
                Physics.SyncTransforms();
                int pushed = 0;
                for (int i = 0; i < v.Length; i++)
                {
                    if (!affect[i] || outerSet.Contains(i)) continue;
                    var p = v[i] + delta[i];
                    if (p.y < s.regionMinY || p.y > s.regionMaxY || Mathf.Abs(p.x) > s.regionMaxX) continue;
                    float zo = Hit(dSurf, p.x, p.y);
                    if (float.IsNaN(zo) || p.z < zo - s.layerDepth) continue;
                    if (p.z > zo - s.innerLayerGap) { delta[i].z = zo - s.innerLayerGap - v[i].z; pushed++; }
                }
                WeldDeltas();
                maxD = 0; minD = 0; foreach (var dd in delta) { maxD = Mathf.Max(maxD, dd.z); minD = Mathf.Min(minD, dd.z); }

                // normals: difference of recalculated normals, welded by position so seams stay smooth
                var na = WeldedNormals(v, mesh);
                var vb = new Vector3[v.Length]; for (int i = 0; i < v.Length; i++) vb[i] = v[i] + delta[i];
                var nb = WeldedNormals(vb, mesh);
                var dn = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) if (delta[i] != Vector3.zero || (nb[i] - na[i]).sqrMagnitude > 1e-8f) dn[i] = nb[i] - na[i];

                int existing = mesh.GetBlendShapeIndex(shapeName);
                if (existing >= 0) throw new Exception("blend shape already exists: " + shapeName);
                mesh.AddBlendShapeFrame(shapeName, 100f, delta, dn, null);
                return $"{shapeName}: moved={moved} max={maxD * 1000:F1}mm min={minD * 1000:F1}mm innerPushed={pushed}";
            }
            finally
            {
                foreach (var g in keep) { var mc = g.GetComponent<MeshCollider>(); if (mc && mc.sharedMesh) Object.DestroyImmediate(mc.sharedMesh); Object.DestroyImmediate(g); }
            }
        }

        static Vector3[] WeldedNormals(Vector3[] pos, Mesh topo)
        {
            var acc = new Dictionary<Vector3, Vector3>();
            var basePos = topo.vertices; // weld key = rest position so seams stay welded after displacement
            for (int sm = 0; sm < topo.subMeshCount; sm++)
            {
                var t = topo.GetTriangles(sm);
                for (int i = 0; i < t.Length; i += 3)
                {
                    var fn = Vector3.Cross(pos[t[i + 1]] - pos[t[i]], pos[t[i + 2]] - pos[t[i]]); // area weighted
                    for (int k = 0; k < 3; k++) { var key = basePos[t[i + k]]; acc.TryGetValue(key, out var o); acc[key] = o + fn; }
                }
            }
            var r = new Vector3[pos.Length];
            for (int i = 0; i < pos.Length; i++) r[i] = acc.TryGetValue(basePos[i], out var a) ? a.normalized : Vector3.zero;
            return r;
        }

        static void CopyMeshInto(Mesh src, Mesh dst)
        {
            dst.Clear();
            dst.ClearBlendShapes();
            dst.name = src.name;
            dst.indexFormat = src.indexFormat;
            dst.vertices = src.vertices;
            dst.normals = src.normals;
            if (src.tangents.Length == src.vertexCount) dst.tangents = src.tangents;
            dst.uv = src.uv;
            if (src.uv2.Length == src.vertexCount) dst.uv2 = src.uv2;
            if (src.colors.Length == src.vertexCount) dst.colors = src.colors;
            dst.boneWeights = src.boneWeights;
            dst.bindposes = src.bindposes;
            dst.subMeshCount = src.subMeshCount;
            for (int sm = 0; sm < src.subMeshCount; sm++) dst.SetTriangles(src.GetTriangles(sm), sm, false);
            int n = src.vertexCount;
            for (int b = 0; b < src.blendShapeCount; b++)
                for (int f = 0; f < src.GetBlendShapeFrameCount(b); f++)
                {
                    var dv = new Vector3[n]; var dn = new Vector3[n]; var dt = new Vector3[n];
                    src.GetBlendShapeFrameVertices(b, f, dv, dn, dt);
                    dst.AddBlendShapeFrame(src.GetBlendShapeName(b), src.GetBlendShapeFrameWeight(b, f), dv, dn, dt);
                }
            dst.RecalculateBounds();
        }

        /// <summary>Full pipeline: subdivide, add shapes, save mesh asset, assign to renderer.</summary>
        public static string Build(GameObject avatar, GameObject referenceAvatar, string assetPath)
        {
            var smr = avatar.transform.Find("Body").GetComponent<SkinnedMeshRenderer>();
            var refBody = referenceAvatar.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Luchika_Body");
            var s = new Settings();

            // always start from the original VRM mesh so the result is reproducible
            var original = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/01_Avatars/KemoNeon/ケモねおんV4.Meshes/Body (merged).baked.asset");
            if (original == null) throw new Exception("original body mesh not found");

            var mesh = SubdivideRegion(original, s);
            mesh.name = "Body_KemoNeonQuality";
            Undo.RecordObject(smr, "Bust shape");
            smr.sharedMesh = mesh; // temporary, needed for baking
            var log = new System.Text.StringBuilder();
            log.AppendLine($"verts {original.vertexCount} -> {mesh.vertexCount}");
            void ZeroWeights() { for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++) smr.SetBlendShapeWeight(i, 0); }
            ZeroWeights();
            log.AppendLine(AddBustShape(smr, refBody, referenceAvatar.transform, s, "Bust_Luchika", 1.0f));
            ZeroWeights();
            log.AppendLine(AddBustShape(smr, refBody, referenceAvatar.transform, s, "Bust_Luchika_Plus20", 1.2f));

            var folder = System.IO.Path.GetDirectoryName(assetPath).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(System.IO.Path.GetDirectoryName(folder).Replace('\\', '/'), System.IO.Path.GetFileName(folder));
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                CopyMeshInto(mesh, existing); // keeps the asset GUID so references stay valid
                Object.DestroyImmediate(mesh);
                mesh = existing;
                EditorUtility.SetDirty(mesh);
            }
            else AssetDatabase.CreateAsset(mesh, assetPath);
            AssetDatabase.SaveAssets();
            smr.sharedMesh = mesh;
            for (int i = 0; i < mesh.blendShapeCount; i++) smr.SetBlendShapeWeight(i, 0);
            smr.SetBlendShapeWeight(mesh.GetBlendShapeIndex("Bust_Luchika"), 100f);
            EditorUtility.SetDirty(smr);
            return log.ToString();
        }
    }
}
