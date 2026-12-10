using System.Collections.Generic;
using System.IO;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// 使い魔: a chibi neon fox spirit built from scratch (procedural skinned mesh), styled after the avatar: grey fur like her
    /// hair, tall ears with white fluff, green eyes, a little black-green sweater with neon piping like her uniform,
    /// fluffy grey tails with white tips and a neon piping ring. Flat cel shading and few, crisp neon lines (no glow gradients).
    /// Only rounded shapes (no spikes, fangs or horns); the "final boss" feel comes from the giant form's effects.
    ///   KN_Pet (synced int, saved): 0 = off, 1 = 通常 (floats behind the right shoulder, 3 tails),
    ///                               2 = 巨大化 / ラスボス形態 (≈2.7 m, nine tails, rotating sigil, rising embers).
    ///   Its face follows the avatar's expression mood (喜怒哀楽 + 驚き / 眠い), turns to battle mode while a spell is cast
    ///   (KN_Mage) and is happy when patted (KN_PetPat contact).
    ///   Neon parts follow the neon line colour (ColorTargets, written by the colour clips of KemoNeonMenuSetup).
    /// Follow: the classic world-constraint follower. PetWorld is parent-constrained to an asset transform at the origin
    /// (KN_PetWorld.prefab), so its children live in world space; PetFollow is position/rotation constrained to FollowTarget
    /// (a child of the avatar) with a small weight against itself, which eases it towards the target every frame.
    /// </summary>
    public static class KemoNeonPet
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/Pet";
        const string MenuName = "使い魔";
        public const string Root = "KemoNeon_Menu/" + MenuName;
        public const string PetParam = "KN_Pet", PatParam = "KN_PetPat";
        const string TexSrcDir = "C:/Users/kenic/codex-work/kemoneon_pet/";
        static readonly Color DefaultNeon = Color.HSVToRGB(0.333f, 0.7f, 1f);
        const float NeonGain = 1.15f;

        // forms: scale of PetBody, FollowTarget position (avatar space), follow weight (per frame), tails shown
        const float GiantScale = 6.5f;
        static readonly Vector3 NormalTarget = new Vector3(0.36f, 1.12f, -0.3f);
        static readonly Vector3 GiantTarget = new Vector3(0.95f, 0.42f, -1.15f);
        const float NormalFollow = 0.012f, GiantFollow = 0.007f;
        static readonly int[] NormalTails = { 2, 4, 6 };
        const int TailCount = 9;

        public static readonly (string path, System.Type type, string prop, float gain)[] ColorTargets =
        {
            (Root + "/PetWorld/PetFollow/PetBody/Rig/Pet", typeof(SkinnedMeshRenderer), "material._EmissionColor", NeonGain),
            (Root + "/PetWorld/PetFollow/PetBody/Rig/Pet", typeof(SkinnedMeshRenderer), "material._RimColor", 0.6f),
            (Root + "/PetWorld/PetFollow/PetBody/Sigil", typeof(MeshRenderer), "material._TintColor", 0.45f),
            (Root + "/PetWorld/PetFollow/PetBody/Embers", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/PetWorld/PetFollow/BossIntro/Flash", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/PetWorld/PetFollow/BossIntro/Shock1", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/PetWorld/PetFollow/BossIntro/Shock2", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/PetWorld/PetFollow/BossIntro/Cracks", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
        };
        const float IntroLen = 3.6f, HudLen = 12f;

        // ------------------------------------------------------------------ moods (face variants)
        public enum Mood { Neutral, Joy, Anger, Sorrow, Fun, Surprise, Sleep, Battle }
        static readonly string[] EyeVariants = { "EyesNormal", "EyesHappy", "EyesAngry", "EyesSad", "EyesSleep" };
        static readonly string[] MouthVariants = { "MouthCat", "MouthOpen", "MouthFrown" };
        static readonly string[] Marks = { "MarkHeart", "MarkAnger", "MarkSweat", "MarkExclaim", "MarkSparkle", "MarkSleep" };

        static (string eyes, float eyeScale, string mouth, string mark) Face(Mood m)
        {
            switch (m)
            {
                case Mood.Joy: return ("EyesHappy", 1f, "MouthOpen", "MarkHeart");
                case Mood.Anger: return ("EyesAngry", 1f, "MouthFrown", "MarkAnger");
                case Mood.Sorrow: return ("EyesSad", 1f, "MouthFrown", "MarkSweat");
                case Mood.Fun: return ("EyesHappy", 1f, "MouthCat", "MarkSparkle");
                case Mood.Surprise: return ("EyesNormal", 1.25f, "MouthOpen", "MarkExclaim");
                case Mood.Sleep: return ("EyesSleep", 1f, "MouthCat", "MarkSleep");
                case Mood.Battle: return ("EyesAngry", 1f, "MouthOpen", null);
                default: return ("EyesNormal", 1f, "MouthCat", null);
            }
        }

        // ------------------------------------------------------------------ procedural skinned mesh
        const int MatBody = 0, MatNeon = 1, MatEye = 2;
        // palette swatches in the body texture (UV0)
        // matched to the avatar: grey fur like her hair / ears / fox tail, white fluff like the inside of her ears,
        // a black-green sweater like her uniform (the neon piping is MatNeon)
        const int PalFur = 0, PalCream = 1, PalPink = 2, PalDark = 3, PalBlush = 4, PalCloth = 5, PalInner = 6;
        static readonly Color[] Palette =
        {
            new Color(0.5f, 0.5f, 0.515f),      // 0 grey fur (hair)
            new Color(0.9f, 0.9f, 0.92f),       // 1 white fluff (snout, inner ears, collar)
            new Color(1.0f, 0.72f, 0.78f),      // 2 pink (tongue, toe beans)
            new Color(0.08f, 0.075f, 0.1f),     // 3 near black (nose, mouth, brows, lids, closed eyes)
            new Color(1.0f, 0.6f, 0.68f),       // 4 blush
            new Color(0.06f, 0.09f, 0.065f),    // 5 sweater (black-green like the uniform)
            new Color(0.3f, 0.3f, 0.32f),       // 6 inner ear (darker grey)
        };
        static Vector2 Pal(int i) => new Vector2((i + 0.5f) / Palette.Length, 0.5f);

        class PetMesh
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Vector2> uv0 = new List<Vector2>(), uv1 = new List<Vector2>();
            public readonly List<BoneWeight> w = new List<BoneWeight>();
            public readonly List<int>[] tris = { new List<int>(), new List<int>(), new List<int>() };

            /// <summary>Neon glow of the fur (UV1.x, 0..1): the body material's emission mask is a gradient along UV1.x, so fur
            /// can fade into the neon colour (tail and ear tips). Set it before adding a part; Tube can give it per ring.</summary>
            public float glow;
            float ringGlow = -1f;
            int Add(Vector3 p, Vector3 nn, Vector2 a, Vector2 b, BoneWeight bw) { v.Add(p); n.Add(nn); uv0.Add(a); uv1.Add(new Vector2(ringGlow >= 0f ? ringGlow : glow, 0.5f)); w.Add(bw); return v.Count - 1; }
            static BoneWeight W(int b) => new BoneWeight { boneIndex0 = b, weight0 = 1f };
            static BoneWeight W(int b0, int b1, float t) => t <= 0.001f ? W(b0) : t >= 0.999f ? W(b1) : new BoneWeight { boneIndex0 = b0, weight0 = 1f - t, boneIndex1 = b1, weight1 = t };
            void T(int mat, int a, int b, int c) { tris[mat].Add(a); tris[mat].Add(b); tris[mat].Add(c); }

            /// <summary>Ellipsoid; seg/rings low (4/2) makes a diamond.</summary>
            public void Ellipsoid(Vector3 c, Vector3 r, Quaternion rot, int mat, int pal, int bone, int seg = 18, int rings = 12, float uvTile = 2f)
            {
                int b = v.Count;
                for (int i = 0; i <= rings; i++)
                {
                    float th = Mathf.PI * i / rings;
                    for (int j = 0; j <= seg; j++)
                    {
                        float ph = 2f * Mathf.PI * j / seg;
                        var d = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                        var p = new Vector3(d.x * r.x, d.y * r.y, d.z * r.z);
                        var nn = new Vector3(d.x / r.x, d.y / r.y, d.z / r.z).normalized;
                        Add(c + rot * p, rot * nn, mat == MatEye ? new Vector2(0.5f, 0.5f) : Pal(pal), new Vector2(uvTile * j / seg, uvTile * 0.5f * i / rings), W(bone));
                    }
                }
                for (int i = 0; i < rings; i++)
                    for (int j = 0; j < seg; j++)
                    {
                        int a = b + i * (seg + 1) + j, a2 = a + seg + 1;
                        T(mat, a, a + 1, a2 + 1); T(mat, a, a2 + 1, a2);
                    }
            }

            /// <summary>Tube along a polyline. Each ring has an elliptic radius (x across, y "flat" axis) and a bone weight pair.</summary>
            public void Tube(IList<Vector3> pts, IList<Vector2> radii, IList<(int b0, int b1, float t)> bw, int mat, int pal, Vector3 flatAxis, int seg = 12, bool capEnd = true, IList<float> glows = null)
            {
                int b = v.Count; int R = pts.Count;
                float along = 0f;
                for (int i = 0; i < R; i++)
                {
                    var fwd = (i < R - 1 ? pts[i + 1] - pts[i] : pts[i] - pts[i - 1]).normalized;
                    if (i > 0 && i < R - 1) fwd = (pts[i + 1] - pts[i - 1]).normalized;
                    var side = Vector3.Cross(fwd, flatAxis); if (side.sqrMagnitude < 1e-6f) side = Vector3.Cross(fwd, Vector3.right);
                    side.Normalize(); var up = Vector3.Cross(side, fwd).normalized;
                    if (i > 0) along += (pts[i] - pts[i - 1]).magnitude;
                    ringGlow = glows != null ? glows[i] : -1f;
                    for (int j = 0; j <= seg; j++)
                    {
                        float a = 2f * Mathf.PI * j / seg;
                        var d = side * Mathf.Cos(a) * radii[i].x + up * Mathf.Sin(a) * radii[i].y;
                        var nn = (side * Mathf.Cos(a) / Mathf.Max(radii[i].x, 1e-4f) + up * Mathf.Sin(a) / Mathf.Max(radii[i].y, 1e-4f)).normalized;
                        Add(pts[i] + d, nn, Pal(pal), new Vector2((float)j / seg * 0.5f, along * 2.5f), W(bw[i].b0, bw[i].b1, bw[i].t));
                    }
                }
                for (int i = 0; i < R - 1; i++)
                    for (int j = 0; j < seg; j++)
                    {
                        int a = b + i * (seg + 1) + j, a2 = a + seg + 1;
                        T(mat, a, a2, a2 + 1); T(mat, a, a2 + 1, a + 1);
                    }
                if (capEnd && radii[R - 1].x > 1e-4f)
                {
                    ringGlow = glows != null ? glows[R - 1] : -1f;
                    var fwd = (pts[R - 1] - pts[R - 2]).normalized;
                    int c = Add(pts[R - 1] + fwd * radii[R - 1].x * 0.6f, fwd, Pal(pal), Vector2.zero, W(bw[R - 1].b0, bw[R - 1].b1, bw[R - 1].t));
                    int last = b + (R - 1) * (seg + 1);
                    for (int j = 0; j < seg; j++) T(mat, last + j, c, last + j + 1);
                }
                ringGlow = -1f;
            }

            /// <summary>Slightly domed disc facing +normal; UV0 0..1 across it (the eye texture).</summary>
            public void Disc(Vector3 c, Vector3 normal, Vector3 up, float rx, float ry, float dome, int mat, int bone, int seg = 28)
            {
                // right = the viewer's right when looking at the disc, so the points run counter-clockwise on screen
                // and the fan below winds clockwise (front face)
                normal.Normalize(); var right = Vector3.Cross(normal, up).normalized; up = Vector3.Cross(right, normal);
                int center = Add(c + normal * dome, normal, new Vector2(0.5f, 0.5f), Vector2.zero, W(bone));
                int b = v.Count;
                for (int j = 0; j <= seg; j++)
                {
                    float a = 2f * Mathf.PI * j / seg; float cx = Mathf.Cos(a), cy = Mathf.Sin(a);
                    Add(c + right * cx * rx + up * cy * ry, (normal + (right * cx + up * cy) * 0.35f).normalized, new Vector2(0.5f + cx * 0.5f, 0.5f + cy * 0.5f), Vector2.zero, W(bone));
                }
                for (int j = 0; j < seg; j++) T(mat, center, b + j + 1, b + j);
            }

            /// <summary>Elliptic patch lying on a surface: f(r 0..1, angle) gives the point and normal (angle counter-clockwise as the
            /// viewer sees it); UV0 0..1 across it like Disc. Several rings, so it follows the curvature instead of floating.</summary>
            public void Polar(System.Func<float, float, (Vector3 p, Vector3 n)> f, int mat, int bone, int seg = 32, int rings = 5)
            {
                var c0 = f(0f, 0f);
                int center = Add(c0.p, c0.n, new Vector2(0.5f, 0.5f), Vector2.zero, W(bone));
                int b = v.Count;
                for (int i = 1; i <= rings; i++)
                {
                    float r = (float)i / rings;
                    for (int j = 0; j <= seg; j++)
                    {
                        float a = 2f * Mathf.PI * j / seg; var q = f(r, a);
                        Add(q.p, q.n, new Vector2(0.5f + 0.5f * r * Mathf.Cos(a), 0.5f + 0.5f * r * Mathf.Sin(a)), Vector2.zero, W(bone));
                    }
                }
                for (int j = 0; j < seg; j++) T(mat, center, b + j + 1, b + j);
                for (int i = 0; i < rings - 1; i++)
                    for (int j = 0; j < seg; j++)
                    {
                        int a0 = b + i * (seg + 1) + j, o0 = a0 + seg + 1;
                        T(mat, a0, o0 + 1, o0); T(mat, a0, a0 + 1, o0 + 1);
                    }
            }

            public void Torus(Vector3 c, Quaternion rot, float R, float r, int mat, int pal, int bone, int seg = 32, int side = 8)
            {
                int b = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = 2f * Mathf.PI * i / seg; var ring = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    for (int j = 0; j <= side; j++)
                    {
                        float s = 2f * Mathf.PI * j / side;
                        var nn = ring * Mathf.Cos(s) + Vector3.up * Mathf.Sin(s);
                        Add(c + rot * (ring * R + nn * r), rot * nn, Pal(pal), new Vector2((float)i / seg * 4f, (float)j / side), W(bone));
                    }
                }
                for (int i = 0; i < seg; i++)
                    for (int j = 0; j < side; j++)
                    {
                        int a = b + i * (side + 1) + j, a2 = a + side + 1;
                        T(mat, a, a2, a2 + 1); T(mat, a, a2 + 1, a + 1);
                    }
            }

            /// <summary>Extruded star-shaped polygon (triangulated as a fan from its centre), in the plane given by right/up.</summary>
            public void Extrude(IList<Vector2> poly, Vector3 c, Vector3 right, Vector3 up, float depth, int mat, int pal, int bone)
            {
                var fwd = Vector3.Cross(right, up).normalized;
                var ctr = new Vector2(poly.Average(p => p.x), poly.Average(p => p.y));
                foreach (var face in new[] { 1f, -1f })
                {
                    var off = fwd * depth * 0.5f * face;
                    int ci = Add(c + right * ctr.x + up * ctr.y + off, fwd * face, Pal(pal), Vector2.zero, W(bone));
                    int b = v.Count;
                    foreach (var p in poly) Add(c + right * p.x + up * p.y + off, fwd * face, Pal(pal), Vector2.zero, W(bone));
                    for (int i = 0; i < poly.Count; i++)
                    {
                        int i0 = b + i, i1 = b + (i + 1) % poly.Count;
                        if (face > 0) T(mat, ci, i0, i1); else T(mat, ci, i1, i0);
                    }
                }
                for (int i = 0; i < poly.Count; i++)
                {
                    var p0 = poly[i]; var p1 = poly[(i + 1) % poly.Count];
                    var e = p1 - p0; var nn = (right * e.y - up * e.x).normalized;
                    var a0 = c + right * p0.x + up * p0.y; var a1 = c + right * p1.x + up * p1.y;
                    int s = Add(a0 + fwd * depth * 0.5f, nn, Pal(pal), Vector2.zero, W(bone));
                    Add(a1 + fwd * depth * 0.5f, nn, Pal(pal), Vector2.zero, W(bone));
                    Add(a1 - fwd * depth * 0.5f, nn, Pal(pal), Vector2.zero, W(bone));
                    Add(a0 - fwd * depth * 0.5f, nn, Pal(pal), Vector2.zero, W(bone));
                    T(mat, s, s + 2, s + 1); T(mat, s, s + 3, s + 2);
                }
            }
        }

        // ------------------------------------------------------------------ rig
        class Rig
        {
            public readonly Transform root; public readonly List<Transform> bones = new List<Transform>();
            readonly Dictionary<string, int> index = new Dictionary<string, int>();
            public Rig(Transform root) { this.root = root; }
            public int Bone(string name, string parent, Vector3 pos, Quaternion? rot = null)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent == null ? root : bones[index[parent]], false);
                t.position = root.TransformPoint(pos); t.rotation = root.rotation * (rot ?? Quaternion.identity);
                bones.Add(t); index[name] = bones.Count - 1; return bones.Count - 1;
            }
            public int this[string name] => index[name];
            public Transform T(string name) => bones[index[name]];
        }

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
        /// <summary>Shader-style smoothstep (Mathf.SmoothStep interpolates between its first two arguments instead).</summary>
        static float Ss(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }

        static void BuildModel(Rig rig, PetMesh m)
        {
            // chibi proportions: a big round head, a small round body, soft rounded shapes only (no spikes)
            var hc = V(0, 0.155f, 0); var hr = V(0.105f, 0.092f, 0.095f);
            // point on the head surface at (x, y) on the front, and its outward normal
            Vector3 OnHead(float x, float y, float inset = 0f)
            {
                float k = 1f - Mathf.Pow(x / hr.x, 2) - Mathf.Pow((y - hc.y) / hr.y, 2);
                var p = V(x, y, hr.z * Mathf.Sqrt(Mathf.Max(0f, k)));
                return p - HeadNormal(p) * inset;
            }
            Vector3 HeadNormal(Vector3 p) => V((p.x - hc.x) / (hr.x * hr.x), (p.y - hc.y) / (hr.y * hr.y), (p.z - hc.z) / (hr.z * hr.z)).normalized;
            const float EyeX = 0.042f, EyeY = 0.146f;
            const float ERx = 0.0195f, ERy = 0.024f;   // eye radii (open)
            var eyeC = OnHead(EyeX, EyeY);

            // --- skeleton (rig space: y up, +z = the way the pet faces)
            rig.Bone("Float", null, V(0, 0, 0));
            rig.Bone("Body", "Float", V(0, 0.04f, 0));
            rig.Bone("Head", "Body", V(0, 0.11f, 0));
            rig.Bone("Blink", "Head", V(0, EyeY, eyeC.z - 0.005f));
            foreach (var e in EyeVariants) rig.Bone(e, "Blink", V(0, EyeY, eyeC.z - 0.005f));
            foreach (var mo in MouthVariants) rig.Bone(mo, "Head", V(0, 0.105f, 0.095f));
            rig.Bone("Halo", "Head", V(0, 0.315f, -0.02f), Quaternion.Euler(-14f, 0, 0));
            rig.Bone("HaloSpin", "Halo", V(0, 0.315f, -0.02f), Quaternion.Euler(-14f, 0, 0));   // spins about the tilted ring axis
            rig.Bone("Marks", "Head", V(0.13f, 0.29f, 0.02f));
            foreach (var mk in Marks) rig.Bone(mk, "Marks", V(0.13f, 0.29f, 0.02f));
            foreach (var s in new[] { 1, -1 })
            {
                string L = s > 0 ? "L" : "R";   // +x is the pet's left (it faces +z)
                rig.Bone("Ear" + L, "Head", V(0.062f * s, 0.218f, -0.008f), Quaternion.Euler(-10f, 0, -24f * s));
                rig.Bone("Ear" + L + "Tip", "Ear" + L, rig.T("Ear" + L).position - rig.root.position + rig.T("Ear" + L).rotation * V(0, 0.14f, 0));
            }
            rig.Bone("TailRoot", "Body", V(0, 0.0f, -0.05f));
            rig.Bone("Orbit", "Float", V(0, 0.12f, 0));

            int head = rig["Head"], body = rig["Body"];

            // --- head: white fur, round cheek puffs, a small snout with a dark nose, pink blush
            m.Ellipsoid(hc, hr, Quaternion.identity, MatBody, PalFur, head, 26, 18);
            // cheek fluff: three soft rounded tufts per side fanning out and down (the classic chibi fox face outline)
            foreach (var s in new[] { 1f, -1f })
            {
                m.Ellipsoid(V(0.08f * s, 0.115f, 0.012f), V(0.04f, 0.03f, 0.038f), Quaternion.Euler(0, 0, 22f * s), MatBody, PalFur, head, 16, 10);
                foreach (var (ang, len, y) in new[] { (-8f, 0.024f, 0.124f), (-30f, 0.026f, 0.11f), (-52f, 0.02f, 0.098f) })
                {
                    var d = V(Mathf.Cos(ang * Mathf.Deg2Rad) * s, Mathf.Sin(ang * Mathf.Deg2Rad), -0.1f).normalized;
                    m.Ellipsoid(V(0.088f * s, y, 0.008f) + d * len * 0.45f, V(len * 0.7f, 0.012f, 0.015f), Quaternion.FromToRotation(Vector3.right, d * s), MatBody, PalFur, head, 16, 10);
                }
            }
            // a small swirl of fluff on top between the ears
            foreach (var (x, y, z, ang) in new[] { (0f, 0.244f, 0.025f, 0f), (0.016f, 0.24f, 0.012f, -30f), (-0.016f, 0.24f, 0.012f, 30f) })
                m.Ellipsoid(V(x, y, z), V(0.011f, 0.02f, 0.012f), Quaternion.Euler(-25f, 0, ang), MatBody, PalFur, head, 12, 8);
            m.Ellipsoid(V(0, 0.116f, 0.07f), V(0.034f, 0.024f, 0.029f), Quaternion.identity, MatBody, PalCream, head, 16, 10);
            m.Ellipsoid(V(0, 0.127f, 0.098f), V(0.0085f, 0.0062f, 0.006f), Quaternion.identity, MatBody, PalDark, head, 12, 8);
            foreach (var s in new[] { 1f, -1f })
            {
                var bp = OnHead(0.07f * s, 0.122f); var bn = HeadNormal(bp);
                m.Ellipsoid(bp - bn * 0.0022f, V(0.015f, 0.0075f, 0.003f), Quaternion.LookRotation(bn, Vector3.up), MatBody, PalBlush, head, 14, 8);
            }
            // --- ears: big soft fox ears, white outside, pink inside, neon tips; two bones each for PhysBone wiggle
            foreach (var s in new[] { 1, -1 })
            {
                string L = s > 0 ? "L" : "R"; int eb = rig["Ear" + L], et = rig["Ear" + L + "Tip"];
                var t0 = rig.T("Ear" + L); var o = t0.position - rig.root.position; var q = t0.rotation;
                Vector3 P(float x, float y, float z) => o + q * V(x, y, z);
                // tall ears with rounded tips, like the avatar's
                var ep = new[] { P(0, -0.015f, 0), P(0, 0.035f, -0.003f), P(0, 0.08f, -0.005f), P(0, 0.115f, -0.004f), P(0, 0.135f, -0.001f) };
                var er = new[] { new Vector2(0.046f, 0.021f), new Vector2(0.043f, 0.019f), new Vector2(0.033f, 0.015f), new Vector2(0.019f, 0.01f), new Vector2(0.007f, 0.005f) };
                var ew = new[] { (eb, eb, 0f), (eb, et, 0.27f), (eb, et, 0.58f), (eb, et, 0.8f), (et, et, 0f) };
                m.Tube(ep, er, ew, MatBody, PalFur, q * Vector3.forward, 18);
                var ip = ep.Take(4).Select(p => p + q * V(0, 0, 0.011f)).ToArray();
                m.Tube(ip, new[] { new Vector2(0.031f, 0.007f), new Vector2(0.029f, 0.007f), new Vector2(0.02f, 0.006f), new Vector2(0.008f, 0.003f) }, ew.Take(4).ToArray(), MatBody, PalInner, q * Vector3.forward, 14);
                // white fluff inside the ear (three soft tufts rising from the base)
                foreach (var (x, y, len, ang) in new[] { (0f, 0.002f, 0.05f, 0f), (0.013f, -0.002f, 0.038f, -18f), (-0.013f, -0.002f, 0.038f, 18f) })
                    m.Ellipsoid(P(x, y + len * 0.5f, 0.015f), V(0.009f, len * 0.6f, 0.007f), q * Quaternion.Euler(0, 0, ang), MatBody, PalCream, eb, 12, 8);
            }

            // strokes lying on a surface (brows, closed eyes, mouths): points projected onto an ellipsoid front, lifted along its normal
            void SurfStroke(Vector3 ec, Vector3 er, IList<Vector2> xy, IList<float> thick, int bone, int mat, int pal, float lift)
            {
                var pts = new List<Vector3>(); var rad = new List<Vector2>(); var bw = new List<(int, int, float)>();
                for (int i = 0; i < xy.Count; i++)
                {
                    float k = 1f - Mathf.Pow((xy[i].x - ec.x) / er.x, 2) - Mathf.Pow((xy[i].y - ec.y) / er.y, 2);
                    var sp = V(xy[i].x, xy[i].y, ec.z + er.z * Mathf.Sqrt(Mathf.Max(0f, k)));
                    var sn = V((sp.x - ec.x) / (er.x * er.x), (sp.y - ec.y) / (er.y * er.y), (sp.z - ec.z) / (er.z * er.z)).normalized;
                    pts.Add(sp + sn * lift); rad.Add(new Vector2(thick[i], thick[i] * 0.75f)); bw.Add((bone, bone, 0f));
                }
                m.Tube(pts, rad, bw, mat, pal, Vector3.forward, 8);
            }
            void SurfArc(Vector3 ec, Vector3 er, float cx, float cy, float r, float a0, float a1, float thick, int bone, int pal, float lift)
            {
                const int N = 12; var xy = new List<Vector2>(); var th = new List<float>();
                for (int i = 0; i < N; i++)
                {
                    float a = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, i / (N - 1f));
                    xy.Add(new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r));
                    th.Add(thick * Mathf.Sin(Mathf.PI * (0.15f + 0.7f * i / (N - 1f))));
                }
                SurfStroke(ec, er, xy, th, bone, MatBody, pal, lift);
            }

            // eyes are painted onto the head: a patch following the head surface (no flat disc standing off it)
            void SurfEye(float cx, float cy, float rx, float ry, int bone)
            {
                m.Polar((r, a) =>
                {
                    var p = OnHead(cx - Mathf.Cos(a) * r * rx, cy + Mathf.Sin(a) * r * ry); var n = HeadNormal(p);   // the viewer's right is -x
                    return (p + n * 0.0009f, n);
                }, MatEye, bone, 32, 5);
            }
            // upper lid: a dark line along the top of the eye with a small flick at the outer corner (on the surface too)
            void Lid(float ex, float rx, float ry, int bone, float s)
            {
                var xy = new List<Vector2> { new Vector2(ex + s * rx * 1.34f, EyeY + ry * 0.5f) };
                var th = new List<float> { 0.0007f };
                for (int i = 0; i <= 8; i++)
                {
                    float a = Mathf.Deg2Rad * Mathf.Lerp(16f, 160f, i / 8f);
                    xy.Add(new Vector2(ex + s * Mathf.Cos(a) * rx * 1.06f, EyeY + Mathf.Sin(a) * ry * 1.06f));
                    th.Add(Mathf.Lerp(0.0032f, 0.0012f, Ss(0.25f, 1f, i / 8f)));
                }
                SurfStroke(hc, hr, xy, th, bone, MatBody, PalDark, 0.0016f);
            }

            // --- eyes: flat cel-shaded anime eyes like the avatar's (green iris, dark top, two highlights), plus the expression variants
            foreach (var s in new[] { 1f, -1f })
            {
                float ex = EyeX * s;
                SurfEye(ex, EyeY, ERx, ERy, rig["EyesNormal"]);
                Lid(ex, ERx, ERy, rig["EyesNormal"], s);
                // angry: slightly narrowed, a dark brow slanting down to the inside
                int ea = rig["EyesAngry"];
                SurfEye(ex, EyeY, ERx, ERy * 0.84f, ea);
                Lid(ex, ERx, ERy * 0.84f, ea, s);
                SurfStroke(hc, hr, new[] { new Vector2(ex + 0.017f * s, EyeY + 0.034f), new Vector2(ex - 0.013f * s, EyeY + 0.024f) }, new[] { 0.0034f, 0.0028f }, ea, MatBody, PalDark, 0.0016f);
                // sad: brows the other way and a small tear
                int es = rig["EyesSad"];
                SurfEye(ex, EyeY, ERx, ERy * 0.94f, es);
                Lid(ex, ERx, ERy * 0.94f, es, s);
                SurfStroke(hc, hr, new[] { new Vector2(ex + 0.017f * s, EyeY + 0.025f), new Vector2(ex - 0.011f * s, EyeY + 0.035f) }, new[] { 0.0032f, 0.0028f }, es, MatBody, PalDark, 0.0016f);
                var tp = OnHead(ex + 0.014f * s, EyeY - 0.028f); var tn = HeadNormal(tp);
                m.Ellipsoid(tp + tn * 0.0005f, V(0.0038f, 0.0062f, 0.002f), Quaternion.LookRotation(tn, Vector3.up), MatBody, PalCream, es, 10, 8);
                // happy: dark ^ arcs;  sleep: closed U arcs
                SurfArc(hc, hr, ex, EyeY - 0.006f, 0.015f, 20f, 160f, 0.0034f, rig["EyesHappy"], PalDark, 0.0016f);
                SurfArc(hc, hr, ex, EyeY + 0.008f, 0.014f, 200f, 340f, 0.0032f, rig["EyesSleep"], PalDark, 0.0016f);
            }

            // --- mouths on the snout: ω, open (with a little tongue), small frown
            {
                int mc = rig["MouthCat"], mo = rig["MouthOpen"], mf = rig["MouthFrown"];
                var sc = V(0, 0.116f, 0.07f); var sr = V(0.034f, 0.024f, 0.029f);
                foreach (var s in new[] { 1f, -1f }) SurfArc(sc, sr, 0.0085f * s, 0.108f, 0.0085f, 200f, 340f, 0.0021f, mc, PalDark, 0.0015f);
                m.Ellipsoid(V(0, 0.1f, 0.093f), V(0.013f, 0.011f, 0.006f), Quaternion.Euler(-20f, 0, 0), MatBody, PalDark, mo, 12, 8);
                m.Ellipsoid(V(0, 0.095f, 0.096f), V(0.008f, 0.005f, 0.004f), Quaternion.Euler(-20f, 0, 0), MatBody, PalPink, mo, 10, 6);
                SurfArc(sc, sr, 0, 0.094f, 0.011f, 30f, 150f, 0.0021f, mf, PalDark, 0.0015f);
            }

            // --- body: small round torso, round paws
            // torso in a little sweater like the avatar's uniform: black-green with neon piping (V-neck and two hem lines)
            var bc = V(0, 0.035f, -0.005f); var br = V(0.066f, 0.068f, 0.06f);
            m.Ellipsoid(bc, br, Quaternion.identity, MatBody, PalCloth, body, 20, 14);
            SurfStroke(bc, br, new[] { new Vector2(-0.04f, 0.052f), new Vector2(-0.02f, 0.03f), new Vector2(0f, 0.01f), new Vector2(0.02f, 0.03f), new Vector2(0.04f, 0.052f) },
                       new[] { 0.0024f, 0.0024f, 0.0024f, 0.0024f, 0.0024f }, body, MatNeon, 0, 0.0012f);
            m.Torus(V(0, -0.012f, -0.005f), Quaternion.identity, 0.048f, 0.0026f, MatNeon, 0, body, 36, 6);
            m.Torus(V(0, -0.003f, -0.005f), Quaternion.identity, 0.0535f, 0.0022f, MatNeon, 0, body, 36, 6);
            // sweater neckband under the chin with a neon piping line (like the avatar's collar)
            m.Torus(V(0, 0.07f, -0.002f), Quaternion.Euler(10f, 0, 0), 0.044f, 0.0075f, MatBody, PalCloth, body, 36, 8);
            m.Torus(V(0, 0.0635f, -0.001f), Quaternion.Euler(10f, 0, 0), 0.0475f, 0.0019f, MatNeon, 0, body, 36, 6);
            foreach (var s in new[] { 1f, -1f })
            {
                m.Ellipsoid(V(0.032f * s, -0.022f, 0.036f), V(0.021f, 0.018f, 0.024f), Quaternion.identity, MatBody, PalFur, body, 14, 10);
                m.Ellipsoid(V(0.032f * s, -0.03f, 0.052f), V(0.009f, 0.004f, 0.006f), Quaternion.identity, MatBody, PalPink, body, 10, 6);   // toe bean
                m.Ellipsoid(V(0.05f * s, -0.026f, -0.012f), V(0.024f, 0.016f, 0.03f), Quaternion.identity, MatBody, PalFur, body, 14, 10);
            }
            // --- tails: fluffy rounded fox tails, grey with a white tip and a neon piping ring; each is a 4-bone chain under TailRoot.
            // They fan out behind the head (centre one straight up, outer ones sideways), so the nine-tail silhouette reads from the front.
            int troot = rig["TailRoot"];
            for (int k = 0; k < TailCount; k++)
            {
                float fan = (k - 4) * 21f * Mathf.Deg2Rad;
                var dir = V(Mathf.Sin(fan), Mathf.Cos(fan) * 0.95f + 0.1f, -0.42f).normalized;
                var side = Vector3.Cross(dir, Vector3.forward).normalized;
                var basePos = V(0, 0.0f, -0.055f);
                const float Len = 0.32f;
                Vector3 At(float t) => basePos + V(0, 0, -0.05f) * Mathf.Sin(Mathf.PI * t) + dir * Len * t
                                       + side * 0.03f * Mathf.Sin(Mathf.PI * 1.2f * t) * (k % 2 == 0 ? 1 : -1);
                var ids = new int[4];
                for (int b = 0; b < 4; b++) ids[b] = rig.Bone($"Tail{k}_{b}", b == 0 ? "TailRoot" : $"Tail{k}_{b - 1}", At(b / 3f));
                const int N = 40;
                var pts = new List<Vector3>(); var rad = new List<Vector2>(); var bw = new List<(int, int, float)>();
                for (int i = 0; i < N; i++)
                {
                    float t = i / (N - 1f); pts.Add(At(t));
                    float r = 0.013f + 0.039f * Ss(0f, 0.5f, t);                                  // thin root, plump from the middle
                    if (t > 0.72f) r *= Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((t - 0.72f) / 0.28f, 2)));   // round, fluffy end
                    r *= 1f + 0.035f * Mathf.Sin(t * Mathf.PI * 9f) * Ss(0.1f, 0.4f, t);                      // soft fluffy bumps
                    r = Mathf.Max(r, 0.0006f);
                    rad.Add(new Vector2(r, r));
                    float ft = t * 3f; int b0 = Mathf.Min(2, Mathf.FloorToInt(ft)); bw.Add((ids[b0], ids[b0 + 1], ft - b0));
                }
                // grey with a white fox tip, a neon piping ring where they meet (crisp lines like the avatar's uniform)
                const int Kb = 26;   // t = 2/3: exactly on bone 2, so the piping ring (one bone) sways with the tail
                m.Tube(pts.Take(Kb + 1).ToList(), rad.Take(Kb + 1).ToList(), bw.Take(Kb + 1).ToList(), MatBody, PalFur, Vector3.forward, 20, false);
                m.Tube(pts.Skip(Kb).ToList(), rad.Skip(Kb).ToList(), bw.Skip(Kb).ToList(), MatBody, PalCream, Vector3.forward, 20, true);
                var tan = (pts[Kb + 1] - pts[Kb - 1]).normalized;
                m.Torus(pts[Kb], Quaternion.FromToRotation(Vector3.up, tan), rad[Kb].x * 1.01f, 0.0026f, MatNeon, 0, bw[Kb].Item1, 40, 6);
            }

            // --- marks above the head (one shown per mood)
            {
                var mc = V(0.13f, 0.29f, 0.02f); var right = Vector3.right; var up = Vector3.up;
                var heart = new List<Vector2>();
                for (int i = 0; i < 40; i++)
                {
                    float t = 2f * Mathf.PI * i / 40f;
                    heart.Add(new Vector2(16f * Mathf.Pow(Mathf.Sin(t), 3), 13f * Mathf.Cos(t) - 5f * Mathf.Cos(2 * t) - 2f * Mathf.Cos(3 * t) - Mathf.Cos(4 * t)) * 0.0022f);
                }
                m.Extrude(heart, mc, right, up, 0.012f, MatNeon, 0, rig["MarkHeart"]);
                // anger vein: four bent strokes around a centre
                for (int i = 0; i < 4; i++)
                {
                    var q = Quaternion.AngleAxis(90f * i + 45f, Vector3.forward);
                    var a = q * V(0.012f, 0.004f, 0); var b = q * V(0.03f, 0.012f, 0); var c2 = q * V(0.034f, 0.03f, 0);
                    m.Tube(new[] { mc + a, mc + b, mc + c2 }, new[] { new Vector2(0.0045f, 0.0045f), new Vector2(0.0045f, 0.0045f), new Vector2(0.0035f, 0.0035f) },
                           new[] { (rig["MarkAnger"], rig["MarkAnger"], 0f), (rig["MarkAnger"], rig["MarkAnger"], 0f), (rig["MarkAnger"], rig["MarkAnger"], 0f) }, MatNeon, 0, Vector3.forward, 6);
                }
                var drop = new List<Vector2>();
                for (int i = 0; i < 32; i++) { float t = 2f * Mathf.PI * i / 32f; drop.Add(new Vector2(Mathf.Sin(t) * (1f - Mathf.Cos(t)) * 0.5f, -Mathf.Cos(t)) * 0.022f); }
                m.Extrude(drop, mc + V(-0.02f, -0.06f, 0), right, up, 0.01f, MatNeon, 0, rig["MarkSweat"]);
                var bar = new[] { new Vector2(-0.007f, 0.045f), new Vector2(0.007f, 0.045f), new Vector2(0.004f, 0.0f), new Vector2(-0.004f, 0.0f) };
                m.Extrude(bar, mc, right, up, 0.01f, MatNeon, 0, rig["MarkExclaim"]);
                m.Ellipsoid(mc + V(0, -0.014f, 0), V(0.0065f, 0.0065f, 0.005f), Quaternion.identity, MatNeon, 0, rig["MarkExclaim"], 10, 6);
                foreach (var (off, sz) in new[] { (V(0, 0.01f, 0), 0.03f), (V(0.03f, -0.02f, 0), 0.017f) })
                {
                    var star = new List<Vector2>();
                    for (int i = 0; i < 8; i++) { float a = Mathf.PI * 0.25f * i; float r = (i % 2 == 0) ? sz : sz * 0.25f; star.Add(new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * r); }
                    m.Extrude(star, mc + off, right, up, 0.008f, MatNeon, 0, rig["MarkSparkle"]);
                }
                foreach (var (off, r) in new[] { (V(-0.01f, -0.02f, 0), 0.008f), (V(0.004f, 0.0f, 0), 0.012f), (V(0.024f, 0.028f, 0), 0.017f) })
                    m.Torus(mc + off, Quaternion.Euler(90f, 0, 0), r, 0.0028f, MatNeon, 0, rig["MarkSleep"], 20, 6);
            }
        }

        /// <summary>Tapered fur tuft / spike from start along dir (slightly flattened across flatAxis).</summary>
        static void Spike(PetMesh m, Vector3 start, Vector3 dir, float len, float r, int mat, int pal, int bone, Vector3 flatAxis)
        {
            dir.Normalize();
            m.Tube(new[] { start, start + dir * len * 0.45f, start + dir * len },
                   new[] { new Vector2(r, r * 0.7f), new Vector2(r * 0.62f, r * 0.45f), new Vector2(0.0004f, 0.0004f) },
                   new[] { (bone, bone, 0f), (bone, bone, 0f), (bone, bone, 0f) }, mat, pal, flatAxis, 8);
        }

        /// <summary>Glowing stroke along a circular arc (angles in degrees, 0 = +x, counter-clockwise), mirrored by s.</summary>
        static void Arc(PetMesh m, Vector3 c, float r, float a0, float a1, float thick, int mat, int bone, float s, int pal = 0)
        {
            const int N = 10; var pts = new List<Vector3>(); var rad = new List<Vector2>(); var bw = new List<(int, int, float)>();
            for (int i = 0; i < N; i++)
            {
                float a = Mathf.Deg2Rad * Mathf.Lerp(a0, a1, i / (N - 1f));
                pts.Add(c + V(Mathf.Cos(a) * r * s, Mathf.Sin(a) * r, 0));
                float taper = Mathf.Sin(Mathf.PI * (0.15f + 0.7f * i / (N - 1f)));
                rad.Add(new Vector2(thick * taper, thick * taper)); bw.Add((bone, bone, 0f));
            }
            m.Tube(pts, rad, bw, mat, pal, Vector3.forward, 6);
        }

        // ------------------------------------------------------------------ assets
        static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/'); EnsureDir(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static T Save<T>(T obj, string path) where T : Object
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path); return obj;
        }

        /// <summary>Copies a Codex-generated texture into the project (grayscale for masks), or draws a simple fallback.</summary>
        static Texture2D Tex(string name, bool gray, bool repeat, int size, System.Func<float, float, Color> fallback)
        {
            var path = $"{Dir}/Textures/KN_Pet_{name}.png";
            var src = TexSrcDir + name + ".png";
            Texture2D t;
            if (File.Exists(src))
            {
                t = new Texture2D(2, 2); t.LoadImage(File.ReadAllBytes(src));
                if (t.width != size)
                {
                    var rt = RenderTexture.GetTemporary(size, size, 0); Graphics.Blit(t, rt);
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    var r2 = new Texture2D(size, size, TextureFormat.RGBA32, false); r2.ReadPixels(new Rect(0, 0, size, size), 0, 0); r2.Apply();
                    RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); Object.DestroyImmediate(t); t = r2;
                }
                if (gray) { var px = t.GetPixels(); for (int i = 0; i < px.Length; i++) { float g = Mathf.Max(px[i].r, px[i].g, px[i].b); px[i] = new Color(g, g, g, 1f); } t.SetPixels(px); t.Apply(); }
            }
            else
            {
                t = new Texture2D(size, size, TextureFormat.RGBA32, false);
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) t.SetPixel(x, y, fallback((x + 0.5f) / size, (y + 0.5f) / size));
                t.Apply();
            }
            File.WriteAllBytes(path, t.EncodeToPNG()); Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp; imp.mipmapEnabled = true; imp.maxTextureSize = size;
            imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.sRGBTexture = true; imp.streamingMipmaps = true;   // required by VRChat
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Texture2D PaletteTex()
        {
            var path = $"{Dir}/Textures/KN_Pet_Palette.png";
            var t = new Texture2D(Palette.Length * 4, 4, TextureFormat.RGBA32, false);
            for (int x = 0; x < t.width; x++) for (int y = 0; y < 4; y++) t.SetPixel(x, y, Palette[x / 4]);
            File.WriteAllBytes(path, t.EncodeToPNG()); Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.filterMode = FilterMode.Point; imp.mipmapEnabled = false; imp.textureCompression = TextureImporterCompression.Uncompressed; imp.wrapMode = TextureWrapMode.Clamp;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Material Mat(string name, string shader, System.Action<Material> set)
        {
            var path = $"{Dir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find(shader); set(m); EditorUtility.SetDirty(m); return m;
        }

        // ------------------------------------------------------------------ build
        public static string Build(GameObject avatar, Transform menuRoot)
        {
            EnsureDir(Dir); EnsureDir(Dir + "/Textures"); EnsureDir(Dir + "/Anim");
            var old = menuRoot.Find(MenuName); if (old != null) Object.DestroyImmediate(old.gameObject);
            string Rel(Transform t) => AnimationUtility.CalculateTransformPath(t, avatar.transform);

            // textures and materials
            // eye: base colour (dark navy iris, darker pupil, two white highlights) + a grey glow map for the lower iris,
            // tinted by the emission colour so the eyes follow the neon colour and gaming mode
            float EyeD(float u, float v) => new Vector2(u - 0.5f, v - 0.5f).magnitude * 2f;
            float Pupil(float u, float v) => Ss(0.4f, 0.32f, new Vector2((u - 0.5f) * 1.2f, v - 0.47f).magnitude * 2f);
            float Hl(float u, float v) => Mathf.Max(Ss(0.3f, 0.25f, new Vector2(u - 0.36f, v - 0.67f).magnitude * 2f),
                                                     Ss(0.13f, 0.09f, new Vector2(u - 0.64f, v - 0.33f).magnitude * 2f));
            // flat cel-style eye like the avatar's: dark green top, green iris with a light crescent at the bottom, dark pupil,
            // dark rim, two crisp highlights (narrow smoothsteps only for anti-aliasing)
            var eye = Tex("pet2_eye", false, false, 256, (u, v) =>
            {
                const float aa = 0.025f;
                float d = new Vector2(u - 0.5f, v - 0.5f).magnitude * 2f;
                var c = new Color(0.17f, 0.52f, 0.27f);
                c = Color.Lerp(c, new Color(0.5f, 0.86f, 0.44f), Ss(0.3f + aa, 0.3f - aa, v) * Ss(0.8f, 0.8f - aa * 2f, d));   // light crescent
                c = Color.Lerp(c, new Color(0.05f, 0.15f, 0.08f), Ss(0.6f - aa, 0.6f + aa, v));                             // dark top
                float pupil = new Vector2((u - 0.5f) / 0.16f, (v - 0.5f) / 0.23f).magnitude;
                c = Color.Lerp(c, new Color(0.02f, 0.06f, 0.035f), Ss(1f + aa * 4f, 1f - aa * 4f, pupil));
                c = Color.Lerp(c, new Color(0.03f, 0.08f, 0.05f), Ss(0.86f - aa, 0.86f + aa, d));                            // rim
                float h1 = new Vector2((u - 0.35f) / 0.12f, (v - 0.68f) / 0.1f).magnitude, h2 = new Vector2(u - 0.64f, v - 0.33f).magnitude / 0.045f;
                c = Color.Lerp(c, Color.white, Mathf.Max(Ss(1f + aa * 5f, 1f - aa * 5f, h1), Ss(1f + aa * 8f, 1f - aa * 8f, h2)));
                c.a = 1f; return c;
            });
            var sigilTex = Tex("pet_sigil", true, false, 1024, (u, v) =>
            {
                float d = new Vector2(u - 0.5f, v - 0.5f).magnitude * 2f;
                float g = Mathf.SmoothStep(0.02f, 0f, Mathf.Abs(d - 0.95f)) + Mathf.SmoothStep(0.015f, 0f, Mathf.Abs(d - 0.8f)) + Mathf.SmoothStep(0.01f, 0f, Mathf.Abs(d - 0.55f));
                return new Color(g, g, g, 1);
            });
            var palette = PaletteTex();

            var neonHdr = DefaultNeon * NeonGain;
            var bodyMat = Mat("KN_Pet_Body", "Hidden/lilToonOutline", m =>
            {
                m.SetColor("_Color", Color.white); m.SetTexture("_MainTex", palette); m.SetFloat("_Cull", 0f);
                // flat cel look like the avatar: no glow or rim on the fur, a crisp two-tone shadow and a dark outline
                m.SetFloat("_UseEmission", 0f); m.SetTexture("_EmissionMap", null); m.SetVector("_EmissionBlink", Vector4.zero);
                m.SetFloat("_UseRim", 0f);
                m.SetFloat("_UseOutline", 1f); m.SetColor("_OutlineColor", new Color(0.09f, 0.09f, 0.11f)); m.SetFloat("_OutlineWidth", 0.05f);
                m.SetFloat("_UseShadow", 1f); m.SetFloat("_ShadowStrength", 0.55f); m.SetColor("_ShadowColor", new Color(0.66f, 0.68f, 0.78f));
                m.SetFloat("_ShadowBorder", 0.5f); m.SetFloat("_ShadowBlur", 0.06f);
                m.SetColor("_Shadow2ndColor", new Color(0.6f, 0.62f, 0.75f, 0f));
            });
            var neonMat = Mat("KN_Pet_Neon", "lilToon", m =>
            {
                m.SetColor("_Color", new Color(0.05f, 0.08f, 0.06f)); m.SetTexture("_MainTex", null); m.SetFloat("_Cull", 2f);
                m.SetFloat("_UseEmission", 1f); m.SetColor("_EmissionColor", neonHdr); m.SetTexture("_EmissionMap", null);
                m.SetVector("_EmissionBlink", Vector4.zero);
                m.SetFloat("_UseRim", 1f); m.SetColor("_RimColor", DefaultNeon * 0.6f);
            });
            var eyeMat = Mat("KN_Pet_Eye", "lilToon", m =>
            {
                m.SetColor("_Color", Color.white); m.SetTexture("_MainTex", eye); m.SetFloat("_Cull", 2f);
                m.SetFloat("_UseEmission", 0f); m.SetTexture("_EmissionMap", null); m.SetVector("_EmissionBlink", Vector4.zero);
                m.SetFloat("_UseRim", 0f); m.SetFloat("_ShadowStrength", 0f);
            });
            var sigilMat = Mat("KN_Pet_Sigil", "Legacy Shaders/Particles/Additive", m => { m.mainTexture = sigilTex; m.SetColor("_TintColor", DefaultNeon * 0.45f); });
            var emberMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/01_Avatars/KemoNeon/Mage/Materials/KN_Mage_Spark_1.mat");

            // hierarchy
            var petRoot = new GameObject(MenuName); petRoot.transform.SetParent(menuRoot, false);
            var target = new GameObject("FollowTarget").transform; target.SetParent(petRoot.transform, false);
            target.localPosition = NormalTarget; target.localRotation = Quaternion.Euler(0, -18f, 0);
            var world = new GameObject("PetWorld"); world.transform.SetParent(petRoot.transform, false);
            var follow = new GameObject("PetFollow").transform; follow.SetParent(world.transform, false);
            follow.position = avatar.transform.TransformPoint(NormalTarget); follow.rotation = avatar.transform.rotation * target.localRotation;
            var petBody = new GameObject("PetBody").transform; petBody.SetParent(follow, false);
            var rigRoot = new GameObject("Rig").transform; rigRoot.SetParent(petBody, false);

            // model
            var rig = new Rig(rigRoot); var pm = new PetMesh();
            BuildModel(rig, pm);
            var mesh = new Mesh { name = "KN_Pet" };
            mesh.indexFormat = pm.v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            // vertices are in rig space; the rig sits at the origin of PetBody while building
            mesh.SetVertices(pm.v); mesh.SetNormals(pm.n); mesh.SetUVs(0, pm.uv0); mesh.SetUVs(1, pm.uv1);
            mesh.boneWeights = pm.w.ToArray();
            mesh.subMeshCount = 3; for (int i = 0; i < 3; i++) mesh.SetTriangles(pm.tris[i], i);
            mesh.bindposes = rig.bones.Select(b => b.worldToLocalMatrix * rigRoot.localToWorldMatrix).ToArray();
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            Save(mesh, $"{Dir}/KN_Pet_Mesh.asset");
            var smrGo = new GameObject("Pet"); smrGo.transform.SetParent(rigRoot, false);
            var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh; smr.bones = rig.bones.ToArray(); smr.rootBone = rig.T("Float");
            smr.sharedMaterials = new[] { bodyMat, neonMat, eyeMat };
            smr.localBounds = new Bounds(V(0, 0.15f, -0.05f), V(0.7f, 0.6f, 0.7f));
            smr.updateWhenOffscreen = false; smr.allowOcclusionWhenDynamic = false;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            smr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
            var anchor = new GameObject("AnchorOverride").transform; anchor.SetParent(petBody, false); anchor.localPosition = V(0, 0.15f, 0);
            smr.probeAnchor = anchor;

            // hide the variants that are not neutral, and the tails of the giant form (bind pose stays full size)
            foreach (var e in EyeVariants) if (e != "EyesNormal") rig.T(e).localScale = Vector3.zero;
            foreach (var mo in MouthVariants) if (mo != "MouthCat") rig.T(mo).localScale = Vector3.zero;
            foreach (var mk in Marks) rig.T(mk).localScale = Vector3.zero;
            for (int k = 0; k < TailCount; k++) if (!NormalTails.Contains(k)) rig.T($"Tail{k}_0").localScale = Vector3.zero;

            // giant-form extras: sigil behind and rising embers
            var sigil = GameObject.CreatePrimitive(PrimitiveType.Quad); sigil.name = "Sigil";
            Object.DestroyImmediate(sigil.GetComponent<Collider>());
            sigil.transform.SetParent(petBody, false); sigil.transform.localPosition = V(0, 0.17f, -0.16f);
            sigil.transform.localRotation = Quaternion.Euler(0, 180f, 0); sigil.transform.localScale = Vector3.one * 0.5f;
            var sr = sigil.GetComponent<MeshRenderer>(); sr.sharedMaterial = sigilMat; sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; sr.receiveShadows = false;
            sigil.SetActive(false);
            var embers = new GameObject("Embers"); embers.transform.SetParent(petBody, false); embers.transform.localPosition = V(0, 0.05f, -0.05f);
            {
                var ps = embers.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main; main.loop = true; main.playOnAwake = true; main.duration = 2f; main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.06f); main.startSize = new ParticleSystem.MinMaxCurve(0.006f, 0.016f);
                main.startColor = DefaultNeon; main.simulationSpace = ParticleSystemSimulationSpace.World; main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.gravityModifier = -0.01f; main.maxParticles = 120;
                var em = ps.emission; em.rateOverTime = 40f;
                var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.16f;
                var col = ps.colorOverLifetime; col.enabled = true;
                var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0f, 1f) });
                col.color = g;
                var r = embers.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = emberMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            }
            embers.SetActive(false);

            // ---------------- final-boss entrance (played when the giant form is called):
            // black fog and ground cracks spread, two shockwaves, a flash as the sigil ignites, a deep rumble,
            // then the boss name and a long thin health bar fade in above it (billboard, readable from any side).
            var bossFx = new GameObject("BossIntro"); bossFx.transform.SetParent(follow, false);
            var ground = V(0, -GiantTarget.y + 0.03f, 0);
            ParticleSystem FxPS(string name, string mat, Vector3 pos, ParticleSystemRenderMode mode)
            {
                var g = new GameObject(name); g.transform.SetParent(bossFx.transform, false); g.transform.localPosition = pos;
                if (mode == ParticleSystemRenderMode.Billboard) g.transform.localRotation = Quaternion.Euler(-90f, 0, 0);   // emit upwards
                var ps = g.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var mn = ps.main; mn.loop = false; mn.playOnAwake = true; mn.startSpeed = 0f; mn.simulationSpace = ParticleSystemSimulationSpace.World;
                mn.scalingMode = ParticleSystemScalingMode.Hierarchy; mn.startColor = DefaultNeon; mn.duration = 3f;
                var sh = ps.shape; sh.enabled = false;
                var em = ps.emission; em.rateOverTime = 0f;
                var r = g.GetComponent<ParticleSystemRenderer>(); r.renderMode = mode; r.maxParticleSize = 10f;
                r.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>($"Assets/01_Avatars/KemoNeon/Mage/Materials/KN_Mage_{mat}.mat");
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                return ps;
            }
            void Burst(ParticleSystem ps, float t, int n) { var em = ps.emission; em.SetBursts(new[] { new ParticleSystem.Burst(t, (short)n) }); }
            void Fade(ParticleSystem ps, float inT, float outT)
            {
                var col = ps.colorOverLifetime; col.enabled = true; var gr = new Gradient();
                gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                           new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, inT), new GradientAlphaKey(1f, outT), new GradientAlphaKey(0f, 1f) });
                col.color = gr;
            }
            void Grow(ParticleSystem ps, float from, float to) { var s = ps.sizeOverLifetime; s.enabled = true; s.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0, from, 1, to)); }
            {
                var fog = FxPS("Fog", "Smoke_DissipateFlipbook_AB", ground + V(0, 0.2f, 0), ParticleSystemRenderMode.Billboard);
                Burst(fog, 0f, 36); { var mn = fog.main; mn.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.4f); mn.startSize = new ParticleSystem.MinMaxCurve(1.4f, 2.6f);
                    mn.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3.2f); mn.startColor = new Color(0.03f, 0.03f, 0.05f, 0.85f); mn.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2f); }
                { var sh = fog.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 80f; sh.radius = 0.6f; }
                { var lv = fog.limitVelocityOverLifetime; lv.enabled = true; lv.drag = 1.6f; lv.limit = 1000f; }
                { var ts = fog.textureSheetAnimation; ts.enabled = true; ts.numTilesX = 4; ts.numTilesY = 4; ts.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0, 1, 1)); }
                Grow(fog, 0.6f, 1.5f); Fade(fog, 0.15f, 0.6f);
                fog.GetComponent<ParticleSystemRenderer>().sortingFudge = 40f;

                var cracks = FxPS("Cracks", "GroundCracks_Radial", ground, ParticleSystemRenderMode.HorizontalBillboard);
                Burst(cracks, 0.9f, 1); { var mn = cracks.main; mn.startLifetime = 3.5f; mn.startSize = 6.5f; mn.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2f); }
                Fade(cracks, 0.05f, 0.6f);
                foreach (var (nm, t, size) in new[] { ("Shock1", 0.95f, 9f), ("Shock2", 1.25f, 14f) })
                {
                    var sh = FxPS(nm, "Ring_Shockwave2", ground + V(0, 0.02f, 0), ParticleSystemRenderMode.HorizontalBillboard);
                    Burst(sh, t, 1); { var mn = sh.main; mn.startLifetime = 0.9f; mn.startSize = size; } Grow(sh, 0.05f, 1f); Fade(sh, 0.02f, 0.4f);
                }
                var flash = FxPS("Flash", "StarImpactFlare", V(0, 1.4f, -0.2f), ParticleSystemRenderMode.Billboard);
                flash.transform.localRotation = Quaternion.identity;
                Burst(flash, 0.95f, 1); { var mn = flash.main; mn.startLifetime = 0.7f; mn.startSize = 7f; mn.startRotation = new ParticleSystem.MinMaxCurve(0, Mathf.PI * 2f); }
                Grow(flash, 0.3f, 1.2f); Fade(flash, 0.05f, 0.3f);
                var sparks = FxPS("Sparks", "Spark_1", ground + V(0, 0.2f, 0), ParticleSystemRenderMode.Stretch);
                Burst(sparks, 0.95f, 140); { var mn = sparks.main; mn.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.4f); mn.startSpeed = new ParticleSystem.MinMaxCurve(4f, 14f);
                    mn.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.14f); mn.gravityModifier = 0.8f; mn.startColor = new ParticleSystem.MinMaxGradient(DefaultNeon, Color.white); }
                { var sh = sparks.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 60f; sh.radius = 0.5f; }
                { var r = sparks.GetComponent<ParticleSystemRenderer>(); r.velocityScale = 0.04f; r.lengthScale = 2f; }
                sparks.transform.localRotation = Quaternion.Euler(-90f, 0, 0);
                // sounds: a dark swell, then the impact
                foreach (var (nm, file, delay) in new[] { ("SfxSwell", "SFX_Vefects_Dark_Portal_Fade_In_01", 0f), ("SfxImpact", "SFX_Vefects_Explosion_Black", 0.9f) })
                {
                    var clip = AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/01_Avatars/KemoNeon/Mage/Sfx/{file}.wav");
                    if (clip == null) continue;
                    var g = new GameObject(nm); g.transform.SetParent(bossFx.transform, false); g.transform.localPosition = V(0, 1.2f, 0);
                    var a = g.AddComponent<AudioSource>(); a.clip = clip; a.playOnAwake = false; a.loop = false; a.volume = 0.9f;
                    a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 2f; a.maxDistance = 30f; a.dopplerLevel = 0f;
                    // played by a delayed child activation: the source itself plays on awake
                    a.playOnAwake = true; g.SetActive(delay <= 0f);
                    AddSpatial(g);
                }
            }
            bossFx.SetActive(false);

            var banner = new GameObject("BossBanner"); banner.transform.SetParent(follow, false); banner.transform.localPosition = V(0, 3.25f, 0);
            Material bannerMat;
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Dir}/Textures/KN_Pet_BossBar.png");
                var imp = (TextureImporter)AssetImporter.GetAtPath($"{Dir}/Textures/KN_Pet_BossBar.png");
                if (imp != null) { imp.alphaIsTransparency = true; imp.wrapMode = TextureWrapMode.Clamp; imp.mipmapEnabled = true; imp.maxTextureSize = 2048; imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.streamingMipmaps = true; imp.SaveAndReimport(); }
                bannerMat = Mat("KN_Pet_BossBanner", "Legacy Shaders/Particles/Alpha Blended", m => { m.mainTexture = tex; m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f)); });
                var ps = banner.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var mn = ps.main; mn.loop = true; mn.playOnAwake = true; mn.duration = 1f; mn.startLifetime = 100000f; mn.startSpeed = 0f; mn.maxParticles = 1;
                mn.startSize3D = true; mn.startSizeX = 2.8f; mn.startSizeY = 2.8f * 288f / 2048f; mn.startSizeZ = 1f; mn.startColor = Color.white;
                mn.simulationSpace = ParticleSystemSimulationSpace.Local; mn.scalingMode = ParticleSystemScalingMode.Hierarchy;
                var em = ps.emission; em.rateOverTime = 0f; em.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
                var sh = ps.shape; sh.enabled = false;
                var r = banner.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = bannerMat; r.renderMode = ParticleSystemRenderMode.Billboard;
                r.maxParticleSize = 10f; r.sortingFudge = -50f;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }
            banner.SetActive(false);

            // physics: tails and ears sway (one PhysBone each), headpat contact
            var tailPb = rig.T("TailRoot").gameObject.AddComponent<VRCPhysBone>();
            tailPb.pull = 0.12f; tailPb.spring = 0.55f; tailPb.stiffness = 0.15f; tailPb.gravity = 0.04f; tailPb.immobile = 0f;
            tailPb.radius = 0.02f; tailPb.limitType = VRC.Dynamics.VRCPhysBoneBase.LimitType.Angle; tailPb.maxAngleX = 60f;
            tailPb.multiChildType = VRC.Dynamics.VRCPhysBoneBase.MultiChildType.Ignore;
            foreach (var ear in new[] { "EarL", "EarR" })
            {
                var earPb = rig.T(ear).gameObject.AddComponent<VRCPhysBone>();
                earPb.pull = 0.35f; earPb.spring = 0.6f; earPb.stiffness = 0.4f; earPb.gravity = 0f;
                earPb.limitType = VRC.Dynamics.VRCPhysBoneBase.LimitType.Angle; earPb.maxAngleX = 25f;
            }
            var pat = new GameObject("PatReceiver"); pat.transform.SetParent(rig.T("Head"), false); pat.transform.localPosition = V(0, 0.06f, 0);
            var rc = pat.AddComponent<VRCContactReceiver>();
            rc.shapeType = VRC.Dynamics.ContactBase.ShapeType.Sphere; rc.radius = 0.11f;
            rc.receiverType = VRC.Dynamics.ContactReceiver.ReceiverType.Constant; rc.parameter = PatParam;
            rc.collisionTags = new List<string> { "Hand", "Finger" }; rc.allowSelf = true; rc.allowOthers = true; rc.localOnly = false;

            // follow constraints
            var worldAsset = WorldAnchor();
            var pc = world.AddComponent<ParentConstraint>();
            pc.AddSource(new ConstraintSource { sourceTransform = worldAsset, weight = 1f });
            pc.translationAtRest = Vector3.zero; pc.rotationAtRest = Vector3.zero;
            pc.SetTranslationOffset(0, Vector3.zero); pc.SetRotationOffset(0, Vector3.zero);
            pc.weight = 1f; pc.locked = true; pc.constraintActive = true;
            var pos = follow.gameObject.AddComponent<PositionConstraint>();
            pos.AddSource(new ConstraintSource { sourceTransform = target, weight = NormalFollow });
            pos.AddSource(new ConstraintSource { sourceTransform = follow, weight = 1f });
            pos.translationOffset = Vector3.zero; pos.weight = 1f; pos.locked = true; pos.constraintActive = true;
            var rot = follow.gameObject.AddComponent<RotationConstraint>();
            rot.AddSource(new ConstraintSource { sourceTransform = target, weight = NormalFollow * 2f });
            rot.AddSource(new ConstraintSource { sourceTransform = follow, weight = 1f });
            rot.rotationOffset = Vector3.zero; rot.weight = 1f; rot.locked = true; rot.constraintActive = true;
            world.SetActive(false);   // the animator switches it on

            // ---------------- animator
            var ctrlPath = $"{Dir}/KN_Pet_FX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null) AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.RemoveLayer(0);
            ctrl.AddParameter(PetParam, AnimatorControllerParameterType.Int);
            ctrl.AddParameter(PatParam, AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("KN_Expression", AnimatorControllerParameterType.Int);
            ctrl.AddParameter(KemoNeonMageSetup.SpellParam, AnimatorControllerParameterType.Int);

            string pWorld = Rel(world.transform), pFollow = Rel(follow), pTarget = Rel(target), pBody = Rel(petBody), pSigil = Rel(sigil.transform), pEmbers = Rel(embers.transform);
            AnimationCurve K(float val) => AnimationCurve.Constant(0, 1f / 60f, val);
            void Vec(AnimationClip c, string p, string prop, Vector3 val) { c.SetCurve(p, typeof(Transform), prop + ".x", K(val.x)); c.SetCurve(p, typeof(Transform), prop + ".y", K(val.y)); c.SetCurve(p, typeof(Transform), prop + ".z", K(val.z)); }
            // a switch at time t (infinite tangents = stepped, so the object really stays off until then)
            AnimationCurve Step(float t, float v0, float v1) => new AnimationCurve(new Keyframe(0, v0, 0, float.PositiveInfinity), new Keyframe(t, v1, float.PositiveInfinity, 0));
            // a colour property needs all four channels written, otherwise Unity writes black into the missing ones
            void Tint(AnimationClip c, string p, AnimationCurve a)
            {
                foreach (var ch in new[] { "r", "g", "b" }) c.SetCurve(p, typeof(ParticleSystemRenderer), "material._TintColor." + ch, K(0.5f));
                c.SetCurve(p, typeof(ParticleSystemRenderer), "material._TintColor.a", a);
            }
            string pIntro = Rel(bossFx.transform), pBanner = Rel(banner.transform), pImpact = Rel(bossFx.transform.Find("SfxImpact"));
            // every clip of the form layer writes the same properties (write defaults off)
            AnimationClip Form(string name, bool on, float scale, Vector3 tgt, float followW, bool giant, bool hud = false)
            {
                var c = new AnimationClip { name = "KN_Pet_" + name };
                c.SetCurve(pWorld, typeof(GameObject), "m_IsActive", K(on ? 1 : 0));
                if (on)
                {
                    Vec(c, pBody, "m_LocalScale", Vector3.one * scale);
                    Vec(c, pTarget, "m_LocalPosition", tgt);
                    c.SetCurve(pFollow, typeof(PositionConstraint), "m_Sources.Array.data[0].weight", K(followW));
                    c.SetCurve(pFollow, typeof(RotationConstraint), "m_Sources.Array.data[0].weight", K(Mathf.Min(1f, followW * 2f)));
                    c.SetCurve(pSigil, typeof(GameObject), "m_IsActive", K(giant ? 1 : 0));
                    Vec(c, pSigil, "m_LocalScale", Vector3.one * 0.5f);
                    c.SetCurve(pEmbers, typeof(GameObject), "m_IsActive", K(giant ? 1 : 0));
                    c.SetCurve(pIntro, typeof(GameObject), "m_IsActive", K(0));
                    if (pImpact != null) c.SetCurve(pImpact, typeof(GameObject), "m_IsActive", K(0));
                    c.SetCurve(pBanner, typeof(GameObject), "m_IsActive", K(hud ? 1 : 0));
                    Tint(c, pBanner, hud ? new AnimationCurve(new Keyframe(0, 0.5f), new Keyframe(HudLen - 1.5f, 0.5f), new Keyframe(HudLen, 0f)) : K(0f));
                    for (int k = 0; k < TailCount; k++)
                        Vec(c, Rel(rig.T($"Tail{k}_0")), "m_LocalScale", Vector3.one * ((giant || NormalTails.Contains(k)) ? 1f : 0f));
                }
                return Save(c, $"{Dir}/Anim/{c.name}.anim");
            }
            var cOff = Form("Off", false, 1f, NormalTarget, NormalFollow, false);
            var cSnap = Form("Snap", true, 0.2f, NormalTarget, 1f, false);           // appears right at the shoulder, popping in
            var cNormal = Form("Normal", true, 1f, NormalTarget, NormalFollow, false);
            var cGiant = Form("Giant", true, GiantScale, GiantTarget, GiantFollow, true);
            var cHud = Form("BossHud", true, GiantScale, GiantTarget, GiantFollow, true, true);
            { var st = AnimationUtility.GetAnimationClipSettings(cHud); st.stopTime = HudLen; AnimationUtility.SetAnimationClipSettings(cHud, st); }
            // the entrance: crouch and charge, burst up to full size with an overshoot, tails unfurl one by one,
            // the sigil ignites with the shockwave, the name and bar fade in
            var cIntro = Form("BossIntro", true, GiantScale, GiantTarget, GiantFollow, true);
            {
                var c = cIntro;
                var sc = new AnimationCurve(new Keyframe(0, 1f), new Keyframe(0.55f, 0.72f), new Keyframe(0.95f, 2.2f), new Keyframe(1.3f, GiantScale * 1.12f), new Keyframe(1.7f, GiantScale * 0.97f), new Keyframe(2.1f, GiantScale), new Keyframe(IntroLen, GiantScale));
                foreach (var ax in new[] { "x", "y", "z" }) c.SetCurve(pBody, typeof(Transform), "m_LocalScale." + ax, sc);
                var sg = new AnimationCurve(new Keyframe(0, 0f), new Keyframe(0.95f, 0f), new Keyframe(1.2f, 0.65f), new Keyframe(1.6f, 0.5f), new Keyframe(IntroLen, 0.5f));
                foreach (var ax in new[] { "x", "y", "z" }) c.SetCurve(pSigil, typeof(Transform), "m_LocalScale." + ax, sg);
                c.SetCurve(pEmbers, typeof(GameObject), "m_IsActive", Step(0.95f, 0, 1));
                c.SetCurve(pIntro, typeof(GameObject), "m_IsActive", K(1));
                if (pImpact != null) c.SetCurve(pImpact, typeof(GameObject), "m_IsActive", Step(0.9f, 0, 1));
                c.SetCurve(pBanner, typeof(GameObject), "m_IsActive", Step(2.0f, 0, 1));
                Tint(c, pBanner, new AnimationCurve(new Keyframe(0, 0f), new Keyframe(2.0f, 0f), new Keyframe(3.2f, 0.5f), new Keyframe(IntroLen, 0.5f)));
                for (int k = 0; k < TailCount; k++)
                {
                    if (NormalTails.Contains(k)) continue;
                    int order = new[] { 3, 5, 1, 7, 0, 8 }.ToList().IndexOf(k); float t0 = 1.0f + order * 0.12f;
                    var tc = new AnimationCurve(new Keyframe(0, 0), new Keyframe(t0, 0), new Keyframe(t0 + 0.25f, 1.15f), new Keyframe(t0 + 0.4f, 1f), new Keyframe(IntroLen, 1f));
                    foreach (var ax in new[] { "x", "y", "z" }) c.SetCurve(Rel(rig.T($"Tail{k}_0")), typeof(Transform), "m_LocalScale." + ax, tc);
                }
                var st = AnimationUtility.GetAnimationClipSettings(c); st.stopTime = IntroLen; AnimationUtility.SetAnimationClipSettings(c, st);
                EditorUtility.SetDirty(c);
            }

            AnimatorStateMachine Layer(string name)
            {
                var l = new AnimatorControllerLayer { name = name, defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = name } };
                AssetDatabase.AddObjectToAsset(l.stateMachine, ctrl); ctrl.AddLayer(l); return l.stateMachine;
            }
            AnimatorState St(AnimatorStateMachine sm, string name, Motion mo, Vector3 p) { var s = sm.AddState(name, p); s.motion = mo; s.writeDefaultValues = false; return s; }
            AnimatorStateTransition Tr(AnimatorState a, AnimatorState b, float dur, bool exit = false, float exitTime = 1f)
            { var t = a.AddTransition(b); t.hasExitTime = exit; t.exitTime = exitTime; t.hasFixedDuration = true; t.duration = dur; return t; }

            // form layer
            {
                var sm = Layer("KN Pet Form");
                var off = St(sm, "Off", cOff, V(300, 0, 0)); sm.defaultState = off;
                var snap = St(sm, "Snap", cSnap, V(300, 100, 0));
                var normal = St(sm, "Normal", cNormal, V(600, 60, 0));
                var intro = St(sm, "BossIntro", cIntro, V(900, 160, 0));
                var hud = St(sm, "BossHud", cHud, V(900, 260, 0));
                var giant = St(sm, "Giant", cGiant, V(600, 260, 0));
                Tr(off, snap, 0f).AddCondition(AnimatorConditionMode.Greater, 0, PetParam);
                var s1 = Tr(snap, normal, 0.35f, true, 0.1f); s1.AddCondition(AnimatorConditionMode.Equals, 1, PetParam);
                var s2 = Tr(snap, intro, 0f, true, 0.1f); s2.AddCondition(AnimatorConditionMode.Equals, 2, PetParam);
                Tr(normal, intro, 0f).AddCondition(AnimatorConditionMode.Equals, 2, PetParam);
                Tr(intro, hud, 0f, true, 1f);
                Tr(hud, giant, 0f, true, 1f);
                foreach (var s in new[] { intro, hud, giant }) Tr(s, normal, 0.8f).AddCondition(AnimatorConditionMode.Equals, 1, PetParam);
                foreach (var s in new[] { snap, normal, intro, hud, giant }) Tr(s, off, 0f).AddCondition(AnimatorConditionMode.Less, 1, PetParam);
            }

            // idle layer: bobbing, crown spin, sigil spin, blinking
            {
                var c = new AnimationClip { name = "KN_Pet_Idle" };
                const float L = 4f;
                var bob = new AnimationCurve(); for (int i = 0; i <= 8; i++) bob.AddKey(L * i / 8f, 0.012f * Mathf.Sin(2f * Mathf.PI * 2f * i / 8f));
                c.SetCurve(Rel(rig.T("Float")), typeof(Transform), "m_LocalPosition.y", bob);
                c.SetCurve(Rel(rig.T("Float")), typeof(Transform), "m_LocalPosition.x", K(0)); c.SetCurve(Rel(rig.T("Float")), typeof(Transform), "m_LocalPosition.z", K(0));
                var hp = Rel(rig.T("HaloSpin"));
                c.SetCurve(hp, typeof(Transform), "localEulerAnglesRaw.x", K(0)); c.SetCurve(hp, typeof(Transform), "localEulerAnglesRaw.z", K(0));
                c.SetCurve(hp, typeof(Transform), "localEulerAnglesRaw.y", AnimationCurve.Linear(0, 0, L, 120f));   // the crown repeats every 120 degrees: seamless loop
                var op = Rel(rig.T("Orbit"));   // three crystals: 120 degrees per loop is seamless
                c.SetCurve(op, typeof(Transform), "localEulerAnglesRaw.x", K(0)); c.SetCurve(op, typeof(Transform), "localEulerAnglesRaw.z", K(0));
                c.SetCurve(op, typeof(Transform), "localEulerAnglesRaw.y", AnimationCurve.Linear(0, 0, L, -120f));
                c.SetCurve(pSigil, typeof(Transform), "localEulerAnglesRaw.x", K(0)); c.SetCurve(pSigil, typeof(Transform), "localEulerAnglesRaw.y", K(180f));
                c.SetCurve(pSigil, typeof(Transform), "localEulerAnglesRaw.z", AnimationCurve.Linear(0, 0, L, -40f));
                var blink = new AnimationCurve(new Keyframe(0, 1), new Keyframe(2.9f, 1), new Keyframe(3.0f, 0.1f), new Keyframe(3.1f, 1), new Keyframe(L, 1));
                c.SetCurve(Rel(rig.T("Blink")), typeof(Transform), "m_LocalScale.y", blink);
                c.SetCurve(Rel(rig.T("Blink")), typeof(Transform), "m_LocalScale.x", K(1)); c.SetCurve(Rel(rig.T("Blink")), typeof(Transform), "m_LocalScale.z", K(1));
                var st = AnimationUtility.GetAnimationClipSettings(c); st.loopTime = true; AnimationUtility.SetAnimationClipSettings(c, st);
                Save(c, $"{Dir}/Anim/{c.name}.anim");
                var sm = Layer("KN Pet Idle"); sm.defaultState = St(sm, "Idle", c, V(300, 0, 0));
            }

            // face layer: mood from the avatar expression, battle face while casting, joy when patted
            {
                var clips = new Dictionary<Mood, AnimationClip>();
                foreach (Mood mood in System.Enum.GetValues(typeof(Mood)))
                {
                    var f = Face(mood);
                    var c = new AnimationClip { name = "KN_Pet_Face_" + mood };
                    foreach (var e in EyeVariants) Vec(c, Rel(rig.T(e)), "m_LocalScale", Vector3.one * (e == f.eyes ? f.eyeScale : 0f));
                    foreach (var mo in MouthVariants) Vec(c, Rel(rig.T(mo)), "m_LocalScale", Vector3.one * (mo == f.mouth ? 1f : 0f));
                    foreach (var mk in Marks) Vec(c, Rel(rig.T(mk)), "m_LocalScale", Vector3.one * (mk == f.mark ? 1f : 0f));
                    clips[mood] = Save(c, $"{Dir}/Anim/{c.name}.anim");
                }
                var sm = Layer("KN Pet Face");
                var states = new Dictionary<Mood, AnimatorState>(); int row = 0;
                foreach (var kv in clips) states[kv.Key] = St(sm, kv.Key.ToString(), kv.Value, V(600, 60 * row++, 0));
                sm.defaultState = states[Mood.Neutral];
                // mutually exclusive conditions: pat > battle > expression mood
                AnimatorStateTransition Any(Mood mood)
                {
                    var t = sm.AddAnyStateTransition(states[mood]); t.hasExitTime = false; t.hasFixedDuration = true; t.duration = 0.08f; t.canTransitionToSelf = false; return t;
                }
                Any(Mood.Joy).AddCondition(AnimatorConditionMode.If, 0, PatParam);
                var bt = Any(Mood.Battle); bt.AddCondition(AnimatorConditionMode.IfNot, 0, PatParam); bt.AddCondition(AnimatorConditionMode.Greater, 0, KemoNeonMageSetup.SpellParam);
                var moods = KemoNeonMenuSetup.PetMoods();
                foreach (var g in moods.GroupBy(x => x.mood))
                    foreach (var (index, _) in g)
                    {
                        var t = Any(g.Key);
                        t.AddCondition(AnimatorConditionMode.IfNot, 0, PatParam);
                        t.AddCondition(AnimatorConditionMode.Less, 1, KemoNeonMageSetup.SpellParam);
                        t.AddCondition(AnimatorConditionMode.Equals, index, "KN_Expression");
                    }
                {
                    var t = Any(Mood.Neutral);   // 通常 (index 0)
                    t.AddCondition(AnimatorConditionMode.IfNot, 0, PatParam);
                    t.AddCondition(AnimatorConditionMode.Less, 1, KemoNeonMageSetup.SpellParam);
                    t.AddCondition(AnimatorConditionMode.Equals, 0, "KN_Expression");
                }
                // pat ends while the expression stays the same: leave Joy for the current mood
                var back = states[Mood.Joy].AddTransition(states[Mood.Neutral]); back.hasExitTime = false; back.duration = 0.1f;
                back.AddCondition(AnimatorConditionMode.IfNot, 0, PatParam); back.AddCondition(AnimatorConditionMode.Less, 1, KemoNeonMageSetup.SpellParam);
                foreach (var (index, mood) in moods.Where(x => x.mood == Mood.Joy)) back.AddCondition(AnimatorConditionMode.NotEqual, index, "KN_Expression");
                var back2 = states[Mood.Battle].AddTransition(states[Mood.Neutral]); back2.hasExitTime = false; back2.duration = 0.1f;
                back2.AddCondition(AnimatorConditionMode.Less, 1, KemoNeonMageSetup.SpellParam);
            }
            EditorUtility.SetDirty(ctrl);

            // ---------------- MA wiring and menu
            var merge = petRoot.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = ctrl; merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute; merge.matchAvatarWriteDefaults = true;
            var prm = petRoot.AddComponent<ModularAvatarParameters>();
            prm.parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = PetParam, syncType = ParameterSyncType.Int, defaultValue = 0, saved = true },
                new ParameterConfig { nameOrPrefix = PatParam, syncType = ParameterSyncType.Bool, defaultValue = 0, saved = false },
            };
            var icons = RenderIcons(petRoot, rig, smr);
            var mi = petRoot.AddComponent<ModularAvatarMenuItem>();
            mi.Control = new VRCExpressionsMenu.Control { name = MenuName, type = VRCExpressionsMenu.Control.ControlType.SubMenu, icon = icons[0] };
            mi.MenuSource = SubmenuSource.Children; mi.label = MenuName;
            foreach (var (label, value, icon) in new[] { ("使い魔 召喚", 1, icons[0]), ("ラスボス形態", 2, icons[1]) })
            {
                var g = new GameObject(label); g.transform.SetParent(petRoot.transform, false);
                g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
                { name = label, type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = PetParam }, value = value, icon = icon };
            }

            AssetDatabase.SaveAssets();
            return $"pet: verts={pm.v.Count} tris={pm.tris.Sum(t => t.Count) / 3} bones={rig.bones.Count} ";
        }

        static System.Type spatialType;
        /// <summary>VRC Spatial Audio Source (looked up by name, like the mage sounds), 30 m falloff.</summary>
        static void AddSpatial(GameObject o)
        {
            if (spatialType == null)
                foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    System.Type[] ts; try { ts = asm.GetTypes(); } catch { continue; }
                    spatialType = ts.FirstOrDefault(x => x.Name == "VRCSpatialAudioSource" && typeof(Component).IsAssignableFrom(x));
                    if (spatialType != null) break;
                }
            if (spatialType == null) return;
            var c = o.AddComponent(spatialType);
            void Set(string f, object v) { var fi = spatialType.GetField(f); if (fi != null && fi.FieldType == v.GetType()) fi.SetValue(c, v); }
            Set("Gain", 6f); Set("Near", 0f); Set("Far", 30f); Set("VolumetricRadius", 0f); Set("EnableSpatialization", true); Set("UseAudioSourceVolumeCurve", false);
        }

        /// <summary>An empty prefab at the origin: constraining to an asset transform pins PetWorld to world space.</summary>
        static Transform WorldAnchor()
        {
            var path = $"{Dir}/KN_PetWorld.prefab";
            var p = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (p == null) { var g = new GameObject("KN_PetWorld"); p = PrefabUtility.SaveAsPrefabAsset(g, path); Object.DestroyImmediate(g); }
            return p.transform;
        }

        // ------------------------------------------------------------------ icons and preview renders
        static Texture2D[] RenderIcons(GameObject petRoot, Rig rig, SkinnedMeshRenderer smr)
        {
            var a = RenderPet(petRoot, $"{Dir}/Textures/KN_Pet_Icon_Normal.png", 256, false, Mood.Joy, V(0.55f, 0.35f, 1f), true);
            var b = RenderPet(petRoot, $"{Dir}/Textures/KN_Pet_Icon_Boss.png", 256, true, Mood.Battle, V(0.55f, 0.3f, 1f), true);
            return new[] { a, b };
        }

        /// <summary>Renders a copy of the pet (form + mood) with a temporary camera. Returns the imported texture when asIcon.</summary>
        public static Texture2D RenderPet(GameObject petRoot, string outPath, int size, bool giant, Mood mood, Vector3 viewDir, bool asIcon)
        {
            var src = petRoot.transform.Find("PetWorld/PetFollow/PetBody");
            var copy = Object.Instantiate(src.gameObject); copy.hideFlags = HideFlags.HideAndDontSave;
            copy.transform.position = new Vector3(0, -400, 0); copy.transform.rotation = Quaternion.identity; copy.transform.localScale = Vector3.one;
            var r = copy.transform.Find("Rig");
            foreach (var e in EyeVariants) r.Find(PathOf(r, e)).localScale = Vector3.zero;
            foreach (var mo in MouthVariants) r.Find(PathOf(r, mo)).localScale = Vector3.zero;
            foreach (var mk in Marks) r.Find(PathOf(r, mk)).localScale = Vector3.zero;
            var f = Face(mood);
            r.Find(PathOf(r, f.eyes)).localScale = Vector3.one * f.eyeScale;
            r.Find(PathOf(r, f.mouth)).localScale = Vector3.one;
            if (f.mark != null) r.Find(PathOf(r, f.mark)).localScale = Vector3.one;
            for (int k = 0; k < TailCount; k++) r.Find(PathOf(r, $"Tail{k}_0")).localScale = Vector3.one * ((giant || NormalTails.Contains(k)) ? 1f : 0f);
            var sig = copy.transform.Find("Sigil"); sig.gameObject.SetActive(giant);
            copy.transform.Find("Embers").gameObject.SetActive(false);

            var center = copy.transform.position + new Vector3(0, giant ? 0.17f : 0.16f, giant ? -0.04f : 0f);
            var camGo = new GameObject("tmpcam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>(); cam.enabled = false; cam.fieldOfView = 30f; cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = asIcon ? new Color(0.03f, 0.03f, 0.06f, 0f) : new Color(0.07f, 0.08f, 0.12f); cam.nearClipPlane = 0.01f; cam.farClipPlane = 20f;
            float dist = giant ? 1.75f : 1.45f;
            cam.transform.position = center + viewDir.normalized * dist; cam.transform.LookAt(center);
            var lgo = new GameObject("tmplight") { hideFlags = HideFlags.HideAndDontSave };
            var l = lgo.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.0f; lgo.transform.rotation = Quaternion.Euler(30, 200, 0);
            var amb = RenderSettings.ambientLight; var ambMode = RenderSettings.ambientMode;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32); rt.antiAliasing = 4; cam.targetTexture = rt;
            // only the temporary light: a second (scene) light is drawn by lilToon's ForwardAdd pass with Max blending,
            // which paints the lit fur over the neon tips
            var sceneLights = Object.FindObjectsOfType<Light>().Where(x => x != l && x.enabled).ToList();
            foreach (var x in sceneLights) x.enabled = false;
            try { cam.Render(); }
            finally { foreach (var x in sceneLights) x.enabled = true; }
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false); tex.ReadPixels(new Rect(0, 0, size, size), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            RenderSettings.ambientLight = amb; RenderSettings.ambientMode = ambMode;
            if (asIcon)
            {
                // round dark badge like the other menu icons
                var px = tex.GetPixels();
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                {
                    float d = new Vector2((x + 0.5f) / size - 0.5f, (y + 0.5f) / size - 0.5f).magnitude * 2f;
                    var c = px[y * size + x]; c.a = Mathf.Clamp01((0.98f - d) * size * 0.5f); px[y * size + x] = c;
                }
                tex.SetPixels(px); tex.Apply();
            }
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex); cam.targetTexture = null; rt.Release();
            Object.DestroyImmediate(camGo); Object.DestroyImmediate(lgo); Object.DestroyImmediate(copy);
            if (!asIcon) return null;
            AssetDatabase.ImportAsset(outPath);
            var imp = (TextureImporter)AssetImporter.GetAtPath(outPath);
            imp.alphaIsTransparency = true; imp.mipmapEnabled = false; imp.maxTextureSize = 256; imp.textureCompression = TextureImporterCompression.Compressed;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(outPath);
        }

        static string PathOf(Transform root, string name)
        {
            var t = root.GetComponentsInChildren<Transform>(true).First(x => x.name == name);
            return AnimationUtility.CalculateTransformPath(t, root);
        }

        /// <summary>Rebuilds only the pet inside the avatar prefab (the full rebuild also does this).</summary>
        [MenuItem("Tools/KemoNeon/Rebuild Pet Only")]
        public static void RebuildPetOnly()
        {
            var path = AssetDatabase.GUIDToAssetPath("a4ee0b3e32d9c7b4ea441974e58338d9");
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var menu = root.transform.Find("KemoNeon_Menu");
                var result = Build(root, menu);
                // keep it before the light / invisible menu like the full rebuild does
                var pet = menu.Find(MenuName); var lights = menu.Find("ライト");
                if (lights != null) pet.SetSiblingIndex(lights.GetSiblingIndex());
                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log("[KemoNeon] " + result);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>Preview sheet for checking the design (needs the avatar prefab rebuilt with the pet).</summary>
        public static string Preview(string outDir)
        {
            var path = AssetDatabase.GUIDToAssetPath("a4ee0b3e32d9c7b4ea441974e58338d9");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var petRoot = prefab.transform.Find(Root);
            if (petRoot == null) return "no pet in the prefab";
            Directory.CreateDirectory(outDir);
            var list = new List<string>();
            foreach (var (name, giant, mood, dir) in new[]
            {
                ("normal_front", false, Mood.Neutral, V(0.25f, 0.15f, 1f)), ("normal_side", false, Mood.Neutral, V(1f, 0.2f, 0.3f)), ("normal_back", false, Mood.Neutral, V(-0.4f, 0.4f, -1f)),
                ("joy", false, Mood.Joy, V(0.2f, 0.1f, 1f)), ("anger", false, Mood.Anger, V(0.2f, 0.1f, 1f)), ("sorrow", false, Mood.Sorrow, V(0.2f, 0.1f, 1f)),
                ("fun", false, Mood.Fun, V(0.2f, 0.1f, 1f)), ("surprise", false, Mood.Surprise, V(0.2f, 0.1f, 1f)), ("sleep", false, Mood.Sleep, V(0.2f, 0.1f, 1f)),
                ("boss_front", true, Mood.Battle, V(0.35f, 0.1f, 1f)), ("boss_back", true, Mood.Battle, V(-0.6f, 0.3f, -1f)),
            })
            {
                var p = Path.Combine(outDir, "pet_" + name + ".png");
                RenderPet(petRoot.gameObject, p, 512, giant, mood, dir, false); list.Add(p);
            }
            return string.Join("\n", list);
        }
    }
}
