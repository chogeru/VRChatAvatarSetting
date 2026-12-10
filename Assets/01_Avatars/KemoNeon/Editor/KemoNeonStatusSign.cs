using System.Collections.Generic;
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
    /// ステータス札: a neon sign above the head (離席中 / 作業中 / 寝落ち中 / ...) with the time elapsed since it was put up.
    /// An avatar cannot read the real clock, so the sign shows elapsed time: each status state plays a 24 h clip that
    /// ramps the material's _Minutes; others' clients start counting when they receive the change (late joiners from 0).
    /// KN_Sign (int): 0 off, 1..15 status (see Labels). KN_SignTime (bool, saved): show the elapsed time.
    /// </summary>
    public static class KemoNeonStatusSign
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/StatusSign";
        public const string Root = "KemoNeon_Menu/StatusSign";
        public const string SignParam = "KN_Sign", TimeParam = "KN_SignTime";
        // order of the atlas rows = KN_Sign - 1 (append only; the atlas is built by Tools~/make_sign_atlas.py from the same list)
        public static readonly string[] Labels =
        {
            "離席中", "作業中", "寝落ち中", "食事中", "お風呂中", "配信中", "話しかけてOK",
            "ミュート中", "聞き専", "撮影中", "ゲーム中", "勉強中", "休憩中", "迷子中", "フレンド募集中",
        };
        // menu pages (a page holds 8 controls): label indices per submenu
        static readonly (string name, int[] items)[] MenuGroups =
        {
            ("生活", new[] { 0, 12, 3, 4, 2, 13 }),          // 離席 休憩 食事 お風呂 寝落ち 迷子
            ("活動", new[] { 1, 11, 10, 5, 9 }),             // 作業 勉強 ゲーム 配信 撮影
            ("会話", new[] { 6, 7, 8, 14 }),                 // 話しかけてOK ミュート 聞き専 フレンド募集
        };

        public static readonly (string path, System.Type type, string prop, float gain)[] ColorTargets =
        {
            (Root + "/Sign", typeof(MeshRenderer), "material._NeonColor", 1f),
        };

        static T Save<T>(T obj, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null) { EditorUtility.CopySerialized(obj, existing); EditorUtility.SetDirty(existing); return existing; }
            AssetDatabase.CreateAsset(obj, path); return obj;
        }

        public static string Build(GameObject avatar, Transform menuRoot)
        {
            var old = menuRoot.Find("StatusSign"); if (old != null) Object.DestroyImmediate(old.gameObject);
            var an = avatar.GetComponent<Animator>();

            // atlas import: linear data (R text, G glow), mipmaps for reading at a distance
            var atlasPath = Dir + "/KN_SignAtlas.png";
            var imp = (TextureImporter)AssetImporter.GetAtPath(atlasPath);
            if (imp.sRGBTexture || !imp.mipmapEnabled || imp.textureCompression != TextureImporterCompression.CompressedHQ || imp.maxTextureSize < 4096)
            {
                imp.maxTextureSize = 4096;   // 1024 x 4096: 15 label rows + digits
                imp.sRGBTexture = false; imp.mipmapEnabled = true; imp.alphaSource = TextureImporterAlphaSource.None;
                imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.wrapMode = TextureWrapMode.Clamp; imp.anisoLevel = 4;
                imp.SaveAndReimport();
            }
            var matPath = Dir + "/KN_StatusSign.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var shader = Shader.Find("KemoNeon/StatusSign");
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, matPath); }
            mat.shader = shader; mat.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(atlasPath));
            mat.SetColor("_NeonColor", Color.HSVToRGB(0.333f, 0.7f, 1f)); mat.SetFloat("_Status", 1); mat.SetFloat("_Minutes", 12); mat.SetFloat("_ShowTime", 1); mat.SetVector("_Size", new Vector4(0.52f, 0.23f, 0, 0));
            EditorUtility.SetDirty(mat);

            // ---- objects: anchor on the head, sign follows it (position only; the shader turns it towards the viewer)
            var head = an.GetBoneTransform(HumanBodyBones.Head);
            float top = head.position.y;
            foreach (var r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (r.name == "Hair" || r.name == "Body" || r.name == "Face") top = Mathf.Max(top, r.bounds.max.y);
            var signPos = new Vector3(head.position.x, top + 0.2f, head.position.z);

            var root = new GameObject("StatusSign"); root.transform.SetParent(menuRoot, false);
            var anchor = new GameObject("HeadAnchor"); anchor.transform.SetParent(root.transform, false); anchor.transform.position = signPos;
            var bp = anchor.AddComponent<ModularAvatarBoneProxy>(); bp.boneReference = HumanBodyBones.Head; bp.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            var sign = new GameObject("Sign"); sign.transform.SetParent(root.transform, false); sign.transform.position = signPos;
            var pc = sign.AddComponent<VRCPositionConstraint>();
            pc.Sources.Add(new VRCConstraintSource(anchor.transform, 1f)); pc.PositionAtRest = sign.transform.localPosition; pc.IsActive = true; pc.Locked = true;
            sign.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var mr = sign.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            // the quad is turned in the shader; keep the bounds large enough for any viewing direction
            sign.SetActive(false);

            // ---- FX
            string Rel(Transform t) => AnimationUtility.CalculateTransformPath(t, avatar.transform);
            if (!AssetDatabase.IsValidFolder(Dir + "/Anim")) AssetDatabase.CreateFolder(Dir, "Anim");
            var ctrlPath = Dir + "/KN_StatusSign_FX.controller";
            AssetDatabase.DeleteAsset(ctrlPath);
            var fx = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            fx.RemoveLayer(0);
            fx.AddParameter(SignParam, AnimatorControllerParameterType.Int);
            fx.AddParameter(new AnimatorControllerParameter { name = TimeParam, type = AnimatorControllerParameterType.Bool, defaultBool = true });
            AnimatorStateMachine Layer(string name)
            {
                var l = new AnimatorControllerLayer { name = name, defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = name } };
                AssetDatabase.AddObjectToAsset(l.stateMachine, fx); fx.AddLayer(l); return l.stateMachine;
            }
            const float F = 1f / 60f, Day = 86400f;
            var p = Rel(sign.transform);
            {
                var sm = Layer("KN Status Sign");
                var offClip = new AnimationClip { name = "KN_Sign_Off" };
                offClip.SetCurve(p, typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, F, 0f));
                offClip.SetCurve(p, typeof(MeshRenderer), "material._Minutes", AnimationCurve.Constant(0, F, 0f));
                var off = sm.AddState("Off", new Vector3(300, 0, 0)); off.motion = Save(offClip, $"{Dir}/Anim/KN_Sign_Off.anim"); off.writeDefaultValues = false;
                sm.defaultState = off;
                var toOff = sm.AddAnyStateTransition(off); toOff.hasExitTime = false; toOff.duration = 0f; toOff.canTransitionToSelf = false;
                toOff.AddCondition(AnimatorConditionMode.Equals, 0, SignParam);
                for (int i = 0; i < Labels.Length; i++)
                {
                    var c = new AnimationClip { name = "KN_Sign_" + (i + 1) };
                    c.SetCurve(p, typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, Day, 1f));
                    c.SetCurve(p, typeof(MeshRenderer), "material._Status", AnimationCurve.Constant(0, Day, i + 1));
                    c.SetCurve(p, typeof(MeshRenderer), "material._Minutes", AnimationCurve.Linear(0, 0, Day, Day / 60f));
                    var st = sm.AddState("Status " + Labels[i], new Vector3(600, 60 * i, 0)); st.motion = Save(c, $"{Dir}/Anim/KN_Sign_{i + 1}.anim"); st.writeDefaultValues = false;
                    var t = sm.AddAnyStateTransition(st); t.hasExitTime = false; t.duration = 0f; t.canTransitionToSelf = false;
                    t.AddCondition(AnimatorConditionMode.Equals, i + 1, SignParam);
                }
            }
            {
                var sm = Layer("KN Status Sign Time");
                AnimatorState S(string name, float v, int row)
                {
                    var c = new AnimationClip { name = "KN_SignTime_" + name };
                    c.SetCurve(p, typeof(MeshRenderer), "material._ShowTime", AnimationCurve.Constant(0, F, v));
                    var st = sm.AddState(name, new Vector3(300, 60 * row, 0)); st.motion = Save(c, $"{Dir}/Anim/KN_SignTime_{name}.anim"); st.writeDefaultValues = false;
                    return st;
                }
                var on = S("On", 1f, 0); var off = S("Off", 0f, 1); sm.defaultState = on;
                var a = on.AddTransition(off); a.hasExitTime = false; a.duration = 0f; a.AddCondition(AnimatorConditionMode.IfNot, 0, TimeParam);
                var b = off.AddTransition(on); b.hasExitTime = false; b.duration = 0f; b.AddCondition(AnimatorConditionMode.If, 0, TimeParam);
            }
            EditorUtility.SetDirty(fx);

            var merge = root.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = fx; merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX; merge.pathMode = MergeAnimatorPathMode.Absolute; merge.matchAvatarWriteDefaults = true;
            root.AddComponent<ModularAvatarParameters>().parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = SignParam, syncType = ParameterSyncType.Int, defaultValue = 0, saved = false },
                new ParameterConfig { nameOrPrefix = TimeParam, syncType = ParameterSyncType.Bool, defaultValue = 1, saved = true },
            };

            // ---- menu ステータス札 (the root object itself is the submenu; the sign objects carry no menu item)
            var mi = root.AddComponent<ModularAvatarMenuItem>();
            mi.Control = new VRCExpressionsMenu.Control { name = "ステータス札", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
            mi.MenuSource = SubmenuSource.Children; mi.label = "ステータス札";   // object name is StatusSign (animation paths)
            foreach (var (groupName, items) in MenuGroups)
            {
                var sub = new GameObject(groupName); sub.transform.SetParent(root.transform, false);
                var smi = sub.AddComponent<ModularAvatarMenuItem>();
                smi.Control = new VRCExpressionsMenu.Control { name = groupName, type = VRCExpressionsMenu.Control.ControlType.SubMenu };
                smi.MenuSource = SubmenuSource.Children;
                foreach (var i in items)
                {
                    var g = new GameObject(Labels[i]); g.transform.SetParent(sub.transform, false);
                    g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
                    { name = Labels[i], type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = SignParam }, value = i + 1 };
                }
            }
            {
                var g = new GameObject("経過時間を表示"); g.transform.SetParent(root.transform, false);
                g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
                { name = "経過時間を表示", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = TimeParam }, value = 1 };
            }
            AssetDatabase.SaveAssets();
            return $"sign: height={signPos.y - avatar.transform.position.y:F2}";
        }
    }
}
