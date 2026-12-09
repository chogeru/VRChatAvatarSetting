using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Constraint.Components;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Hand weapons for the mage motions (menu 魔法使い/武器): a neon staff or a neon-edged blade in the right hand.
    /// Shown only while the mage or floating motion is selected (KN_Loco > 0). The meshes are generated here (original designs),
    /// the neon parts and the swing trails follow the neon line colour.
    /// </summary>
    public static class KemoNeonWeapons
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/Weapons";
        const string TrailTex = "Assets/01_Avatars/KemoNeon/Mage/Textures/Trail_TaperedSoft.png";
        const string GlowTex = "Assets/01_Avatars/KemoNeon/Mage/Textures/KN_Glow.png";
        public const string Root = "KemoNeon_Menu/魔法使い/Weapons";
        public const string WeaponParam = "KN_Weapon";
        static readonly Color DefaultNeon = Color.HSVToRGB(0.333f, 0.7f, 1f);
        const float StaffDrop = 0.36f;   // staff mesh moved down so the hand holds it in the upper middle

        public static readonly (string path, System.Type type, string prop, float gain)[] ColorTargets =
        {
            (Root + "/Staff/Neon", typeof(MeshRenderer), "material._Color", 1f),
            (Root + "/Staff/Glow", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/Staff/Trail0", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/Blade/Neon", typeof(MeshRenderer), "material._Color", 1f),
            (Root + "/Blade/Trail0", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/Blade/Trail1", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
        };

        // ------------------------------------------------------------------ mesh building
        class MB
        {
            public readonly List<Vector3> v = new List<Vector3>(); public readonly List<Vector3> n = new List<Vector3>(); public readonly List<int> t = new List<int>();
            void Tri(int a, int b, int c) { t.Add(a); t.Add(b); t.Add(c); }
            /// <summary>Tube along Y from y0 (radius r0) to y1 (radius r1), optional caps.</summary>
            public void Cyl(float y0, float y1, float r0, float r1, int seg = 16, bool caps = true, float x = 0f, float z = 0f)
            {
                int b = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = 2f * Mathf.PI * i / seg; var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var nn = (d + Vector3.up * (r0 - r1) / Mathf.Max(0.001f, y1 - y0)).normalized;
                    v.Add(new Vector3(x, y0, z) + d * r0); n.Add(nn); v.Add(new Vector3(x, y1, z) + d * r1); n.Add(nn);
                }
                for (int i = 0; i < seg; i++) { int k = b + i * 2; Tri(k, k + 1, k + 3); Tri(k, k + 3, k + 2); }
                if (!caps) return;
                foreach (var (y, r, up) in new[] { (y0, r0, false), (y1, r1, true) })
                {
                    if (r <= 0f) continue;
                    int c = v.Count; v.Add(new Vector3(x, y, z)); n.Add(up ? Vector3.up : Vector3.down);
                    for (int i = 0; i <= seg; i++) { float a = 2f * Mathf.PI * i / seg; v.Add(new Vector3(x + Mathf.Cos(a) * r, y, z + Mathf.Sin(a) * r)); n.Add(up ? Vector3.up : Vector3.down); }
                    for (int i = 0; i < seg; i++) { if (up) Tri(c, c + i + 2, c + i + 1); else Tri(c, c + i + 1, c + i + 2); }
                }
            }
            /// <summary>Ring in the XY plane (vertical) around center.</summary>
            public void Torus(Vector3 center, float R, float r, int seg = 40, int side = 10, float arc = 1f)
            {
                int b = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = 2f * Mathf.PI * arc * i / seg; var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    for (int j = 0; j <= side; j++)
                    {
                        float q = 2f * Mathf.PI * j / side; var nn = d * Mathf.Cos(q) + Vector3.forward * Mathf.Sin(q);
                        v.Add(center + d * R + nn * r); n.Add(nn);
                    }
                }
                for (int i = 0; i < seg; i++) for (int j = 0; j < side; j++)
                { int k = b + i * (side + 1) + j; Tri(k, k + side + 1, k + 1); Tri(k + 1, k + side + 1, k + side + 2); }
            }
            /// <summary>Flat-shaded polygon from a list of points (convex fan) with a given normal.</summary>
            public void Face(Vector3 nn, params Vector3[] p)
            {
                int b = v.Count; foreach (var x in p) { v.Add(x); n.Add(nn); }
                for (int i = 1; i < p.Length - 1; i++) Tri(b, b + i, b + i + 1);
            }
            /// <summary>Elongated octahedron (crystal).</summary>
            public void Crystal(Vector3 c, float w, float hUp, float hDown)
            {
                var top = c + Vector3.up * hUp; var bot = c + Vector3.down * hDown;
                var ring = new[] { new Vector3(w, 0, 0), new Vector3(0, 0, w), new Vector3(-w, 0, 0), new Vector3(0, 0, -w) }.Select(x => c + x).ToArray();
                for (int i = 0; i < 4; i++)
                {
                    var a = ring[i]; var b2 = ring[(i + 1) % 4];
                    Face(Vector3.Cross(b2 - a, top - a).normalized * -1f, a, top, b2);
                    Face(Vector3.Cross(bot - a, b2 - a).normalized * -1f, a, b2, bot);
                }
            }
            public void Shift(Vector3 d) { for (int i = 0; i < v.Count; i++) v[i] += d; }
            public Mesh Build(string name)
            {
                var m = new Mesh { name = name }; m.SetVertices(v); m.SetNormals(n); m.SetTriangles(t, 0); m.RecalculateBounds();
                // facing check: flip any triangle whose winding disagrees with its vertex normals
                var tris = m.triangles; var vs = m.vertices; var ns = m.normals;
                for (int i = 0; i < tris.Length; i += 3)
                {
                    var fn = Vector3.Cross(vs[tris[i + 1]] - vs[tris[i]], vs[tris[i + 2]] - vs[tris[i]]);
                    if (Vector3.Dot(fn, ns[tris[i]] + ns[tris[i + 1]] + ns[tris[i + 2]]) < 0f) { var x = tris[i + 1]; tris[i + 1] = tris[i + 2]; tris[i + 2] = x; }
                }
                m.triangles = tris; m.RecalculateTangents();
                return m;
            }
        }

        /// <summary>Blade: slightly curved, spine along -Z, edge along +Z, from y0 to the point at y1. Returns (steel, edge line).</summary>
        static void Blade(MB steel, MB neon, float y0, float y1, float width, float thick, float curve)
        {
            const int N = 24;
            Vector3 Spine(float u) => new Vector3(0f, Mathf.Lerp(y0, y1, u), -curve * u * u);
            float W(float u) => u < 0.88f ? width * (1f - 0.18f * u) : width * (1f - 0.18f * 0.88f) * (1f - (u - 0.88f) / 0.12f);
            for (int i = 0; i < N; i++)
            {
                float a = (float)i / N, b = (float)(i + 1) / N;
                // cross section: spine back (z-), two flats, edge (z+)
                Vector3[] Sec(float u)
                {
                    var s = Spine(u); float w = Mathf.Max(0.0005f, W(u)); float th = thick * (u < 0.9f ? 1f : (1f - (u - 0.9f) / 0.1f) * 0.9f + 0.1f);
                    return new[] { s + new Vector3(0, 0, -w * 0.5f), s + new Vector3(th * 0.5f, 0, -w * 0.2f), s + new Vector3(0, 0, w * 0.5f), s + new Vector3(-th * 0.5f, 0, -w * 0.2f) };
                }
                var A = Sec(a); var B = Sec(b);
                for (int k = 0; k < 4; k++)
                {
                    int k2 = (k + 1) % 4;
                    var nn = Vector3.Cross(B[k] - A[k], A[k2] - A[k]).normalized;
                    steel.Face(nn, A[k], B[k], B[k2], A[k2]);
                }
                // neon edge line: a thin strip just inside the cutting edge, on both flats
                foreach (var side in new[] { 1f, -1f })
                {
                    Vector3 E(float u, float f) { var s = Spine(u); float w = Mathf.Max(0.0005f, W(u)); float th = thick * 0.5f * side * 1.15f; return s + new Vector3(th * (1f - f) * 0.6f, 0, w * (0.5f - 0.22f * f)); }
                    if (b > 0.985f) continue;
                    var nn2 = new Vector3(side, 0, 0);
                    neon.Face(nn2, E(a, 0.15f), E(b, 0.15f), E(b, 0.55f), E(a, 0.55f));
                }
            }
        }

        static T Save<T>(T obj, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null) { EditorUtility.CopySerialized(obj, existing); EditorUtility.SetDirty(existing); return existing; }
            AssetDatabase.CreateAsset(obj, path); return obj;
        }

        static Material Mat(string name, string shader, System.Action<Material> set)
        {
            var path = $"{Dir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find(shader); set(m); EditorUtility.SetDirty(m); return m;
        }

        static GameObject Part(Transform parent, string name, Mesh mesh, Material mat)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false);
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes;
            return g;
        }

        static ParticleSystem Fx(Transform parent, string name, Vector3 pos, Material mat)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false); g.transform.localPosition = pos;
            var ps = g.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main; m.playOnAwake = true; m.loop = true; m.duration = 1f; m.startSpeed = 0f; m.startColor = DefaultNeon; m.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var sh = ps.shape; sh.enabled = false;
            var r = g.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return ps;
        }

        /// <summary>Swing trail: an invisible point emitted per distance, joined into a ribbon that fades within a fraction of a second.</summary>
        static void Trail(Transform parent, string name, Vector3 pos, float width, Material trailMat, Material glowMat)
        {
            var ps = Fx(parent, name, pos, glowMat);
            var m = ps.main; m.simulationSpace = ParticleSystemSimulationSpace.World; m.startLifetime = 0.22f; m.startSize = 0f; m.maxParticles = 200;
            var e = ps.emission; e.rateOverTime = 0f; e.rateOverDistance = 45f;
            var tr = ps.trails; tr.enabled = true; tr.mode = ParticleSystemTrailMode.Ribbon; tr.ribbonCount = 1; tr.sizeAffectsWidth = false;
            tr.widthOverTrail = new ParticleSystem.MinMaxCurve(width); tr.inheritParticleColor = true; tr.worldSpace = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(0.9f, 0), new GradientAlphaKey(0f, 1) });
            tr.colorOverLifetime = new ParticleSystem.MinMaxGradient(g);
            ps.GetComponent<ParticleSystemRenderer>().trailMaterial = trailMat;
        }

        public static string Build(GameObject avatar, Transform mageRoot)
        {
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/01_Avatars/KemoNeon", "Weapons");
            var an = avatar.GetComponent<Animator>();
            var old = mageRoot.Find("Weapons"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var oldMenu = mageRoot.Find("武器"); if (oldMenu != null) Object.DestroyImmediate(oldMenu.gameObject);

            // ---- grip pose in the right hand: tip direction across the palm towards the thumb, edge along the fingers
            var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            var mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal).position;
            var idx = an.GetBoneTransform(HumanBodyBones.RightIndexProximal).position;
            var lit = an.GetBoneTransform(HumanBodyBones.RightLittleProximal).position;
            var finger = (mid - hand.position).normalized;
            var across = Vector3.ProjectOnPlane(idx - lit, finger).normalized;      // weapon +Y
            var palm = Vector3.Cross(finger, across).normalized;                       // right hand: palm side
            var gripPos = Vector3.Lerp(hand.position, mid, 0.7f) + palm * 0.028f;
            var gripRot = Quaternion.LookRotation(finger, across);                    // +Z = finger (edge), +Y = tip
            // the staff is planted instead: in the mage idle pose (palm down, measured in play mode on this avatar) world up and
            // avatar forward are these directions in the right hand bone's space, so the staff stands upright beside the leg there
            var upInHand = new Vector3(-0.50f, 0.85f, 0.18f).normalized; var fwdInHand = new Vector3(-0.42f, -0.42f, 0.81f);
            var staffRot = hand.rotation * Quaternion.LookRotation(Vector3.ProjectOnPlane(fwdInHand, upInHand), upInHand);

            // ---- materials
            var dark = Mat("KN_Weapon_Dark", "Standard", m => { m.color = new Color(0.06f, 0.06f, 0.07f); m.SetFloat("_Metallic", 0.7f); m.SetFloat("_Glossiness", 0.7f); });
            var steel = Mat("KN_Weapon_Steel", "Standard", m => { m.color = new Color(0.82f, 0.84f, 0.88f); m.SetFloat("_Metallic", 0.55f); m.SetFloat("_Glossiness", 0.85f); });
            var neon = Mat("KN_Weapon_Neon", "Unlit/Color", m => m.color = DefaultNeon);
            var trailMat = Mat("KN_Weapon_Trail", "Legacy Shaders/Particles/Additive", m => { m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(TrailTex); m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f)); });
            var glowMat = Mat("KN_Weapon_Glow", "Legacy Shaders/Particles/Additive", m => { m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(GlowTex); m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f)); });

            // ---- meshes (origin = grip, +Y = tip)
            var staffDark = new MB(); var staffNeon = new MB();
            staffDark.Cyl(-0.47f, 0.98f, 0.010f, 0.0135f, 14);
            staffDark.Cyl(-0.50f, -0.47f, 0.004f, 0.012f, 10);                       // foot
            staffDark.Cyl(0.95f, 1.01f, 0.019f, 0.022f, 14);                          // collar
            staffDark.Cyl(1.01f, 1.05f, 0.022f, 0.008f, 14);
            for (int i = 0; i < 3; i++)                                                // three prongs holding the ring
            {
                float a = i * 2f * Mathf.PI / 3f + Mathf.PI / 2f;
                staffDark.Cyl(1.0f, 1.06f, 0.006f, 0.004f, 6, true, Mathf.Cos(a) * 0.05f, 0f);
            }
            staffNeon.Torus(new Vector3(0, 1.13f, 0), 0.078f, 0.0075f, 48, 10);
            staffNeon.Torus(new Vector3(0, 1.13f, 0), 0.058f, 0.003f, 40, 6, 0.75f);
            staffNeon.Crystal(new Vector3(0, 1.13f, 0), 0.026f, 0.07f, 0.05f);
            foreach (var y in new[] { 0.80f, 0.30f, -0.20f }) staffNeon.Cyl(y, y + 0.012f, 0.0142f, 0.0142f, 14, false);
            staffNeon.Cyl(-0.53f, -0.50f, 0.0f, 0.005f, 8);
            // grip in the upper middle: the foot reaches the ground from the hand height of the idle pose
            var staffShift = new Vector3(0f, -StaffDrop, 0f); staffDark.Shift(staffShift); staffNeon.Shift(staffShift);

            var bladeDark = new MB(); var bladeSteel = new MB(); var bladeNeon = new MB();
            bladeDark.Cyl(-0.10f, 0.15f, 0.015f, 0.0165f, 12);                         // handle
            bladeDark.Cyl(-0.12f, -0.10f, 0.017f, 0.017f, 12);                         // pommel
            bladeDark.Cyl(0.15f, 0.158f, 0.042f, 0.042f, 24);                          // guard
            bladeDark.Cyl(0.158f, 0.18f, 0.017f, 0.015f, 12);                          // collar
            bladeNeon.Torus(new Vector3(0, 0.154f, 0), 0.043f, 0.003f, 40, 6);         // guard rim (vertical ring reads as a glint from the side)
            foreach (var y in new[] { -0.06f, 0.0f, 0.06f, 0.12f }) bladeNeon.Cyl(y, y + 0.006f, 0.017f, 0.017f, 12, false);
            Blade(bladeSteel, bladeNeon, 0.178f, 0.92f, 0.032f, 0.007f, 0.03f);

            Mesh SaveMesh(MB b, string n) => Save(b.Build(n), $"{Dir}/{n}.asset");

            // ---- objects: an anchor on the hand (bone proxy), the weapons follow it with a parent constraint
            var root = new GameObject("Weapons"); root.transform.SetParent(mageRoot, false);
            Transform Anchor(string name, Quaternion rot)
            {
                var a = new GameObject(name); a.transform.SetParent(root.transform, false);
                a.transform.SetPositionAndRotation(gripPos, rot);
                var bp = a.AddComponent<ModularAvatarBoneProxy>(); bp.boneReference = HumanBodyBones.RightHand; bp.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
                return a.transform;
            }
            var gripAnchor = Anchor("GripAnchor", gripRot);
            var staffAnchor = Anchor("StaffAnchor", staffRot);

            GameObject Weapon(string name, Transform anchor)
            {
                var g = new GameObject(name); g.transform.SetParent(root.transform, false); g.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
                var pc = g.AddComponent<VRCParentConstraint>();
                pc.Sources.Add(new VRCConstraintSource(anchor, 1f, Vector3.zero, Vector3.zero));
                pc.IsActive = true; pc.Locked = true;
                g.SetActive(false);
                return g;
            }
            var staff = Weapon("Staff", staffAnchor);
            staff.transform.localScale = Vector3.one * 0.88f;   // reaches about shoulder height from the ground
            Part(staff.transform, "Dark", SaveMesh(staffDark, "KN_Staff_Dark"), dark);
            Part(staff.transform, "Neon", SaveMesh(staffNeon, "KN_Staff_Neon"), neon);
            {
                var gl = Fx(staff.transform, "Glow", new Vector3(0, 1.13f - StaffDrop, 0), glowMat);
                var m = gl.main; m.startLifetime = 0.6f; m.startSize = new ParticleSystem.MinMaxCurve(0.16f, 0.22f); m.maxParticles = 10; m.simulationSpace = ParticleSystemSimulationSpace.Local;
                var e = gl.emission; e.rateOverTime = 8f;
                var c = gl.colorOverLifetime; c.enabled = true; var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(0f, 0), new GradientAlphaKey(0.7f, 0.4f), new GradientAlphaKey(0f, 1) });
                c.color = new ParticleSystem.MinMaxGradient(g);
            }
            Trail(staff.transform, "Trail0", new Vector3(0, 1.13f - StaffDrop, 0), 0.07f, trailMat, glowMat);

            var blade = Weapon("Blade", gripAnchor);
            Part(blade.transform, "Dark", SaveMesh(bladeDark, "KN_Blade_Dark"), dark);
            Part(blade.transform, "Steel", SaveMesh(bladeSteel, "KN_Blade_Steel"), steel);
            Part(blade.transform, "Neon", SaveMesh(bladeNeon, "KN_Blade_Neon"), neon);
            Trail(blade.transform, "Trail0", new Vector3(0, 0.55f, -0.008f), 0.05f, trailMat, glowMat);
            Trail(blade.transform, "Trail1", new Vector3(0, 0.88f, -0.026f), 0.06f, trailMat, glowMat);

            // ---- FX: weapon shown while the mage / floating motion is on
            string Rel(Transform t) => AnimationUtility.CalculateTransformPath(t, avatar.transform);
            var ctrlPath = Dir + "/KN_Weapons_FX.controller";
            AssetDatabase.DeleteAsset(ctrlPath);
            var fx = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            fx.RemoveLayer(0);
            fx.AddParameter(WeaponParam, AnimatorControllerParameterType.Int);
            fx.AddParameter(KemoNeonMageSetup.LocoParam, AnimatorControllerParameterType.Float);
            var layer = new AnimatorControllerLayer { name = "KN Weapon", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Weapon" } };
            AssetDatabase.AddObjectToAsset(layer.stateMachine, fx); fx.AddLayer(layer);
            var sm = layer.stateMachine;
            AnimatorState St(string name, bool s, bool b, int row)
            {
                var c = new AnimationClip { name = "KN_Weapon_" + name };
                c.SetCurve(Rel(staff.transform), typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1f / 60f, s ? 1f : 0f));
                c.SetCurve(Rel(blade.transform), typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1f / 60f, b ? 1f : 0f));
                var st = sm.AddState(name, new Vector3(300, 70 * row, 0)); st.motion = Save(c, $"{Dir}/KN_Weapon_{name}.anim"); st.writeDefaultValues = false;
                return st;
            }
            var none = St("None", false, false, 0); sm.defaultState = none;
            var sS = St("Staff", true, false, 1); var sB = St("Blade", false, true, 2);
            AnimatorStateTransition Any(AnimatorState to) { var t = sm.AddAnyStateTransition(to); t.hasExitTime = false; t.duration = 0f; t.canTransitionToSelf = false; return t; }
            { var t = Any(sS); t.AddCondition(AnimatorConditionMode.Equals, 1, WeaponParam); t.AddCondition(AnimatorConditionMode.Greater, 0.25f, KemoNeonMageSetup.LocoParam); }
            { var t = Any(sB); t.AddCondition(AnimatorConditionMode.Equals, 2, WeaponParam); t.AddCondition(AnimatorConditionMode.Greater, 0.25f, KemoNeonMageSetup.LocoParam); }
            Any(none).AddCondition(AnimatorConditionMode.Equals, 0, WeaponParam);
            Any(none).AddCondition(AnimatorConditionMode.Less, 0.25f, KemoNeonMageSetup.LocoParam);
            EditorUtility.SetDirty(fx);

            var merge = root.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = fx; merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX; merge.pathMode = MergeAnimatorPathMode.Absolute; merge.matchAvatarWriteDefaults = true;
            root.AddComponent<ModularAvatarParameters>().parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = WeaponParam, syncType = ParameterSyncType.Int, defaultValue = 0, saved = true },
            };

            // ---- menu 魔法使い/武器
            var menu = new GameObject("武器"); menu.transform.SetParent(mageRoot, false);
            var mmi = menu.AddComponent<ModularAvatarMenuItem>();
            mmi.Control = new VRCExpressionsMenu.Control { name = "武器", type = VRCExpressionsMenu.Control.ControlType.SubMenu }; mmi.MenuSource = SubmenuSource.Children;
            foreach (var (label, v) in new[] { ("杖", 1), ("刀", 2) })
            {
                var g = new GameObject(label); g.transform.SetParent(menu.transform, false);
                g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
                { name = label, type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = WeaponParam }, value = v };
            }
            AssetDatabase.SaveAssets();
            return $"weapons: grip={gripPos - avatar.transform.position}";
        }
    }
}
