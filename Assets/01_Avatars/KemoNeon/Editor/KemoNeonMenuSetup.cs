using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Builds the expression menu and the line-colour menu as a Modular Avatar prefab-style child object:
    ///   KemoNeon_Menu
    ///     (MA Merge Animator: FX with expression + line colour layers, MA Parameters, MA Menu Installer + submenu)
    ///     表情/...  toggles   (KN_Expression int)
    ///     ラインの色 radial   (KN_LineHue float, saved)
    /// Expressions that close the eyes switch eye tracking to animation so blinking does not fight them.
    /// </summary>
    public static class KemoNeonMenuSetup
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/Menu";

        class Exp
        {
            public string name; public Dictionary<string, float> shapes; public bool eyesAnimated;
            public Exp(string n, bool eyes, params object[] kv)
            {
                name = n; eyesAnimated = eyes; shapes = new Dictionary<string, float>();
                for (int i = 0; i < kv.Length; i += 2) shapes[(string)kv[i]] = System.Convert.ToSingle(kv[i + 1]);
            }
        }

        static readonly Exp[] Expressions =
        {
            // "@blush" = cheek blush strength (0..1) on the face material's colour layer
            new Exp("通常", false, "@blush", 0),
            new Exp("笑顔", true, "Fcl_ALL_Joy", 100, "@blush", 0.45f),
            new Exp("にっこり", true, "Fcl_EYE_Joy", 70, "Fcl_MTH_Joy", 45, "Fcl_BRW_Fun", 60, "@blush", 0.5f),
            new Exp("楽しい", false, "Fcl_ALL_Fun", 100, "@blush", 0.35f),
            new Exp("ウインク", true, "Fcl_EYE_Close_R", 100, "Fcl_MTH_Fun", 70, "Fcl_BRW_Fun", 50, "@blush", 0.35f),
            new Exp("怒り", false, "Fcl_ALL_Angry", 100, "@blush", 0),
            new Exp("悲しい", false, "Fcl_ALL_Sorrow", 100, "@blush", 0),
            new Exp("驚き", false, "Fcl_ALL_Surprised", 100, "@blush", 0),
            new Exp("ジト目", true, "Fcl_EYE_Close", 45, "Fcl_BRW_Angry", 35, "Fcl_MTH_Small", 40, "@blush", 0),
            new Exp("にやり", false, "Fcl_MTH_SkinFung_R", 100, "Fcl_MTH_Fun", 50, "Fcl_EYE_Fun", 40, "Fcl_BRW_Fun", 40, "@blush", 0.2f),
            new Exp("照れ", true, "Fcl_EYE_Joy", 45, "Fcl_MTH_Small", 45, "Fcl_BRW_Sorrow", 40, "@blush", 1.0f),
        };

        // hue wheel for the line colour (first entry = default neon green)
        static readonly (string name, Color c)[] LineColors =
        {
            ("Green", new Color(0.30f, 1.00f, 0.32f)),
            ("Cyan", new Color(0.20f, 0.95f, 1.00f)),
            ("Blue", new Color(0.25f, 0.45f, 1.00f)),
            ("Purple", new Color(0.70f, 0.30f, 1.00f)),
            ("Pink", new Color(1.00f, 0.30f, 0.80f)),
            ("Red", new Color(1.00f, 0.22f, 0.25f)),
            ("Orange", new Color(1.00f, 0.55f, 0.15f)),
            ("Yellow", new Color(1.00f, 0.95f, 0.25f)),
            ("White", new Color(1.00f, 1.00f, 1.00f)),
        };

        static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureDir(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        static T SaveAsset<T>(T obj, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        public static string Build(GameObject avatar)
        {
            EnsureDir(Dir + "/Clips");
            var face = avatar.transform.Find("Face").GetComponent<SkinnedMeshRenderer>();
            var managed = Expressions.SelectMany(e => e.shapes.Keys).Where(k => !k.StartsWith("@")).Distinct().ToList();

            // ---------------- expression clips
            var clips = new List<AnimationClip>();
            for (int i = 0; i < Expressions.Length; i++)
            {
                var e = Expressions[i];
                var clip = new AnimationClip { name = "KN_Exp_" + i };
                foreach (var s in managed)
                {
                    float v = e.shapes.TryGetValue(s, out var w) ? w : 0f;
                    clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "blendShape." + s, AnimationCurve.Constant(0, 1f / 60f, v));
                }
                float blush = e.shapes.TryGetValue("@blush", out var bv) ? bv : 0f;
                clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "material._Color3rd.a", AnimationCurve.Constant(0, 1f / 60f, blush * 0.55f));
                clips.Add(SaveAsset(clip, $"{Dir}/Clips/KN_Exp_{i:00}.anim"));
            }

            // ---------------- line colour clips (animate the colour layer of the clothes; shoes use a different layer)
            var colorClips = new List<AnimationClip>();
            for (int i = 0; i < LineColors.Length; i++)
            {
                var clip = new AnimationClip { name = "KN_Line_" + LineColors[i].name };
                var c = LineColors[i].c;
                foreach (var (prop, val) in new[] { ("r", c.r), ("g", c.g), ("b", c.b), ("a", 1f) })
                    clip.SetCurve("Body", typeof(SkinnedMeshRenderer), "material._Color2nd." + prop, AnimationCurve.Constant(0, 1f / 60f, val));
                colorClips.Add(SaveAsset(clip, $"{Dir}/Clips/KN_Line_{i:00}_{LineColors[i].name}.anim"));
            }

            // ---------------- FX controller
            var ctrlPath = Dir + "/KN_FX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null) AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.RemoveLayer(0);
            ctrl.AddParameter("KN_Expression", AnimatorControllerParameterType.Int);
            ctrl.AddParameter("KN_LineHue", AnimatorControllerParameterType.Float);
            ctrl.AddParameter(new AnimatorControllerParameter { name = "KN_GestureFace", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            ctrl.AddParameter("KN_NeonMode", AnimatorControllerParameterType.Int);
            ctrl.AddParameter("GestureLeft", AnimatorControllerParameterType.Int);   // VRChat built-in
            ctrl.AddParameter("GestureRight", AnimatorControllerParameterType.Int);  // VRChat built-in

            VRCAnimatorTrackingControl Track(AnimatorState st, bool eyesAnimated)
            {
                var tc = st.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                tc.trackingEyes = eyesAnimated ? VRC_AnimatorTrackingControl.TrackingType.Animation : VRC_AnimatorTrackingControl.TrackingType.Tracking;
                return tc;
            }

            // --- gesture expression layer (VRChat hand gestures; right hand has priority, then left hand)
            //     VRChat gesture ids: 1 Fist, 2 HandOpen, 3 FingerPoint, 4 Victory, 5 RockNRoll, 6 HandGun, 7 ThumbsUp
            var gestureToExp = new Dictionary<int, int> { { 1, 8 }, { 2, 7 }, { 3, 9 }, { 4, 1 }, { 5, 3 }, { 6, 4 }, { 7, 2 } };
            var gLayer = new AnimatorControllerLayer { name = "KN Gesture Expression", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Gesture Expression" } };
            AssetDatabase.AddObjectToAsset(gLayer.stateMachine, ctrl);
            ctrl.AddLayer(gLayer);
            var gsm = gLayer.stateMachine;
            var gNeutral = gsm.AddState("Neutral", new Vector3(300, 0, 0));
            gNeutral.motion = clips[0]; gNeutral.writeDefaultValues = false; Track(gNeutral, false);
            gsm.defaultState = gNeutral;
            {
                var t = gsm.AddAnyStateTransition(gNeutral); t.hasExitTime = false; t.duration = 0.1f; t.canTransitionToSelf = false;
                t.AddCondition(AnimatorConditionMode.IfNot, 0, "KN_GestureFace");
                var t2 = gsm.AddAnyStateTransition(gNeutral); t2.hasExitTime = false; t2.duration = 0.1f; t2.canTransitionToSelf = false;
                t2.AddCondition(AnimatorConditionMode.If, 0, "KN_GestureFace");
                t2.AddCondition(AnimatorConditionMode.Equals, 0, "GestureRight");
                t2.AddCondition(AnimatorConditionMode.Equals, 0, "GestureLeft");
            }
            int row = 1;
            foreach (var kv in gestureToExp)
            {
                var e = Expressions[kv.Value];
                var st = gsm.AddState("G" + kv.Key + " " + e.name, new Vector3(300, 60 * row++, 0));
                st.motion = clips[kv.Value]; st.writeDefaultValues = false; Track(st, e.eyesAnimated);
                var tr = gsm.AddAnyStateTransition(st); tr.hasExitTime = false; tr.duration = 0.1f; tr.canTransitionToSelf = false;
                tr.AddCondition(AnimatorConditionMode.If, 0, "KN_GestureFace");
                tr.AddCondition(AnimatorConditionMode.Equals, kv.Key, "GestureRight");
                var tl = gsm.AddAnyStateTransition(st); tl.hasExitTime = false; tl.duration = 0.1f; tl.canTransitionToSelf = false;
                tl.AddCondition(AnimatorConditionMode.If, 0, "KN_GestureFace");
                tl.AddCondition(AnimatorConditionMode.Equals, 0, "GestureRight");
                tl.AddCondition(AnimatorConditionMode.Equals, kv.Key, "GestureLeft");
            }

            // --- menu expression layer (overrides gestures while a menu expression is selected)
            var expLayer = new AnimatorControllerLayer { name = "KN Expression", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Expression" } };
            AssetDatabase.AddObjectToAsset(expLayer.stateMachine, ctrl);
            ctrl.AddLayer(expLayer);
            var sm = expLayer.stateMachine;
            for (int i = 0; i < Expressions.Length; i++)
            {
                var st = sm.AddState(i == 0 ? "Off (gesture)" : Expressions[i].name, new Vector3(300, 60 * i, 0));
                st.writeDefaultValues = false;
                if (i == 0) st.motion = null;          // writes nothing -> the gesture layer shows through
                else { st.motion = clips[i]; Track(st, Expressions[i].eyesAnimated); }
                var t = sm.AddAnyStateTransition(st);
                t.hasExitTime = false; t.duration = 0.12f; t.canTransitionToSelf = false;
                t.AddCondition(AnimatorConditionMode.Equals, i, "KN_Expression");
                if (i == 0) sm.defaultState = st;
            }

            // --- neon effect layer: 0 steady, 1 slow pulse, 2 AudioLink (falls back to steady when the world has no AudioLink)
            var neonClips = new List<AnimationClip>();
            var neonModes = new[]
            {
                (name: "Steady", blinkX: 0f, blinkZ: 0f, audio: 0f),
                (name: "Pulse", blinkX: 0.7f, blinkZ: 2.0f, audio: 0f),
                (name: "AudioLink", blinkX: 0f, blinkZ: 0f, audio: 1f),
            };
            foreach (var nm in neonModes)
            {
                var clip = new AnimationClip { name = "KN_Neon_" + nm.name };
                void C(string prop, float v) => clip.SetCurve("Body", typeof(SkinnedMeshRenderer), prop, AnimationCurve.Constant(0, 1f / 60f, v));
                C("material._EmissionBlink.x", nm.blinkX); C("material._EmissionBlink.y", 0f); C("material._EmissionBlink.z", nm.blinkZ); C("material._EmissionBlink.w", 0f);
                C("material._UseAudioLink", nm.audio); C("material._AudioLink2Emission", nm.audio);
                neonClips.Add(SaveAsset(clip, $"{Dir}/Clips/KN_Neon_{nm.name}.anim"));
            }
            var nLayer = new AnimatorControllerLayer { name = "KN Neon", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Neon" } };
            AssetDatabase.AddObjectToAsset(nLayer.stateMachine, ctrl);
            ctrl.AddLayer(nLayer);
            for (int i = 0; i < neonClips.Count; i++)
            {
                var st = nLayer.stateMachine.AddState(neonModes[i].name, new Vector3(300, 60 * i, 0));
                st.motion = neonClips[i]; st.writeDefaultValues = false;
                var t = nLayer.stateMachine.AddAnyStateTransition(st); t.hasExitTime = false; t.duration = 0f; t.canTransitionToSelf = false;
                t.AddCondition(AnimatorConditionMode.Equals, i, "KN_NeonMode");
                if (i == 0) nLayer.stateMachine.defaultState = st;
            }

            // line colour layer (1D blend tree over the colour wheel)
            var lineLayer = new AnimatorControllerLayer { name = "KN Line Color", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Line Color" } };
            AssetDatabase.AddObjectToAsset(lineLayer.stateMachine, ctrl);
            ctrl.AddLayer(lineLayer);
            var tree = new BlendTree { name = "KN Line Hue", blendType = BlendTreeType.Simple1D, blendParameter = "KN_LineHue", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(tree, ctrl);
            for (int i = 0; i < colorClips.Count; i++) tree.AddChild(colorClips[i], (float)i / (colorClips.Count - 1));
            var ls = lineLayer.stateMachine.AddState("Line Color", new Vector3(300, 0, 0));
            ls.motion = tree; ls.writeDefaultValues = false;
            lineLayer.stateMachine.defaultState = ls;
            EditorUtility.SetDirty(ctrl);

            // ---------------- MA objects
            var old = avatar.transform.Find("KemoNeon_Menu");
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var root = new GameObject("KemoNeon_Menu");
            Undo.RegisterCreatedObjectUndo(root, "KemoNeon menu");
            root.transform.SetParent(avatar.transform, false);

            var merge = root.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = ctrl;
            merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute;
            merge.matchAvatarWriteDefaults = true;

            var prm = root.AddComponent<ModularAvatarParameters>();
            prm.parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = "KN_Expression", syncType = ParameterSyncType.Int, defaultValue = 0, saved = false },
                new ParameterConfig { nameOrPrefix = "KN_LineHue", syncType = ParameterSyncType.Float, defaultValue = 0, saved = true },
                new ParameterConfig { nameOrPrefix = "KN_GestureFace", syncType = ParameterSyncType.Bool, defaultValue = 1, saved = true },
                new ParameterConfig { nameOrPrefix = "KN_NeonMode", syncType = ParameterSyncType.Int, defaultValue = 0, saved = true },
            };

            root.AddComponent<ModularAvatarMenuInstaller>();
            var top = root.AddComponent<ModularAvatarMenuItem>();
            top.Control = new VRCExpressionsMenu.Control { name = "ケモねおん", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
            top.MenuSource = SubmenuSource.Children;

            // expressions submenu
            var expGo = new GameObject("表情"); expGo.transform.SetParent(root.transform, false);
            var expMenu = expGo.AddComponent<ModularAvatarMenuItem>();
            expMenu.Control = new VRCExpressionsMenu.Control { name = "表情", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
            expMenu.MenuSource = SubmenuSource.Children;
            for (int i = 1; i < Expressions.Length; i++)
            {
                var g = new GameObject(Expressions[i].name); g.transform.SetParent(expGo.transform, false);
                var mi = g.AddComponent<ModularAvatarMenuItem>();
                mi.Control = new VRCExpressionsMenu.Control
                {
                    name = Expressions[i].name,
                    type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_Expression" },
                    value = i,
                };
            }

            // gesture expression on/off (inside the expression submenu)
            {
                var g = new GameObject("ジェスチャー表情"); g.transform.SetParent(expGo.transform, false); g.transform.SetAsFirstSibling();
                var mi = g.AddComponent<ModularAvatarMenuItem>();
                mi.Control = new VRCExpressionsMenu.Control { name = "ジェスチャー表情", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_GestureFace" }, value = 1 };
            }

            // neon effect submenu
            {
                var ng = new GameObject("ネオン演出"); ng.transform.SetParent(root.transform, false);
                var nmi = ng.AddComponent<ModularAvatarMenuItem>();
                nmi.Control = new VRCExpressionsMenu.Control { name = "ネオン演出", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
                nmi.MenuSource = SubmenuSource.Children;
                var labels = new[] { "点灯", "ゆっくり脈打つ", "音に反応 (AudioLink)" };
                for (int i = 0; i < labels.Length; i++)
                {
                    var g = new GameObject(labels[i]); g.transform.SetParent(ng.transform, false);
                    var mi = g.AddComponent<ModularAvatarMenuItem>();
                    mi.Control = new VRCExpressionsMenu.Control { name = labels[i], type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_NeonMode" }, value = i };
                }
            }

            // line colour radial
            var lc = new GameObject("ラインの色"); lc.transform.SetParent(root.transform, false);
            var lmi = lc.AddComponent<ModularAvatarMenuItem>();
            lmi.Control = new VRCExpressionsMenu.Control
            {
                name = "ラインの色",
                type = VRCExpressionsMenu.Control.ControlType.RadialPuppet,
                subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = "KN_LineHue" } },
            };

            AssetDatabase.SaveAssets();
            return $"clips={clips.Count} lineColors={colorClips.Count} managedShapes={managed.Count}";
        }
    }
}
