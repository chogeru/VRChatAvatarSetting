using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// Small utility gimmicks, each with its own synced bool:
    ///   ライト (darkness helpers)  正面ライト: spot light in front of the face that lights avatars only
    ///                             中範囲ライト: point light, ~8 m, lights the surroundings
    ///                             広範囲ライト: point light, ~30 m
    ///   透明化: switches every renderer of the avatar off (and back to its built state).
    /// All lights start disabled and are only enabled by animation, so nothing lights up before the animator runs.
    /// </summary>
    public static class KemoNeonExtraGimmicks
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/Menu";

        // VRChat layers: 9 Player, 10 PlayerLocal, 18 MirrorReflection
        const int AvatarLayers = (1 << 9) | (1 << 10) | (1 << 18);

        class Lamp
        {
            public string key, label; public LightType type; public float range, intensity, spot; public Color color;
            public int mask; public LightRenderMode mode; public HumanBodyBones bone; public Vector3 offset; public bool faceBack;
        }

        static readonly Lamp[] Lamps =
        {
            new Lamp { key = "Front", label = "正面ライト", type = LightType.Spot, range = 2f, intensity = 1.2f, spot = 70f,
                color = new Color(1f, 0.97f, 0.92f), mask = AvatarLayers, mode = LightRenderMode.ForcePixel,
                bone = HumanBodyBones.Head, offset = new Vector3(0f, 0.08f, 0.6f), faceBack = true },
            new Lamp { key = "Mid", label = "中範囲ライト", type = LightType.Point, range = 8f, intensity = 1.0f,
                color = new Color(1f, 0.98f, 0.95f), mask = ~0, mode = LightRenderMode.Auto,
                bone = HumanBodyBones.Chest, offset = new Vector3(0f, 0.3f, 0.3f) },
            new Lamp { key = "Wide", label = "広範囲ライト", type = LightType.Point, range = 30f, intensity = 1.0f,
                color = Color.white, mask = ~0, mode = LightRenderMode.Auto,
                bone = HumanBodyBones.Head, offset = new Vector3(0f, 1.5f, 0f) },
        };

        static T SaveAsset<T>(T obj, string path) where T : Object
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        public static string Build(GameObject avatar, Transform menuRoot)
        {
            var an = avatar.GetComponent<Animator>();
            string Rel(Transform t) => AnimationUtility.CalculateTransformPath(t, avatar.transform);

            foreach (var n in new[] { "ライト", "透明化" })
            {
                var o = menuRoot.Find(n);
                if (o != null) Object.DestroyImmediate(o.gameObject);
            }

            var ctrlPath = Dir + "/KN_Extra_FX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null) AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.RemoveLayer(0);

            void Toggle(string layerName, string param, AnimationClip off, AnimationClip on)
            {
                ctrl.AddParameter(param, AnimatorControllerParameterType.Bool);
                var l = new AnimatorControllerLayer { name = layerName, defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = layerName } };
                AssetDatabase.AddObjectToAsset(l.stateMachine, ctrl);
                ctrl.AddLayer(l);
                var sOff = l.stateMachine.AddState("Off", new Vector3(300, 0, 0)); sOff.motion = off; sOff.writeDefaultValues = false;
                var sOn = l.stateMachine.AddState("On", new Vector3(300, 80, 0)); sOn.motion = on; sOn.writeDefaultValues = false;
                l.stateMachine.defaultState = sOff;
                var t1 = sOff.AddTransition(sOn); t1.hasExitTime = false; t1.duration = 0f; t1.AddCondition(AnimatorConditionMode.If, 0, param);
                var t2 = sOn.AddTransition(sOff); t2.hasExitTime = false; t2.duration = 0f; t2.AddCondition(AnimatorConditionMode.IfNot, 0, param);
            }

            // ---------------- lights
            var lightRoot = new GameObject("ライト"); lightRoot.transform.SetParent(menuRoot, false);
            var lights = new GameObject("Lights"); lights.transform.SetParent(lightRoot.transform, false);
            var fwd = avatar.transform.forward;
            foreach (var lp in Lamps)
            {
                var bone = an.GetBoneTransform(lp.bone);
                var go = new GameObject("KN_Light_" + lp.key);
                go.transform.SetParent(lights.transform, false);
                go.transform.position = bone.position + avatar.transform.rotation * lp.offset;
                go.transform.rotation = lp.faceBack ? Quaternion.LookRotation(-fwd, avatar.transform.up) : avatar.transform.rotation;
                var bp = go.AddComponent<ModularAvatarBoneProxy>();
                bp.boneReference = lp.bone; bp.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
                var light = go.AddComponent<Light>();
                light.type = lp.type; light.range = lp.range; light.intensity = lp.intensity; light.color = lp.color;
                if (lp.type == LightType.Spot) light.spotAngle = lp.spot;
                light.cullingMask = lp.mask; light.renderMode = lp.mode; light.shadows = LightShadows.None;
                light.enabled = false;   // only the On animation turns it on

                // pre-build path: Modular Avatar rewrites animation paths when the bone proxy moves the object (same as the touch receivers)
                var path = Rel(go.transform);
                AnimationClip LC(bool on)
                {
                    var c = new AnimationClip { name = $"KN_Light_{lp.key}_{(on ? "On" : "Off")}" };
                    c.SetCurve(path, typeof(Light), "m_Enabled", AnimationCurve.Constant(0, 1f / 60f, on ? 1f : 0f));
                    return SaveAsset(c, $"{Dir}/Clips/{c.name}.anim");
                }
                Toggle("KN Light " + lp.key, "KN_Light_" + lp.key, LC(false), LC(true));
            }

            // ---------------- invisible: every mesh renderer off / back to its built enabled state.
            // Particle renderers are left alone: third-party gimmicks switch those themselves and a second writer would override them.
            var renderers = avatar.GetComponentsInChildren<Renderer>(true)
                .Where(r => r.transform != avatar.transform && (r is SkinnedMeshRenderer || r is MeshRenderer)).ToList();
            AnimationClip VC(bool hidden)
            {
                var c = new AnimationClip { name = hidden ? "KN_Invisible_On" : "KN_Invisible_Off" };
                foreach (var r in renderers)
                    c.SetCurve(Rel(r.transform), r.GetType(), "m_Enabled", AnimationCurve.Constant(0, 1f / 60f, hidden ? 0f : (r.enabled ? 1f : 0f)));
                return SaveAsset(c, $"{Dir}/Clips/{c.name}.anim");
            }
            Toggle("KN Invisible", "KN_Invisible", VC(false), VC(true));
            EditorUtility.SetDirty(ctrl);

            // ---------------- MA: one merge for both, menus as separate entries in the ケモねおん menu
            var merge = lightRoot.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = ctrl; merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.pathMode = MergeAnimatorPathMode.Absolute; merge.matchAvatarWriteDefaults = true;
            var prm = lightRoot.AddComponent<ModularAvatarParameters>();
            prm.parameters = Lamps.Select(lp => new ParameterConfig { nameOrPrefix = "KN_Light_" + lp.key, syncType = ParameterSyncType.Bool, defaultValue = 0, saved = false }).ToList();
            prm.parameters.Add(new ParameterConfig { nameOrPrefix = "KN_Invisible", syncType = ParameterSyncType.Bool, defaultValue = 0, saved = false });

            var lmi = lightRoot.AddComponent<ModularAvatarMenuItem>();
            lmi.Control = new VRCExpressionsMenu.Control { name = "ライト・透明化", type = VRCExpressionsMenu.Control.ControlType.SubMenu };
            lmi.MenuSource = SubmenuSource.Children; lmi.label = "ライト・透明化";
            foreach (var lp in Lamps)
            {
                var g = new GameObject(lp.label); g.transform.SetParent(lightRoot.transform, false);
                g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
                { name = lp.label, type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_Light_" + lp.key }, value = 1 };
            }

            // inside the light submenu (the top menu is full)
            var inv = new GameObject("透明化"); inv.transform.SetParent(lightRoot.transform, false);
            inv.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
            { name = "透明化", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = "KN_Invisible" }, value = 1 };

            AssetDatabase.SaveAssets();
            return $"lights={Lamps.Length} invisibleRenderers={renderers.Count}";
        }
    }
}
