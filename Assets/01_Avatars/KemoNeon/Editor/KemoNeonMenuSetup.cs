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

        // line colour: hue radial starts at neon green; default saturation 0.7 reproduces the original green
        const float HueStart = 0.333f;
        const int HueSteps = 12;
        const float DefaultSat = 0.7f;

        // custom face sliders (radial puppets): parameter, menu label, blendshape ("@blush" = cheek colour layer)
        static readonly (string param, string label, string shape)[] FaceSliders =
        {
            ("KN_F_Blush", "頬染め", "@blush"),
            ("KN_F_EyeClose", "目を閉じる", "Fcl_EYE_Close"),
            ("KN_F_EyeJoy", "にっこり目", "Fcl_EYE_Joy"),
            ("KN_F_Smile", "口角", "Fcl_MTH_Fun"),
            ("KN_F_BrowAngry", "怒り眉", "Fcl_BRW_Angry"),
            ("KN_F_BrowSad", "困り眉", "Fcl_BRW_Sorrow"),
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

            // ---------------- line colour clips: hue wheel (full saturation) + white + black, nested as
            //   brightness( black .. saturation( white .. hue ) )  -> any colour from three radials
            AnimationClip ColorClip(string name, Color c, string file)
            {
                var clip = new AnimationClip { name = name };
                foreach (var (prop, val) in new[] { ("r", c.r), ("g", c.g), ("b", c.b), ("a", 1f) })
                    clip.SetCurve("Body", typeof(SkinnedMeshRenderer), "material._Color2nd." + prop, AnimationCurve.Constant(0, 1f / 60f, val));
                return SaveAsset(clip, $"{Dir}/Clips/{file}.anim");
            }
            var colorClips = new List<AnimationClip>();
            for (int i = 0; i <= HueSteps; i++)
            {
                float h = Mathf.Repeat(HueStart + (float)i / HueSteps, 1f);
                colorClips.Add(ColorClip("KN_Line_Hue" + i, Color.HSVToRGB(h, 1f, 1f), $"KN_Line_Hue_{i:00}"));
            }
            var whiteClip = ColorClip("KN_Line_White", Color.white, "KN_Line_White");
            var blackClip = ColorClip("KN_Line_Black", Color.black, "KN_Line_Black");

            // gaming: rainbow that keeps cycling
            var gamingClip = new AnimationClip { name = "KN_Line_Gaming" };
            {
                var cr = new AnimationCurve(); var cg = new AnimationCurve(); var cb = new AnimationCurve();
                const int keys = 24; const float period = 3f;
                for (int k = 0; k <= keys; k++)
                {
                    float t = period * k / keys;
                    var c = Color.HSVToRGB(Mathf.Repeat(HueStart + (float)k / keys, 1f), 0.9f, 1f);
                    cr.AddKey(t, c.r); cg.AddKey(t, c.g); cb.AddKey(t, c.b);
                }
                gamingClip.SetCurve("Body", typeof(SkinnedMeshRenderer), "material._Color2nd.r", cr);
                gamingClip.SetCurve("Body", typeof(SkinnedMeshRenderer), "material._Color2nd.g", cg);
                gamingClip.SetCurve("Body", typeof(SkinnedMeshRenderer), "material._Color2nd.b", cb);
                gamingClip.SetCurve("Body", typeof(SkinnedMeshRenderer), "material._Color2nd.a", AnimationCurve.Constant(0, period, 1f));
                var st = AnimationUtility.GetAnimationClipSettings(gamingClip); st.loopTime = true; AnimationUtility.SetAnimationClipSettings(gamingClip, st);
                SaveAsset(gamingClip, $"{Dir}/Clips/KN_Line_Gaming.anim");
            }

            // ---------------- FX controller
            var ctrlPath = Dir + "/KN_FX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null) AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.RemoveLayer(0);
            ctrl.AddParameter("KN_Expression", AnimatorControllerParameterType.Int);
            ctrl.AddParameter("KN_LineHue", AnimatorControllerParameterType.Float);
            ctrl.AddParameter(new AnimatorControllerParameter { name = "KN_LineSat", type = AnimatorControllerParameterType.Float, defaultFloat = DefaultSat });
            ctrl.AddParameter(new AnimatorControllerParameter { name = "KN_LineBright", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            ctrl.AddParameter("KN_FaceCustom", AnimatorControllerParameterType.Bool);
            foreach (var f in FaceSliders) ctrl.AddParameter(f.param, AnimatorControllerParameterType.Float);
            ctrl.AddParameter(new AnimatorControllerParameter { name = "KN_One", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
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

            // --- custom face layer: while KN_FaceCustom is on, neutral face + radial sliders (direct blend tree, additive weights)
            {
                var cLayer = new AnimatorControllerLayer { name = "KN Custom Face", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Custom Face" } };
                AssetDatabase.AddObjectToAsset(cLayer.stateMachine, ctrl);
                ctrl.AddLayer(cLayer);
                var csm = cLayer.stateMachine;
                var off = csm.AddState("Off", new Vector3(300, 0, 0)); off.writeDefaultValues = false; off.motion = null;
                csm.defaultState = off;
                var direct = new BlendTree { name = "KN Custom Face", blendType = BlendTreeType.Direct };
                AssetDatabase.AddObjectToAsset(direct, ctrl);
                var children = new List<ChildMotion> { new ChildMotion { motion = clips[0], directBlendParameter = "KN_One", timeScale = 1f } };
                foreach (var f in FaceSliders)
                {
                    var clip = new AnimationClip { name = "KN_Face_" + f.param };
                    if (f.shape == "@blush") clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "material._Color3rd.a", AnimationCurve.Constant(0, 1f / 60f, 0.55f));
                    else clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "blendShape." + f.shape, AnimationCurve.Constant(0, 1f / 60f, 100f));
                    children.Add(new ChildMotion { motion = SaveAsset(clip, $"{Dir}/Clips/KN_Face_{f.param}.anim"), directBlendParameter = f.param, timeScale = 1f });
                }
                direct.children = children.ToArray();
                var on = csm.AddState("Custom", new Vector3(300, 60, 0)); on.writeDefaultValues = false; on.motion = direct; Track(on, true);
                var tOn = off.AddTransition(on); tOn.hasExitTime = false; tOn.duration = 0.12f; tOn.AddCondition(AnimatorConditionMode.If, 0, "KN_FaceCustom");
                var tOff = on.AddTransition(off); tOff.hasExitTime = false; tOff.duration = 0.12f; tOff.AddCondition(AnimatorConditionMode.IfNot, 0, "KN_FaceCustom");
                // leaving custom: hand eye tracking back (the Off state writes nothing, lower layers take over)
                Track(off, false);
            }

            // --- neon effect layer: 0 steady, 1 slow pulse, 2 AudioLink, 3 gaming (rainbow, see line colour layer) (falls back to steady when the world has no AudioLink)
            var neonClips = new List<AnimationClip>();
            var neonModes = new[]
            {
                (name: "Steady", blinkX: 0f, blinkZ: 0f, audio: 0f),
                (name: "Pulse", blinkX: 0.7f, blinkZ: 2.0f, audio: 0f),
                (name: "AudioLink", blinkX: 0f, blinkZ: 0f, audio: 1f),
                (name: "Gaming", blinkX: 0f, blinkZ: 0f, audio: 0f),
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
            BlendTree Tree1D(string name, string param)
            {
                var bt = new BlendTree { name = name, blendType = BlendTreeType.Simple1D, blendParameter = param, useAutomaticThresholds = false };
                AssetDatabase.AddObjectToAsset(bt, ctrl);
                return bt;
            }
            var hueTree = Tree1D("KN Line Hue", "KN_LineHue");
            for (int i = 0; i < colorClips.Count; i++) hueTree.AddChild(colorClips[i], (float)i / HueSteps);
            var satTree = Tree1D("KN Line Saturation", "KN_LineSat");
            satTree.AddChild(whiteClip, 0f); satTree.AddChild(hueTree, 1f);
            var brightTree = Tree1D("KN Line Brightness", "KN_LineBright");
            brightTree.AddChild(blackClip, 0f); brightTree.AddChild(satTree, 1f);
            var ls = lineLayer.stateMachine.AddState("Line Color", new Vector3(300, 0, 0));
            ls.motion = brightTree; ls.writeDefaultValues = false;
            lineLayer.stateMachine.defaultState = ls;
            var gs = lineLayer.stateMachine.AddState("Gaming", new Vector3(300, 60, 0));
            gs.motion = gamingClip; gs.writeDefaultValues = false;
            var tg = ls.AddTransition(gs); tg.hasExitTime = false; tg.duration = 0.2f; tg.AddCondition(AnimatorConditionMode.Equals, 3, "KN_NeonMode");
            var tb = gs.AddTransition(ls); tb.hasExitTime = false; tb.duration = 0.2f; tb.AddCondition(AnimatorConditionMode.NotEqual, 3, "KN_NeonMode");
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
                new ParameterConfig { nameOrPrefix = "KN_LineSat", syncType = ParameterSyncType.Float, defaultValue = DefaultSat, saved = true },
                new ParameterConfig { nameOrPrefix = "KN_LineBright", syncType = ParameterSyncType.Float, defaultValue = 1, saved = true },
                new ParameterConfig { nameOrPrefix = "KN_FaceCustom", syncType = ParameterSyncType.Bool, defaultValue = 0, saved = false },
                new ParameterConfig { nameOrPrefix = "KN_One", syncType = ParameterSyncType.NotSynced, defaultValue = 1, localOnly = true },
            };
            foreach (var f in FaceSliders)
                prm.parameters.Add(new ParameterConfig { nameOrPrefix = f.param, syncType = ParameterSyncType.Float, defaultValue = 0, saved = false });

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
                var labels = new[] { "点灯", "ゆっくり脈打つ", "音に反応 (AudioLink)", "ゲーミング" };
                for (int i = 0; i < labels.Length; i++)
                {
                    var g = new GameObject(labels[i]); g.transform.SetParent(ng.transform, false);
                    var mi = g.AddComponent<ModularAvatarMenuItem>();
                    mi.Control = new VRCExpressionsMenu.Control { name = labels[i], type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_NeonMode" }, value = i };
                }
            }

            // custom face submenu (inside the expression submenu)
            {
                var cg = new GameObject("カスタム表情"); cg.transform.SetParent(expGo.transform, false); cg.transform.SetSiblingIndex(1);
                var cmi = cg.AddComponent<ModularAvatarMenuItem>();
                cmi.Control = new VRCExpressionsMenu.Control { name = "カスタム表情", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
                cmi.MenuSource = SubmenuSource.Children;
                var tg2 = new GameObject("カスタム表情ON"); tg2.transform.SetParent(cg.transform, false);
                tg2.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control { name = "カスタム表情ON", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_FaceCustom" }, value = 1 };
                foreach (var f in FaceSliders)
                {
                    var g = new GameObject(f.label); g.transform.SetParent(cg.transform, false);
                    g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control { name = f.label, type = VRCExpressionsMenu.Control.ControlType.RadialPuppet, subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = f.param } } };
                }
            }

            // neon colour submenu: hue / saturation / brightness radials
            {
                var lc = new GameObject("ネオンカラー"); lc.transform.SetParent(root.transform, false);
                var lmi = lc.AddComponent<ModularAvatarMenuItem>();
                lmi.Control = new VRCExpressionsMenu.Control { name = "ネオンカラー", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
                lmi.MenuSource = SubmenuSource.Children;
                foreach (var (label, param) in new[] { ("色相", "KN_LineHue"), ("彩度", "KN_LineSat"), ("明るさ", "KN_LineBright") })
                {
                    var g = new GameObject(label); g.transform.SetParent(lc.transform, false);
                    g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control { name = label, type = VRCExpressionsMenu.Control.ControlType.RadialPuppet, subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = param } } };
                }
            }

            // touch reactions (child of the menu root -> merged after the expression layers, listed inside this menu)
            var touch = KemoNeonTouchSetup.Build(avatar, root.transform, managed);

            AssetDatabase.SaveAssets();
            return touch + " | " + $"clips={clips.Count} hues={colorClips.Count} faceSliders={FaceSliders.Length} managedShapes={managed.Count}";
        }
    }
}
