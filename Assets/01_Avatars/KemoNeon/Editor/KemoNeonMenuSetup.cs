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

        /// <summary>
        /// VRChat's blink shape (descriptor eyelid blendshape 0). The FX layer must never bind it: once any clip in the
        /// controller animates it, the animator writes it every frame and the avatar stops blinking.  Closed eyes use
        /// Fcl_EYE_Close_L + Fcl_EYE_Close_R instead.
        /// </summary>
        public const string BlinkShape = "Fcl_EYE_Close";

        class Exp
        {
            public string name; public Dictionary<string, float> shapes;
            // any expression that reshapes the eyes takes the eyelids over from tracking, otherwise blinking stacks on top of it
            public bool eyesAnimated => shapes.Keys.Any(k => k.StartsWith("Fcl_EYE_") || k.StartsWith("Fcl_ALL_"));
            public Exp(string n, params object[] kv)
            {
                name = n; shapes = new Dictionary<string, float>();
                for (int i = 0; i < kv.Length; i += 2) shapes[(string)kv[i]] = System.Convert.ToSingle(kv[i + 1]);
            }
        }

        // Notes on this face: the combined Fcl_EYE_Joy is empty, so Fcl_ALL_Joy only moves mouth/brows (eyes need Fcl_EYE_Joy_L/R).
        // The hair covers the right eye, so one-eye expressions use the visible left eye.
        static readonly Exp[] Expressions =
        {
            // "@blush" = cheek blush strength (0..1) on the face material's colour layer
            new Exp("通常", "@blush", 0),
            new Exp("笑顔", "Fcl_ALL_Joy", 100, "Fcl_EYE_Joy_L", 100, "Fcl_EYE_Joy_R", 100, "@blush", 0.45f),
            new Exp("にっこり", "Fcl_EYE_Joy_L", 70, "Fcl_EYE_Joy_R", 70, "Fcl_MTH_Joy", 45, "Fcl_BRW_Fun", 60, "@blush", 0.5f),
            new Exp("楽しい", "Fcl_ALL_Fun", 100, "@blush", 0.35f),
            new Exp("ウインク", "Fcl_EYE_Close_L", 100, "Fcl_MTH_Fun", 60, "Fcl_BRW_Fun", 50, "@blush", 0.35f),
            new Exp("怒り", "Fcl_ALL_Angry", 100, "@blush", 0),
            new Exp("悲しい", "Fcl_ALL_Sorrow", 100, "@blush", 0),
            new Exp("驚き", "Fcl_ALL_Surprised", 100, "@blush", 0),
            new Exp("ジト目", "Fcl_EYE_Close_L", 40, "Fcl_EYE_Close_R", 40, "Fcl_BRW_Angry", 35, "Fcl_MTH_Small", 40, "@blush", 0),
            new Exp("にやり", "Fcl_MTH_SkinFung_R", 100, "Fcl_MTH_Fun", 50, "Fcl_EYE_Fun", 40, "Fcl_BRW_Fun", 40, "@blush", 0.2f),
            new Exp("照れ", "Fcl_EYE_Joy_L", 55, "Fcl_EYE_Joy_R", 55, "Fcl_MTH_Small", 45, "Fcl_BRW_Sorrow", 40, "@blush", 1.0f),
            // ---- added variations (indices 11+; gesture mapping below only uses 1..9)
            new Exp("ほほえみ", "Fcl_EYE_Joy_L", 30, "Fcl_EYE_Joy_R", 30, "Fcl_MTH_Joy", 35, "Fcl_BRW_Joy", 40, "@blush", 0.2f),
            new Exp("大笑い", "Fcl_EYE_Joy_L", 100, "Fcl_EYE_Joy_R", 100, "Fcl_MTH_Fun", 100, "Fcl_MTH_A", 35, "Fcl_BRW_Fun", 70, "@blush", 0.5f),
            new Exp("ドヤ顔", "Fcl_EYE_Close_L", 30, "Fcl_EYE_Close_R", 30, "Fcl_MTH_Fun", 45, "Fcl_BRW_Joy", 70, "@blush", 0.1f),
            new Exp("ぷんぷん", "Fcl_EYE_Angry", 40, "Fcl_BRW_Angry", 70, "Fcl_MTH_Small", 70, "@blush", 0.45f),
            new Exp("むすっ", "Fcl_EYE_Close_L", 25, "Fcl_EYE_Close_R", 25, "Fcl_BRW_Angry", 30, "Fcl_MTH_Angry", 60, "@blush", 0),
            new Exp("困り顔", "Fcl_EYE_Sorrow", 30, "Fcl_BRW_Sorrow", 80, "Fcl_MTH_Sorrow", 40, "@blush", 0.1f),
            new Exp("泣き", "Fcl_EYE_Close_L", 70, "Fcl_EYE_Close_R", 70, "Fcl_BRW_Sorrow", 100, "Fcl_MTH_Sorrow", 80, "@blush", 0.6f),
            new Exp("はわわ", "Fcl_EYE_Surprised", 50, "Fcl_BRW_Sorrow", 70, "Fcl_MTH_Surprised", 60, "@blush", 0.8f),
            new Exp("眠い", "Fcl_EYE_Close_L", 65, "Fcl_EYE_Close_R", 65, "Fcl_BRW_Sorrow", 30, "Fcl_MTH_Small", 30, "@blush", 0),
            new Exp("キリッ", "Fcl_EYE_Angry", 40, "Fcl_BRW_Angry", 45, "Fcl_MTH_Small", 20, "@blush", 0),
            // ---- 喜怒哀楽 variations (indices 21+; existing indices stay so gestures and saved menus keep working)
            new Exp("キラキラ", "Fcl_EYE_Spread", 45, "Fcl_MTH_Joy", 80, "Fcl_BRW_Joy", 80, "@blush", 0.5f),
            new Exp("デレデレ", "Fcl_EYE_Joy_L", 80, "Fcl_EYE_Joy_R", 80, "Fcl_MTH_Fun", 70, "Fcl_BRW_Sorrow", 35, "@blush", 1.0f),
            new Exp("ドキドキ", "Fcl_EYE_Surprised", 30, "Fcl_BRW_Sorrow", 30, "Fcl_MTH_Small", 60, "@blush", 1.0f),
            new Exp("激怒", "Fcl_EYE_Angry", 100, "Fcl_BRW_Angry", 100, "Fcl_MTH_A", 55, "Fcl_MTH_Angry", 45, "Fcl_HA_Fung1", 100, "@blush", 0.3f),
            new Exp("ガルル", "Fcl_EYE_Angry", 80, "Fcl_BRW_Angry", 90, "Fcl_MTH_I", 80, "Fcl_HA_Fung2", 100, "@blush", 0),
            new Exp("不機嫌", "Fcl_EYE_Close_L", 45, "Fcl_EYE_Close_R", 45, "Fcl_BRW_Angry", 50, "Fcl_MTH_Down", 70, "@blush", 0),
            new Exp("冷たい目", "Fcl_EYE_Angry", 50, "Fcl_EYE_Highlight_Hide", 100, "Fcl_BRW_Angry", 40, "Fcl_MTH_Close", 60, "@blush", 0),
            new Exp("しょんぼり", "Fcl_EYE_Sorrow", 60, "Fcl_BRW_Sorrow", 100, "Fcl_MTH_Down", 50, "@blush", 0),
            new Exp("うるうる", "Fcl_EYE_Sorrow", 30, "Fcl_EYE_Spread", 30, "Fcl_BRW_Sorrow", 90, "Fcl_MTH_Sorrow", 60, "@blush", 0.6f),
            new Exp("ぐすん", "Fcl_EYE_Close_L", 55, "Fcl_EYE_Close_R", 55, "Fcl_BRW_Sorrow", 100, "Fcl_MTH_Sorrow", 100, "Fcl_MTH_Small", 40, "@blush", 0.7f),
            new Exp("絶望", "Fcl_EYE_Highlight_Hide", 100, "Fcl_EYE_Sorrow", 40, "Fcl_BRW_Sorrow", 70, "Fcl_MTH_Small", 50, "@blush", 0),
            new Exp("がっかり", "Fcl_EYE_Close_L", 35, "Fcl_EYE_Close_R", 35, "Fcl_BRW_Sorrow", 60, "Fcl_MTH_Sorrow", 40, "Fcl_MTH_Down", 40, "@blush", 0),
            new Exp("わくわく", "Fcl_EYE_Spread", 40, "Fcl_MTH_Joy", 80, "Fcl_MTH_A", 30, "Fcl_BRW_Joy", 70, "@blush", 0.4f),
            new Exp("ノリノリ", "Fcl_EYE_Fun", 80, "Fcl_MTH_Fun", 100, "Fcl_MTH_A", 40, "Fcl_BRW_Fun", 80, "@blush", 0.3f),
            new Exp("いたずら", "Fcl_EYE_Close_L", 100, "Fcl_MTH_SkinFung_L", 100, "Fcl_HA_Fung1", 60, "Fcl_BRW_Fun", 50, "@blush", 0.2f),
            new Exp("ルンルン", "Fcl_EYE_Joy_L", 100, "Fcl_EYE_Joy_R", 100, "Fcl_MTH_U", 60, "Fcl_BRW_Joy", 60, "@blush", 0.35f),
            new Exp("白目", "Fcl_EYE_Iris_Hide", 100, "Fcl_EYE_Spread", 60, "Fcl_BRW_Surprised", 100, "Fcl_MTH_Large", 60, "@blush", 0),
            new Exp("ぽかーん", "Fcl_EYE_Spread", 30, "Fcl_BRW_Surprised", 60, "Fcl_MTH_O", 70, "@blush", 0),
        };

        /// <summary>Expression menu by mood (喜怒哀楽 + その他); the pet (使い魔) shows the same mood.</summary>
        static readonly (string label, KemoNeonPet.Mood mood, string[] names)[] Categories =
        {
            ("喜", KemoNeonPet.Mood.Joy, new[] { "笑顔", "にっこり", "ほほえみ", "大笑い", "照れ", "キラキラ", "デレデレ", "ドキドキ" }),
            ("怒", KemoNeonPet.Mood.Anger, new[] { "怒り", "ぷんぷん", "むすっ", "ジト目", "激怒", "ガルル", "不機嫌", "冷たい目" }),
            ("哀", KemoNeonPet.Mood.Sorrow, new[] { "悲しい", "困り顔", "泣き", "しょんぼり", "うるうる", "ぐすん", "絶望", "がっかり" }),
            ("楽", KemoNeonPet.Mood.Fun, new[] { "楽しい", "ウインク", "にやり", "ドヤ顔", "わくわく", "ノリノリ", "いたずら", "ルンルン" }),
            ("驚・他", KemoNeonPet.Mood.Surprise, new[] { "驚き", "はわわ", "白目", "ぽかーん", "眠い", "キリッ" }),
        };

        /// <summary>Hand gesture (VRChat id: 1 Fist, 2 HandOpen, 3 FingerPoint, 4 Victory, 5 RockNRoll, 6 HandGun, 7 ThumbsUp) -> expression index.</summary>
        public static readonly Dictionary<int, int> GestureToExpression = new Dictionary<int, int> { { 1, 8 }, { 2, 7 }, { 3, 9 }, { 4, 1 }, { 5, 3 }, { 6, 4 }, { 7, 2 } };

        /// <summary>(expression index, pet mood) for every menu expression except 通常.</summary>
        public static List<(int index, KemoNeonPet.Mood mood)> PetMoods()
        {
            var list = new List<(int, KemoNeonPet.Mood)>();
            foreach (var (_, mood, names) in Categories)
                foreach (var n in names)
                {
                    int i = System.Array.FindIndex(Expressions, e => e.name == n);
                    var m = n == "眠い" ? KemoNeonPet.Mood.Sleep : n == "キリッ" ? KemoNeonPet.Mood.Neutral : mood;
                    list.Add((i, m));
                }
            return list;
        }

        // faces while casting (KN_Mage): a focused face for the magic spells, a cold, menacing grin for 伏魔御厨子
        static readonly (Exp face, int from, int to)[] SpellFaces =
        {
            (new Exp("詠唱", "Fcl_EYE_Angry", 30, "Fcl_BRW_Angry", 55, "Fcl_MTH_Small", 35, "Fcl_MTH_Close", 40, "@blush", 0), 1, KemoNeonMageSetup.FirstSukunaSpell - 1),
            (new Exp("冷笑", "Fcl_EYE_Angry", 75, "Fcl_EYE_Close_L", 22, "Fcl_EYE_Close_R", 22, "Fcl_BRW_Angry", 100,
                     "Fcl_MTH_Fun", 40, "Fcl_MTH_I", 60, "Fcl_MTH_SkinFung", 100, "@blush", 0), KemoNeonMageSetup.FirstSukunaSpell, 99),
        };

        // line colour: hue radial starts at neon green; default saturation 0.7 reproduces the original green
        const float HueStart = 0.333f;
        const int HueSteps = 12;
        const float DefaultSat = 0.7f;

        // "ゆっくり脈打つ": one breath every PulsePeriod seconds, dimming the line colour by PulseDepth at the bottom
        const float PulsePeriod = 2.4f;
        const float PulseDepth = 0.85f;

        // custom face sliders (radial puppets): parameter, menu label, blendshape ("@blush" = cheek colour layer)
        static readonly (string param, string label, string shape)[] FaceSliders =
        {
            ("KN_F_Blush", "頬染め", "@blush"),
            ("KN_F_EyeClose", "目を閉じる", "Fcl_EYE_Close_L|Fcl_EYE_Close_R"),   // not Fcl_EYE_Close: that is the blink shape
            ("KN_F_EyeJoy", "にっこり目", "Fcl_EYE_Joy_L|Fcl_EYE_Joy_R"),   // the combined Fcl_EYE_Joy is empty on this face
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

        /// <summary>
        /// Cheek blush = colour layer 3 of the face skin. Animating only ".a" makes Unity write r,g,b = 0 (black smudge),
        /// so every clip writes the whole colour. The property block hits all face materials; only the skin uses layer 3.
        /// </summary>
        public static void SetBlush(AnimationClip clip, Color rgb, float alpha)
        {
            foreach (var (ch, v) in new[] { ("r", rgb.r), ("g", rgb.g), ("b", rgb.b), ("a", alpha) })
                clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "material._Color3rd." + ch, AnimationCurve.Constant(0, 1f / 60f, v));
        }

        public static Color BlushColor(SkinnedMeshRenderer face)
        {
            foreach (var m in face.sharedMaterials)
                if (m != null && m.HasProperty("_UseMain3rdTex") && m.GetFloat("_UseMain3rdTex") > 0.5f) { var c = m.GetColor("_Color3rd"); c.a = 1f; return c; }
            return new Color(1f, 0.52f, 0.58f);
        }

        const string AvatarPrefabGuid = "a4ee0b3e32d9c7b4ea441974e58338d9";   // ケモねおんV4_VRChat.prefab

        /// <summary>Regenerates clips, FX controllers, face icons and the MA menu inside the avatar prefab.</summary>
        [MenuItem("Tools/KemoNeon/Rebuild Menu, Face and Icons")]
        public static void RebuildPrefab()
        {
            var path = AssetDatabase.GUIDToAssetPath(AvatarPrefabGuid);
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var result = Build(root);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log("[KemoNeon] rebuilt " + path + " : " + result);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        public static string Build(GameObject avatar)
        {
            EnsureDir(Dir + "/Clips");
            var face = avatar.transform.Find("Face").GetComponent<SkinnedMeshRenderer>();
            var blushColor = BlushColor(face);
            // all shapes any face layer writes (presets, custom sliders, touch reactions): the neutral clip resets every one of them,
            // otherwise a shape only some layer uses would stay stuck after that layer stops writing it (write defaults off)
            var managed = Expressions.SelectMany(e => e.shapes.Keys)
                .Concat(FaceSliders.SelectMany(f => f.shape.Split('|')))
                .Concat(KemoNeonTouchSetup.AllShapes)
                .Concat(SpellFaces.SelectMany(f => f.face.shapes.Keys))
                .Where(k => !k.StartsWith("@")).Distinct().ToList();
            if (managed.Contains(BlinkShape))
                throw new System.InvalidOperationException(BlinkShape + " is the blink shape; animating it in FX stops blinking. Use Fcl_EYE_Close_L/_R.");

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
                SetBlush(clip, blushColor, blush * 0.55f);
                clips.Add(SaveAsset(clip, $"{Dir}/Clips/KN_Exp_{i:00}.anim"));
            }

            // ---------------- line colour clips: hue wheel (full saturation) + white + black, nested as
            //   brightness( black .. saturation( white .. hue ) )  -> any colour from three radials
            AnimationClip ColorClip(string name, Color c, string file)
            {
                var clip = new AnimationClip { name = name };
                foreach (var (prop, val) in new[] { ("r", c.r), ("g", c.g), ("b", c.b), ("a", 1f) })
                    clip.SetCurve("Body", typeof(SkinnedMeshRenderer), "material._Color2nd." + prop, AnimationCurve.Constant(0, 1f / 60f, val));
                // neon afterimage / pens take the same colour as start colour of new particles
                KemoNeonNeonArt.AddColorCurves(clip, AnimationCurve.Constant(0, 1f / 60f, c.r), AnimationCurve.Constant(0, 1f / 60f, c.g), AnimationCurve.Constant(0, 1f / 60f, c.b), 1f / 60f);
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
                KemoNeonNeonArt.AddColorCurves(gamingClip, cr, cg, cb, period);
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
            ctrl.AddParameter("KN_PulseDim", AnimatorControllerParameterType.Float);   // animated by the Pulse clip (local, not synced)
            ctrl.AddParameter("GestureLeft", AnimatorControllerParameterType.Int);   // VRChat built-in
            ctrl.AddParameter("GestureRight", AnimatorControllerParameterType.Int);  // VRChat built-in
            ctrl.AddParameter(KemoNeonMageSetup.SpellParam, AnimatorControllerParameterType.Int);

            VRCAnimatorTrackingControl Track(AnimatorState st, bool eyesAnimated)
            {
                var tc = st.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                tc.trackingEyes = eyesAnimated ? VRC_AnimatorTrackingControl.TrackingType.Animation : VRC_AnimatorTrackingControl.TrackingType.Tracking;
                return tc;
            }

            // --- ONE face layer for everything that drives the face.  With write-defaults off, a layer whose current state has no
            //     motion keeps holding its last values, so separate "override" layers would freeze the face after they turn off.
            //     Priority: touch reaction > casting face > custom face > menu expression > hand gesture > neutral (conditions are mutually exclusive).
            var touches = KemoNeonTouchSetup.Reactions.ToList();
            foreach (var z in touches) ctrl.AddParameter(z.param, AnimatorControllerParameterType.Float);
            var fLayer = new AnimatorControllerLayer { name = "KN Face", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Face" } };
            AssetDatabase.AddObjectToAsset(fLayer.stateMachine, ctrl);
            ctrl.AddLayer(fLayer);
            var fsm = fLayer.stateMachine;
            const float TouchOn = 0.05f;

            AnimatorStateTransition AnyT(AnimatorState to, float dur)
            {
                var t = fsm.AddAnyStateTransition(to); t.hasExitTime = false; t.duration = dur; t.canTransitionToSelf = false;
                return t;
            }
            void NoTouch(AnimatorStateTransition t, int upTo)
            {
                for (int i = 0; i < upTo; i++) t.AddCondition(AnimatorConditionMode.Less, TouchOn, touches[i].param);
            }
            void Base(AnimatorStateTransition t, bool custom, int expression)
            {
                NoTouch(t, touches.Count);
                t.AddCondition(AnimatorConditionMode.Less, 1, KemoNeonMageSetup.SpellParam);
                t.AddCondition(custom ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, "KN_FaceCustom");
                if (!custom) t.AddCondition(AnimatorConditionMode.Equals, expression, "KN_Expression");
            }

            // neutral
            var neutral = fsm.AddState("Neutral", new Vector3(300, 0, 0));
            neutral.motion = clips[0]; neutral.writeDefaultValues = false; Track(neutral, false);
            fsm.defaultState = neutral;

            // 1) touch reactions (proximity blends neutral -> reaction)
            for (int i = 0; i < touches.Count; i++)
            {
                var z = touches[i];
                var react = new AnimationClip { name = "KN_Touch_" + z.key };
                foreach (var sname in managed)
                    react.SetCurve("Face", typeof(SkinnedMeshRenderer), "blendShape." + sname, AnimationCurve.Constant(0, 1f / 60f, z.face.TryGetValue(sname, out var tv) ? tv : 0f));
                SetBlush(react, blushColor, (z.face.TryGetValue("@blush", out var touchBlush) ? touchBlush : 0f) * 0.55f);
                SaveAsset(react, $"{Dir}/Clips/KN_Touch_{z.key}.anim");
                var tree = new BlendTree { name = "KN Touch " + z.key, blendType = BlendTreeType.Simple1D, blendParameter = z.param, useAutomaticThresholds = false };
                AssetDatabase.AddObjectToAsset(tree, ctrl);
                tree.AddChild(clips[0], 0f); tree.AddChild(react, 0.45f);
                var st = fsm.AddState("Touch " + z.label, new Vector3(650, 60 * i, 0));
                st.motion = tree; st.writeDefaultValues = false; Track(st, true);
                var t = AnyT(st, 0.15f);
                NoTouch(t, i);
                t.AddCondition(AnimatorConditionMode.Greater, TouchOn, z.param);
            }

            // 1b) casting faces (while a spell plays)
            for (int i = 0; i < SpellFaces.Length; i++)
            {
                var (e, from, to) = SpellFaces[i];
                var clip = new AnimationClip { name = "KN_Spell_" + e.name };
                foreach (var sname in managed)
                    clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "blendShape." + sname, AnimationCurve.Constant(0, 1f / 60f, e.shapes.TryGetValue(sname, out var sv) ? sv : 0f));
                SetBlush(clip, blushColor, 0f);
                SaveAsset(clip, $"{Dir}/Clips/KN_Spell_{i}.anim");
                var st = fsm.AddState("Spell " + e.name, new Vector3(650, -80 - 60 * i, 0));
                st.motion = clip; st.writeDefaultValues = false; Track(st, true);
                var t = AnyT(st, 0.2f);
                NoTouch(t, touches.Count);
                t.AddCondition(AnimatorConditionMode.Greater, from - 1, KemoNeonMageSetup.SpellParam);
                t.AddCondition(AnimatorConditionMode.Less, to + 1, KemoNeonMageSetup.SpellParam);
            }

            // 2) custom face: neutral + radial sliders (direct blend tree = weighted SUM, so every child writes every channel it touches)
            {
                var direct = new BlendTree { name = "KN Custom Face", blendType = BlendTreeType.Direct };
                AssetDatabase.AddObjectToAsset(direct, ctrl);
                var children = new List<ChildMotion> { new ChildMotion { motion = clips[0], directBlendParameter = "KN_One", timeScale = 1f } };
                foreach (var f in FaceSliders)
                {
                    var clip = new AnimationClip { name = "KN_Face_" + f.param };
                    // the base clip carries the blush colour; children add 0 to r,g,b (otherwise their default colour gets summed in)
                    // a property missing from a child is summed in with an undefined "default", so each child writes every channel
                    SetBlush(clip, Color.black, f.shape == "@blush" ? 0.55f : 0f);
                    var own = f.shape.Split('|');
                    foreach (var shp in managed)
                        clip.SetCurve("Face", typeof(SkinnedMeshRenderer), "blendShape." + shp, AnimationCurve.Constant(0, 1f / 60f, own.Contains(shp) ? 100f : 0f));
                    children.Add(new ChildMotion { motion = SaveAsset(clip, $"{Dir}/Clips/KN_Face_{f.param}.anim"), directBlendParameter = f.param, timeScale = 1f });
                }
                direct.children = children.ToArray();
                var st = fsm.AddState("Custom", new Vector3(650, 60 * touches.Count, 0));
                st.motion = direct; st.writeDefaultValues = false; Track(st, true);
                Base(AnyT(st, 0.12f), true, 0);
            }

            // 3) menu expressions
            for (int i = 1; i < Expressions.Length; i++)
            {
                var st = fsm.AddState("Menu " + Expressions[i].name, new Vector3(1000, 60 * i, 0));
                st.motion = clips[i]; st.writeDefaultValues = false; Track(st, Expressions[i].eyesAnimated);
                Base(AnyT(st, 0.12f), false, i);
            }

            // 4) hand gestures (right hand first, then left).  VRChat ids: 1 Fist, 2 HandOpen, 3 FingerPoint, 4 Victory, 5 RockNRoll, 6 HandGun, 7 ThumbsUp
            var gestureToExp = GestureToExpression;
            int row = 0;
            foreach (var kv in gestureToExp)
            {
                var e = Expressions[kv.Value];
                var st = fsm.AddState("Gesture" + kv.Key + " " + e.name, new Vector3(1350, 60 * row++, 0));
                st.motion = clips[kv.Value]; st.writeDefaultValues = false; Track(st, e.eyesAnimated);
                var tr = AnyT(st, 0.1f); Base(tr, false, 0);
                tr.AddCondition(AnimatorConditionMode.If, 0, "KN_GestureFace");
                tr.AddCondition(AnimatorConditionMode.Equals, kv.Key, "GestureRight");
                var tl = AnyT(st, 0.1f); Base(tl, false, 0);
                tl.AddCondition(AnimatorConditionMode.If, 0, "KN_GestureFace");
                tl.AddCondition(AnimatorConditionMode.Equals, 0, "GestureRight");
                tl.AddCondition(AnimatorConditionMode.Equals, kv.Key, "GestureLeft");
            }

            // 5) back to neutral
            {
                var t1 = AnyT(neutral, 0.12f); Base(t1, false, 0);
                t1.AddCondition(AnimatorConditionMode.IfNot, 0, "KN_GestureFace");
                var t2 = AnyT(neutral, 0.12f); Base(t2, false, 0);
                t2.AddCondition(AnimatorConditionMode.Equals, 0, "GestureRight");
                t2.AddCondition(AnimatorConditionMode.Equals, 0, "GestureLeft");
            }

            // --- neon effect layer: 0 steady, 1 slow pulse, 2 AudioLink, 3 gaming (rainbow, see line colour layer) (falls back to steady when the world has no AudioLink)
            // The neon lines are the lilToon 2nd colour layer; emission only adds a weak glow on top (0.2-0.6), so _EmissionBlink
            // alone is barely visible.  Pulse instead animates the animator float KN_PulseDim, which the line colour layer uses
            // to fade the line colour itself towards black (the emission follows, it is multiplied by the main colour).
            var neonClips = new List<AnimationClip>();
            var neonModes = new[]
            {
                (name: "Steady", audio: 0f, pulse: false),
                (name: "Pulse", audio: 0f, pulse: true),
                (name: "AudioLink", audio: 1f, pulse: false),
                (name: "Gaming", audio: 0f, pulse: false),
            };
            foreach (var nm in neonModes)
            {
                var clip = new AnimationClip { name = "KN_Neon_" + nm.name };
                void C(string prop, float v) => clip.SetCurve("Body", typeof(SkinnedMeshRenderer), prop, AnimationCurve.Constant(0, 1f / 60f, v));
                C("material._EmissionBlink.x", 0f); C("material._EmissionBlink.y", 0f); C("material._EmissionBlink.z", 0f); C("material._EmissionBlink.w", 0f);
                C("material._UseAudioLink", nm.audio); C("material._AudioLink2Emission", nm.audio);
                if (nm.pulse)
                {
                    // smooth breathing: full -> dim (15 %) -> full every PulsePeriod seconds
                    var dim = new AnimationCurve();
                    const int keys = 16;
                    for (int k = 0; k <= keys; k++)
                    {
                        float t = PulsePeriod * k / keys;
                        dim.AddKey(new Keyframe(t, PulseDepth * (0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * k / keys))));
                    }
                    for (int k = 0; k < dim.length; k++) dim.SmoothTangents(k, 0f);
                    clip.SetCurve("", typeof(Animator), "KN_PulseDim", dim);
                    var st = AnimationUtility.GetAnimationClipSettings(clip); st.loopTime = true; AnimationUtility.SetAnimationClipSettings(clip, st);
                }
                else clip.SetCurve("", typeof(Animator), "KN_PulseDim", AnimationCurve.Constant(0, 1f / 60f, 0f));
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
            var pulseTree = Tree1D("KN Line Pulse", "KN_PulseDim");   // driven by the neon layer's Pulse clip, 0 otherwise
            pulseTree.AddChild(brightTree, 0f); pulseTree.AddChild(blackClip, 1f);
            var ls = lineLayer.stateMachine.AddState("Line Color", new Vector3(300, 0, 0));
            ls.motion = pulseTree; ls.writeDefaultValues = false;
            lineLayer.stateMachine.defaultState = ls;
            var gs = lineLayer.stateMachine.AddState("Gaming", new Vector3(300, 60, 0));
            gs.motion = gamingClip; gs.writeDefaultValues = false;
            var tg = ls.AddTransition(gs); tg.hasExitTime = false; tg.duration = 0.2f; tg.AddCondition(AnimatorConditionMode.Equals, 3, "KN_NeonMode");
            var tb = gs.AddTransition(ls); tb.hasExitTime = false; tb.duration = 0.2f; tb.AddCondition(AnimatorConditionMode.NotEqual, 3, "KN_NeonMode");
            EditorUtility.SetDirty(ctrl);

            // ---------------- MA objects
            var old = avatar.transform.Find("KemoNeon_Menu");
            if (old != null) Object.DestroyImmediate(old.gameObject);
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
                new ParameterConfig { nameOrPrefix = "KN_PulseDim", syncType = ParameterSyncType.NotSynced, defaultValue = 0, localOnly = true },
            };
            foreach (var f in FaceSliders)
                prm.parameters.Add(new ParameterConfig { nameOrPrefix = f.param, syncType = ParameterSyncType.Float, defaultValue = 0, saved = false });

            root.AddComponent<ModularAvatarMenuInstaller>();
            var top = root.AddComponent<ModularAvatarMenuItem>();
            top.Control = new VRCExpressionsMenu.Control { name = "ケモねおん", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
            top.MenuSource = SubmenuSource.Children;
            top.label = "ケモねおん";   // MA otherwise labels the menu with the object name

            // expressions submenu
            // face icons rendered from the avatar itself (one per expression), so the menu shows what each one looks like
            var icons = KemoNeonFaceIcons.Render(avatar, face, blushColor,
                Expressions.Select(e => (e.name, (IDictionary<string, float>)e.shapes)).ToList(), Dir + "/Icons");

            var expGo = new GameObject("表情"); expGo.transform.SetParent(root.transform, false);
            var expMenu = expGo.AddComponent<ModularAvatarMenuItem>();
            expMenu.Control = new VRCExpressionsMenu.Control { name = "表情", type = VRCExpressionsMenu.Control.ControlType.SubMenu, icon = icons[1] };
            expMenu.MenuSource = SubmenuSource.Children;
            // one submenu per mood (喜 / 怒 / 哀 / 楽 / 驚・他), at most 8 controls each
            var listed = Categories.SelectMany(c => c.names).ToList();
            var missing = Expressions.Skip(1).Select(e => e.name).Where(n => !listed.Contains(n)).ToList();
            if (missing.Count > 0 || listed.Count != listed.Distinct().Count())
                throw new System.InvalidOperationException("expression categories out of sync: " + string.Join(",", missing));
            foreach (var (label, _, names) in Categories)
            {
                var idx = names.Select(n => System.Array.FindIndex(Expressions, e => e.name == n)).ToList();
                var pg = new GameObject(label); pg.transform.SetParent(expGo.transform, false);
                var pmi = pg.AddComponent<ModularAvatarMenuItem>();
                pmi.Control = new VRCExpressionsMenu.Control { name = label, type = VRCExpressionsMenu.Control.ControlType.SubMenu, icon = icons[idx[0]] };
                pmi.MenuSource = SubmenuSource.Children;
                foreach (int i in idx)
                {
                    var g = new GameObject(Expressions[i].name); g.transform.SetParent(pg.transform, false);
                    var mi = g.AddComponent<ModularAvatarMenuItem>();
                    mi.Control = new VRCExpressionsMenu.Control
                    {
                        name = Expressions[i].name,
                        type = VRCExpressionsMenu.Control.ControlType.Toggle,
                        parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_Expression" },
                        value = i,
                        icon = icons[i],
                    };
                }
            }

            // gesture expression on/off (inside the expression submenu)
            {
                var g = new GameObject("ジェスチャー表情"); g.transform.SetParent(expGo.transform, false); g.transform.SetAsFirstSibling();
                var mi = g.AddComponent<ModularAvatarMenuItem>();
                mi.Control = new VRCExpressionsMenu.Control { name = "ジェスチャー表情", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_GestureFace" }, value = 1, icon = icons[0] };
            }

            // neon effect submenu
            {
                var ng = new GameObject("ネオン演出"); ng.transform.SetParent(root.transform, false);
                var nmi = ng.AddComponent<ModularAvatarMenuItem>();
                nmi.Control = new VRCExpressionsMenu.Control { name = "ネオン演出", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
                nmi.MenuSource = SubmenuSource.Children;
                // the four lighting modes in their own submenu (menus hold at most 8 controls; ネオン演出 also gets the afterimage,
                // doodle, eye glow, footprint toggles and the colour menu)
                var modeGo = new GameObject("光り方"); modeGo.transform.SetParent(ng.transform, false);
                var modeMi = modeGo.AddComponent<ModularAvatarMenuItem>();
                modeMi.Control = new VRCExpressionsMenu.Control { name = "光り方", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
                modeMi.MenuSource = SubmenuSource.Children;
                var labels = new[] { "点灯", "ゆっくり脈打つ", "音に反応 (AudioLink)", "ゲーミング" };
                for (int i = 0; i < labels.Length; i++)
                {
                    var g = new GameObject(labels[i]); g.transform.SetParent(modeGo.transform, false);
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
                var lc = new GameObject("ネオンカラー"); lc.transform.SetParent(root.transform.Find("ネオン演出"), false);   // inside ネオン演出 (the top menu is full)
                lc.transform.SetSiblingIndex(1);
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
            // manga marks (from the Helltaker faces), then lights + invisible (built last so 透明化 also covers KN_MangaFX)
            var manga = KemoNeonMangaFx.Build(avatar, root.transform);
            var mage = KemoNeonMageSetup.Build(avatar, root.transform);
            var neonArt = KemoNeonNeonArt.Build(avatar, root.transform);
            var sign = KemoNeonStatusSign.Build(avatar, root.transform);
            var pet = KemoNeonPet.Build(avatar, root.transform);   // before the lights: 透明化 also hides the pet
            var earTail = KemoNeonEarTail.Build(avatar, root.transform);
            var foot = KemoNeonFootprints.Build(avatar, root.transform);
            var extra = KemoNeonExtraGimmicks.Build(avatar, root.transform);

            AssetDatabase.SaveAssets();
            return touch + " | " + manga + " | " + mage + " | " + neonArt + " | " + sign + " | " + pet + " | " + earTail + " | " + foot + " | " + extra + " | " + $"clips={clips.Count} hues={colorClips.Count} faceSliders={FaceSliders.Length} managedShapes={managed.Count}";
        }
    }
}
