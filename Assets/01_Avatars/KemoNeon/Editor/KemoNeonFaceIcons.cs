using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Renders one round 256px face icon per expression from the avatar itself, for the expression menu.
    /// The face is baked with the expression's blendshapes into a temporary mesh (the real face renderer is hidden
    /// while rendering), so the avatar's own blendshape weights are never touched.
    /// Works in a normal scene and in a prefab-contents preview scene.
    /// </summary>
    public static class KemoNeonFaceIcons
    {
        const int Size = 256;
        const int Super = 2;                       // render at 2x and downsample for clean edges
        static readonly Color Backdrop = new Color(0.15f, 0.16f, 0.21f, 1f);

        public static Texture2D[] Render(GameObject avatar, SkinnedMeshRenderer face, Color blushRgb,
            IList<(string name, IDictionary<string, float> shapes)> expressions, string dir)
        {
            EnsureDir(dir);
            // A prefab-contents preview scene does not render through a normal camera: render a temporary copy of the
            // avatar placed far away in the open scene instead.
            GameObject temp = null;
            if (EditorSceneManager.IsPreviewScene(avatar.scene))
            {
                var facePath = AnimationUtility.CalculateTransformPath(face.transform, avatar.transform);
                temp = Object.Instantiate(avatar);
                if (temp.scene != SceneManager.GetActiveScene()) SceneManager.MoveGameObjectToScene(temp, SceneManager.GetActiveScene());
                temp.hideFlags = HideFlags.HideAndDontSave;
                temp.transform.position = new Vector3(0f, -300f, 0f);
                avatar = temp;
                face = temp.transform.Find(facePath).GetComponent<SkinnedMeshRenderer>();
            }
            try { return RenderAll(avatar, face, blushRgb, expressions, dir); }
            finally { if (temp != null) Object.DestroyImmediate(temp); }
        }

        static Texture2D[] RenderAll(GameObject avatar, SkinnedMeshRenderer face, Color blushRgb,
            IList<(string name, IDictionary<string, float> shapes)> expressions, string dir)
        {
            var mesh = face.sharedMesh;
            var saved = new float[mesh.blendShapeCount];
            for (int i = 0; i < saved.Length; i++) saved[i] = face.GetBlendShapeWeight(i);

            // framing from the iris geometry (eye centre) and the avatar's facing direction
            Vector3 eyes = Vector3.zero; int n = 0;
            {
                var m = new Mesh(); face.BakeMesh(m, true);
                var vs = m.vertices; var mats = face.sharedMaterials;
                var mtx = Matrix4x4.TRS(face.transform.position, face.transform.rotation, Vector3.one);
                for (int sm = 0; sm < m.subMeshCount && sm < mats.Length; sm++)
                {
                    if (mats[sm] == null || !mats[sm].name.Contains("EyeIris")) continue;
                    foreach (int v in m.GetTriangles(sm)) { eyes += mtx.MultiplyPoint3x4(vs[v]); n++; }
                }
                Object.DestroyImmediate(m);
            }
            if (n == 0) eyes = face.bounds.center + Vector3.up * 0.03f; else eyes /= n;
            var fwd = avatar.transform.forward; var up = avatar.transform.up;
            var target = eyes - up * 0.032f;       // between brows and chin (keeps the mouth inside the circle)

            var scene = avatar.scene;
            bool preview = EditorSceneManager.IsPreviewScene(scene);
            var camGo = new GameObject("KN_IconCamera");
            var lightGo = new GameObject("KN_IconLight");
            var bakedGo = new GameObject("KN_IconFace");
            foreach (var g in new[] { camGo, lightGo, bakedGo })
            {
                if (preview) SceneManager.MoveGameObjectToScene(g, scene);
                g.hideFlags = HideFlags.HideAndDontSave;
            }

            var cam = camGo.AddComponent<Camera>();
            if (preview) cam.scene = scene;
            cam.transform.position = target + fwd * 0.5f;
            cam.transform.rotation = Quaternion.LookRotation(-fwd, up);
            cam.fieldOfView = 18f; cam.nearClipPlane = 0.02f; cam.farClipPlane = 5f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Backdrop;
            cam.allowHDR = false; cam.allowMSAA = true; cam.enabled = false;

            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 1.0f; light.color = Color.white; light.shadows = LightShadows.None;
            light.transform.rotation = Quaternion.LookRotation(-fwd - up * 0.4f + avatar.transform.right * 0.2f, up);

            var mf = bakedGo.AddComponent<MeshFilter>();
            var mr = bakedGo.AddComponent<MeshRenderer>();
            mr.sharedMaterials = face.sharedMaterials;
            bakedGo.transform.SetPositionAndRotation(face.transform.position, face.transform.rotation);
            var baked = new Mesh();

            var rt = new RenderTexture(Size * Super, Size * Super, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            var grab = new Texture2D(Size * Super, Size * Super, TextureFormat.RGBA32, false);
            var result = new Texture2D[expressions.Count];
            bool faceWasEnabled = face.enabled;
            var prevActive = RenderTexture.active;
            try
            {
                face.enabled = false;
                cam.targetTexture = rt;
                for (int e = 0; e < expressions.Count; e++)
                {
                    var shapes = expressions[e].shapes;
                    for (int i = 0; i < saved.Length; i++) face.SetBlendShapeWeight(i, 0f);
                    float blush = 0f;
                    foreach (var kv in shapes)
                    {
                        if (kv.Key == "@blush") { blush = kv.Value; continue; }
                        int idx = mesh.GetBlendShapeIndex(kv.Key);
                        if (idx >= 0) face.SetBlendShapeWeight(idx, kv.Value);
                    }
                    face.BakeMesh(baked, true);
                    mf.sharedMesh = baked;
                    var mpb = new MaterialPropertyBlock();
                    mpb.SetColor("_Color3rd", new Color(blushRgb.r, blushRgb.g, blushRgb.b, blush * 0.55f));
                    mr.SetPropertyBlock(mpb);

                    cam.Render();
                    RenderTexture.active = rt;
                    grab.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    grab.Apply();
                    result[e] = Save(Downsample(grab), $"{dir}/KN_Exp_{e:00}.png");
                }
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = null;
                face.enabled = faceWasEnabled;
                for (int i = 0; i < saved.Length; i++) face.SetBlendShapeWeight(i, saved[i]);
                Object.DestroyImmediate(camGo); Object.DestroyImmediate(lightGo); Object.DestroyImmediate(bakedGo);
                Object.DestroyImmediate(baked); Object.DestroyImmediate(grab);
                rt.Release(); Object.DestroyImmediate(rt);
            }
            return result;
        }

        /// <summary>2x box downsample + round mask with a soft edge (outside the circle is transparent).</summary>
        static Texture2D Downsample(Texture2D src)
        {
            var dst = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            var s = src.GetPixels(); int sw = src.width;
            var d = new Color[Size * Size];
            float c = (Size - 1) * 0.5f, r = Size * 0.5f - 1.5f;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    Color acc = Color.clear;
                    for (int j = 0; j < Super; j++)
                        for (int i = 0; i < Super; i++) acc += s[(y * Super + j) * sw + x * Super + i];
                    acc /= Super * Super;
                    float dist = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    acc.a = Mathf.Clamp01(r - dist + 0.5f);
                    d[y * Size + x] = acc;
                }
            dst.SetPixels(d); dst.Apply();
            return dst;
        }

        static Texture2D Save(Texture2D tex, string assetPath)
        {
            var full = Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
            File.WriteAllBytes(full, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var ti = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            ti.textureType = TextureImporterType.Default;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.maxTextureSize = Size;
            ti.textureCompression = TextureImporterCompression.Compressed;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureDir(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
