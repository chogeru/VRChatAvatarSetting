using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.PhysBone.Components;
using Mood = KemoNeon.EditorTools.KemoNeonPet.Mood;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// 耳・しっぽ連動 (toggle in the 表情 menu, KN_EarTail, saved): the cat ears and the fox tail follow the current mood.
    ///   喜: ears perk up, quick happy wag      楽: big slow swishes, an ear flick      怒: ears flattened back, tail up and bristled
    ///   哀: ears droop sideways, tail hangs     驚: ears straight up, tail puffed      眠: ears relaxed down, tail curled low
    ///   (casting a spell: alert ears, raised tail)
    /// The mood comes from the menu expression, else the hand-gesture expression, the same mapping the familiar uses.
    /// Ears: J_Opt_*_CatEar1_01 (the parent of each ear PhysBone, so the physics keeps swinging on top).
    /// Tail: J_Opt_C_FoxTail1..3, inside the tail PhysBone chain, which is switched to isAnimated so it swings around the animated pose.
    /// Every bone here has an identity rest rotation (all bone axes = avatar axes, avatar faces +Z).
    /// </summary>
    public static class KemoNeonEarTail
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/EarTail";
        public const string Param = "KN_EarTail";
        const float Len = 2.4f;   // every clip loops over this; wag cycle counts are whole numbers per Len
        const float Fps = 60f;

        class Pose
        {
            public float earFwd, earOut, earTwist, earQuiver;   // degrees: tip forward, tip outward, opening turned outward; quiver amplitude
            public float tailRaise, wagAmp, curl, bob, puff = 1f;
            public int wagCycles = 1;
            public float[] flicks = new float[0];   // (time, side) pairs: a quick ear twitch
        }

        static Pose PoseOf(Mood m)
        {
            switch (m)
            {
                case Mood.Joy: return new Pose { earFwd = 10, earOut = -7, tailRaise = 14, wagAmp = 22, wagCycles = 6, flicks = new[] { 0.6f, -1f, 1.7f, 1f } };
                case Mood.Fun: return new Pose { earFwd = 6, earOut = 2, tailRaise = 8, wagAmp = 30, wagCycles = 3, flicks = new[] { 1.1f, 1f } };
                case Mood.Anger: return new Pose { earFwd = -52, earOut = 22, earTwist = 35, earQuiver = 2.5f, tailRaise = 32, wagAmp = 4, wagCycles = 12, puff = 1.28f };
                case Mood.Sorrow: return new Pose { earFwd = -14, earOut = 55, earTwist = 12, tailRaise = -40, wagAmp = 3, bob = 2 };
                case Mood.Surprise: return new Pose { earFwd = 4, earOut = -11, earQuiver = 1.5f, tailRaise = 26, puff = 1.38f };
                case Mood.Sleep: return new Pose { earFwd = -8, earOut = 40, earTwist = 8, tailRaise = -30, curl = 24, wagAmp = 2, bob = 3 };
                case Mood.Battle: return new Pose { earFwd = 12, earOut = -4, tailRaise = 20, wagAmp = 10, wagCycles = 2, puff = 1.1f };
                default: return new Pose { wagAmp = 5, bob = 2 };   // neutral: a lazy sway
            }
        }

        static T Save<T>(T obj, string path) where T : Object
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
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
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/01_Avatars/KemoNeon", "EarTail");
            var all = avatar.GetComponentsInChildren<Transform>(true);
            Transform B(string n) => all.First(t => t.name == n);
            string Rel(Transform t) => AnimationUtility.CalculateTransformPath(t, avatar.transform);
            var earL = B("J_Opt_L_CatEar1_01"); var earR = B("J_Opt_R_CatEar1_01");
            var tail = new[] { B("J_Opt_C_FoxTail1_01"), B("J_Opt_C_FoxTail2_01"), B("J_Opt_C_FoxTail3_01") };

            // the tail PhysBone has to take the animated pose as its rest pose (the ear PhysBones start below the animated bone)
            foreach (var pb in avatar.GetComponentsInChildren<VRCPhysBone>(true))
                if ((pb.rootTransform ? pb.rootTransform : pb.transform) == tail[0] && !pb.isAnimated) { pb.isAnimated = true; EditorUtility.SetDirty(pb); }

            // ---------------- clips
            var ears = new[] { (earL, Mathf.Sign(earL.position.x - avatar.transform.position.x)), (earR, Mathf.Sign(earR.position.x - avatar.transform.position.x)) };
            AnimationClip MakeClip(string name, Pose p)
            {
                var clip = new AnimationClip { name = name };
                int n = p == null ? 1 : Mathf.RoundToInt(Len * Fps);
                var rot = new Dictionary<Transform, AnimationCurve[]>();
                foreach (var t in ears.Select(e => e.Item1).Concat(tail)) rot[t] = Enumerable.Range(0, 4).Select(_ => new AnimationCurve()).ToArray();
                var scale = Enumerable.Range(0, 3).Select(_ => new AnimationCurve()).ToArray();
                for (int i = 0; i <= n; i++)
                {
                    float t = p == null ? 0f : Len * i / n;
                    void Key(Transform b, Quaternion q)
                    {
                        var c = rot[b]; c[0].AddKey(t, q.x); c[1].AddKey(t, q.y); c[2].AddKey(t, q.z); c[3].AddKey(t, q.w);
                    }
                    if (p == null)
                    {
                        foreach (var b in rot.Keys.ToList()) Key(b, Quaternion.identity);
                        foreach (var c in scale) c.AddKey(t, 1f);
                        continue;
                    }
                    float w = 2f * Mathf.PI * t / Len;
                    foreach (var (bone, s) in ears)
                    {
                        float fwd = p.earFwd + p.earQuiver * Mathf.Sin(w * 12f + (s > 0 ? 0f : 1.3f)), outw = p.earOut, tw = p.earTwist;
                        for (int k = 0; k + 1 < p.flicks.Length; k += 2)
                        {
                            if (Mathf.Sign(p.flicks[k + 1]) != s) continue;
                            float u = (t - p.flicks[k]) / 0.28f;
                            if (u <= 0f || u >= 1f) continue;
                            float f = Mathf.Sin(Mathf.PI * u);   // twitch back and turn out, then return
                            fwd -= 20f * f; tw += 18f * f; outw += 6f * f;
                        }
                        // x: tip forward (+Z), y: opening turned outward, z: tip outward (side s = sign of the ear's x)
                        Key(bone, Quaternion.Euler(fwd, s * tw, -s * outw));
                    }
                    float ph = w * p.wagCycles;
                    float bob = p.bob * Mathf.Sin(w);
                    // x > 0 raises the tail (it points to -Z), y swings it sideways; each segment lags a little behind the previous one
                    Key(tail[0], Quaternion.Euler(p.tailRaise + bob, p.wagAmp * Mathf.Sin(ph), 0f));
                    Key(tail[1], Quaternion.Euler(p.tailRaise * 0.22f, p.wagAmp * 0.7f * Mathf.Sin(ph - 0.8f) + p.curl, 0f));
                    Key(tail[2], Quaternion.Euler(p.tailRaise * 0.12f, p.wagAmp * 0.5f * Mathf.Sin(ph - 1.6f) + p.curl, 0f));
                    scale[0].AddKey(t, p.puff); scale[1].AddKey(t, p.puff); scale[2].AddKey(t, 1f);
                }
                if (p == null) { foreach (var c in rot.Values.SelectMany(x => x).Concat(scale)) c.AddKey(1f / 60f, c.keys[0].value); }
                foreach (var kv in rot)
                {
                    var path = Rel(kv.Key);
                    string[] comp = { "x", "y", "z", "w" };
                    for (int c = 0; c < 4; c++)
                    {
                        for (int k = 0; k < kv.Value[c].length; k++) kv.Value[c].SmoothTangents(k, 0f);
                        clip.SetCurve(path, typeof(Transform), "m_LocalRotation." + comp[c], kv.Value[c]);
                    }
                }
                string[] sc = { "x", "y", "z" };
                for (int c = 0; c < 3; c++) clip.SetCurve(Rel(tail[0]), typeof(Transform), "m_LocalScale." + sc[c], scale[c]);
                clip.EnsureQuaternionContinuity();
                if (p != null) { var st = AnimationUtility.GetAnimationClipSettings(clip); st.loopTime = true; AnimationUtility.SetAnimationClipSettings(clip, st); }
                return Save(clip, $"{Dir}/{name}.anim");
            }

            var offClip = MakeClip("KN_EarTail_Off", null);
            var moods = new[] { Mood.Neutral, Mood.Joy, Mood.Fun, Mood.Anger, Mood.Sorrow, Mood.Surprise, Mood.Sleep, Mood.Battle };
            var clips = moods.ToDictionary(m => m, m => MakeClip("KN_EarTail_" + m, PoseOf(m)));

            // ---------------- FX
            var ctrlPath = Dir + "/KN_EarTail_FX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null) AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.RemoveLayer(0);
            ctrl.AddParameter(new AnimatorControllerParameter { name = Param, type = AnimatorControllerParameterType.Bool, defaultBool = true });
            ctrl.AddParameter("KN_Expression", AnimatorControllerParameterType.Int);
            ctrl.AddParameter(new AnimatorControllerParameter { name = "KN_GestureFace", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            ctrl.AddParameter("KN_FaceCustom", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("GestureLeft", AnimatorControllerParameterType.Int);
            ctrl.AddParameter("GestureRight", AnimatorControllerParameterType.Int);
            ctrl.AddParameter(KemoNeonMageSetup.SpellParam, AnimatorControllerParameterType.Int);

            var layer = new AnimatorControllerLayer { name = "KN Ear Tail", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Ear Tail" } };
            AssetDatabase.AddObjectToAsset(layer.stateMachine, ctrl);
            ctrl.AddLayer(layer);
            var sm = layer.stateMachine;
            var off = sm.AddState("Off", new Vector3(300, -80, 0)); off.motion = offClip; off.writeDefaultValues = false;
            sm.defaultState = off;
            var states = new Dictionary<Mood, AnimatorState>(); int row = 0;
            foreach (var m in moods) { var st = sm.AddState(m.ToString(), new Vector3(650, 60 * row++, 0)); st.motion = clips[m]; st.writeDefaultValues = false; states[m] = st; }

            AnimatorStateTransition Any(AnimatorState to, float dur)
            {
                var t = sm.AddAnyStateTransition(to); t.hasExitTime = false; t.hasFixedDuration = true; t.duration = dur; t.canTransitionToSelf = false;
                return t;
            }
            AnimatorStateTransition On(Mood m)
            {
                var t = Any(states[m], 0.3f); t.AddCondition(AnimatorConditionMode.If, 0, Param); return t;
            }
            Any(off, 0.3f).AddCondition(AnimatorConditionMode.IfNot, 0, Param);
            On(Mood.Battle).AddCondition(AnimatorConditionMode.Greater, 0, KemoNeonMageSetup.SpellParam);
            AnimatorStateTransition NoSpell(AnimatorStateTransition t) { t.AddCondition(AnimatorConditionMode.Less, 1, KemoNeonMageSetup.SpellParam); return t; }

            // menu expression
            var moodOf = KemoNeonMenuSetup.PetMoods().ToDictionary(x => x.index, x => x.mood);
            foreach (var kv in moodOf)
                NoSpell(On(kv.Value)).AddCondition(AnimatorConditionMode.Equals, kv.Key, "KN_Expression");
            // hand gestures (only when no menu expression; the right hand wins), as the face layer does
            AnimatorStateTransition Gesture(Mood m)
            {
                var t = NoSpell(On(m));
                t.AddCondition(AnimatorConditionMode.Equals, 0, "KN_Expression");
                t.AddCondition(AnimatorConditionMode.If, 0, "KN_GestureFace");
                t.AddCondition(AnimatorConditionMode.IfNot, 0, "KN_FaceCustom");
                return t;
            }
            foreach (var kv in KemoNeonMenuSetup.GestureToExpression)
            {
                if (!moodOf.TryGetValue(kv.Value, out var gm)) gm = Mood.Neutral;
                Gesture(gm).AddCondition(AnimatorConditionMode.Equals, kv.Key, "GestureRight");
                var tl = Gesture(gm); tl.AddCondition(AnimatorConditionMode.Equals, 0, "GestureRight"); tl.AddCondition(AnimatorConditionMode.Equals, kv.Key, "GestureLeft");
            }
            // neutral: no expression and no (active) gesture
            foreach (var cond in new System.Action<AnimatorStateTransition>[]
            {
                t => t.AddCondition(AnimatorConditionMode.IfNot, 0, "KN_GestureFace"),
                t => t.AddCondition(AnimatorConditionMode.If, 0, "KN_FaceCustom"),
                t => { t.AddCondition(AnimatorConditionMode.Equals, 0, "GestureRight"); t.AddCondition(AnimatorConditionMode.Equals, 0, "GestureLeft"); },
            })
            {
                var t = NoSpell(On(Mood.Neutral)); t.AddCondition(AnimatorConditionMode.Equals, 0, "KN_Expression"); cond(t);
            }
            EditorUtility.SetDirty(ctrl);

            // ---------------- MA: logic object + toggle inside the 表情 menu
            var old = menuRoot.Find("EarTail"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject("EarTail"); go.transform.SetParent(menuRoot, false);
            var merge = go.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = ctrl; merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute; merge.matchAvatarWriteDefaults = true;
            go.AddComponent<ModularAvatarParameters>().parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = Param, syncType = ParameterSyncType.Bool, defaultValue = 1, saved = true },
            };
            var expMenu = menuRoot.Find("表情");
            var oldItem = expMenu != null ? expMenu.Find("耳・しっぽ連動") : null; if (oldItem != null) Object.DestroyImmediate(oldItem.gameObject);
            var item = new GameObject("耳・しっぽ連動"); item.transform.SetParent(expMenu != null ? expMenu : go.transform, false);
            if (expMenu != null) item.transform.SetSiblingIndex(2);
            item.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
            { name = "耳・しっぽ連動", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = Param }, value = 1 };

            AssetDatabase.SaveAssets();
            return $"earTail moods={moods.Length}";
        }
    }
}
