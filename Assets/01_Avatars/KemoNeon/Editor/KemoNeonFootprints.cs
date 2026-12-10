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
using VRC.SDK3.Dynamics.Contact.Components;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// ネオン足跡 (toggle in ネオン演出, KN_Footprints, saved): every step leaves a glowing fox paw print in the neon colour,
    /// with a ripple ring and a few rising sparks; the print flashes in, stays a few seconds and fades.
    ///
    /// Step detection runs on every client from the pose it sees (nothing extra is synced):
    ///   a contact sender on each toe, two flat box receivers at the avatar root (= the floor):
    ///   Low  (toe centre below StampHeight)   -> stamp once
    ///   High (toe centre below ReleaseHeight) -> the foot has to leave this one before the next stamp (hysteresis)
    /// The emitters follow the foot on the floor plane only (position X/Z from the sole, rotation Y from the foot) and simulate
    /// in world space, so prints stay where they were made. A print points where the foot pointed: it is emitted with a tiny
    /// velocity along the foot and the mesh is aligned to the velocity.
    /// A stamp is a short burst of the emission rate (about one print; a duplicate lands exactly on top and does not show).
    /// </summary>
    public static class KemoNeonFootprints
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/Footprints";
        public const string Param = "KN_Footprints";
        public const string Root = "KemoNeon_Menu/Footprints";
        const float SenderRadius = 0.015f, StampHeight = 0.048f, ReleaseHeight = 0.062f;   // walk cycles lift the toe ~5.5-7 cm
        const float StampTime = 0.05f;
        static readonly Color DefaultNeon = Color.HSVToRGB(0.333f, 0.7f, 1f);
        static readonly (string name, float rate)[] Systems = { ("Print", 24f), ("Ring", 24f), ("Sparks", 130f) };

        /// <summary>Particle start colours that follow the neon colour menu (see KemoNeonNeonArt.AddColorCurves).</summary>
        public static readonly (string path, System.Type type, string prop, float gain)[] ColorTargets =
            new[] { "L", "R" }.SelectMany(s => Systems.Select(x => (Root + "/Foot" + s + "/" + x.name, typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f))).ToArray();

        static T Save<T>(T obj, string path) where T : Object
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        static float Ss(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }

        // ---------------- textures (premultiplied for the print: alpha = covered part, colour beyond it = additive glow)
        static float Ellipse(Vector2 p, Vector2 c, Vector2 r, float ang)
        {
            var d = p - c; float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
            var q = new Vector2(ca * d.x + sa * d.y, -sa * d.x + ca * d.y);
            float k = new Vector2(q.x / r.x, q.y / r.y).magnitude;
            return (k - 1f) * Mathf.Min(r.x, r.y);   // approximate signed distance
        }
        static float SMin(float a, float b, float k) { float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k); return Mathf.Lerp(b, a, h) - k * h * (1 - h); }

        /// <summary>Fox paw: a rounded main pad (three blended lobes) and four oval toes; v points to the toes.</summary>
        static float PawSdf(Vector2 p)
        {
            float pad = SMin(SMin(Ellipse(p, new Vector2(0, -0.2f), new Vector2(0.27f, 0.22f), 0),
                                  Ellipse(p, new Vector2(-0.2f, -0.36f), new Vector2(0.19f, 0.17f), 0.3f), 0.08f),
                             Ellipse(p, new Vector2(0.2f, -0.36f), new Vector2(0.19f, 0.17f), -0.3f), 0.08f);
            float toes = Mathf.Min(Mathf.Min(Ellipse(p, new Vector2(-0.43f, 0.13f), new Vector2(0.12f, 0.155f), 0.45f),
                                             Ellipse(p, new Vector2(-0.16f, 0.4f), new Vector2(0.125f, 0.165f), 0.12f)),
                                   Mathf.Min(Ellipse(p, new Vector2(0.16f, 0.4f), new Vector2(0.125f, 0.165f), -0.12f),
                                             Ellipse(p, new Vector2(0.43f, 0.13f), new Vector2(0.12f, 0.155f), -0.45f)));
            return Mathf.Min(pad, toes);
        }

        static Texture2D MakeTex(string file, int size, System.Func<Vector2, Color> f)
        {
            var path = $"{Dir}/{file}.png";
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color[size * size];
            const int SS = 3;   // supersampling for clean edges
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var acc = Color.clear;
                    for (int sy = 0; sy < SS; sy++)
                        for (int sx = 0; sx < SS; sx++)
                            acc += f(new Vector2((x + (sx + 0.5f) / SS) / size * 2f - 1f, (y + (sy + 0.5f) / SS) / size * 2f - 1f));
                    px[y * size + x] = acc / (SS * SS);
                }
            tex.SetPixels(px); tex.Apply();
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType = TextureImporterType.Default; imp.alphaIsTransparency = false; imp.mipmapEnabled = true;
            imp.wrapMode = TextureWrapMode.Clamp; imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.maxTextureSize = size;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>KemoNeon/FootprintParticle: premultiplied (print) or additive (ring, sparks), HDR intensity for bloom.</summary>
        static Material MakeMat(string name, Texture tex, float intensity, bool additive, float hotCore)
        {
            var path = $"{Dir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            var sh = Shader.Find("KemoNeon/FootprintParticle");
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            m.shader = sh; m.mainTexture = tex;
            m.SetFloat("_Intensity", intensity); m.SetFloat("_HotCore", hotCore);
            m.SetFloat("_Additive", additive ? 1f : 0f); m.SetFloat("_DstBlend", additive ? 1f : 10f);   // One / OneMinusSrcAlpha
            m.renderQueue = 3000 + (additive ? 2 : 1);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        static Mesh FlatQuad()
        {
            var path = $"{Dir}/KN_Foot_Quad.asset";
            var mesh = new Mesh { name = "KN_Foot_Quad" };
            // lies on the floor (normal +Y), +Z = toe direction: the velocity-aligned particle turns +Z along the foot
            mesh.vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, -0.5f), new Vector3(-0.5f, 0, 0.5f), new Vector3(0.5f, 0, 0.5f) };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            mesh.normals = Enumerable.Repeat(Vector3.up, 4).ToArray();
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();
            return Save(mesh, path);
        }

        static AnimationCurve Curve(params float[] tv)
        {
            var c = new AnimationCurve();
            for (int i = 0; i < tv.Length; i += 2) c.AddKey(tv[i], tv[i + 1]);
            for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0f);
            return c;
        }
        static Gradient Grad((float t, Color c)[] cols, (float t, float a)[] alphas)
        {
            var g = new Gradient();
            g.SetKeys(cols.Select(x => new GradientColorKey(x.c, x.t)).ToArray(), alphas.Select(x => new GradientAlphaKey(x.a, x.t)).ToArray());
            return g;
        }

        static ParticleSystem NewSystem(Transform parent, string name, Material mat, float lifeMin, float lifeMax, float size0, float size1, int max)
        {
            var g = new GameObject(name); g.transform.SetParent(parent, false);
            var ps = g.AddComponent<ParticleSystem>();
            var m = ps.main;
            m.duration = 1f; m.loop = true; m.playOnAwake = true; m.prewarm = false;
            m.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            m.startSize = new ParticleSystem.MinMaxCurve(size0, size1);
            m.startSpeed = 0f; m.startColor = DefaultNeon; m.gravityModifier = 0f;
            m.simulationSpace = ParticleSystemSimulationSpace.World; m.scalingMode = ParticleSystemScalingMode.Hierarchy;
            m.maxParticles = max;
            var em = ps.emission; em.enabled = true; em.rateOverTime = 0f; em.rateOverDistance = 0f;
            var sh = ps.shape; sh.enabled = false;
            var r = g.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return ps;
        }

        /// <summary>Rebuilds only this part inside the avatar prefab (the full rebuild is KemoNeonMenuSetup.RebuildPrefab).</summary>
        public static string RebuildOnly()
        {
            var path = AssetDatabase.GUIDToAssetPath("a4ee0b3e32d9c7b4ea441974e58338d9");
            var root = PrefabUtility.LoadPrefabContents(path);
            try { var r = Build(root, root.transform.Find("KemoNeon_Menu")); PrefabUtility.SaveAsPrefabAsset(root, path); return r; }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        public static string Build(GameObject avatar, Transform menuRoot)
        {
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/01_Avatars/KemoNeon", "Footprints");
            var an = avatar.GetComponent<Animator>();

            // ---------------- assets
            var pawTex = MakeTex("KN_Foot_Paw", 256, p =>
            {
                p *= 1.12f;
                float d = PawSdf(p);
                float tube = Mathf.Abs(d + 0.016f);
                float rim = 1f - Ss(0.008f, 0.026f, tube);                           // neon tube just inside the edge
                float inside = Ss(0.004f, -0.004f, d);
                float fill = inside * Mathf.Lerp(0.16f, 0.42f, Ss(-0.16f, -0.02f, d));   // translucent pads, lighter towards the tube
                float a = Mathf.Max(rim, fill * 1.4f) * Mathf.Max(inside, rim);
                float lum = Mathf.Max(rim, fill);
                float glow = (0.5f * Mathf.Exp(-Mathf.Max(d, 0f) / 0.045f) + 0.22f * Mathf.Exp(-Mathf.Max(d, 0f) / 0.14f)) * Ss(0.98f, 0.7f, p.magnitude);
                float v = Mathf.Clamp01(lum + glow * (1f - lum)) * (rim > 0.5f ? 1f : 0.85f);
                return new Color(v, v, v, Mathf.Clamp01(a));
            });
            var ringTex = MakeTex("KN_Foot_Ring", 128, p =>
            {
                float d = Mathf.Abs(p.magnitude - 0.8f);
                float v = Mathf.Clamp01(Mathf.Exp(-d / 0.03f) + 0.4f * Mathf.Exp(-d / 0.1f)) * Ss(1f, 0.92f, p.magnitude);
                v += 0.1f * Ss(0.8f, 0.1f, p.magnitude);   // faint inner fill
                return new Color(v, v, v, v);
            });
            var sparkTex = MakeTex("KN_Foot_Spark", 64, p =>
            {
                float r = p.magnitude;
                float star = Mathf.Exp(-Mathf.Abs(p.x) / 0.05f) * Mathf.Exp(-Mathf.Abs(p.y) / 0.5f) + Mathf.Exp(-Mathf.Abs(p.y) / 0.05f) * Mathf.Exp(-Mathf.Abs(p.x) / 0.5f);
                float v = Mathf.Clamp01(Mathf.Exp(-r / 0.12f) + 0.6f * star) * Ss(1f, 0.7f, r);
                return new Color(v, v, v, v);
            });
            var printMat = MakeMat("KN_Foot_Print", pawTex, 2.2f, false, 0.55f);
            var ringMat = MakeMat("KN_Foot_Ring", ringTex, 2.4f, true, 0.4f);
            var sparkMat = MakeMat("KN_Foot_Spark", sparkTex, 3f, true, 0.7f);
            var quad = FlatQuad();

            // ---------------- objects
            var old = menuRoot.Find("Footprints"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject("Footprints"); root.transform.SetParent(menuRoot, false);
            float floor = avatar.transform.position.y;

            foreach (var (side, footBone, toeBone) in new[] { ("L", HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes), ("R", HumanBodyBones.RightFoot, HumanBodyBones.RightToes) })
            {
                var foot = an.GetBoneTransform(footBone); var toe = an.GetBoneTransform(toeBone);
                var e = new GameObject("Foot" + side); e.transform.SetParent(root.transform, false);
                var sole = Vector3.Lerp(foot.position, toe.position, 0.55f);
                e.transform.position = new Vector3(sole.x, floor + 0.004f, sole.z);
                // on the floor under the sole: X/Z from foot+toe, Y untouched; turn with the foot around Y only
                var pc = e.AddComponent<VRCPositionConstraint>();
                pc.Sources.Add(new VRCConstraintSource(foot, 0.45f)); pc.Sources.Add(new VRCConstraintSource(toe, 0.55f));
                pc.AffectsPositionY = false; pc.PositionAtRest = e.transform.localPosition; pc.IsActive = true; pc.Locked = true;
                var rc = e.AddComponent<VRCRotationConstraint>();
                rc.Sources.Add(new VRCConstraintSource(foot, 1f));
                rc.AffectsRotationX = false; rc.AffectsRotationZ = false; rc.IsActive = true; rc.Locked = true;

                // print: flashes in slightly large, settles, holds, fades out
                var print = NewSystem(e.transform, "Print", printMat, 6f, 6f, 0.21f, 0.21f, 40);
                {
                    var m = print.main; m.startSpeed = 0.002f;   // direction only (mesh follows the velocity)
                    var sh = print.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 0f; sh.radius = 0.0001f; sh.radiusThickness = 1f;
                    var col = print.colorOverLifetime; col.enabled = true;
                    col.color = Grad(new[] { (0f, Color.white), (0.06f, new Color(0.82f, 0.82f, 0.82f)), (1f, new Color(0.7f, 0.7f, 0.7f)) },
                                     new[] { (0f, 1f), (0.5f, 1f), (0.82f, 0.5f), (1f, 0f) });
                    var sol = print.sizeOverLifetime; sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, Curve(0f, 1.45f, 0.025f, 0.96f, 0.05f, 1f, 1f, 1f));
                    var r = print.GetComponent<ParticleSystemRenderer>();
                    r.renderMode = ParticleSystemRenderMode.Mesh; r.mesh = quad; r.alignment = ParticleSystemRenderSpace.Velocity;
                }
                // ripple: one ring spreading out from the step
                var ring = NewSystem(e.transform, "Ring", ringMat, 0.6f, 0.6f, 0.6f, 0.6f, 12);
                {
                    ring.transform.localPosition = new Vector3(0, 0.002f, 0);
                    var col = ring.colorOverLifetime; col.enabled = true;
                    col.color = Grad(new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 1f), (0.35f, 0.7f), (1f, 0f) });
                    var sol = ring.sizeOverLifetime; sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, Curve(0f, 0.12f, 0.3f, 0.72f, 1f, 1f));
                    ring.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                }
                // sparks: a few motes popping up and drifting, shrinking out
                var sparks = NewSystem(e.transform, "Sparks", sparkMat, 0.6f, 1.2f, 0.035f, 0.07f, 80);
                {
                    var m = sparks.main; m.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.5f); m.gravityModifier = -0.015f;
                    m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    var sh = sparks.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 38f; sh.radius = 0.07f;
                    sh.rotation = new Vector3(-90f, 0f, 0f);
                    var lv = sparks.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 10f; lv.drag = 2.2f; lv.multiplyDragByParticleSize = false; lv.multiplyDragByParticleVelocity = false;
                    var nz = sparks.noise; nz.enabled = true; nz.strength = 0.12f; nz.frequency = 1.4f; nz.scrollSpeed = 0.4f; nz.quality = ParticleSystemNoiseQuality.Medium;
                    var col = sparks.colorOverLifetime; col.enabled = true;
                    col.color = Grad(new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 1f), (0.5f, 0.9f), (1f, 0f) });
                    var sol = sparks.sizeOverLifetime; sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, Curve(0f, 1f, 0.6f, 0.75f, 1f, 0f));
                }

                // step detection
                var snd = new GameObject("ToeSender" + side); snd.transform.SetParent(root.transform, false);
                var s = snd.AddComponent<VRCContactSender>();
                s.rootTransform = toe; s.shapeType = ContactBase.ShapeType.Sphere; s.radius = SenderRadius;
                s.collisionTags = new List<string> { "KN_Toe" + side }; s.localOnly = false;
                foreach (var (key, h) in new[] { ("Low", StampHeight), ("High", ReleaseHeight) })
                {
                    var rg = new GameObject($"Floor{key}{side}"); rg.transform.SetParent(root.transform, false);
                    var rcv = rg.AddComponent<VRCContactReceiver>();
                    float top = h - SenderRadius;   // contact while the toe centre is below h
                    rcv.shapeType = ContactBase.ShapeType.Box; rcv.size = new Vector3(4f, 2f * top, 4f); rcv.position = Vector3.zero;
                    rcv.receiverType = ContactReceiver.ReceiverType.Constant; rcv.parameter = $"KN_Toe{side}_{key}";
                    rcv.collisionTags = new List<string> { "KN_Toe" + side }; rcv.allowSelf = true; rcv.allowOthers = false; rcv.localOnly = false;
                }
            }

            // ---------------- FX: one layer per foot  Off -> Wait (lift) -> Armed (planted) -> Stamp -> Wait ...
            var ctrlPath = Dir + "/KN_Footprints_FX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null) AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.RemoveLayer(0);
            ctrl.AddParameter(Param, AnimatorControllerParameterType.Bool);
            ctrl.AddParameter(new AnimatorControllerParameter { name = "Grounded", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            ctrl.AddParameter("Seated", AnimatorControllerParameterType.Bool);
            foreach (var side in new[] { "L", "R" })
            {
                string low = $"KN_Toe{side}_Low", high = $"KN_Toe{side}_High";
                ctrl.AddParameter(low, AnimatorControllerParameterType.Bool); ctrl.AddParameter(high, AnimatorControllerParameterType.Bool);
                AnimationClip Rates(bool on)
                {
                    var c = new AnimationClip { name = $"KN_Foot_{side}_{(on ? "Stamp" : "Idle")}" };
                    foreach (var (n, rate) in Systems)
                        c.SetCurve($"{Root}/Foot{side}/{n}", typeof(ParticleSystem), "EmissionModule.rateOverTime.scalar", AnimationCurve.Constant(0, on ? StampTime : 1f / 60f, on ? rate : 0f));
                    return Save(c, $"{Dir}/{c.name}.anim");
                }
                var idle = Rates(false); var stamp = Rates(true);
                var l = new AnimatorControllerLayer { name = "KN Footprint " + side, defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Footprint " + side } };
                AssetDatabase.AddObjectToAsset(l.stateMachine, ctrl); ctrl.AddLayer(l);
                var sm = l.stateMachine;
                AnimatorState St(string n, Motion mo, float y) { var st = sm.AddState(n, new Vector3(300, y, 0)); st.motion = mo; st.writeDefaultValues = false; return st; }
                var off = St("Off", idle, 0); var wait = St("Wait", idle, 70); var armed = St("Armed", idle, 140); var hit = St("Stamp", stamp, 210);
                sm.defaultState = off;
                AnimatorStateTransition T(AnimatorState a, AnimatorState b) { var t = a.AddTransition(b); t.hasExitTime = false; t.duration = 0f; t.hasFixedDuration = true; return t; }
                var toOff = sm.AddAnyStateTransition(off); toOff.hasExitTime = false; toOff.duration = 0f; toOff.canTransitionToSelf = false;
                toOff.AddCondition(AnimatorConditionMode.IfNot, 0, Param);
                T(off, wait).AddCondition(AnimatorConditionMode.If, 0, Param);
                T(wait, armed).AddCondition(AnimatorConditionMode.IfNot, 0, high);
                var ts = T(armed, hit); ts.AddCondition(AnimatorConditionMode.If, 0, low); ts.AddCondition(AnimatorConditionMode.If, 0, "Grounded"); ts.AddCondition(AnimatorConditionMode.IfNot, 0, "Seated");
                var tb = hit.AddTransition(wait); tb.hasExitTime = true; tb.exitTime = 1f; tb.duration = 0f; tb.hasFixedDuration = true;
            }
            EditorUtility.SetDirty(ctrl);

            var merge = root.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = ctrl; merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute; merge.matchAvatarWriteDefaults = true;
            var prm = root.AddComponent<ModularAvatarParameters>();
            prm.parameters = new List<ParameterConfig> { new ParameterConfig { nameOrPrefix = Param, syncType = ParameterSyncType.Bool, defaultValue = 0, saved = true } };
            foreach (var side in new[] { "L", "R" })
                foreach (var key in new[] { "Low", "High" })
                    prm.parameters.Add(new ParameterConfig { nameOrPrefix = $"KN_Toe{side}_{key}", syncType = ParameterSyncType.NotSynced, localOnly = true });

            var neonMenu = menuRoot.Find("ネオン演出");
            var oldItem = neonMenu != null ? neonMenu.Find("ネオン足跡") : null; if (oldItem != null) Object.DestroyImmediate(oldItem.gameObject);
            var item = new GameObject("ネオン足跡"); item.transform.SetParent(neonMenu != null ? neonMenu : root.transform, false);
            item.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
            { name = "ネオン足跡", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = Param }, value = 1 };

            AssetDatabase.SaveAssets();
            return "footprints";
        }
    }
}
