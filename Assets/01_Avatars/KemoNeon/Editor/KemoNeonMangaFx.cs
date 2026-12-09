using System.Collections.Generic;
using System.IO;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Manga marks (漫符) taken from the Helltaker avatars in this project.  On those avatars every mark is a few quads
    /// in the face mesh that a blendshape unfolds.  This copies just those quads (with their UVs and material) into one
    /// new mesh "KN_MangaFX" skinned to KemoNeon's head, scaled and placed by matching the eyes (centre + spacing).
    /// In the new mesh every mark rests collapsed to a single point (invisible) and its blendshape KN_FX_&lt;key&gt; unfolds it.
    /// Each mark has its own synced bool and menu toggle (submenu "漫符").
    /// </summary>
    public static class KemoNeonMangaFx
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/MangaFX";

        // Helltaker face meshes (Meshes/Face.asset) and their prefabs (for the materials)
        const string Azazel = "a9f03212a09b62e4fbb51188931c0863";
        const string Cerberus = "60505e4cd4b617f4ebf703f42f9af785";
        const string Modeus = "92f5a2fd9b57aae4daf7a505db93eaec";
        const string Malina = "b0b6a0e16fc15254a9c0383175d60b2b";
        const string Beelzebub = "1f3e7bdffc3423c45a8c1612b890da58";

        class Mark
        {
            public string key, label, mesh; public string[] show; public string[] hide = new string[0];
            public float size = 1f;   // extra scale around the mark's own centre
            public bool soft;         // semi-transparent texture (steam): alpha-blended instead of cutout
            public Vector3 offset;    // extra move in avatar space after fitting (KemoNeon's thick hair hides some marks)
        }

        // show: shapes that unfold the mark.  hide: shapes that hide a mark that is visible at rest (the halo)
        static readonly Mark[] Marks =
        {
            new Mark { key = "Bubble",   label = "吹き出し♡",     mesh = Cerberus,  show = new[] { "EX-15-DialogBox", "EX-16-Love" } },
            new Mark { key = "Question", label = "？",           mesh = Cerberus,  show = new[] { "EX-7-QuestionMark-1", "EX-8-QuestionMark-2", "EX-9-QuestionMark-3" } },
            new Mark { key = "Shine",    label = "キラキラ",      mesh = Azazel,    show = new[] { "EX-4_Shiny" } },
            new Mark { key = "Sweat",    label = "汗",           mesh = Azazel,    show = new[] { "EX-6_Sweat", "EX-9_Sweat" } },
            new Mark { key = "Marvel",   label = "！吹き出し",    mesh = Modeus,    show = new[] { "EX_8_Marvel" } },
            new Mark { key = "Steam",    label = "湯気",         mesh = Modeus,    show = new[] { "EX_7_Steam" }, soft = true, offset = new Vector3(0f, 0.13f, -0.01f) },
            new Mark { key = "Note",     label = "♪",           mesh = Malina,    show = new[] { "EX_5-hum" } },
            new Mark { key = "Bother",   label = "もやもや",      mesh = Malina,    show = new[] { "EX_6-Bother" } },
            new Mark { key = "Halo",     label = "天使の輪",      mesh = Azazel,    show = new string[0], hide = new[] { "C2-Halo_off" } },
            new Mark { key = "Tears",    label = "涙",           mesh = Azazel,    show = new[] { "EX-8_Tears" }, size = 1.4f },
            new Mark { key = "BigSweat", label = "大きい汗",      mesh = Beelzebub, show = new[] { "EX_8_SweatPlus" } },
            new Mark { key = "BigHeart", label = "大きいハート",   mesh = Modeus,    show = new[] { "EX_16_Love" }, size = 2.2f },
        };

        public static string Param(string key) => "KN_M_" + key;
        public static string Shape(string key) => "KN_FX_" + key;

        static int FindShape(Mesh m, string name)
        {
            int i = m.GetBlendShapeIndex(name);
            if (i >= 0) return i;
            for (int k = 0; k < m.blendShapeCount; k++) if (m.GetBlendShapeName(k).EndsWith(name)) return k;
            return -1;
        }

        /// <summary>Full-weight (100) vertex deltas of a blendshape.</summary>
        static Vector3[] Delta(Mesh m, string name)
        {
            int i = FindShape(m, name);
            if (i < 0) throw new System.Exception($"[KemoNeon] blendshape '{name}' not found on {m.name}");
            int f = m.GetBlendShapeFrameCount(i) - 1;
            float w = m.GetBlendShapeFrameWeight(i, f);
            var d = new Vector3[m.vertexCount];
            m.GetBlendShapeFrameVertices(i, f, d, null, null);
            if (Mathf.Abs(w - 100f) > 0.01f && w > 0f) for (int k = 0; k < d.Length; k++) d[k] *= 100f / w;
            return d;
        }

        /// <summary>Eye centre and spacing from the vertices the one-eye close shapes move (same rule for every face).</summary>
        static (Vector3 mid, float ipd) Eyes(Mesh m)
        {
            Vector3 C(string side)
            {
                var d = Delta(m, side); var v = m.vertices; Vector3 s = Vector3.zero; int n = 0;
                for (int k = 0; k < d.Length; k++) if (d[k].sqrMagnitude > 1e-10f) { s += v[k]; n++; }
                return s / Mathf.Max(1, n);
            }
            var l = C("EYE_Close_L"); var r = C("EYE_Close_R");
            return ((l + r) * 0.5f, Mathf.Abs(l.x - r.x));
        }

        static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureDir(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static T SaveAsset<T>(T obj, string path) where T : Object
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        /// <summary>Materials of the renderer that uses this mesh in the Helltaker avatar's prefab (same folder).</summary>
        static Material[] SourceMaterials(Mesh mesh)
        {
            var dir = Path.GetDirectoryName(Path.GetDirectoryName(AssetDatabase.GetAssetPath(mesh))).Replace('\\', '/');
            foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { dir }))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
                if (go == null) continue;
                foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (r.sharedMesh == mesh) return r.sharedMaterials;
            }
            throw new System.Exception("[KemoNeon] no renderer uses " + mesh.name + " under " + dir);
        }

        public static string Build(GameObject avatar, Transform menuRoot)
        {
            EnsureDir(Dir + "/Icons");
            var an = avatar.GetComponent<Animator>();
            var head = an.GetBoneTransform(HumanBodyBones.Head);
            var face = avatar.transform.Find("Face").GetComponent<SkinnedMeshRenderer>();
            var dst = Eyes(face.sharedMesh);   // KemoNeon face mesh space = avatar space (renderer at the root)

            // ---------------- mesh
            var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>();
            var subTris = new List<List<int>>(); var mats = new List<Material>(); var matKey = new Dictionary<string, int>();
            var markRange = new List<(int first, int count)>();
            var onPos = new List<Vector3>();       // unfolded positions (rest = collapsed centroid)
            var iconUv = new List<Rect>(); var iconTex = new List<Texture>();
            var srcCache = new Dictionary<string, (Mesh mesh, Vector3[] v, Vector3[] n, Vector2[] uv, Material[] mats, Vector3 mid, float ipd)>();

            foreach (var mk in Marks)
            {
                if (!srcCache.TryGetValue(mk.mesh, out var src))
                {
                    var m = AssetDatabase.LoadAssetAtPath<Mesh>(AssetDatabase.GUIDToAssetPath(mk.mesh));
                    if (m == null) throw new System.Exception("[KemoNeon] Helltaker face mesh missing: " + mk.mesh);
                    var e = Eyes(m);
                    src = (m, m.vertices, m.normals, m.uv, SourceMaterials(m), e.mid, e.ipd);
                    srcCache[mk.mesh] = src;
                }
                int n = src.v.Length;
                var on = new Vector3[n];
                var moving = new bool[n];
                for (int k = 0; k < n; k++) on[k] = src.v[k];
                foreach (var s in mk.show) { var d = Delta(src.mesh, s); for (int k = 0; k < n; k++) if (d[k].sqrMagnitude > 1e-10f) { on[k] += d[k]; moving[k] = true; } }
                foreach (var s in mk.hide) { var d = Delta(src.mesh, s); for (int k = 0; k < n; k++) if (d[k].sqrMagnitude > 1e-10f) moving[k] = true; }
                // the icon shows the first shape only (a mark's parts can sit far apart in the texture, e.g. bubble + heart)
                var iconSet = new bool[n];
                { var d = Delta(src.mesh, mk.show.Length > 0 ? mk.show[0] : mk.hide[0]); for (int k = 0; k < n; k++) iconSet[k] = d[k].sqrMagnitude > 1e-10f; }

                float scale = dst.ipd / src.ipd;
                Vector3 Map(Vector3 p) => (p - src.mid) * scale + dst.mid;

                var remap = new Dictionary<int, int>();
                int first = pos.Count;
                Vector2 uvMin = Vector2.one * float.MaxValue, uvMax = Vector2.one * float.MinValue; Texture tex = null;
                for (int sm = 0; sm < src.mesh.subMeshCount; sm++)
                {
                    var tris = src.mesh.GetTriangles(sm);
                    var keep = new List<int>();
                    for (int t = 0; t < tris.Length; t += 3)
                        if (moving[tris[t]] && moving[tris[t + 1]] && moving[tris[t + 2]]) keep.AddRange(new[] { tris[t], tris[t + 1], tris[t + 2] });
                    if (keep.Count == 0) continue;

                    string mkey = mk.mesh + "/" + sm + (mk.soft ? "/soft" : "");
                    if (!matKey.TryGetValue(mkey, out int mi))
                    {
                        var srcMat = src.mats[Mathf.Min(sm, src.mats.Length - 1)];
                        var copy = new Material(srcMat) { name = "KN_MangaFX_" + Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(AssetDatabase.GetAssetPath(src.mesh)))) + "_" + sm };
                        // marks need the main texture's alpha: an alpha-mask mode without a mask texture renders a solid box (Malina)
                        if (copy.HasProperty("_AlphaMaskMode") && (copy.GetTexture("_AlphaMask") == null)) copy.SetFloat("_AlphaMaskMode", 0f);
                        // flat cards: visible from both sides (some face backwards in the source, e.g. Modeus' steam)
                        if (copy.HasProperty("_Cull")) copy.SetFloat("_Cull", 0f);
                        if (mk.soft)
                        {
                            copy.shader = Shader.Find("Hidden/lilToonTransparent");
                            copy.SetFloat("_TransparentMode", 2f);
                            copy.renderQueue = 3000;
                            copy.name += "_Soft";
                        }
                        mi = mats.Count; matKey[mkey] = mi;
                        mats.Add(SaveAsset(copy, $"{Dir}/{copy.name}.mat"));
                        subTris.Add(new List<int>());
                    }
                    tex = tex != null ? tex : mats[mi].mainTexture;
                    for (int t = 0; t < keep.Count; t += 3)
                        if (iconSet[keep[t]] && iconSet[keep[t + 1]] && iconSet[keep[t + 2]])
                            for (int j = 0; j < 3; j++) { uvMin = Vector2.Min(uvMin, src.uv[keep[t + j]]); uvMax = Vector2.Max(uvMax, src.uv[keep[t + j]]); }
                    foreach (int v in keep)
                    {
                        if (!remap.TryGetValue(v, out int nv))
                        {
                            nv = pos.Count; remap[v] = nv;
                            onPos.Add(Map(on[v])); pos.Add(Vector3.zero);
                            nrm.Add(src.n != null && src.n.Length == n ? src.n[v] : Vector3.forward);
                            uv.Add(src.uv[v]);
                        }
                        subTris[mi].Add(nv);
                    }
                }
                int count = pos.Count - first;
                if (count == 0) throw new System.Exception($"[KemoNeon] mark {mk.key}: no triangles found");
                // collapse to the centroid: invisible at rest, grows out of its own centre when switched on
                Vector3 c = Vector3.zero; for (int k = first; k < pos.Count; k++) c += onPos[k]; c /= count;
                for (int k = first; k < pos.Count; k++) onPos[k] = c + (onPos[k] - c) * mk.size + mk.offset;
                c += mk.offset;
                for (int k = first; k < pos.Count; k++) pos[k] = c;
                markRange.Add((first, count));
                iconUv.Add(Rect.MinMaxRect(uvMin.x, uvMin.y, uvMax.x, uvMax.y)); iconTex.Add(tex);
            }

            var old = avatar.transform.Find("KN_MangaFX");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var fxGo = new GameObject("KN_MangaFX");
            fxGo.transform.SetParent(avatar.transform, false);

            var mesh = new Mesh { name = "KN_MangaFX" };
            mesh.SetVertices(pos); mesh.SetNormals(nrm); mesh.SetUVs(0, uv);
            mesh.subMeshCount = subTris.Count;
            for (int s = 0; s < subTris.Count; s++) mesh.SetTriangles(subTris[s], s);
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1f }, pos.Count).ToArray();
            mesh.bindposes = new[] { head.worldToLocalMatrix * fxGo.transform.localToWorldMatrix };
            for (int i = 0; i < Marks.Length; i++)
            {
                var d = new Vector3[pos.Count];
                var (first, count) = markRange[i];
                for (int k = first; k < first + count; k++) d[k] = onPos[k] - pos[k];
                mesh.AddBlendShapeFrame(Shape(Marks[i].key), 100f, d, null, null);
            }
            mesh.RecalculateBounds();
            SaveAsset(mesh, Dir + "/KN_MangaFX.asset");

            var smr = fxGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh; smr.sharedMaterials = mats.ToArray();
            smr.bones = new[] { head }; smr.rootBone = head;
            var b = new Bounds(head.InverseTransformPoint(fxGo.transform.TransformPoint(onPos[0])), Vector3.zero);
            foreach (var p in onPos) b.Encapsulate(head.InverseTransformPoint(fxGo.transform.TransformPoint(p)));
            b.Expand(0.05f);
            smr.localBounds = b; smr.updateWhenOffscreen = false;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; smr.receiveShadows = false;
            smr.probeAnchor = head;

            // ---------------- icons: the mark's own texture region
            var icons = new Texture2D[Marks.Length];
            for (int i = 0; i < Marks.Length; i++) icons[i] = Icon(iconTex[i], iconUv[i], $"{Dir}/Icons/KN_M_{Marks[i].key}.png");

            // ---------------- animator: one direct blend tree, one float per mark (synced as bool)
            var ctrlPath = Dir + "/KN_MangaFX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null) AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.RemoveLayer(0);
            ctrl.AddParameter(new AnimatorControllerParameter { name = "KN_One", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            foreach (var mk in Marks) ctrl.AddParameter(Param(mk.key), AnimatorControllerParameterType.Float);

            AnimationClip Clip(string name, string onKey)
            {
                var c = new AnimationClip { name = name };
                foreach (var mk in Marks)
                    c.SetCurve("KN_MangaFX", typeof(SkinnedMeshRenderer), "blendShape." + Shape(mk.key), AnimationCurve.Constant(0, 1f / 60f, mk.key == onKey ? 100f : 0f));
                return SaveAsset(c, $"{Dir}/{name}.anim");
            }
            var direct = new BlendTree { name = "KN Manga FX", blendType = BlendTreeType.Direct };
            AssetDatabase.AddObjectToAsset(direct, ctrl);
            var children = new List<ChildMotion> { new ChildMotion { motion = Clip("KN_M_Off", null), directBlendParameter = "KN_One", timeScale = 1f } };
            foreach (var mk in Marks) children.Add(new ChildMotion { motion = Clip("KN_M_" + mk.key, mk.key), directBlendParameter = Param(mk.key), timeScale = 1f });
            direct.children = children.ToArray();
            var layer = new AnimatorControllerLayer { name = "KN Manga FX", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Manga FX" } };
            AssetDatabase.AddObjectToAsset(layer.stateMachine, ctrl);
            ctrl.AddLayer(layer);
            var st = layer.stateMachine.AddState("Marks", new Vector3(300, 0, 0));
            st.motion = direct; st.writeDefaultValues = false;
            layer.stateMachine.defaultState = st;
            EditorUtility.SetDirty(ctrl);

            // ---------------- MA
            var oldMenu = menuRoot.Find("漫符");
            if (oldMenu != null) Object.DestroyImmediate(oldMenu.gameObject);
            var root = new GameObject("漫符");
            root.transform.SetParent(menuRoot, false);
            var merge = root.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = ctrl; merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute; merge.matchAvatarWriteDefaults = true;
            var prm = root.AddComponent<ModularAvatarParameters>();
            prm.parameters = new List<ParameterConfig> { new ParameterConfig { nameOrPrefix = "KN_One", syncType = ParameterSyncType.NotSynced, defaultValue = 1, localOnly = true } };
            foreach (var mk in Marks) prm.parameters.Add(new ParameterConfig { nameOrPrefix = Param(mk.key), syncType = ParameterSyncType.Bool, defaultValue = 0, saved = false });

            var item = root.AddComponent<ModularAvatarMenuItem>();
            item.Control = new VRCExpressionsMenu.Control { name = "漫符", type = VRCExpressionsMenu.Control.ControlType.SubMenu, icon = icons[0] };
            item.MenuSource = SubmenuSource.Children;
            const int PageSize = 8;
            for (int p = 0; p * PageSize < Marks.Length; p++)
            {
                var pg = new GameObject($"漫符 {p + 1}"); pg.transform.SetParent(root.transform, false);
                var pmi = pg.AddComponent<ModularAvatarMenuItem>();
                pmi.Control = new VRCExpressionsMenu.Control { name = $"漫符 {p + 1}", type = VRCExpressionsMenu.Control.ControlType.SubMenu, icon = icons[p * PageSize] };
                pmi.MenuSource = SubmenuSource.Children;
                for (int i = p * PageSize; i < Mathf.Min(Marks.Length, (p + 1) * PageSize); i++)
                {
                    var g = new GameObject(Marks[i].label); g.transform.SetParent(pg.transform, false);
                    g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
                    {
                        name = Marks[i].label, type = VRCExpressionsMenu.Control.ControlType.Toggle,
                        parameter = new VRCExpressionsMenu.Control.Parameter { name = Param(Marks[i].key) }, value = 1, icon = icons[i],
                    };
                }
            }

            AssetDatabase.SaveAssets();
            return $"manga marks={Marks.Length} verts={pos.Count} materials={mats.Count} eyes={dst.mid:F3}/{dst.ipd:F3}";
        }

        /// <summary>Square 256px icon cut from the mark's texture region (keeps the texture's alpha).</summary>
        static Texture2D Icon(Texture tex, Rect r, string assetPath)
        {
            const int S = 256;
            if (tex == null) return null;
            float side = Mathf.Max(r.width, r.height) * 1.1f;
            var c = r.center;
            var rt = RenderTexture.GetTemporary(S, S, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(tex, rt, new Vector2(side, side), new Vector2(c.x - side * 0.5f, c.y - side * 0.5f));
            RenderTexture.active = rt;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, S, S), 0, 0); t.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath), t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var ti = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            ti.alphaIsTransparency = true; ti.mipmapEnabled = false; ti.wrapMode = TextureWrapMode.Clamp;
            ti.maxTextureSize = S; ti.textureCompression = TextureImporterCompression.Compressed;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }
    }
}
