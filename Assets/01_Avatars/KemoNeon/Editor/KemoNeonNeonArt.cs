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
    /// Neon art (menu ネオン演出):
    ///   ネオン残像: glowing dots shed from the body surface (world space), so moving leaves a neon afterimage.
    ///     KN_Afterimage (int, saved): 0 off, 1 always, 2 only while floating (KN_Loco) or casting (KN_Mage).
    ///   ネオン落書き: with KN_Draw on, pointing with the right index finger (GestureRight == 3) draws neon lines that stay in the world.
    ///     KN_DrawMirror (saved) also draws the mirror image across the avatar's left/right plane, KN_DrawClear (button) erases everything.
    /// The start colour of the afterimage and the pens follows the neon line colour: the colour clips of KemoNeonMenuSetup
    /// also write it (ColorTargets), so finished strokes keep their colour.
    /// </summary>
    public static class KemoNeonNeonArt
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/NeonArt";
        const string GlowTex = "Assets/01_Avatars/KemoNeon/Mage/Textures/KN_Glow.png";
        public const string Root = "KemoNeon_Menu/NeonArt";
        public const string AfterParam = "KN_Afterimage", DrawParam = "KN_Draw", MirrorParam = "KN_DrawMirror", ClearParam = "KN_DrawClear";
        static readonly Color DefaultNeon = Color.HSVToRGB(0.333f, 0.7f, 1f);

        public const string EyeGlowParam = "KN_EyeGlow";
        /// <summary>Iris emission strength over the neon colour (the emission map already darkens most of the iris).</summary>
        const float EyeGain = 2.6f;

        /// <summary>
        /// Everything that follows the neon line colour: path, component, colour property prefix, gain.
        /// The colour clips of KemoNeonMenuSetup write these, so they change together with the neon lines.
        /// </summary>
        public static readonly (string path, System.Type type, string prop, float gain)[] ColorTargets = new (string, System.Type, string, float)[]
        {
            (Root + "/Afterimage", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/PenRoot/Pen", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            (Root + "/Mirror/MirrorPen/Pen", typeof(ParticleSystem), "InitialModule.startColor.maxColor", 1f),
            ("Face", typeof(SkinnedMeshRenderer), "material._EmissionColor", EyeGain),   // iris glow (only the iris material has emission on)
        }.Concat(KemoNeonWeapons.ColorTargets).Concat(KemoNeonStatusSign.ColorTargets).Concat(KemoNeonPet.ColorTargets).Concat(KemoNeonFootprints.ColorTargets).ToArray();

        public static void AddColorCurves(AnimationClip clip, AnimationCurve r, AnimationCurve g, AnimationCurve b, float len)
        {
            AnimationCurve Gain(AnimationCurve c, float k) => k == 1f ? c : new AnimationCurve(c.keys.Select(x => { x.value *= k; x.inTangent *= k; x.outTangent *= k; return x; }).ToArray());
            foreach (var (p, type, prop, gain) in ColorTargets)
            {
                clip.SetCurve(p, type, prop + ".r", Gain(r, gain));
                clip.SetCurve(p, type, prop + ".g", Gain(g, gain));
                clip.SetCurve(p, type, prop + ".b", Gain(b, gain));
                clip.SetCurve(p, type, prop + ".a", AnimationCurve.Constant(0, len, 1f));
            }
        }

        /// <summary>The iris material gets emission (blend 0 = off); the eye glow layer animates _EmissionBlend.</summary>
        static void PrepareIris(SkinnedMeshRenderer face)
        {
            foreach (var m in face.sharedMaterials)
            {
                if (m == null || !m.name.Contains("EyeIris") || !m.HasProperty("_UseEmission")) continue;
                // normal blend (replaces the iris colour where the emission map is bright), not tinted by the iris colour
                m.SetFloat("_UseEmission", 1f); m.SetFloat("_EmissionBlend", 0f); m.SetFloat("_EmissionBlendMode", 0f); m.SetFloat("_EmissionMainStrength", 0f);
                var c = DefaultNeon * EyeGain; c.a = 1f; m.SetColor("_EmissionColor", c);
                EditorUtility.SetDirty(m);
            }
        }

        static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureDir(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        static T Save<T>(T obj, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(obj, existing); existing.name = System.IO.Path.GetFileNameWithoutExtension(path);
                EditorUtility.SetDirty(existing); return existing;
            }
            AssetDatabase.CreateAsset(obj, path); return obj;
        }

        static Material GlowMat()
        {
            var path = Dir + "/KN_NeonArt_Glow.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            var sh = Shader.Find("Legacy Shaders/Particles/Additive");
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            m.shader = sh; m.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(GlowTex);
            m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f)); EditorUtility.SetDirty(m);
            return m;
        }

        static ParticleSystem MakePS(Transform parent, string name, Material mat, bool world)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main; m.playOnAwake = true; m.loop = true; m.duration = 1f; m.startSpeed = 0f; m.gravityModifier = 0f;
            m.simulationSpace = world ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
            m.scalingMode = ParticleSystemScalingMode.Local;
            var sh = ps.shape; sh.enabled = false;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat; r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return ps;
        }

        static void Fade(ParticleSystem ps, float hold)
        {
            var c = ps.colorOverLifetime; c.enabled = true; var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, hold), new GradientAlphaKey(0f, 1f) });
            c.color = new ParticleSystem.MinMaxGradient(g);
        }

        /// <summary>A pen: neon glow dots plus a thin white core, emitted per distance moved, kept until replaced (ring buffer).</summary>
        static void Pen(Transform parent, Material mat)
        {
            foreach (var (n, size, col) in new[] { ("Pen", 0.034f, DefaultNeon), ("Core", 0.011f, new Color(1f, 1f, 1f, 0.8f)) })
            {
                var ps = MakePS(parent, n, mat, true);
                var m = ps.main; m.startLifetime = 3600f; m.startSize = size; m.startColor = col; m.maxParticles = 2500;
                m.ringBufferMode = ParticleSystemRingBufferMode.LoopUntilReplaced;
                var e = ps.emission; e.enabled = false; e.rateOverTime = 0f; e.rateOverDistance = 260f;
            }
        }

        public static string Build(GameObject avatar, Transform menuRoot)
        {
            EnsureDir(Dir);
            var an = avatar.GetComponent<Animator>();
            var mat = GlowMat();
            var old = menuRoot.Find("NeonArt"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject("NeonArt"); root.transform.SetParent(menuRoot, false);

            // ---- afterimage: dots on the body surface, left behind in world space
            var body = avatar.transform.Find("Body").GetComponent<SkinnedMeshRenderer>();
            var after = MakePS(root.transform, "Afterimage", mat, true);
            {
                var m = after.main; m.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.75f); m.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.1f); m.startColor = DefaultNeon; m.maxParticles = 2500;
                var e = after.emission; e.enabled = false; e.rateOverTime = 450f; e.rateOverDistance = 1400f;
                var sh = after.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer; sh.skinnedMeshRenderer = body;
                sh.meshShapeType = ParticleSystemMeshShapeType.Triangle;
                Fade(after, 0.2f);
                var so = after.sizeOverLifetime; so.enabled = true; so.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 1f), new Keyframe(1, 0.4f)));
            }

            // ---- pen at the right index fingertip (bone proxy), followed by a constraint so the mirror can copy its local position
            var dist = an.GetBoneTransform(HumanBodyBones.RightIndexDistal); var mid = an.GetBoneTransform(HumanBodyBones.RightIndexIntermediate);
            var tipPos = dist.position + (dist.position - mid.position).normalized * 0.022f;
            var tip = new GameObject("PenTip"); tip.transform.SetParent(root.transform, false); tip.transform.position = tipPos;
            var bp = tip.AddComponent<ModularAvatarBoneProxy>(); bp.boneReference = HumanBodyBones.RightIndexDistal; bp.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            var penRoot = new GameObject("PenRoot"); penRoot.transform.SetParent(root.transform, false); penRoot.transform.position = tipPos;
            var pc = penRoot.AddComponent<VRCPositionConstraint>();
            pc.Sources.Add(new VRCConstraintSource(tip.transform, 1f)); pc.PositionAtRest = penRoot.transform.localPosition; pc.IsActive = true; pc.Locked = true;
            Pen(penRoot.transform, mat);
            var cur = MakePS(penRoot.transform, "Cursor", mat, false);
            { var m = cur.main; m.startLifetime = 0.15f; m.startSize = 0.045f; m.startColor = new Color(1f, 1f, 1f, 0.6f); m.maxParticles = 10; var e = cur.emission; e.rateOverTime = 25f; }
            cur.gameObject.SetActive(false);

            // mirror: under a parent flipped on X; its pen copies the pen's local position (local-space constraint)
            var mirror = new GameObject("Mirror"); mirror.transform.SetParent(root.transform, false); mirror.transform.localScale = new Vector3(-1f, 1f, 1f);
            var mpen = new GameObject("MirrorPen"); mpen.transform.SetParent(mirror.transform, false); mpen.transform.localPosition = penRoot.transform.localPosition;
            var mc = mpen.AddComponent<VRCPositionConstraint>();
            mc.Sources.Add(new VRCConstraintSource(penRoot.transform, 1f)); mc.SolveInLocalSpace = true; mc.PositionAtRest = mpen.transform.localPosition; mc.IsActive = true; mc.Locked = true;
            Pen(mpen.transform, mat);

            string Rel(Transform t) => AnimationUtility.CalculateTransformPath(t, avatar.transform);
            var pens = new[] { penRoot.transform.Find("Pen"), penRoot.transform.Find("Core") };
            var mpens = new[] { mpen.transform.Find("Pen"), mpen.transform.Find("Core") };

            // ---- FX
            EnsureDir(Dir + "/Anim");
            var ctrlPath = Dir + "/KN_NeonArt_FX.controller";
            AssetDatabase.DeleteAsset(ctrlPath);
            var fx = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            fx.RemoveLayer(0);
            fx.AddParameter(AfterParam, AnimatorControllerParameterType.Int);
            fx.AddParameter(DrawParam, AnimatorControllerParameterType.Bool);
            fx.AddParameter(MirrorParam, AnimatorControllerParameterType.Bool);
            fx.AddParameter(ClearParam, AnimatorControllerParameterType.Bool);
            fx.AddParameter("GestureRight", AnimatorControllerParameterType.Int);
            fx.AddParameter(KemoNeonMageSetup.LocoParam, AnimatorControllerParameterType.Float);
            fx.AddParameter(KemoNeonMageSetup.SpellParam, AnimatorControllerParameterType.Int);
            const float F = 1f / 60f;
            AnimationClip Clip(string name, System.Action<AnimationClip> fill) { var c = new AnimationClip { name = name }; fill(c); return Save(c, $"{Dir}/Anim/{name}.anim"); }
            void Emit(AnimationClip c, Transform t, bool on) => c.SetCurve(Rel(t), typeof(ParticleSystem), "EmissionModule.enabled", AnimationCurve.Constant(0, F, on ? 1f : 0f));
            void Active(AnimationClip c, Transform t, bool on) => c.SetCurve(Rel(t), typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, F, on ? 1f : 0f));
            AnimatorControllerLayer Layer(string name)
            {
                var l = new AnimatorControllerLayer { name = name, defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = name } };
                AssetDatabase.AddObjectToAsset(l.stateMachine, fx); fx.AddLayer(l); return l;
            }
            AnimatorState State(AnimatorStateMachine sm, string name, Motion m, int row) { var s = sm.AddState(name, new Vector3(300, 70 * row, 0)); s.motion = m; s.writeDefaultValues = false; return s; }
            AnimatorStateTransition T(AnimatorState a, AnimatorState b) { var t = a.AddTransition(b); t.hasExitTime = false; t.duration = 0f; return t; }

            // afterimage: emission on/off (switching emission, not the object, lets the dots already out fade away)
            {
                var off = Clip("KN_Afterimage_Off", c => Emit(c, after.transform, false));
                var on = Clip("KN_Afterimage_On", c => Emit(c, after.transform, true));
                var sm = Layer("KN Afterimage").stateMachine;
                var sOff = State(sm, "Off", off, 0); var sOn = State(sm, "On", on, 1); sm.defaultState = sOff;
                T(sOff, sOn).AddCondition(AnimatorConditionMode.Equals, 1, AfterParam);
                { var t = T(sOff, sOn); t.AddCondition(AnimatorConditionMode.Equals, 2, AfterParam); t.AddCondition(AnimatorConditionMode.Greater, 0.75f, KemoNeonMageSetup.LocoParam); }
                { var t = T(sOff, sOn); t.AddCondition(AnimatorConditionMode.Equals, 2, AfterParam); t.AddCondition(AnimatorConditionMode.Greater, 0, KemoNeonMageSetup.SpellParam); }
                T(sOn, sOff).AddCondition(AnimatorConditionMode.Equals, 0, AfterParam);
                { var t = T(sOn, sOff); t.AddCondition(AnimatorConditionMode.Equals, 2, AfterParam); t.AddCondition(AnimatorConditionMode.Less, 0.75f, KemoNeonMageSetup.LocoParam); t.AddCondition(AnimatorConditionMode.Less, 1, KemoNeonMageSetup.SpellParam); }
            }
            // drawing: pen emission while pointing (GestureRight 3) in drawing mode; clear = pens off for a moment (drops their particles)
            {
                AnimationClip DrawClip(string name, bool pen, bool mir, bool active) => Clip(name, c =>
                {
                    foreach (var t in pens) Emit(c, t, pen);
                    foreach (var t in mpens) Emit(c, t, mir);
                    Active(c, penRoot.transform, active); Active(c, mpen.transform, active);
                });
                var sm = Layer("KN Draw").stateMachine;
                var idle = State(sm, "Idle", DrawClip("KN_Draw_Idle", false, false, true), 0); sm.defaultState = idle;
                var draw = State(sm, "Draw", DrawClip("KN_Draw_Pen", true, false, true), 1);
                var drawM = State(sm, "Draw Mirror", DrawClip("KN_Draw_PenMirror", true, true, true), 2);
                var clear = State(sm, "Clear", DrawClip("KN_Draw_Clear", false, false, false), 3);
                { var t = T(idle, draw); t.AddCondition(AnimatorConditionMode.If, 0, DrawParam); t.AddCondition(AnimatorConditionMode.Equals, 3, "GestureRight"); t.AddCondition(AnimatorConditionMode.IfNot, 0, MirrorParam); }
                { var t = T(idle, drawM); t.AddCondition(AnimatorConditionMode.If, 0, DrawParam); t.AddCondition(AnimatorConditionMode.Equals, 3, "GestureRight"); t.AddCondition(AnimatorConditionMode.If, 0, MirrorParam); }
                foreach (var s in new[] { draw, drawM })
                {
                    T(s, idle).AddCondition(AnimatorConditionMode.NotEqual, 3, "GestureRight");
                    T(s, idle).AddCondition(AnimatorConditionMode.IfNot, 0, DrawParam);
                }
                T(draw, drawM).AddCondition(AnimatorConditionMode.If, 0, MirrorParam);
                T(drawM, draw).AddCondition(AnimatorConditionMode.IfNot, 0, MirrorParam);
                var any = sm.AddAnyStateTransition(clear); any.hasExitTime = false; any.duration = 0f; any.canTransitionToSelf = false; any.AddCondition(AnimatorConditionMode.If, 0, ClearParam);
                var back = clear.AddTransition(idle); back.hasExitTime = true; back.exitTime = 0f; back.duration = 0f; back.AddCondition(AnimatorConditionMode.IfNot, 0, ClearParam);
            }
            // fingertip cursor while drawing mode is on
            {
                var sm = Layer("KN Draw Cursor").stateMachine;
                var off = State(sm, "Off", Clip("KN_Draw_CursorOff", c => Active(c, cur.transform, false)), 0); sm.defaultState = off;
                var on = State(sm, "On", Clip("KN_Draw_CursorOn", c => Active(c, cur.transform, true)), 1);
                T(off, on).AddCondition(AnimatorConditionMode.If, 0, DrawParam);
                T(on, off).AddCondition(AnimatorConditionMode.IfNot, 0, DrawParam);
            }
            // eye glow: menu toggle, or automatically while casting
            {
                fx.AddParameter(EyeGlowParam, AnimatorControllerParameterType.Bool);
                PrepareIris(avatar.transform.Find("Face").GetComponent<SkinnedMeshRenderer>());
                AnimationClip Blend(string name, float v) => Clip(name, c => c.SetCurve("Face", typeof(SkinnedMeshRenderer), "material._EmissionBlend", AnimationCurve.Constant(0, F, v)));
                var sm = Layer("KN Eye Glow").stateMachine;
                var off = State(sm, "Off", Blend("KN_EyeGlow_Off", 0f), 0); sm.defaultState = off;
                var on = State(sm, "On", Blend("KN_EyeGlow_On", 1f), 1);
                { var t = T(off, on); t.duration = 0.15f; t.AddCondition(AnimatorConditionMode.If, 0, EyeGlowParam); }
                { var t = T(off, on); t.duration = 0.15f; t.AddCondition(AnimatorConditionMode.Greater, 0, KemoNeonMageSetup.SpellParam); }
                { var t = T(on, off); t.duration = 0.3f; t.AddCondition(AnimatorConditionMode.IfNot, 0, EyeGlowParam); t.AddCondition(AnimatorConditionMode.Less, 1, KemoNeonMageSetup.SpellParam); }
            }
            EditorUtility.SetDirty(fx);

            // ---- MA
            var merge = root.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = fx; merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX; merge.pathMode = MergeAnimatorPathMode.Absolute; merge.matchAvatarWriteDefaults = true;
            var prm = root.AddComponent<ModularAvatarParameters>();
            prm.parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = AfterParam, syncType = ParameterSyncType.Int, defaultValue = 0, saved = true },
                new ParameterConfig { nameOrPrefix = DrawParam, syncType = ParameterSyncType.Bool, defaultValue = 0, saved = false },
                new ParameterConfig { nameOrPrefix = MirrorParam, syncType = ParameterSyncType.Bool, defaultValue = 0, saved = true },
                new ParameterConfig { nameOrPrefix = ClearParam, syncType = ParameterSyncType.Bool, defaultValue = 0, saved = false },
                new ParameterConfig { nameOrPrefix = EyeGlowParam, syncType = ParameterSyncType.Bool, defaultValue = 0, saved = true },
            };

            // ---- menu: inside ネオン演出
            var neonMenu = menuRoot.Find("ネオン演出") ?? throw new System.Exception("menu ネオン演出 not found");
            void Item(Transform parent, string label, VRCExpressionsMenu.Control.ControlType type, string param, float value)
            {
                var g = new GameObject(label); g.transform.SetParent(parent, false);
                g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
                { name = label, type = type, parameter = new VRCExpressionsMenu.Control.Parameter { name = param }, value = value };
            }
            Item(neonMenu, "ネオン残像 いつも", VRCExpressionsMenu.Control.ControlType.Toggle, AfterParam, 1);
            Item(neonMenu, "ネオン残像 浮遊・魔法中", VRCExpressionsMenu.Control.ControlType.Toggle, AfterParam, 2);
            var drawMenu = new GameObject("ネオン落書き"); drawMenu.transform.SetParent(neonMenu, false);
            var dmi = drawMenu.AddComponent<ModularAvatarMenuItem>();
            dmi.Control = new VRCExpressionsMenu.Control { name = "ネオン落書き", type = VRCExpressionsMenu.Control.ControlType.SubMenu }; dmi.MenuSource = SubmenuSource.Children;
            Item(drawMenu.transform, "落書きモード (右手人差し指)", VRCExpressionsMenu.Control.ControlType.Toggle, DrawParam, 1);
            Item(drawMenu.transform, "左右対称", VRCExpressionsMenu.Control.ControlType.Toggle, MirrorParam, 1);
            Item(drawMenu.transform, "全部消す", VRCExpressionsMenu.Control.ControlType.Button, ClearParam, 1);
            Item(neonMenu, "目の発光", VRCExpressionsMenu.Control.ControlType.Toggle, EyeGlowParam, 1);

            AssetDatabase.SaveAssets();
            return $"neonArt: afterimage on {body.name}, pen tip {tipPos - avatar.transform.position}";
        }
    }
}
