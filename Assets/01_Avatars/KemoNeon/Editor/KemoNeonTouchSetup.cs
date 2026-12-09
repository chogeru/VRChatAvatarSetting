using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDKBase;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// KemoNeon-specific "Touch Me": contact receivers fitted to this body (head pat, kiss, chest L/R, stomach, cat ears L/R)
    /// that drive VRoid facial blendshapes + cheek blush. Contacts are evaluated on every client, so the parameters stay local;
    /// only the two menu switches are synced.  Built as a child of KemoNeon_Menu (inside the "ケモねおん" menu, merged after it).
    /// Also places third-party gimmicks: BekoShop breath, SOM 2.0 and maru_maru eye light (fitted to this avatar's eyes).
    /// </summary>
    public static class KemoNeonTouchSetup
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/Menu";

        class Zone
        {
            public string key, label, param; public string[] tags; public float radius; public bool allowSelf;
            public Dictionary<string, float> face;
        }

        static Dictionary<string, float> F(params object[] kv)
        {
            var d = new Dictionary<string, float>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = System.Convert.ToSingle(kv[i + 1]);
            return d;
        }

        // order = priority (first matching wins)
        static readonly Zone[] Zones =
        {
            new Zone { key = "Kiss", label = "キス", param = "KN_T_Kiss", tags = new[] { "Head" }, radius = 0.08f, allowSelf = false,
                face = F("Fcl_EYE_Close", 100, "Fcl_MTH_U", 70, "Fcl_BRW_Sorrow", 40, "@blush", 1f) },
            new Zone { key = "ChestL", label = "胸L", param = "KN_T_ChestL", tags = new[] { "Hand", "Finger", "Head" }, radius = 0.07f, allowSelf = true,
                face = F("Fcl_EYE_Close_L", 100, "Fcl_MTH_Surprised", 55, "Fcl_BRW_Sorrow", 70, "@blush", 1f) },
            new Zone { key = "ChestR", label = "胸R", param = "KN_T_ChestR", tags = new[] { "Hand", "Finger", "Head" }, radius = 0.07f, allowSelf = true,
                face = F("Fcl_EYE_Close_R", 100, "Fcl_MTH_Surprised", 55, "Fcl_BRW_Sorrow", 70, "@blush", 1f) },
            new Zone { key = "Stomach", label = "お腹", param = "KN_T_Stomach", tags = new[] { "Hand", "Finger", "Head" }, radius = 0.1f, allowSelf = true,
                face = F("Fcl_EYE_Joy", 90, "Fcl_MTH_Joy", 80, "Fcl_BRW_Sorrow", 50, "@blush", 0.7f) },
            new Zone { key = "EarL", label = "耳L", param = "KN_T_EarL", tags = new[] { "Hand", "Finger" }, radius = 0.06f, allowSelf = true,
                face = F("Fcl_EYE_Joy_L", 100, "Fcl_EYE_Close_R", 40, "Fcl_MTH_Fun", 40, "Fcl_BRW_Sorrow", 60, "@blush", 0.9f) },
            new Zone { key = "EarR", label = "耳R", param = "KN_T_EarR", tags = new[] { "Hand", "Finger" }, radius = 0.06f, allowSelf = true,
                face = F("Fcl_EYE_Joy_R", 100, "Fcl_EYE_Close_L", 40, "Fcl_MTH_Fun", 40, "Fcl_BRW_Sorrow", 60, "@blush", 0.9f) },
            new Zone { key = "Head", label = "なでなで", param = "KN_T_Head", tags = new[] { "Hand", "Finger" }, radius = 0.13f, allowSelf = true,
                face = F("Fcl_EYE_Joy", 100, "Fcl_MTH_Fun", 70, "Fcl_BRW_Fun", 60, "@blush", 0.8f) },
        };

        static T SaveAsset<T>(T obj, string path) where T : Object
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        /// <summary>Front-most body point near (x, y) — used to put chest/stomach contacts on the surface.</summary>
        static Vector3 FrontPoint(SkinnedMeshRenderer body, float x, float y, float halfW, float halfH)
        {
            var m = new Mesh(); body.BakeMesh(m, true);
            var best = new Vector3(x, y, 0f); float bz = float.MinValue;
            var mtx = Matrix4x4.TRS(body.transform.position, body.transform.rotation, Vector3.one);
            foreach (var v in m.vertices)
            {
                var w = mtx.MultiplyPoint3x4(v);
                if (Mathf.Abs(w.x - x) > halfW || Mathf.Abs(w.y - y) > halfH) continue;
                if (w.z > bz) { bz = w.z; best = w; }
            }
            Object.DestroyImmediate(m);
            return best;
        }

        /// <summary>Farthest descendant of an ear chain (the tip).</summary>
        static Transform Tip(Transform root)
        {
            Transform best = root; float d = 0f;
            foreach (var t in root.parent.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.Contains(root.name.Substring(0, 12))) continue;   // e.g. "J_Opt_L_CatE"
                float dd = Vector3.Distance(t.position, root.position);
                if (dd > d) { d = dd; best = t; }
            }
            return best;
        }

        public static string Build(GameObject avatar, Transform menuRoot, IList<string> extraManagedShapes)
        {
            var an = avatar.GetComponent<Animator>();
            var head = an.GetBoneTransform(HumanBodyBones.Head);
            var chest = an.GetBoneTransform(HumanBodyBones.Chest);
            var spine = an.GetBoneTransform(HumanBodyBones.Spine);
            var body = avatar.transform.Find("Body").GetComponent<SkinnedMeshRenderer>();
            var face = avatar.transform.Find("Face").GetComponent<SkinnedMeshRenderer>();
            var earL = head.GetComponentsInChildren<Transform>(true).First(t => t.name == "J_Opt_L_CatEar1_01");
            var earR = head.GetComponentsInChildren<Transform>(true).First(t => t.name == "J_Opt_R_CatEar1_01");

            // eye / mouth reference from the iris geometry
            float eyeY = 1.397f, faceZ = 0.06f;
            {
                var m = new Mesh(); face.BakeMesh(m, true);
                var mats = face.sharedMaterials;
                for (int sm = 0; sm < m.subMeshCount; sm++)
                {
                    if (!mats[sm].name.Contains("EyeIris")) continue;
                    var vs = m.vertices; var ys = new List<float>(); float mz = float.MinValue;
                    foreach (int i in m.GetTriangles(sm)) { var w = face.transform.TransformPoint(vs[i]); ys.Add(w.y); mz = Mathf.Max(mz, w.z); }
                    eyeY = ys.Average(); faceZ = mz;
                }
                Object.DestroyImmediate(m);
            }
            float headTop = face.bounds.max.y;

            // ---------------- objects
            var old = menuRoot.Find("タッチリアクション");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject("タッチリアクション");
            root.transform.SetParent(menuRoot, false);
            var rootItem = root.AddComponent<ModularAvatarMenuItem>();
            rootItem.Control = new VRCExpressionsMenu.Control { name = "タッチリアクション", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
            rootItem.MenuSource = SubmenuSource.Children;

            var contacts = new GameObject("Contacts"); contacts.transform.SetParent(root.transform, false);
            var receivers = new Dictionary<string, Transform>();
            foreach (var z in Zones)
            {
                Vector3 pos; HumanBodyBones bone = HumanBodyBones.Head; Transform target = null;
                switch (z.key)
                {
                    case "Head": pos = new Vector3(0f, headTop - 0.06f, head.position.z + 0.0f); break;
                    case "Kiss": pos = new Vector3(0f, eyeY - 0.055f, faceZ + 0.04f); break;
                    case "ChestL": pos = FrontPoint(body, -0.055f, 1.13f, 0.03f, 0.06f) + new Vector3(0, 0, -0.015f); bone = HumanBodyBones.Chest; break;
                    case "ChestR": pos = FrontPoint(body, 0.055f, 1.13f, 0.03f, 0.06f) + new Vector3(0, 0, -0.015f); bone = HumanBodyBones.Chest; break;
                    case "Stomach": pos = FrontPoint(body, 0f, spine.position.y + 0.02f, 0.03f, 0.03f) + new Vector3(0, 0, -0.04f); bone = HumanBodyBones.Spine; break;
                    case "EarL": target = earL; pos = Vector3.Lerp(earL.position, Tip(earL).position, 0.5f); break;
                    default: target = earR; pos = Vector3.Lerp(earR.position, Tip(earR).position, 0.5f); break;
                }
                var go = new GameObject("Touch_" + z.key);
                go.transform.SetParent(contacts.transform, false);
                go.transform.position = pos;
                var bp = go.AddComponent<ModularAvatarBoneProxy>();
                if (target != null) bp.target = target; else bp.boneReference = bone;
                bp.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
                var r = go.AddComponent<VRCContactReceiver>();
                r.shapeType = VRC.Dynamics.ContactBase.ShapeType.Sphere;
                r.radius = z.radius;
                r.receiverType = VRC.Dynamics.ContactReceiver.ReceiverType.Proximity;
                r.parameter = z.param;
                r.collisionTags = z.tags.ToList();
                r.allowSelf = z.allowSelf; r.allowOthers = true; r.localOnly = false;
                receivers[z.key] = go.transform;
            }

            // ---------------- clips
            var managed = Zones.SelectMany(z => z.face.Keys).Concat(extraManagedShapes).Where(k => !k.StartsWith("@")).Distinct().ToList();
            AnimationClip FaceClip(string name, Dictionary<string, float> f)
            {
                var c = new AnimationClip { name = name };
                foreach (var s in managed)
                    c.SetCurve("Face", typeof(SkinnedMeshRenderer), "blendShape." + s, AnimationCurve.Constant(0, 1f / 60f, f.TryGetValue(s, out var v) ? v : 0f));
                c.SetCurve("Face", typeof(SkinnedMeshRenderer), "material._Color3rd.a", AnimationCurve.Constant(0, 1f / 60f, (f.TryGetValue("@blush", out var b) ? b : 0f) * 0.55f));
                return SaveAsset(c, $"{Dir}/Clips/{name}.anim");
            }
            var neutral = FaceClip("KN_Touch_Neutral", new Dictionary<string, float>());

            string RelPath(Transform t) => AnimationUtility.CalculateTransformPath(t, avatar.transform);
            AnimationClip SwitchClip(string name, bool on, bool self)
            {
                var c = new AnimationClip { name = name };
                foreach (var z in Zones)
                {
                    var p = RelPath(receivers[z.key]);
                    c.SetCurve(p, typeof(VRCContactReceiver), "m_Enabled", AnimationCurve.Constant(0, 1f / 60f, on ? 1 : 0));
                    if (z.allowSelf) c.SetCurve(p, typeof(VRCContactReceiver), "allowSelf", AnimationCurve.Constant(0, 1f / 60f, self ? 1 : 0));
                }
                return SaveAsset(c, $"{Dir}/Clips/{name}.anim");
            }

            // ---------------- controller
            var ctrlPath = Dir + "/KN_Touch_FX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null) AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.RemoveLayer(0);
            ctrl.AddParameter(new AnimatorControllerParameter { name = "KN_Touch_On", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            ctrl.AddParameter("KN_Touch_Self", AnimatorControllerParameterType.Bool);
            foreach (var z in Zones) ctrl.AddParameter(z.param, AnimatorControllerParameterType.Float);

            AnimatorStateMachine NewLayer(string n)
            {
                var l = new AnimatorControllerLayer { name = n, defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = n } };
                AssetDatabase.AddObjectToAsset(l.stateMachine, ctrl);
                ctrl.AddLayer(l);
                return l.stateMachine;
            }

            // switches: 4 combinations of on/self
            {
                var sm = NewLayer("KN Touch Switch");
                int i = 0;
                foreach (var on in new[] { true, false })
                    foreach (var self in new[] { false, true })
                    {
                        var st = sm.AddState((on ? "On" : "Off") + (self ? "_Self" : ""), new Vector3(300, 60 * i++, 0));
                        st.writeDefaultValues = false;
                        st.motion = SwitchClip($"KN_Touch_Switch_{(on ? "On" : "Off")}{(self ? "_Self" : "")}", on, self);
                        if (on && !self) sm.defaultState = st;
                        var t = sm.AddAnyStateTransition(st); t.hasExitTime = false; t.duration = 0f; t.canTransitionToSelf = false;
                        t.AddCondition(on ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, "KN_Touch_On");
                        t.AddCondition(self ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, "KN_Touch_Self");
                    }
            }

            // reactions
            {
                var sm = NewLayer("KN Touch Reaction");
                var idle = sm.AddState("Idle", new Vector3(300, 0, 0)); idle.writeDefaultValues = false; idle.motion = null;
                sm.defaultState = idle;
                int row = 1;
                foreach (var z in Zones)
                {
                    var tree = new BlendTree { name = "KN Touch " + z.key, blendType = BlendTreeType.Simple1D, blendParameter = z.param, useAutomaticThresholds = false };
                    AssetDatabase.AddObjectToAsset(tree, ctrl);
                    tree.AddChild(neutral, 0f);
                    tree.AddChild(FaceClip("KN_Touch_" + z.key, z.face), 0.45f);
                    var st = sm.AddState(z.label, new Vector3(300, 60 * row++, 0));
                    st.motion = tree; st.writeDefaultValues = false;
                    var tc = st.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                    tc.trackingEyes = VRC_AnimatorTrackingControl.TrackingType.Animation;
                    var tin = sm.AddAnyStateTransition(st); tin.hasExitTime = false; tin.duration = 0.15f; tin.canTransitionToSelf = false;
                    tin.AddCondition(AnimatorConditionMode.Greater, 0.05f, z.param);
                    var tout = st.AddTransition(idle); tout.hasExitTime = false; tout.duration = 0.25f;
                    tout.AddCondition(AnimatorConditionMode.Less, 0.02f, z.param);
                }
                var back = idle.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                back.trackingEyes = VRC_AnimatorTrackingControl.TrackingType.Tracking;
            }
            EditorUtility.SetDirty(ctrl);

            // ---------------- MA
            var merge = root.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = ctrl;
            merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute;
            merge.matchAvatarWriteDefaults = true;

            var prm = root.AddComponent<ModularAvatarParameters>();
            prm.parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = "KN_Touch_On", syncType = ParameterSyncType.Bool, defaultValue = 1, saved = true },
                new ParameterConfig { nameOrPrefix = "KN_Touch_Self", syncType = ParameterSyncType.Bool, defaultValue = 0, saved = true },
            };
            foreach (var z in Zones)
                prm.parameters.Add(new ParameterConfig { nameOrPrefix = z.param, syncType = ParameterSyncType.NotSynced, localOnly = true });

            void Toggle(string label, string param)
            {
                var g = new GameObject(label); g.transform.SetParent(root.transform, false);
                g.transform.SetSiblingIndex(0);
                g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control { name = label, type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = param }, value = 1 };
            }
            Toggle("自分で触っても反応", "KN_Touch_Self");
            Toggle("タッチリアクションON", "KN_Touch_On");

            AssetDatabase.SaveAssets();
            return $"touch zones={Zones.Length} eyeY={eyeY:F3} faceZ={faceZ:F3} headTop={headTop:F3}";
        }

        // ---------------- third-party gimmicks
        const string BreathPrefab = "Assets/03_Gimmicks/BekoShop/Sig_BreathMod/Sig_BreathMod_Manual.prefab";
        const string SomPrefab = "Assets/03_Gimmicks/CHILD WITCH/SOM_2.0/SOM_2.0.prefab";
        const string EyeLightPrefab = "Assets/03_Gimmicks/maru_maru/eye light/eye light.prefab";

        static GameObject Place(GameObject avatar, string prefabPath)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            foreach (Transform c in avatar.transform)
                if (PrefabUtility.GetCorrespondingObjectFromOriginalSource(c.gameObject) == src) return c.gameObject;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(src, avatar.transform);
            Undo.RegisterCreatedObjectUndo(go, "place gimmick");
            return go;
        }

        public static string PlaceGimmicks(GameObject avatar)
        {
            Place(avatar, BreathPrefab);
            Place(avatar, SomPrefab);
            var el = Place(avatar, EyeLightPrefab);

            // fit eye light to this avatar's irises
            var face = avatar.transform.Find("Face").GetComponent<SkinnedMeshRenderer>();
            var m = new Mesh(); face.BakeMesh(m, true);
            var mats = face.sharedMaterials;
            Vector3 l = Vector3.zero, r = Vector3.zero; int nl = 0, nr = 0; float mz = float.MinValue;
            for (int sm = 0; sm < m.subMeshCount; sm++)
            {
                if (!mats[sm].name.Contains("EyeIris")) continue;
                var vs = m.vertices;
                foreach (int i in m.GetTriangles(sm))
                {
                    var w = face.transform.TransformPoint(vs[i]);
                    if (w.x < 0) { l += w; nl++; } else { r += w; nr++; }
                    mz = Mathf.Max(mz, w.z);
                }
            }
            Object.DestroyImmediate(m);
            l /= nl; r /= nr;
            float z = mz + 0.002f;
            el.transform.position = new Vector3(0f, (l.y + r.y) * 0.5f, z);
            foreach (var n in new[] { "eye light_L", "eye light_L_anchor" }) { var t = el.transform.Find(n); t.position = new Vector3(l.x, l.y, z); }
            foreach (var n in new[] { "eye light_R", "eye light_R_anchor" }) { var t = el.transform.Find(n); t.position = new Vector3(r.x, r.y, z); }
            var ha = el.transform.Find("head_anchor"); ha.localPosition = Vector3.zero;
            // re-zero the parent constraint offsets for the new layout
            foreach (var pc in el.GetComponentsInChildren<UnityEngine.Animations.ParentConstraint>(true))
            {
                for (int i = 0; i < pc.sourceCount; i++)
                {
                    var s = pc.GetSource(i).sourceTransform;
                    pc.SetTranslationOffset(i, Quaternion.Inverse(s.rotation) * (pc.transform.position - s.position));
                    pc.SetRotationOffset(i, (Quaternion.Inverse(s.rotation) * pc.transform.rotation).eulerAngles);
                }
                pc.translationAtRest = pc.transform.localPosition;
                pc.rotationAtRest = pc.transform.localEulerAngles;
                EditorUtility.SetDirty(pc);
            }
            return $"eye light L={l:F3} R={r:F3} z={z:F3}";
        }
    }
}
