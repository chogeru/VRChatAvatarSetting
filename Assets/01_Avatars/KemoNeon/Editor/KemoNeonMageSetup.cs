using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;
using Object = UnityEngine.Object;

namespace KemoNeon.EditorTools
{
    /// <summary>
    /// 魔法使い gimmick (Flying_Mage_Volume2 motions):
    ///   移動モーション: KN_Loco (synced float) 0 = VRChat default, 0.5 = mage on the ground (walk/run), 1 = floating.
    ///     (VRChat floats are limited to -1..1, and synced floats are quantised: every tree snaps with flat ranges, see LocoGround/LocoFly.)
    ///     The Base layer is replaced (MA Merge Animator, Replace) by a copy of the VRChat locomotion controller whose Standing
    ///     state blends the default tree / mage ground tree / mage flying tree by KN_Loco. Crouch, prone, jump and fall stay default.
    ///   魔法: KN_Mage (synced int) 1..7 plays one attack/buff motion in the Action layer (ground or flying version by KN_Loco)
    ///     and fires particle effects timed to the motion in the FX layer. The effects sit where the hands actually are at each
    ///     release moment (sampled from the clips), lifted by FlyLift while floating.
    /// Effect textures are copied from the UnityFCAW project (Piloto Studio) into Mage/Textures, plus a few generated ones.
    /// </summary>
    public static class KemoNeonMageSetup
    {
        const string Dir = "Assets/01_Avatars/KemoNeon/Mage";
        const string AnimSrc = "Assets/Flying_Mage_Volume2/Animations/Humanoid/Inplace/";
        const string TexSrc = "D:/UnityGithub/UnityFCAW/UnityFC/Assets/ThirdParty/VFX/Piloto Studio/Textures/";
        const string VrcLocomotion = "Packages/com.vrchat.avatars/Samples/AV3 Demo Assets/Animation/Controllers/vrc_AvatarV3LocomotionLayer.controller";
        const string SfxSrc = "D:/UnityGithub/UnityFCAW/UnityFC/Assets/ThirdParty/Audio/Vefects/Stylized Sound Effects Bundle/";
        public const string LocoParam = "KN_Loco", SpellParam = "KN_Mage", SfxParam = "KN_MageSfx", VoiceParam = "KN_MageVoice";
        public const float LocoGround = 0.5f, LocoFly = 1f;
        /// <summary>KN_Mage values: 1..7 magic, 8..11 伏魔御厨子 (order of Timeline).</summary>
        public const int FirstSukunaSpell = 8;
        // blend thresholds: <=0.2 default, 0.3..0.7 ground, >=0.8 floating (a synced 0.5 arrives as ~0.496/0.504)
        // release points of the flying motions sit ~0.23 m above the ground ones (hips are 0.17 higher, arms lift a bit more)
        const float FlyLift = 0.23f;
        const float Tail = 0.6f;   // FX state runs this long after the motion so hits and trails can finish

        static readonly string[] CopiedTextures =
        {
            "MagicCircle_1", "ManaGain_Runes", "SE_DECAL_Arcane", "Ring_InnerOuterGlow", "Ring_Shockwave2", "StarImpactFlare",
            "Flare_Glint", "tex_Flare_Soft_Arcane", "Impact_Lightrays", "SpiritSphereBloomy", "Spark_1", "Trail_TaperedSoft",
            "Electric_Pickbook2", "LightningTrail_Grey", "Snowflakes_Highres", "FireFlipbook", "Smoke_DissipateFlipbook", "GroundCracks_Radial", "Glints_Pickbook_4x4",
            "AnimeSlash_2", "AnimeSlash_HalfRing", "GlassShards_Pickbook",
        };

        // ------------------------------------------------------------------ timeline (also used by Preview)
        public class Interval { public float on, off; }
        public class SpellTL
        {
            public string key, label, ground, flying, iconTex, menu = "魔法"; public Rect iconRect = new Rect(0, 0, 1, 1);
            public Color color; public float len;
            public Dictionary<GameObject, List<Interval>> active = new Dictionary<GameObject, List<Interval>>();
            public Dictionary<GameObject, AnimationCurve> scale = new Dictionary<GameObject, AnimationCurve>();
            public List<(GameObject go, Type type, string prop, AnimationCurve curve)> extra = new List<(GameObject, Type, string, AnimationCurve)>();
            public float[] preview;
            public Dictionary<string, List<Interval>> activeP;     // same, by avatar-relative path (for Preview)
            public Dictionary<string, AnimationCurve> scaleP;
            public void On(GameObject g, float on, float off = -1f)
            {
                if (!active.TryGetValue(g, out var l)) active[g] = l = new List<Interval>();
                l.Add(new Interval { on = on, off = off < 0 ? len + Tail : off });
            }
        }
        public static List<SpellTL> Timeline;
        public static List<(string path, List<string> spells)> SharedPaths;
        static Dictionary<GameObject, string> groupPath;
        static GameObject persist;

        // ------------------------------------------------------------------ helpers
        /// <summary>Merges a controller with a VRCFury Full Controller (public API, called by reflection: com.vrcfury.api is not
        /// auto-referenced) with all its parameters global. False when VRCFury is not installed.</summary>
        static bool MergeWithVrcFury(GameObject obj, AnimatorController controller, VRCAvatarDescriptor.AnimLayerType type)
        {
            var api = Type.GetType("com.vrcfury.api.FuryComponents, com.vrcfury.api");
            var create = api?.GetMethod("CreateFullController", new[] { typeof(GameObject) });
            if (create == null) { Debug.LogWarning("[KemoNeon] VRCFury API not found, merging " + controller.name + " with MA"); return false; }
            var fc = create.Invoke(null, new object[] { obj });
            fc.GetType().GetMethod("AddController").Invoke(fc, new object[] { controller, type });
            var addGlobal = fc.GetType().GetMethod("AddGlobalParam");
            foreach (var p in controller.parameters) addGlobal.Invoke(fc, new object[] { p.name });
            return true;
        }

        static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureDir(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        /// <summary>Overwrites an existing asset in place (keeps its GUID) or creates it.</summary>
        static T Save<T>(T obj, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(obj, existing);
                existing.name = Path.GetFileNameWithoutExtension(path);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        static AnimationCurve C(params float[] tv)
        {
            var c = new AnimationCurve();
            for (int i = 0; i + 1 < tv.Length; i += 2) c.AddKey(new Keyframe(tv[i], tv[i + 1]));
            return c;
        }

        static AnimationCurve Step(IEnumerable<(float t, float v)> keys)
        {
            var c = new AnimationCurve();
            foreach (var k in keys.OrderBy(k => k.t))
            {
                int i = Array.FindIndex(c.keys, x => Mathf.Abs(x.time - k.t) < 1e-4f);
                if (i >= 0) c.RemoveKey(i);
                c.AddKey(new Keyframe(k.t, k.v));
            }
            for (int i = 0; i < c.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.Constant);
            }
            return c;
        }

        static Gradient Fade(float aIn, float aOut)
        {
            var g = new Gradient();
            var a = new List<GradientAlphaKey> { new GradientAlphaKey(aIn > 0 ? 0f : 1f, 0f) };
            if (aIn > 0) a.Add(new GradientAlphaKey(1f, aIn));
            if (aOut < 1) a.Add(new GradientAlphaKey(1f, aOut));
            a.Add(new GradientAlphaKey(aOut < 1 ? 0f : 1f, 1f));
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, a.ToArray());
            return g;
        }

        static AnimationCurve Flicker(int seed, float lo, float hi, float fadeOut)
        {
            var rnd = new System.Random(seed);
            var c = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.03f, hi));
            for (float t = 0.06f; t < 1f - fadeOut; t += 0.025f) c.AddKey(t, lo + (float)rnd.NextDouble() * (hi - lo));
            c.AddKey(1f, 0f);
            return c;
        }

        // ------------------------------------------------------------------ textures / materials
        static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();

        static Texture2D Tex(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{Dir}/Textures/{name}.png");

        static void ImportTextures()
        {
            EnsureDir(Dir + "/Textures");
            foreach (var n in CopiedTextures)
            {
                var dst = $"{Dir}/Textures/{n}.png";
                if (!File.Exists(dst))
                {
                    var src = TexSrc + n + ".png";
                    if (!File.Exists(src)) throw new Exception("effect texture missing: " + src);
                    File.Copy(src, dst);
                }
                AssetDatabase.ImportAsset(dst);
                var imp = (TextureImporter)AssetImporter.GetAtPath(dst);
                imp.textureType = TextureImporterType.Default;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.mipmapEnabled = true;
                imp.maxTextureSize = n.Contains("Circle") || n.Contains("Runes") || n.Contains("DECAL") ? 1024 : 512;
                imp.alphaSource = n.StartsWith("Smoke") ? TextureImporterAlphaSource.FromGrayScale : TextureImporterAlphaSource.FromInput;
                imp.alphaIsTransparency = true;
                imp.isReadable = false;
                imp.streamingMipmaps = true;   // VRChat requires mip streaming on mipmapped textures
                imp.textureCompression = TextureImporterCompression.Compressed;
                imp.SaveAndReimport();
            }

            // lightning strip with its faint background alpha cut away (it reads as a grey box when additive)
            {
                var src = new Texture2D(2, 2); src.LoadImage(File.ReadAllBytes($"{Dir}/Textures/LightningTrail_Grey.png"));
                var px = src.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    float a = Mathf.Pow(Mathf.Clamp01((px[i].a - 18f) / (255f - 18f)), 1.15f);
                    byte b = (byte)Mathf.RoundToInt(a * 255f);
                    px[i] = new Color32(b, b, b, b);
                }
                var t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false); t.SetPixels32(px);
                var path = $"{Dir}/Textures/KN_Lightning.png";
                File.WriteAllBytes(path, t.EncodeToPNG());
                Object.DestroyImmediate(src); Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(path);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.wrapMode = TextureWrapMode.Clamp; imp.alphaIsTransparency = true; imp.maxTextureSize = 1024; imp.textureCompression = TextureImporterCompression.Compressed; imp.streamingMipmaps = true;
                imp.SaveAndReimport();
            }

            // generated: soft glow dot, vertical light column, beam (fades at both ends along v)
            void Gen(string name, int w, int h, Func<float, float, float> f)
            {
                var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float v = Mathf.Clamp01(f((x + 0.5f) / w, (y + 0.5f) / h));
                        t.SetPixel(x, y, new Color(v, v, v, v));
                    }
                var path = $"{Dir}/Textures/{name}.png";
                File.WriteAllBytes(path, t.EncodeToPNG());
                Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(path);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.wrapMode = TextureWrapMode.Clamp; imp.alphaIsTransparency = true; imp.textureCompression = TextureImporterCompression.Compressed; imp.streamingMipmaps = true;
                imp.SaveAndReimport();
            }
            Gen("KN_Glow", 128, 128, (u, v) =>
            {
                float r = new Vector2(u - 0.5f, v - 0.5f).magnitude * 2f;
                return Mathf.Exp(-r * r * 9f) * 0.85f + Mathf.Exp(-r * r * 2.5f) * 0.35f - 0.03f;
            });
            Gen("KN_Pillar", 128, 256, (u, v) =>
            {
                float x = (u - 0.5f) * 2f;
                float core = Mathf.Exp(-x * x * 18f) + Mathf.Exp(-x * x * 4f) * 0.45f;
                float ends = Mathf.SmoothStep(0f, 1f, v / 0.12f) * Mathf.SmoothStep(0f, 1f, (1f - v) / 0.45f);
                return core * ends;
            });
            // aura cylinder: bright at the bottom, fading upwards, with vertical streaks (whole sine periods, so it wraps)
            Gen("KN_AuraFade", 128, 128, (u, v) =>
            {
                float streak = 0.55f + 0.25f * Mathf.Sin(u * Mathf.PI * 2f * 7f) + 0.2f * Mathf.Sin(u * Mathf.PI * 2f * 13f + 1.3f);
                return Mathf.Pow(1f - v, 2.2f) * Mathf.SmoothStep(0f, 1f, v / 0.04f) * streak;
            });
            Gen("KN_BeamTex", 16, 16, (u, v) => 1f);
            // slash line: thin hot core + glow across u, tapered and faded at both ends along v
            Gen("KN_SlashLine", 64, 512, (u, v) =>
            {
                float taper = Mathf.Pow(Mathf.Sin(Mathf.PI * v), 0.6f);
                float x = (u - 0.5f) * 2f / Mathf.Max(0.05f, taper);
                return Mathf.Exp(-x * x * 60f) + Mathf.Exp(-x * x * 6f) * 0.35f;
            });
            Gen("KN_DomainSigil", 512, 512, (u, v) =>
            {
                float x = (u - 0.5f) * 2f, y = (v - 0.5f) * 2f, r = Mathf.Sqrt(x * x + y * y), a = Mathf.Atan2(y, x);
                if (r > 1f) return 0f;
                float Ring(float rr, float w) => Mathf.Exp(-Mathf.Pow((r - rr) / w, 2f));
                float val = Ring(0.96f, 0.012f) + Ring(0.91f, 0.006f) * 0.8f + Ring(0.64f, 0.01f) + Ring(0.6f, 0.005f) * 0.7f + Ring(0.22f, 0.008f) * 0.8f;
                // tick marks between the outer rings
                float tick = Mathf.Pow(Mathf.Abs(Mathf.Cos(a * 36f)), 60f) * (r > 0.91f && r < 0.96f ? 1f : 0f);
                // radial slash marks of varying length between the middle and outer rings
                var rnd = new System.Random(7); float slash = 0f;
                for (int k = 0; k < 28; k++)
                {
                    float ang = k * Mathf.PI * 2f / 28f + (float)rnd.NextDouble() * 0.08f, r0 = 0.66f + (float)rnd.NextDouble() * 0.06f, r1 = 0.74f + (float)rnd.NextDouble() * 0.15f;
                    float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang), along = x * dx + y * dy, perp = Mathf.Abs(-x * dy + y * dx);
                    if (along < r0 || along > r1) continue;
                    float tpos = (along - r0) / (r1 - r0), width = 0.012f * Mathf.Sin(Mathf.PI * tpos);
                    slash = Mathf.Max(slash, Mathf.Exp(-Mathf.Pow(perp / Mathf.Max(0.001f, width), 2f)));
                }
                // crossing cuts through the centre
                float cuts = 0f;
                foreach (var ang in new[] { 0.35f, 1.2f, 2.05f, 2.75f })
                {
                    float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang), along = x * dx + y * dy, perp = Mathf.Abs(-x * dy + y * dx);
                    float tpos = Mathf.Clamp01((along + 0.58f) / 1.16f), width = 0.016f * Mathf.Sin(Mathf.PI * tpos);
                    if (Mathf.Abs(along) < 0.58f) cuts = Mathf.Max(cuts, Mathf.Exp(-Mathf.Pow(perp / Mathf.Max(0.001f, width), 2f)));
                }
                float glow = Mathf.Exp(-Mathf.Pow((r - 0.8f) / 0.25f, 2f)) * 0.12f;
                return Mathf.Max(val, Mathf.Max(tick, Mathf.Max(slash, cuts * 0.9f))) + glow;
            });
            // shrine faces: dark wood with glowing red outlines and faint vertical grain
            {
                var t = new Texture2D(128, 128, TextureFormat.RGBA32, false);
                for (int y = 0; y < 128; y++)
                    for (int x = 0; x < 128; x++)
                    {
                        float u = (x + 0.5f) / 128f, v = (y + 0.5f) / 128f;
                        float edge = Mathf.Min(Mathf.Min(u, 1 - u), Mathf.Min(v, 1 - v));
                        float line = Mathf.Exp(-edge * edge * 2500f) + Mathf.Exp(-edge * edge * 250f) * 0.3f;
                        float grain = 0.75f + 0.25f * Mathf.Sin(u * 90f + Mathf.Sin(v * 7f) * 2f);
                        var col = new Color(0.07f, 0.025f, 0.03f) * grain + new Color(1f, 0.08f, 0.12f) * line;
                        t.SetPixel(x, y, new Color(Mathf.Clamp01(col.r), Mathf.Clamp01(col.g), Mathf.Clamp01(col.b), 1f));
                    }
                var path = $"{Dir}/Textures/KN_ShrineTex.png";
                File.WriteAllBytes(path, t.EncodeToPNG()); Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(path);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.wrapMode = TextureWrapMode.Clamp; imp.textureCompression = TextureImporterCompression.Compressed; imp.streamingMipmaps = true;
                imp.SaveAndReimport();
            }   // plain: the cylinder UVs are not a clean 0..1 along its length
        }

        // ------------------------------------------------------------------ sound effects (copied from the UnityFCAW project, Vefects)
        static Dictionary<string, string> sfxIndex;
        static AudioClip SfxClip(string file)
        {
            EnsureDir(Dir + "/Sfx");
            var dst = $"{Dir}/Sfx/{file}.wav";
            if (!File.Exists(dst))
            {
                if (sfxIndex == null)
                    sfxIndex = Directory.GetFiles(SfxSrc, "*.wav", SearchOption.AllDirectories)
                        .Where(f => !Path.GetFileName(f).StartsWith("Demo"))
                        .GroupBy(f => Path.GetFileNameWithoutExtension(f)).ToDictionary(gr => gr.Key, gr => gr.First());
                if (!sfxIndex.TryGetValue(file, out var src)) throw new Exception("sound missing: " + file);
                File.Copy(src, dst);
                AssetDatabase.ImportAsset(dst);
            }
            var imp = (AudioImporter)AssetImporter.GetAtPath(dst);
            imp.forceToMono = true; imp.loadInBackground = false;
            var st = imp.defaultSampleSettings;
            st.loadType = AudioClipLoadType.DecompressOnLoad; st.compressionFormat = AudioCompressionFormat.Vorbis; st.quality = 0.45f;
            imp.defaultSampleSettings = st;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<AudioClip>(dst);
        }

        static Type spatialType;
        static void AddSpatial(GameObject o)
        {
            if (spatialType == null)
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] ts; try { ts = asm.GetTypes(); } catch { continue; }
                    spatialType = ts.FirstOrDefault(x => x.Name == "VRCSpatialAudioSource" && typeof(Component).IsAssignableFrom(x));
                    if (spatialType != null) break;
                }
            if (spatialType == null) return;
            var c = o.AddComponent(spatialType);
            void Set(string f, object v) { var fi = spatialType.GetField(f); if (fi != null && fi.FieldType == v.GetType()) fi.SetValue(c, v); }
            Set("Gain", 4f); Set("Near", 0f); Set("Far", 30f); Set("VolumetricRadius", 0f); Set("EnableSpatialization", true); Set("UseAudioSourceVolumeCurve", false);
        }

        static Material Mat(string tex, bool alpha = false, bool bright = false)
        {
            var key = tex + (alpha ? "_AB" : "") + (bright ? "_Hi" : "");
            if (mats.TryGetValue(key, out var m) && m != null) return m;
            EnsureDir(Dir + "/Materials");
            var path = $"{Dir}/Materials/KN_Mage_{key}.mat";
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find(alpha ? "Legacy Shaders/Particles/Alpha Blended" : "Legacy Shaders/Particles/Additive");
            if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
            m.shader = shader;
            m.mainTexture = Tex(tex) ?? throw new Exception("texture not imported: " + tex);
            m.SetColor("_TintColor", alpha ? new Color(0.5f, 0.5f, 0.5f, 0.5f) : bright ? new Color(1f, 1f, 1f, 0.5f) : new Color(0.6f, 0.6f, 0.6f, 0.5f));
            m.SetFloat("_InvFade", 1.5f);
            EditorUtility.SetDirty(m);
            return mats[key] = m;
        }

        // ------------------------------------------------------------------ particle building blocks
        static Transform avatarT;
        static Vector3 P(Vector3 avatarSpace) => avatarT.TransformPoint(avatarSpace);
        static Vector3 Fwd => avatarT.forward;
        static Vector3 Up => avatarT.up;
        static Quaternion FwdRot => Quaternion.LookRotation(Fwd, Up);
        static Mesh tube;
        static Mesh BuiltinMesh(string n) => n == "Tube" ? tube : Resources.GetBuiltinResource<Mesh>(n + ".fbx");

        /// <summary>Open tube like the built-in cylinder (diameter 1, height 2, axis Y) but without caps, v = 0 at the bottom .. 1 at the top.</summary>
        static Mesh MakeTube()
        {
            const int Seg = 40;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var tri = new List<int>();
            for (int i = 0; i <= Seg; i++)
            {
                float a = i * Mathf.PI * 2f / Seg; var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v.Add(d * 0.5f + Vector3.down); uv.Add(new Vector2((float)i / Seg, 0f)); n.Add(d);
                v.Add(d * 0.5f + Vector3.up); uv.Add(new Vector2((float)i / Seg, 1f)); n.Add(d);
                if (i < Seg) { int b = i * 2; tri.AddRange(new[] { b, b + 1, b + 2, b + 1, b + 3, b + 2 }); }
            }
            var m = new Mesh { name = "KN_Tube" };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetNormals(n); m.SetTriangles(tri, 0); m.RecalculateBounds();
            return Save(m, Dir + "/KN_Tube.asset");
        }

        static GameObject Group(Transform parent, string name, Vector3 worldPos, Quaternion rot)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.SetPositionAndRotation(worldPos, rot);
            return g;
        }

        static ParticleSystem PS(GameObject group, string name, string tex, Vector3 worldPos, Quaternion worldRot, bool world = false, bool alpha = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(group.transform, false);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            var ps = go.AddComponent<ParticleSystem>();
            var r = go.GetComponent<ParticleSystemRenderer>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main;
            m.playOnAwake = true; m.loop = false; m.duration = 1f; m.startDelay = 0f;
            m.startLifetime = 1f; m.startSpeed = 0f; m.startSize = 1f; m.startColor = Color.white; m.gravityModifier = 0f;
            m.maxParticles = 200; m.simulationSpace = world ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
            m.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var em = ps.emission; em.rateOverTime = 0f;
            var sh = ps.shape; sh.enabled = false;
            r.sharedMaterial = Mat(tex, alpha);
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.maxParticleSize = 5f;
            return ps;
        }

        static ParticleSystem PS(GameObject group, string name, string tex, bool world = false, bool alpha = false)
            => PS(group, name, tex, group.transform.position, group.transform.rotation, world, alpha);

        static void Bursts(ParticleSystem ps, IEnumerable<float> times, int count)
        {
            var em = ps.emission;
            em.SetBursts(times.Select(t => new ParticleSystem.Burst(t, (short)count)).ToArray());
            var m = ps.main; m.duration = Mathf.Max(0.05f, times.Max() + 0.05f);
        }
        static void Life(ParticleSystem ps, float a, float b = -1) { var m = ps.main; m.startLifetime = b < 0 ? new ParticleSystem.MinMaxCurve(a) : new ParticleSystem.MinMaxCurve(a, b); }
        static void Size(ParticleSystem ps, float a, float b = -1) { var m = ps.main; m.startSize = b < 0 ? new ParticleSystem.MinMaxCurve(a) : new ParticleSystem.MinMaxCurve(a, b); }
        static void Speed(ParticleSystem ps, float a, float b = -1) { var m = ps.main; m.startSpeed = b < 0 ? new ParticleSystem.MinMaxCurve(a) : new ParticleSystem.MinMaxCurve(a, b); }
        static void Col(ParticleSystem ps, Color a) { var m = ps.main; m.startColor = a; }
        static void Col(ParticleSystem ps, Color a, Color b) { var m = ps.main; m.startColor = new ParticleSystem.MinMaxGradient(a, b); }
        static void Grow(ParticleSystem ps, AnimationCurve c) { var s = ps.sizeOverLifetime; s.enabled = true; s.size = new ParticleSystem.MinMaxCurve(1f, c); }
        static void Alpha(ParticleSystem ps, float aIn, float aOut) { var c = ps.colorOverLifetime; c.enabled = true; c.color = new ParticleSystem.MinMaxGradient(Fade(aIn, aOut)); }
        static void RandRot(ParticleSystem ps) { var m = ps.main; m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f); }
        static void Spin(ParticleSystem ps, float degA, float degB)
        { var r = ps.rotationOverLifetime; r.enabled = true; r.z = new ParticleSystem.MinMaxCurve(degA * Mathf.Deg2Rad, degB * Mathf.Deg2Rad); }
        static void Loop(ParticleSystem ps, float rate) { var m = ps.main; m.loop = true; m.duration = 1f; var e = ps.emission; e.rateOverTime = rate; }
        static void Sheet(ParticleSystem ps, int x, int y, bool random)
        {
            var t = ps.textureSheetAnimation; t.enabled = true; t.numTilesX = x; t.numTilesY = y;
            t.animation = ParticleSystemAnimationType.WholeSheet;
            t.frameOverTime = random ? new ParticleSystem.MinMaxCurve(0f, 0.999f) : new ParticleSystem.MinMaxCurve(1f, C(0, 0, 1, 1));
        }
        static void Stretch(ParticleSystem ps, float velScale, float lenScale)
        { var r = ps.GetComponent<ParticleSystemRenderer>(); r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = velScale; r.lengthScale = lenScale; }
        static void Render(ParticleSystem ps, ParticleSystemRenderMode mode) => ps.GetComponent<ParticleSystemRenderer>().renderMode = mode;
        static void Shape(ParticleSystem ps, ParticleSystemShapeType type, float radius, float angle = 25f, Vector3? rot = null, float thickness = 1f)
        {
            var s = ps.shape; s.enabled = true; s.shapeType = type; s.radius = radius; s.angle = angle; s.radiusThickness = thickness;
            if (rot.HasValue) s.rotation = rot.Value;
        }
        static void Drag(ParticleSystem ps, float d) { var l = ps.limitVelocityOverLifetime; l.enabled = true; l.drag = d; l.limit = 1000f; }
        static void Gravity(ParticleSystem ps, float g) { var m = ps.main; m.gravityModifier = g; }
        static void Delay(ParticleSystem ps, float d) { var m = ps.main; m.startDelay = d; }

        static ParticleSystem MeshPS(GameObject g, string name, string tex, string mesh, Vector3 pos, Quaternion rot, Vector3 size3)
        {
            var ps = PS(g, name, tex, pos, rot);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh; r.mesh = BuiltinMesh(mesh); r.alignment = ParticleSystemRenderSpace.Local;
            var m = ps.main; m.startSize3D = true; m.startSizeX = size3.x; m.startSizeY = size3.y; m.startSizeZ = size3.z;
            return ps;
        }

        // ---- shared: ground circles + rising motes + column glow (one set, tinted per spell)
        static GameObject Aura(Transform parent)
        {
            var g = Group(parent, "Aura", avatarT.position, avatarT.rotation);
            var c1 = PS(g, "Circle", "MagicCircle_1", P(new Vector3(0, 0.02f, 0)), avatarT.rotation);
            Render(c1, ParticleSystemRenderMode.HorizontalBillboard); Loop(c1, 0); Bursts(c1, new[] { 0f }, 1); { var m = c1.main; m.loop = true; m.maxParticles = 1; }
            Life(c1, 1000f); Size(c1, 2.4f); Spin(c1, 70f, 70f);
            var c2 = PS(g, "Runes", "ManaGain_Runes", P(new Vector3(0, 0.03f, 0)), avatarT.rotation);
            Render(c2, ParticleSystemRenderMode.HorizontalBillboard); Bursts(c2, new[] { 0f }, 1); { var m = c2.main; m.loop = true; m.maxParticles = 1; }
            Life(c2, 1000f); Size(c2, 3.1f); Spin(c2, -45f, -45f);
            var c3 = PS(g, "Inner", "SE_DECAL_Arcane", P(new Vector3(0, 0.04f, 0)), avatarT.rotation);
            Render(c3, ParticleSystemRenderMode.HorizontalBillboard); Bursts(c3, new[] { 0f }, 1); { var m = c3.main; m.loop = true; m.maxParticles = 1; }
            Life(c3, 1000f); Size(c3, 1.35f); Spin(c3, 120f, 120f);
            var mo = PS(g, "Motes", "Flare_Glint", P(new Vector3(0, 0.05f, 0)), Quaternion.LookRotation(Up, Fwd));
            Loop(mo, 70); Shape(mo, ParticleSystemShapeType.Cone, 1.1f, 0f, null, 0.3f); Life(mo, 0.6f, 1.3f); Speed(mo, 1.2f, 3.2f); Size(mo, 0.08f, 0.22f);
            Grow(mo, C(0, 1, 1, 0)); Alpha(mo, 0.1f, 0.6f);
            // light cylinder around the body (a billboard would sit behind the body and only show above the head)
            var col = MeshPS(g, "Column", "KN_AuraFade", "Tube", P(new Vector3(0, 0.85f, 0)), avatarT.rotation, new Vector3(1.2f, 0.85f, 1.2f));
            Bursts(col, new[] { 0f }, 1); { var m = col.main; m.loop = true; m.maxParticles = 1; }
            Life(col, 1000f); Col(col, new Color(1, 1, 1, 0.6f));
            return g;
        }

        // ---- shared: glowing orb gathering sparks at a hand (BoneProxy follows the hand)
        static GameObject Charge(Transform parent, string name, Animator an, HumanBodyBones hand, HumanBodyBones middle)
        {
            var h = an.GetBoneTransform(hand); var mid = an.GetBoneTransform(middle);
            var pos = mid != null ? Vector3.Lerp(h.position, mid.position, 0.6f) : h.position;
            var g = Group(parent, name, pos, avatarT.rotation);
            var bp = g.AddComponent<ModularAvatarBoneProxy>(); bp.boneReference = hand; bp.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            var orb = PS(g, "Orb", "KN_Glow"); Loop(orb, 30); Life(orb, 0.12f, 0.2f); Size(orb, 0.22f, 0.36f);
            var fl = PS(g, "Flare", "tex_Flare_Soft_Arcane"); Loop(fl, 7); Life(fl, 0.25f, 0.4f); Size(fl, 0.35f, 0.6f); RandRot(fl); Grow(fl, C(0, 0.3f, 0.4f, 1, 1, 0.6f)); Alpha(fl, 0.15f, 0.5f);
            var su = PS(g, "Suck", "Spark_1"); Loop(su, 70); Shape(su, ParticleSystemShapeType.Sphere, 0.38f, 0, null, 0.1f); Speed(su, -1.3f); Life(su, 0.28f);
            Size(su, 0.04f, 0.08f); Stretch(su, 0.06f, 1.5f); Alpha(su, 0.3f, 1f);
            var gl = PS(g, "Glints", "Glints_Pickbook_4x4"); Loop(gl, 18); Sheet(gl, 4, 4, true); Shape(gl, ParticleSystemShapeType.Sphere, 0.25f);
            Speed(gl, 0.1f, 0.4f); Life(gl, 0.3f, 0.6f); Size(gl, 0.08f, 0.16f); Alpha(gl, 0.2f, 0.5f);
            return g;
        }

        // ---- projectile: muzzle flash + ring + sparks, the bolt with a trail, a hit flash/ring at the end of its flight
        static GameObject Bolt(Transform parent, string name, Vector3 p, Color c, float size, float speed, float range, float[] shots, bool snow = false)
        {
            var g = Group(parent, name, P(p), FwdRot);
            float travel = range / speed;
            var core = PS(g, "Core", snow ? "Snowflakes_Highres" : "KN_Glow", true); Bursts(core, shots, 1); Life(core, travel); Speed(core, speed); Size(core, size); Col(core, c);
            if (snow) { Sheet(core, 2, 2, true); Spin(core, 540f, 900f); RandRot(core); }
            var tr = core.trails; tr.enabled = true; tr.ratio = 1f; tr.lifetime = 0.35f; tr.minVertexDistance = 0.04f; tr.worldSpace = true; tr.dieWithParticles = false;
            tr.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, C(0, 1f, 1, 0f)); tr.inheritParticleColor = true; tr.colorOverTrail = new ParticleSystem.MinMaxGradient(Fade(0f, 0.2f));
            core.GetComponent<ParticleSystemRenderer>().trailMaterial = Mat("Trail_TaperedSoft");
            var hot = PS(g, "Hot", "KN_Glow", true); Bursts(hot, shots, 1); Life(hot, travel); Speed(hot, speed); Size(hot, size * 0.5f); Col(hot, Color.white);
            var fl = PS(g, "Flash", "StarImpactFlare"); Bursts(fl, shots, 1); Life(fl, 0.28f); Size(fl, size * 4f); Col(fl, c); RandRot(fl); Grow(fl, C(0, 0.3f, 0.3f, 1.1f, 1, 1.3f)); Alpha(fl, 0f, 0.3f);
            var ring = PS(g, "Ring", "Ring_InnerOuterGlow"); ring.GetComponent<ParticleSystemRenderer>().alignment = ParticleSystemRenderSpace.Local;
            Bursts(ring, shots, 1); Life(ring, 0.35f); Size(ring, size * 4.5f); Col(ring, c); Grow(ring, C(0, 0.1f, 1, 1f)); Alpha(ring, 0f, 0.2f);
            var sp = PS(g, "Sparks", "Spark_1", true); Bursts(sp, shots, 30); Shape(sp, ParticleSystemShapeType.Cone, 0.03f, 28f); Speed(sp, 4f, 14f); Life(sp, 0.15f, 0.45f);
            Size(sp, 0.05f, 0.12f); Col(sp, c, Color.white); Stretch(sp, 0.04f, 2f); Drag(sp, 2f);
            var hitPos = P(p) + Fwd * range;
            var hf = PS(g, "HitFlash", "StarImpactFlare", hitPos, FwdRot); Bursts(hf, shots.Select(s => s + travel), 1); Life(hf, 0.4f); Size(hf, size * 6f); Col(hf, c); RandRot(hf);
            Grow(hf, C(0, 0.4f, 0.2f, 1f, 1, 1.2f)); Alpha(hf, 0f, 0.3f);
            var hr = PS(g, "HitRing", "Ring_Shockwave2", hitPos, FwdRot); Bursts(hr, shots.Select(s => s + travel), 1); Life(hr, 0.5f); Size(hr, size * 8f); Col(hr, c);
            Grow(hr, C(0, 0.1f, 1, 1f)); Alpha(hr, 0f, 0.3f);
            return g;
        }

        // ---- big burst: flash, light rays, shock ring, ground disc, sparks, glitter
        static GameObject Nova(Transform parent, string name, Vector3 p, Color c, float s, float t)
        {
            var g = Group(parent, name, P(p), FwdRot);
            var fl = PS(g, "Flash", "StarImpactFlare"); Bursts(fl, new[] { t }, 1); Life(fl, 0.45f); Size(fl, 4f * s); Col(fl, c); RandRot(fl); Grow(fl, C(0, 0.3f, 0.15f, 1f, 1, 1.2f)); Alpha(fl, 0f, 0.35f);
            var ra = PS(g, "Rays", "Impact_Lightrays"); Bursts(ra, new[] { t }, 1); Life(ra, 0.55f); Size(ra, 5f * s); Col(ra, c); RandRot(ra); Grow(ra, C(0, 0.3f, 1, 1.2f)); Alpha(ra, 0f, 0.4f);
            var sh = PS(g, "Shock", "Ring_Shockwave2"); Bursts(sh, new[] { t }, 1); Life(sh, 0.55f); Size(sh, 6f * s); Col(sh, c); Grow(sh, C(0, 0.05f, 1, 1f)); Alpha(sh, 0f, 0.3f);
            var di = PS(g, "Disc", "Ring_InnerOuterGlow"); Render(di, ParticleSystemRenderMode.HorizontalBillboard); Bursts(di, new[] { t }, 1); Life(di, 0.65f); Size(di, 7f * s); Col(di, c);
            Grow(di, C(0, 0.05f, 1, 1f)); Alpha(di, 0f, 0.3f);
            var sp = PS(g, "Sparks", "Spark_1", true); Bursts(sp, new[] { t }, 70); Shape(sp, ParticleSystemShapeType.Sphere, 0.1f); Speed(sp, 3f * s + 1f, 12f * s + 2f); Life(sp, 0.3f, 0.8f);
            Size(sp, 0.05f, 0.14f); Col(sp, c, Color.white); Stretch(sp, 0.04f, 2f); Gravity(sp, 0.4f); Drag(sp, 1.5f);
            var gl = PS(g, "Glitter", "Glints_Pickbook_4x4", true); Bursts(gl, new[] { t }, 40); Sheet(gl, 4, 4, true); Shape(gl, ParticleSystemShapeType.Sphere, 0.2f); Speed(gl, 1f, 3.5f * s + 0.5f);
            Life(gl, 0.8f, 1.6f); Size(gl, 0.1f, 0.25f); Col(gl, c, Color.white); Drag(gl, 2f); Gravity(gl, -0.05f); Alpha(gl, 0f, 0.6f);
            return g;
        }

        // ---- channelled beam: two cylinders (white core + coloured sheath), streaming sparks, rings travelling along it, muzzle and end hit
        static GameObject Beam(Transform parent, string name, Vector3 p, Color c, float len, float dur)
        {
            var g = Group(parent, name, P(p), FwdRot);
            var cylRot = FwdRot * Quaternion.Euler(90f, 0f, 0f);   // cylinder axis (local Y) along forward
            ParticleSystem Cyl(string n, float w, Color col, int seed)
            {
                var ps = MeshPS(g, n, "KN_BeamTex", "Tube", P(p) + Fwd * (len * 0.5f), cylRot, new Vector3(w, len * 0.5f, w));   // unit cylinder is 2 high
                Bursts(ps, new[] { 0f }, 1); Life(ps, dur); Col(ps, col);
                var so = ps.sizeOverLifetime; so.enabled = true; so.separateAxes = true;
                var fl = Flicker(seed, 0.7f, 1.2f, 0.03f);
                so.x = new ParticleSystem.MinMaxCurve(1f, fl); so.z = new ParticleSystem.MinMaxCurve(1f, fl);
                so.y = new ParticleSystem.MinMaxCurve(1f, C(0, 1f, 1, 1f));
                return ps;
            }
            Cyl("Core", 0.08f, Color.Lerp(c, Color.white, 0.65f), 3);
            Cyl("Sheath", 0.22f, new Color(c.r, c.g, c.b, 0.38f), 7);
            var st = PS(g, "Stream", "Spark_1"); Loop(st, 110); Shape(st, ParticleSystemShapeType.Cone, 0.06f, 3f); Speed(st, 22f, 30f); Life(st, len / 26f);
            Size(st, 0.06f, 0.16f); Col(st, c, Color.white); Stretch(st, 0.03f, 2f);
            var rg = PS(g, "Rings", "Ring_InnerOuterGlow"); rg.GetComponent<ParticleSystemRenderer>().alignment = ParticleSystemRenderSpace.Local;
            Loop(rg, 7); Speed(rg, 9f); Life(rg, len / 9f); Size(rg, 0.55f); Col(rg, c); Grow(rg, C(0, 0.6f, 1, 1.4f)); Alpha(rg, 0.05f, 0.7f);
            { var sh = rg.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 0f; sh.radius = 0.001f; }
            var halo = PS(g, "Halo", "SE_DECAL_Arcane", P(p) + Fwd * 0.1f, FwdRot); halo.GetComponent<ParticleSystemRenderer>().alignment = ParticleSystemRenderSpace.Local;
            Bursts(halo, new[] { 0f }, 1); Life(halo, dur); Size(halo, 0.9f); Col(halo, c); Spin(halo, 200f, 200f); Alpha(halo, 0.05f, 0.95f);
            var mz = PS(g, "Muzzle", "StarImpactFlare"); Loop(mz, 16); Life(mz, 0.18f); Size(mz, 0.6f, 0.9f); Col(mz, c); RandRot(mz);
            var end = Group(g.transform, "End", P(p) + Fwd * len, FwdRot);
            var ef = PS(end, "Flare", "StarImpactFlare"); Loop(ef, 12); Life(ef, 0.25f); Size(ef, 1.3f, 2f); Col(ef, c); RandRot(ef); Alpha(ef, 0f, 0.4f);
            var es = PS(end, "Sparks", "Spark_1", true); Loop(es, 60); Shape(es, ParticleSystemShapeType.Hemisphere, 0.1f, 0, new Vector3(180f, 0, 0)); Speed(es, 2f, 7f);
            Life(es, 0.2f, 0.5f); Size(es, 0.05f, 0.1f); Col(es, c, Color.white); Stretch(es, 0.04f, 2f); Gravity(es, 0.6f);
            foreach (var ps in g.GetComponentsInChildren<ParticleSystem>(true)) { var m = ps.main; if (m.loop) m.duration = 1f; }
            return g;
        }

        // ---- lightning bolt from the hand: crossed flickering arcs, a hot core, flashes at both ends
        static GameObject Lightning(Transform parent, string name, Vector3 p, Color c, float len, float t)
        {
            var g = Group(parent, name, P(p), FwdRot);
            var mid = P(p) + Fwd * (len * 0.5f);
            var arcRot = FwdRot * Quaternion.Euler(0f, -90f, 0f);    // quad X axis along forward
            var arc = MeshPS(g, "Arc", "KN_Lightning", "Quad", mid, arcRot, new Vector3(len, 1.4f, 1f));
            arc.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_Lightning", false, true);
            { var m = arc.main; m.startRotation3D = true; m.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI); m.startRotationY = 0f; m.startRotationZ = 0f; }
            var em = arc.emission; em.SetBursts(new[] { 0f, 0.05f, 0.1f, 0.16f, 0.24f, 0.33f }.Select(x => new ParticleSystem.Burst(t + x, (short)3)).ToArray());
            { var m = arc.main; m.duration = t + 0.4f; }
            Life(arc, 0.06f, 0.12f); Col(arc, c, Color.white);
            var core = MeshPS(g, "Core", "KN_BeamTex", "Tube", mid, FwdRot * Quaternion.Euler(90f, 0, 0), new Vector3(0.045f, len * 0.5f, 0.045f));
            Bursts(core, new[] { t }, 1); Life(core, 0.18f); Col(core, Color.Lerp(c, new Color(1, 1, 1, 0.7f), 0.5f)); Alpha(core, 0f, 0.2f);
            var hf = PS(g, "HandFlash", "StarImpactFlare"); Bursts(hf, new[] { t }, 1); Life(hf, 0.3f); Size(hf, 1.6f); Col(hf, c); RandRot(hf); Alpha(hf, 0f, 0.3f);
            var hs = PS(g, "HandSparks", "Spark_1", true); Bursts(hs, new[] { t }, 30); Shape(hs, ParticleSystemShapeType.Sphere, 0.05f); Speed(hs, 2f, 8f); Life(hs, 0.15f, 0.4f);
            Size(hs, 0.04f, 0.1f); Col(hs, c, Color.white); Stretch(hs, 0.04f, 2f);
            var hit = Group(g.transform, "Hit", P(p) + Fwd * len, FwdRot);
            var xf = PS(hit, "Flash", "StarImpactFlare"); Bursts(xf, new[] { t + 0.02f }, 1); Life(xf, 0.45f); Size(xf, 3.2f); Col(xf, c); RandRot(xf); Alpha(xf, 0f, 0.3f);
            var xs = PS(hit, "Shock", "Ring_Shockwave2"); Bursts(xs, new[] { t + 0.02f }, 1); Life(xs, 0.5f); Size(xs, 4f); Col(xs, c); Grow(xs, C(0, 0.1f, 1, 1)); Alpha(xs, 0f, 0.3f);
            var xp = PS(hit, "Sparks", "Spark_1", true); Bursts(xp, new[] { t + 0.02f }, 50); Shape(xp, ParticleSystemShapeType.Sphere, 0.1f); Speed(xp, 3f, 10f); Life(xp, 0.2f, 0.6f);
            Size(xp, 0.05f, 0.12f); Col(xp, c, Color.white); Stretch(xp, 0.04f, 2f); Gravity(xp, 0.8f);
            return g;
        }

        // ---- warning circles at the target (on the ground and in the sky) while the hand is raised
        static GameObject StrikeMark(Transform parent, string name, Vector3 ground, Color c, float dur)
        {
            var g = Group(parent, name, P(ground), avatarT.rotation);
            var gc = PS(g, "GroundCircle", "SE_DECAL_Arcane", P(ground) + Up * 0.03f, avatarT.rotation); Render(gc, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(gc, new[] { 0f }, 1); Life(gc, dur); Size(gc, 2.6f); Col(gc, c); Spin(gc, 150f, 150f); Grow(gc, C(0, 0f, 0.2f, 1f, 1, 1.1f)); Alpha(gc, 0.1f, 0.9f);
            var sc = PS(g, "SkyCircle", "MagicCircle_1", P(ground) + Up * 6f, avatarT.rotation); Render(sc, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(sc, new[] { 0f }, 1); Life(sc, dur + 0.5f); Size(sc, 3.6f); Col(sc, c); Spin(sc, -90f, -90f); Grow(sc, C(0, 0f, 0.25f, 1f, 1, 1f)); Alpha(sc, 0.1f, 0.8f);
            var fall = PS(g, "Motes", "Flare_Glint", P(ground) + Up * 5.9f, Quaternion.LookRotation(-Up, Fwd)); Loop(fall, 40);
            Shape(fall, ParticleSystemShapeType.Cone, 1.5f, 0f, null, 0.6f); Speed(fall, 3f, 6f); Life(fall, 0.6f, 1f); Size(fall, 0.1f, 0.2f); Col(fall, c, Color.white); Alpha(fall, 0.1f, 0.6f);
            return g;
        }

        // ---- the strike itself: vertical lightning, light column, ground flash, shock ring, glowing cracks, dust, sparks
        static GameObject SkyStrike(Transform parent, string name, Vector3 ground, Color c, float t)
        {
            var g = Group(parent, name, P(ground), avatarT.rotation);
            var arcRot = avatarT.rotation * Quaternion.Euler(0f, 0f, 90f);   // quad X axis pointing up
            var arc = MeshPS(g, "Arc", "KN_Lightning", "Quad", P(ground) + Up * 4.5f, arcRot, new Vector3(9f, 2.4f, 1f));
            arc.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_Lightning", false, true);
            { var m = arc.main; m.startRotation3D = true; m.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI); m.startRotationY = 0f; m.startRotationZ = 0f; m.duration = t + 0.6f; }
            arc.emission.SetBursts(new[] { 0f, 0.06f, 0.12f, 0.2f, 0.3f, 0.42f }.Select(x => new ParticleSystem.Burst(t + x, (short)3)).ToArray());
            Life(arc, 0.07f, 0.13f); Col(arc, c, Color.white);
            var col = PS(g, "Column", "KN_Pillar", P(ground) + Up * 5f, avatarT.rotation); Render(col, ParticleSystemRenderMode.VerticalBillboard);
            Bursts(col, new[] { t }, 1); { var m = col.main; m.startSize3D = true; m.startSizeX = 1.6f; m.startSizeY = 10f; m.startSizeZ = 1f; }
            Life(col, 0.7f); Col(col, Color.Lerp(c, Color.white, 0.3f));
            { var so = col.sizeOverLifetime; so.enabled = true; so.separateAxes = true; so.x = new ParticleSystem.MinMaxCurve(1f, C(0, 1.2f, 1, 0.1f)); so.y = new ParticleSystem.MinMaxCurve(1f, C(0, 1, 1, 1)); so.z = new ParticleSystem.MinMaxCurve(1f, C(0, 1, 1, 1)); }
            Alpha(col, 0f, 0.4f);
            var fl = PS(g, "Flash", "StarImpactFlare", P(ground) + Up * 0.6f, avatarT.rotation); Bursts(fl, new[] { t }, 1); Life(fl, 0.5f); Size(fl, 5.5f); Col(fl, c); RandRot(fl); Alpha(fl, 0f, 0.3f);
            var sh = PS(g, "Shock", "Ring_Shockwave2", P(ground) + Up * 0.06f, avatarT.rotation); Render(sh, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(sh, new[] { t }, 1); Life(sh, 0.75f); Size(sh, 7.5f); Col(sh, c); Grow(sh, C(0, 0.05f, 1, 1f)); Alpha(sh, 0f, 0.3f);
            var cr = PS(g, "Cracks", "GroundCracks_Radial", P(ground) + Up * 0.04f, avatarT.rotation); Render(cr, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(cr, new[] { t }, 1); Life(cr, 2.3f); Size(cr, 3.6f); Col(cr, c); RandRot(cr); Alpha(cr, 0f, 0.4f);
            var du = PS(g, "Dust", "Smoke_DissipateFlipbook", P(ground) + Up * 0.15f, Quaternion.LookRotation(Up, Fwd), true, true);
            Bursts(du, new[] { t + 0.03f }, 16); Shape(du, ParticleSystemShapeType.Circle, 0.4f); Speed(du, 2.5f, 5f); Life(du, 0.8f, 1.4f); Size(du, 0.9f, 1.8f);
            Col(du, new Color(0.75f, 0.8f, 0.95f, 0.45f)); Sheet(du, 4, 4, false); Drag(du, 3f); Grow(du, C(0, 0.6f, 1, 1.3f)); RandRot(du);
            var sp = PS(g, "Sparks", "Spark_1", P(ground) + Up * 0.2f, Quaternion.LookRotation(Up, Fwd), true); Bursts(sp, new[] { t }, 90);
            Shape(sp, ParticleSystemShapeType.Cone, 0.3f, 55f); Speed(sp, 4f, 13f); Life(sp, 0.3f, 0.9f); Size(sp, 0.05f, 0.14f); Col(sp, c, Color.white); Stretch(sp, 0.04f, 2f); Gravity(sp, 1.2f);
            return g;
        }

        // ================================================================== 伏魔御厨子 (original effects: white edge, black seam, red glow)
        static void Fudge(ParticleSystem ps, float f) => ps.GetComponent<ParticleSystemRenderer>().sortingFudge = f;   // higher = drawn earlier (behind)
        static Material InkMat(string tex) => Mat(tex, true);
        static readonly Color InkCol = new Color(0.02f, 0f, 0.01f, 0.95f);
        static readonly Color MistCol = new Color(0.45f, 0f, 0.05f, 0.5f);

        /// <summary>One view-facing slash line (KN_SlashLine) with width/length animated over its life.</summary>
        static ParticleSystem LinePS(GameObject g, string name, Vector3 pos, Material mat, Color col, float w, float len, float deg, float t, float life, AnimationCurve width, AnimationCurve length = null, float fudge = 0f)
        {
            var ps = PS(g, name, "KN_SlashLine", pos, FwdRot); ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat; Fudge(ps, fudge);
            Bursts(ps, new[] { t }, 1); Life(ps, life); Col(ps, col);
            var m = ps.main; m.startSize3D = true; m.startSizeX = w; m.startSizeY = len; m.startSizeZ = 1f; m.startRotation = deg * Mathf.Deg2Rad;
            var so = ps.sizeOverLifetime; so.enabled = true; so.separateAxes = true;
            so.x = new ParticleSystem.MinMaxCurve(1f, width); so.y = new ParticleSystem.MinMaxCurve(1f, length ?? C(0, 0.05f, 0.06f, 1f, 1, 1.05f)); so.z = new ParticleSystem.MinMaxCurve(1f, C(0, 1, 1, 1));
            return ps;
        }

        // ---- shared by the 伏魔御厨子 techniques: black and red cursed energy rising from the feet
        static GameObject CursedAura(Transform parent, Color c)
        {
            var g = Group(parent, "CursedAura", avatarT.position, avatarT.rotation);
            var up = Quaternion.LookRotation(Up, Fwd);
            var cr = PS(g, "Cracks", "GroundCracks_Radial", P(new Vector3(0, 0.03f, 0)), avatarT.rotation); Render(cr, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(cr, new[] { 0f }, 1); { var m = cr.main; m.loop = true; m.maxParticles = 1; } Life(cr, 1000f); Size(cr, 3.2f); Col(cr, c);
            var rg = PS(g, "Ring", "Ring_InnerOuterGlow", P(new Vector3(0, 0.04f, 0)), avatarT.rotation); Render(rg, ParticleSystemRenderMode.HorizontalBillboard);
            Loop(rg, 2.5f); Life(rg, 0.8f); Size(rg, 3.4f); Col(rg, c); Grow(rg, C(0, 0.3f, 1, 1f)); Alpha(rg, 0.1f, 0.4f);
            var sm = PS(g, "Smoke", "Smoke_DissipateFlipbook", P(new Vector3(0, 0.1f, 0)), up, true, true); Fudge(sm, 30f);
            Loop(sm, 28); Shape(sm, ParticleSystemShapeType.Cone, 0.45f, 6f); Speed(sm, 0.8f, 2.2f); Life(sm, 0.7f, 1.2f); Size(sm, 0.5f, 1.1f);
            Col(sm, InkCol, new Color(0.25f, 0f, 0.04f, 0.7f)); Sheet(sm, 4, 4, false); RandRot(sm); Spin(sm, -60f, 60f); Grow(sm, C(0, 0.6f, 1, 1.5f)); { var m = sm.main; m.maxParticles = 80; }
            var fi = PS(g, "Flames", "FireFlipbook", P(new Vector3(0, 0.05f, 0)), up, true); Loop(fi, 34); Shape(fi, ParticleSystemShapeType.Cone, 0.42f, 4f);
            Speed(fi, 1f, 2.6f); Life(fi, 0.35f, 0.65f); Size(fi, 0.35f, 0.75f); Col(fi, c, Color.Lerp(c, new Color(1f, 0.5f, 0.3f), 0.4f)); Sheet(fi, 4, 2, false); RandRot(fi);
            var col = MeshPS(g, "Column", "KN_AuraFade", "Tube", P(new Vector3(0, 0.9f, 0)), avatarT.rotation, new Vector3(1.15f, 0.9f, 1.15f));
            Bursts(col, new[] { 0f }, 1); { var m = col.main; m.loop = true; m.maxParticles = 1; } Life(col, 1000f); Col(col, new Color(c.r, c.g, c.b, 0.75f));
            var em = PS(g, "Embers", "KN_Glow", P(new Vector3(0, 0.1f, 0)), up, true); Loop(em, 30); Shape(em, ParticleSystemShapeType.Cone, 0.7f, 10f);
            Speed(em, 1f, 3f); Life(em, 0.6f, 1.2f); Size(em, 0.04f, 0.1f); Col(em, c, new Color(1f, 0.6f, 0.5f)); Alpha(em, 0.1f, 0.6f);
            return g;
        }

        // ---- burst of instant cuts at a point: white lines, black seams, flash, red mist, sparks
        static GameObject CutBurst(Transform parent, string name, Vector3 p, Color c, float[] times, float s)
        {
            var g = Group(parent, name, P(p), FwdRot);
            var cut = PS(g, "Cuts", "KN_SlashLine", true); cut.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            Bursts(cut, times, 5); Shape(cut, ParticleSystemShapeType.Sphere, 0.7f * s); Life(cut, 0.12f, 0.25f); Col(cut, Color.white, c); RandRot(cut); Alpha(cut, 0f, 0.4f);
            { var m = cut.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.12f * s, 0.25f * s); m.startSizeY = new ParticleSystem.MinMaxCurve(2.5f * s, 5f * s); m.startSizeZ = 1f; }
            var ink = PS(g, "Seams", "KN_SlashLine", true); ink.GetComponent<ParticleSystemRenderer>().sharedMaterial = InkMat("KN_SlashLine"); Fudge(ink, 10f);
            Bursts(ink, times, 3); Shape(ink, ParticleSystemShapeType.Sphere, 0.6f * s); Life(ink, 0.25f, 0.45f); Col(ink, InkCol); RandRot(ink); Alpha(ink, 0f, 0.5f);
            { var m = ink.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.18f * s, 0.32f * s); m.startSizeY = new ParticleSystem.MinMaxCurve(2f * s, 4f * s); m.startSizeZ = 1f; }
            var fl = PS(g, "Flash", "StarImpactFlare"); Bursts(fl, times, 1); Life(fl, 0.3f); Size(fl, 2.6f * s); Col(fl, c); RandRot(fl); Alpha(fl, 0f, 0.3f);
            var mi = PS(g, "Mist", "Smoke_DissipateFlipbook", true, true); Fudge(mi, 30f); Bursts(mi, times, 5); Shape(mi, ParticleSystemShapeType.Sphere, 0.4f * s);
            Speed(mi, 0.4f, 1.4f); Life(mi, 0.8f, 1.3f); Size(mi, 1f * s, 1.8f * s); Col(mi, MistCol, new Color(0.2f, 0f, 0.02f, 0.6f)); Sheet(mi, 4, 4, false); RandRot(mi); Drag(mi, 2f); Grow(mi, C(0, 0.6f, 1, 1.3f));
            var sp = PS(g, "Sparks", "Spark_1", true); Bursts(sp, times, 35); Shape(sp, ParticleSystemShapeType.Sphere, 0.3f); Speed(sp, 3f, 12f); Life(sp, 0.15f, 0.45f);
            Size(sp, 0.05f, 0.12f); Col(sp, c, Color.white); Stretch(sp, 0.04f, 2.5f); Gravity(sp, 0.6f);
            return g;
        }

        // ---- 解: crescent blade waves (white core, black seam, red glow + trail) flying forward, speed lines, cut bursts where they land
        static GameObject SlashFly(Transform parent, string name, Vector3 p, Color c, float[] shots, float[] rolls, float speed, float range, float s = 1f, bool marks = false)
        {
            var g = Group(parent, name, P(p), FwdRot);
            float travel = range / speed;
            for (int i = 0; i < shots.Length; i++)
            {
                float t = shots[i];
                // the quad's X axis points backwards (the crescent bulges forward), rolled about the flight axis; the cone is turned back to forward
                var rot = FwdRot * Quaternion.Euler(0f, 0f, rolls[i % rolls.Length]) * Quaternion.Euler(0f, 90f, 0f);
                ParticleSystem Cres(string n, Material mat, float size, Color col, float fudge)
                {
                    var ps = MeshPS(g, n + i, "AnimeSlash_2", "Quad", P(p), rot, new Vector3(size, size, 1f));
                    ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat; Fudge(ps, fudge);
                    var m = ps.main; m.simulationSpace = ParticleSystemSimulationSpace.World;
                    Bursts(ps, new[] { t }, 1); Speed(ps, speed); Life(ps, travel); Col(ps, col);
                    var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 0f; sh.radius = 0.001f; sh.rotation = new Vector3(0f, -90f, 0f);
                    Grow(ps, C(0, 0.45f, 0.15f, 1f, 1, 1.35f)); Alpha(ps, 0f, 0.8f);
                    return ps;
                }
                var glow = Cres("Glow", Mat("AnimeSlash_2"), 2.7f * s, c, 40f);
                Cres("Ink", InkMat("AnimeSlash_2"), 2.1f * s, InkCol, 20f);
                var core = Cres("Core", Mat("AnimeSlash_2", false, true), 1.75f * s, Color.white, 0f);
                if (marks) WallMarks(core, c, rolls[i % rolls.Length]);
                var tr = glow.trails; tr.enabled = true; tr.ratio = 1f; tr.lifetime = 0.3f; tr.minVertexDistance = 0.05f; tr.worldSpace = true; tr.dieWithParticles = false;
                tr.inheritParticleColor = false; tr.colorOverLifetime = new ParticleSystem.MinMaxGradient(c); tr.widthOverTrail = new ParticleSystem.MinMaxCurve(0.2f, C(0, 1, 1, 0));
                glow.GetComponent<ParticleSystemRenderer>().trailMaterial = Mat("Trail_TaperedSoft");
            }
            var sl = PS(g, "SpeedLines", "Spark_1", true); Bursts(sl, shots, 18); Shape(sl, ParticleSystemShapeType.Cone, 0.2f * s, 5f); Speed(sl, speed * 0.9f, speed * 1.4f);
            Life(sl, 0.15f, 0.3f); Size(sl, 0.05f, 0.1f); Col(sl, Color.white, c); Stretch(sl, 0.05f, 5f);
            var sw = PS(g, "Swish", "AnimeSlash_HalfRing"); Bursts(sw, shots, 1); Life(sw, 0.18f); Size(sw, 1.1f * s, 1.4f * s); Col(sw, c); RandRot(sw); Grow(sw, C(0, 0.5f, 1, 1.3f)); Alpha(sw, 0f, 0.3f);
            var mf = PS(g, "Muzzle", "StarImpactFlare"); Bursts(mf, shots, 1); Life(mf, 0.2f); Size(mf, 1.2f * s); Col(mf, Color.Lerp(c, Color.white, 0.3f)); RandRot(mf);
            CutBurst(g.transform, "Hit", p + new Vector3(0, 0, range), c, shots.Select(x => x + travel).ToArray(), 1.1f * s);
            return g;
        }

        /// <summary>The blade wave dies on world geometry (walls, floors) and spawns sparks and a slash mark that stays a few seconds.</summary>
        static void WallMarks(ParticleSystem core, Color c, float roll)
        {
            var col = core.collision; col.enabled = true; col.type = ParticleSystemCollisionType.World; col.mode = ParticleSystemCollisionMode.Collision3D;
            col.quality = ParticleSystemCollisionQuality.Medium; col.collidesWith = (1 << 0) | (1 << 11); col.lifetimeLoss = 1f; col.bounce = 0f; col.dampen = 1f;
            col.radiusScale = 0.15f; col.enableDynamicColliders = false; col.sendCollisionMessages = false;
            // the sub-emitters sit in the always-active Persist group (not under the spell group, which is switched off when the spell ends)
            ParticleSystem Sub(string n, string tex, Material mat)
            {
                var ps = PS(persist, core.name.Replace("Core", "Kai") + "_" + n, tex, true); ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
                var m = ps.main; m.loop = false; m.duration = 0.1f; m.playOnAwake = false;
                return ps;
            }
            var sp = Sub("WallSparks", "Spark_1", Mat("Spark_1")); sp.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 45) });
            Shape(sp, ParticleSystemShapeType.Sphere, 0.1f); Speed(sp, 3f, 12f); Life(sp, 0.2f, 0.6f); Size(sp, 0.05f, 0.12f); Col(sp, c, Color.white); Stretch(sp, 0.04f, 2.5f); Gravity(sp, 1f);
            var fl = Sub("WallFlash", "StarImpactFlare", Mat("StarImpactFlare")); fl.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            Life(fl, 0.3f); Size(fl, 2.4f); Col(fl, c); RandRot(fl); Alpha(fl, 0f, 0.3f);
            var mk = Sub("WallMark", "KN_SlashLine", Mat("KN_SlashLine", false, true)); mk.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            Life(mk, 3.5f); Col(mk, Color.Lerp(c, Color.white, 0.35f));
            { var m = mk.main; m.startSize3D = true; m.startSizeX = 0.22f; m.startSizeY = 2.4f; m.startSizeZ = 1f; m.startRotation = (90f - roll) * Mathf.Deg2Rad; }
            { var so = mk.sizeOverLifetime; so.enabled = true; so.separateAxes = true; so.x = new ParticleSystem.MinMaxCurve(1f, C(0, 1.6f, 0.05f, 1f, 1, 0.7f)); so.y = new ParticleSystem.MinMaxCurve(1f, C(0, 0.2f, 0.04f, 1f, 1, 1f)); so.z = new ParticleSystem.MinMaxCurve(1f, C(0, 1, 1, 1)); }
            Alpha(mk, 0f, 0.7f);
            var gw = Sub("WallMarkGlow", "KN_SlashLine", Mat("KN_SlashLine")); gw.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            Life(gw, 3.5f); Col(gw, c);
            { var m = gw.main; m.startSize3D = true; m.startSizeX = 0.9f; m.startSizeY = 2.8f; m.startSizeZ = 1f; m.startRotation = (90f - roll) * Mathf.Deg2Rad; }
            Alpha(gw, 0f, 0.5f);
            { var cm = core.main; cm.playOnAwake = true; }
            var se = core.subEmitters; se.enabled = true;
            foreach (var x in new[] { sp, fl, mk, gw }) se.AddSubEmitter(x, ParticleSystemSubEmitterType.Collision, ParticleSystemSubEmitterProperties.InheritNothing);
        }

        // ---- a cloud of instant cuts in a region (連斬 target, domain)
        static GameObject SlashStorm(Transform parent, string name, Vector3 center, Color c, float radius, float rate, float sizeMin, float sizeMax, float shell = 1f)
        {
            var g = Group(parent, name, P(center), avatarT.rotation);
            var gl = PS(g, "SlashGlow", "AnimeSlash_2", true); Fudge(gl, 30f);
            Loop(gl, rate * 0.5f); Shape(gl, ParticleSystemShapeType.Sphere, radius, 0, null, shell); Life(gl, 0.12f, 0.2f); Size(gl, sizeMin * 1.3f, sizeMax * 1.4f);
            Col(gl, c); RandRot(gl); Grow(gl, C(0, 0.5f, 1, 1.25f)); Alpha(gl, 0f, 0.5f); { var m = gl.main; m.maxParticles = 300; }
            var sl = PS(g, "Slashes", "AnimeSlash_2", true); sl.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("AnimeSlash_2", false, true);
            Loop(sl, rate); Shape(sl, ParticleSystemShapeType.Sphere, radius, 0, null, shell); Life(sl, 0.08f, 0.16f); Size(sl, sizeMin, sizeMax);
            Col(sl, Color.white, c); RandRot(sl); Grow(sl, C(0, 0.5f, 1, 1.25f)); Alpha(sl, 0f, 0.5f); { var m = sl.main; m.maxParticles = 400; }
            var ln = PS(g, "Lines", "KN_SlashLine", true); ln.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            Loop(ln, rate * 0.7f); Shape(ln, ParticleSystemShapeType.Sphere, radius, 0, null, shell); Life(ln, 0.06f, 0.12f);
            { var m = ln.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(sizeMin * 0.06f, sizeMax * 0.08f); m.startSizeY = new ParticleSystem.MinMaxCurve(sizeMin * 1.2f, sizeMax * 1.6f); m.startSizeZ = 1f; m.maxParticles = 400; }
            Col(ln, Color.white, c); RandRot(ln); Alpha(ln, 0f, 0.4f);
            var se = PS(g, "Seams", "KN_SlashLine", true); se.GetComponent<ParticleSystemRenderer>().sharedMaterial = InkMat("KN_SlashLine"); Fudge(se, -5f);
            Loop(se, rate * 0.45f); Shape(se, ParticleSystemShapeType.Sphere, radius, 0, null, shell); Life(se, 0.15f, 0.3f);
            { var m = se.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(sizeMin * 0.09f, sizeMax * 0.11f); m.startSizeY = new ParticleSystem.MinMaxCurve(sizeMin * 1.1f, sizeMax * 1.5f); m.startSizeZ = 1f; m.maxParticles = 300; }
            Col(se, InkCol); RandRot(se); Alpha(se, 0f, 0.5f);
            var sp = PS(g, "Sparks", "Spark_1", true); Loop(sp, rate * 2.5f); Shape(sp, ParticleSystemShapeType.Sphere, radius, 0, null, shell); Speed(sp, 3f, 9f);
            Life(sp, 0.15f, 0.4f); Size(sp, 0.04f, 0.1f); Col(sp, c, Color.white); Stretch(sp, 0.04f, 2f); Gravity(sp, 0.5f); { var m = sp.main; m.maxParticles = 600; }
            var fl = PS(g, "Flicker", "StarImpactFlare", true); Loop(fl, rate * 0.25f); Shape(fl, ParticleSystemShapeType.Sphere, radius, 0, null, shell);
            Life(fl, 0.08f, 0.14f); Size(fl, sizeMin * 0.8f, sizeMax); Col(fl, c); RandRot(fl);
            return g;
        }

        // ---- slash rings whirling around the body
        static GameObject Whirl(Transform parent, string name, Color c, float[] times)
        {
            var g = Group(parent, name, P(new Vector3(0, 1.0f, 0)), avatarT.rotation);
            foreach (var (n, y, size) in new[] { ("RingLow", 0.55f, 3.0f), ("RingHigh", 1.35f, 2.4f) })
            {
                var ts = times.Select(t => t + (n == "RingHigh" ? 0.07f : 0f)).ToArray();
                var r = PS(g, n, "AnimeSlash_HalfRing", P(new Vector3(0, y, 0)), avatarT.rotation); Render(r, ParticleSystemRenderMode.HorizontalBillboard);
                r.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("AnimeSlash_HalfRing", false, true);
                Bursts(r, ts, 1); Life(r, 0.28f); Size(r, size); Col(r, Color.white, c); RandRot(r); Spin(r, 900f, 1100f);
                Grow(r, C(0, 0.7f, 1, 1.15f)); Alpha(r, 0f, 0.4f);
                var gl = PS(g, n + "Glow", "AnimeSlash_HalfRing", P(new Vector3(0, y, 0)), avatarT.rotation); Render(gl, ParticleSystemRenderMode.HorizontalBillboard);
                Bursts(gl, ts, 1); Life(gl, 0.34f); Size(gl, size * 1.3f); Col(gl, c); RandRot(gl); Spin(gl, 800f, 1000f); Alpha(gl, 0f, 0.4f);
            }
            return g;
        }

        // ---- big X cut: red glow, black opened seam, white edge, then a radial aftershock
        static GameObject CrossCut(Transform parent, string name, Vector3 p, Color c, float s)
        {
            var g = Group(parent, name, P(p), FwdRot); var pos = P(p);
            foreach (var (n, deg, t) in new[] { ("A", 42f, 0f), ("B", -42f, 0.09f) })
            {
                LinePS(g, "Glow" + n, pos, Mat("KN_SlashLine"), c, 2.8f * s, 8.5f * s, deg, t, 0.85f, C(0, 1f, 0.2f, 1f, 1, 0f), null, 40f);
                LinePS(g, "Ink" + n, pos, InkMat("KN_SlashLine"), InkCol, 0.95f * s, 7.5f * s, deg, t + 0.04f, 0.95f, C(0, 0.15f, 0.18f, 1f, 0.7f, 0.85f, 1, 0f), null, 20f);
                LinePS(g, "Edge" + n, pos, Mat("KN_SlashLine", false, true), Color.white, 0.7f * s, 8f * s, deg, t, 0.5f, C(0, 1.3f, 0.25f, 0.6f, 1, 0f));
            }
            Nova(g.transform, "Burst", Vector3.zero, c, 0.9f * s, 0.05f).transform.SetPositionAndRotation(pos, FwdRot);
            var ra = PS(g, "Radial", "Spark_1", true); Bursts(ra, new[] { 0.22f }, 60); Shape(ra, ParticleSystemShapeType.Sphere, 0.2f * s); Speed(ra, 14f * s, 30f * s);
            Life(ra, 0.15f, 0.32f); Size(ra, 0.06f, 0.13f); Col(ra, Color.white, c); Stretch(ra, 0.06f, 8f);
            var mi = PS(g, "Mist", "Smoke_DissipateFlipbook", true, true); Fudge(mi, 50f); Bursts(mi, new[] { 0.06f }, 12); Shape(mi, ParticleSystemShapeType.Sphere, 0.8f * s);
            Speed(mi, 0.6f, 2f); Life(mi, 1f, 1.6f); Size(mi, 1.2f * s, 2.4f * s); Col(mi, MistCol, new Color(0.15f, 0f, 0.02f, 0.6f)); Sheet(mi, 4, 4, false); RandRot(mi); Drag(mi, 2f); Grow(mi, C(0, 0.5f, 1, 1.4f));
            return g;
        }

        /// <summary>Shrine silhouette built from boxes (dark wood, glowing red outlines), base at the origin, front towards +Z.</summary>
        static Mesh MakeShrine()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            void Box(Vector3 c, Vector3 size, Vector3 euler)
            {
                var q = Quaternion.Euler(euler);
                foreach (var d in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
                {
                    var u = Mathf.Abs(d.y) > 0.5f ? Vector3.right : Vector3.Cross(Vector3.up, d);
                    var w = Vector3.Cross(d, u);
                    int b = v.Count;
                    var pts = new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) };
                    foreach (var (a, bb) in pts)
                    {
                        v.Add(c + q * Vector3.Scale((d + u * a + w * bb) * 0.5f, size)); n.Add(q * d); uv.Add(new Vector2((a + 1) / 2, (bb + 1) / 2));
                    }
                    bool front = Vector3.Dot(Vector3.Cross(v[b + 1] - v[b], v[b + 2] - v[b]), q * d) > 0;
                    if (front) tri.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 }); else tri.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
                }
            }
            Box(new Vector3(0, 0.3f, 0), new Vector3(6.4f, 0.6f, 4.4f), Vector3.zero);            // platform
            Box(new Vector3(0, 0.15f, 2.5f), new Vector3(2.4f, 0.3f, 0.7f), Vector3.zero);        // step
            foreach (var x in new[] { -2.3f, 2.3f }) foreach (var z in new[] { -1.5f, 1.5f })
                    Box(new Vector3(x, 2.0f, z), new Vector3(0.36f, 2.8f, 0.36f), Vector3.zero);  // pillars
            Box(new Vector3(0, 2.0f, -0.3f), new Vector3(3.8f, 2.8f, 2.4f), Vector3.zero);       // hall
            Box(new Vector3(0, 3.5f, 0), new Vector3(5.2f, 0.25f, 3.4f), Vector3.zero);          // beam ring
            foreach (var sgn in new[] { 1f, -1f })
            {
                Box(new Vector3(0, 3.95f, sgn * 1.25f), new Vector3(7.4f, 0.22f, 3.0f), new Vector3(sgn * 26f, 0, 0));   // lower roof
                Box(new Vector3(sgn * 3.75f, 3.75f, 0), new Vector3(0.9f, 0.18f, 4.6f), new Vector3(0, 0, -sgn * 18f)); // upturned eaves
                Box(new Vector3(0, 5.05f, sgn * 0.7f), new Vector3(4.6f, 0.2f, 1.7f), new Vector3(sgn * 32f, 0, 0));    // upper roof
                Box(new Vector3(sgn * 2.35f, 6.0f, 0), new Vector3(0.16f, 1.4f, 0.16f), new Vector3(0, 0, -sgn * 20f)); // horns
            }
            Box(new Vector3(0, 4.55f, 0), new Vector3(1.6f, 0.9f, 1.2f), Vector3.zero);          // upper hall
            Box(new Vector3(0, 5.5f, 0), new Vector3(5.0f, 0.22f, 0.3f), Vector3.zero);          // ridge
            var m = new Mesh { name = "KN_Shrine" };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateBounds();
            return Save(m, Dir + "/KN_Shrine.asset");
        }

        static GameObject Shrine(Transform parent, string name, Vector3 p, Color c)
        {
            var g = Group(parent, name, P(p), FwdRot);
            var riser = new GameObject("Riser"); riser.transform.SetParent(g.transform, false);   // animated up out of the ground
            var mo = new GameObject("Mesh"); mo.transform.SetParent(riser.transform, false);
            mo.AddComponent<MeshFilter>().sharedMesh = MakeShrine();
            var mr = mo.AddComponent<MeshRenderer>();
            var path = $"{Dir}/Materials/KN_Mage_Shrine.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Unlit/Texture")); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = Shader.Find("Unlit/Texture"); mat.mainTexture = Tex("KN_ShrineTex"); EditorUtility.SetDirty(mat);
            mr.sharedMaterial = mat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            var gl = PS(g, "BaseGlow", "Ring_InnerOuterGlow", P(p) + Up * 0.05f, avatarT.rotation); Render(gl, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(gl, new[] { 0f }, 1); { var m = gl.main; m.loop = true; m.maxParticles = 1; } Life(gl, 1000f); Size(gl, 9f); Col(gl, new Color(1f, 0.1f, 0.12f, 0.8f));
            var up = Quaternion.LookRotation(Up, Fwd);
            Vector3 L(float x, float y, float z) => g.transform.TransformPoint(new Vector3(x, y, z));
            var shaft = PS(riser, "Shaft", "KN_Pillar", L(0f, 9f, -2.2f), avatarT.rotation); Render(shaft, ParticleSystemRenderMode.VerticalBillboard); Fudge(shaft, 85f);
            Bursts(shaft, new[] { 0f }, 1); { var m = shaft.main; m.loop = true; m.maxParticles = 1; m.startSize3D = true; m.startSizeX = 6f; m.startSizeY = 20f; m.startSizeZ = 1f; }
            Life(shaft, 1000f); Col(shaft, new Color(c.r, c.g, c.b, 0.6f));
            // eruption where it breaks out of the ground
            var er = PS(g, "Eruption", "Smoke_DissipateFlipbook", P(p) + Up * 0.2f, up, true, true); Fudge(er, 45f);
            Bursts(er, new[] { 0f, 0.15f }, 18); { var sh = er.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(7f, 5f, 0.1f); }
            Speed(er, 2f, 6f); Life(er, 1f, 1.8f); Size(er, 1.5f, 3f); Col(er, InkCol, new Color(0.3f, 0.02f, 0.05f, 0.7f)); Sheet(er, 4, 4, false); RandRot(er); Drag(er, 2.5f); Grow(er, C(0, 0.5f, 1, 1.5f));
            var db = PS(g, "Debris", "GlassShards_Pickbook", P(p) + Up * 0.3f, up, true);   // the shard texture has no alpha: glowing fragments (additive)
            Bursts(db, new[] { 0f, 0.1f }, 30); Sheet(db, 2, 2, true); { var sh = db.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(7f, 5f, 0.1f); }
            Speed(db, 4f, 9f); Life(db, 1.2f, 2f); Size(db, 0.2f, 0.6f); Col(db, c, new Color(1f, 0.5f, 0.4f)); Alpha(db, 0f, 0.6f); RandRot(db); Spin(db, -300f, 300f); Gravity(db, 1.5f);
            var ck = PS(g, "Cracks", "GroundCracks_Radial", P(p) + Up * 0.05f, avatarT.rotation); Render(ck, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(ck, new[] { 0f }, 1); { var m = ck.main; m.loop = true; m.maxParticles = 1; } Life(ck, 1000f); Size(ck, 12f); Col(ck, c);
            var fi = PS(g, "Flames", "FireFlipbook", P(p) + Up * 0.6f, up, true); Loop(fi, 45);
            { var sh = fi.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(6.6f, 4.6f, 0.1f); }
            Speed(fi, 1f, 3f); Life(fi, 0.5f, 0.9f); Size(fi, 0.6f, 1.3f); Col(fi, c, Color.Lerp(c, new Color(1f, 0.5f, 0.3f), 0.4f)); Sheet(fi, 4, 2, false); RandRot(fi); { var m = fi.main; m.maxParticles = 120; }
            var sm = PS(g, "Smoke", "Smoke_DissipateFlipbook", P(p) + Up * 0.8f, up, true, true); Fudge(sm, 40f); Loop(sm, 14);
            { var sh = sm.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(6f, 4f, 0.1f); }
            Speed(sm, 0.8f, 2f); Life(sm, 1.5f, 2.5f); Size(sm, 2f, 3.5f); Col(sm, InkCol, new Color(0.25f, 0f, 0.04f, 0.6f)); Sheet(sm, 4, 4, false); RandRot(sm); Grow(sm, C(0, 0.6f, 1, 1.4f)); { var m = sm.main; m.maxParticles = 60; }
            return g;
        }

        // ---- domain backdrop: dark wall around the area, red moon with light rays behind the shrine, rolling fog, ripples on the ground
        static GameObject DomainSky(Transform parent, string name, Color c, float dur)
        {
            var g = Group(parent, name, avatarT.position, avatarT.rotation);
            var open = C(0, 0.04f, 0.12f, 1f, 1, 1f);
            var wall = MeshPS(g, "Wall", "KN_AuraFade", "Tube", P(new Vector3(0, 5f, 0)), avatarT.rotation, new Vector3(26f, 5f, 26f));
            wall.GetComponent<ParticleSystemRenderer>().sharedMaterial = InkMat("KN_AuraFade"); Fudge(wall, 100f);
            Bursts(wall, new[] { 0f }, 1); Life(wall, dur); Col(wall, new Color(0.05f, 0f, 0.02f, 1f)); Grow(wall, open);
            var wg = MeshPS(g, "WallGlow", "KN_AuraFade", "Tube", P(new Vector3(0, 2.5f, 0)), avatarT.rotation, new Vector3(25.6f, 2.5f, 25.6f)); Fudge(wg, 90f);
            Bursts(wg, new[] { 0f }, 1); Life(wg, dur); Col(wg, new Color(c.r, c.g, c.b, 0.8f)); Grow(wg, open);
            var moonPos = P(new Vector3(0, 10f, -11f));
            var appear = C(0, 0f, 0.15f, 1f, 1, 1f);
            var mo = PS(g, "Moon", "KN_Glow", moonPos, avatarT.rotation); Fudge(mo, 80f); Bursts(mo, new[] { 0.1f }, 1); Life(mo, dur); Size(mo, 9f); Col(mo, c); Grow(mo, appear);
            var mc = PS(g, "MoonCore", "KN_Glow", moonPos, avatarT.rotation); Fudge(mc, 79f); Bursts(mc, new[] { 0.1f }, 1); Life(mc, dur); Size(mc, 3.8f); Col(mc, new Color(1f, 0.55f, 0.5f)); Grow(mc, appear);
            var mr = PS(g, "MoonRing", "Ring_InnerOuterGlow", moonPos, avatarT.rotation); Fudge(mr, 79f); Bursts(mr, new[] { 0.1f }, 1); Life(mr, dur); Size(mr, 8.5f); Col(mr, c); Grow(mr, appear);
            var ry = PS(g, "Rays", "Impact_Lightrays", moonPos, avatarT.rotation); Fudge(ry, 81f); Bursts(ry, new[] { 0.1f }, 1); Life(ry, dur); Size(ry, 24f); Col(ry, new Color(c.r, c.g, c.b, 0.55f)); Spin(ry, 10f, 10f); Grow(ry, appear);
            var fog = PS(g, "Fog", "Smoke_DissipateFlipbook", P(new Vector3(0, 0.3f, 0)), Quaternion.LookRotation(Up, Fwd), true, true); Fudge(fog, 60f);
            Loop(fog, 16); Shape(fog, ParticleSystemShapeType.Circle, 10f, 0, null, 0.8f); Speed(fog, 0.2f, 0.6f); Life(fog, 2f, 3f); Size(fog, 3f, 5f);
            Col(fog, new Color(0.3f, 0f, 0.04f, 0.45f), new Color(0.08f, 0f, 0.02f, 0.55f)); Sheet(fog, 4, 4, false); RandRot(fog); Alpha(fog, 0.2f, 0.6f); { var m = fog.main; m.maxParticles = 80; }
            // the moment of expansion: a black sphere swallows the surroundings, then thins out to reveal the domain
            var en = MeshPS(g, "Engulf", "KN_BeamTex", "Sphere", P(new Vector3(0, 1f, 0)), avatarT.rotation, new Vector3(28f, 28f, 28f));
            en.GetComponent<ParticleSystemRenderer>().sharedMaterial = InkMat("KN_BeamTex"); Fudge(en, -50f);
            Bursts(en, new[] { 0f }, 1); Life(en, 1.1f); Col(en, new Color(0f, 0f, 0f, 1f)); Grow(en, C(0, 0.02f, 0.3f, 1f, 1, 1f));
            { var co = en.colorOverLifetime; co.enabled = true; var gr = new Gradient(); gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.9f, 0.35f), new GradientAlphaKey(0f, 1f) }); co.color = new ParticleSystem.MinMaxGradient(gr); }
            var er2 = MeshPS(g, "EngulfRim", "KN_AuraFade", "Sphere", P(new Vector3(0, 1f, 0)), avatarT.rotation, new Vector3(28.5f, 28.5f, 28.5f));
            Bursts(er2, new[] { 0f }, 1); Life(er2, 0.6f); Col(er2, c); Grow(er2, C(0, 0.02f, 0.5f, 1f, 1, 1f)); Alpha(er2, 0f, 0.3f);
            // seal on the ground
            var sg = PS(g, "Seal", "KN_DomainSigil", P(new Vector3(0, 0.05f, 0)), avatarT.rotation); Render(sg, ParticleSystemRenderMode.HorizontalBillboard); Fudge(sg, 65f);
            Bursts(sg, new[] { 0.05f }, 1); Life(sg, dur); Size(sg, 21f); Col(sg, c); Spin(sg, 6f, 6f); Grow(sg, C(0, 0f, 0.1f, 1f, 1, 1f));
            var sg2 = PS(g, "SealInner", "KN_DomainSigil", P(new Vector3(0, 0.06f, 0)), avatarT.rotation); Render(sg2, ParticleSystemRenderMode.HorizontalBillboard);
            sg2.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_DomainSigil", false, true); Fudge(sg2, 64f);
            Bursts(sg2, new[] { 0.15f }, 1); Life(sg2, dur); Size(sg2, 7f); Col(sg2, Color.Lerp(c, Color.white, 0.25f)); Spin(sg2, -15f, -15f); Grow(sg2, C(0, 0f, 0.1f, 1f, 1, 1f));
            // dark red ash falling over the whole area
            var ash = PS(g, "Ash", "KN_Glow", P(new Vector3(0, 9f, 0)), Quaternion.LookRotation(-Up, Fwd), true); Loop(ash, 45); { var m = ash.main; m.maxParticles = 350; m.startDelay = 0.3f; }
            { var sh = ash.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(22f, 22f, 0.1f); }
            Speed(ash, 0.8f, 1.8f); Life(ash, 5f, 7f); Size(ash, 0.04f, 0.11f); Col(ash, c, new Color(0.35f, 0.02f, 0.04f)); Alpha(ash, 0.1f, 0.8f);
            { var nz = ash.noise; nz.enabled = true; nz.strength = 0.4f; nz.frequency = 0.4f; nz.scrollSpeed = 0.2f; }
            var rp = PS(g, "Ripples", "Ring_Shockwave2", P(new Vector3(0, 0.06f, 0)), avatarT.rotation); Render(rp, ParticleSystemRenderMode.HorizontalBillboard);
            Loop(rp, 1.3f); Life(rp, 2.2f); Size(rp, 22f); Col(rp, new Color(c.r * 0.7f, c.g * 0.7f, c.b * 0.7f, 1f)); Grow(rp, C(0, 0.08f, 1, 1f)); Alpha(rp, 0.1f, 0.5f);
            return g;
        }

        // ---- domain: expansion shock, dark red pool, cut marks on the ground, embers
        static GameObject DomainField(Transform parent, string name, Color c, float dur)
        {
            var g = Group(parent, name, avatarT.position, avatarT.rotation);
            var pool = PS(g, "Pool", "KN_Glow", P(new Vector3(0, 0.02f, 0)), avatarT.rotation, false, true); Render(pool, ParticleSystemRenderMode.HorizontalBillboard); Fudge(pool, 70f);
            Bursts(pool, new[] { 0f }, 1); Life(pool, dur); Size(pool, 22f); Col(pool, new Color(0.22f, 0f, 0.03f, 0.9f)); Grow(pool, C(0, 0f, 0.12f, 1f, 1, 1f)); Alpha(pool, 0f, 0.9f);
            var sh = PS(g, "Shock", "Ring_Shockwave2", P(new Vector3(0, 0.08f, 0)), avatarT.rotation); Render(sh, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(sh, new[] { 0f, 0.12f }, 1); Life(sh, 1.1f); Size(sh, 28f); Col(sh, c); Grow(sh, C(0, 0.02f, 1, 1f)); Alpha(sh, 0f, 0.3f);
            var wall = PS(g, "Wave", "Ring_InnerOuterGlow", P(new Vector3(0, 1.2f, 0)), avatarT.rotation); Bursts(wall, new[] { 0f }, 1); Life(wall, 0.7f); Size(wall, 20f); Col(wall, c);
            Grow(wall, C(0, 0.05f, 1, 1f)); Alpha(wall, 0f, 0.3f);
            var fl = PS(g, "Flash", "StarImpactFlare", P(new Vector3(0, 1.1f, 0.4f)), avatarT.rotation); Bursts(fl, new[] { 0f }, 1); Life(fl, 0.5f); Size(fl, 8f); Col(fl, c); RandRot(fl); Alpha(fl, 0f, 0.3f);
            var rays = PS(g, "FlashRays", "Impact_Lightrays", P(new Vector3(0, 1.1f, 0.4f)), avatarT.rotation); Bursts(rays, new[] { 0f }, 1); Life(rays, 0.6f); Size(rays, 12f); Col(rays, c); RandRot(rays); Grow(rays, C(0, 0.3f, 1, 1.3f)); Alpha(rays, 0f, 0.4f);
            var cuts = PS(g, "GroundCuts", "KN_SlashLine", P(new Vector3(0, 0.04f, 0)), Quaternion.LookRotation(Up, Fwd), true);
            Render(cuts, ParticleSystemRenderMode.HorizontalBillboard); { var e = cuts.emission; e.rateOverTime = 18f; var m = cuts.main; m.loop = true; m.duration = 1f; m.startDelay = 0.4f; m.maxParticles = 200; }
            Shape(cuts, ParticleSystemShapeType.Circle, 9f, 0, null, 0.75f);
            { var m = cuts.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.15f, 0.3f); m.startSizeY = new ParticleSystem.MinMaxCurve(1.5f, 4f); m.startSizeZ = 1f; }
            Life(cuts, 2f, 3f); Col(cuts, c, Color.Lerp(c, Color.white, 0.4f)); RandRot(cuts); Alpha(cuts, 0f, 0.6f);
            var em = PS(g, "Embers", "KN_Glow", P(new Vector3(0, 0.1f, 0)), Quaternion.LookRotation(Up, Fwd), true); Loop(em, 60);
            Shape(em, ParticleSystemShapeType.Cone, 9f, 0f, null, 1f); Speed(em, 0.5f, 2.2f); Life(em, 1.5f, 3f); Size(em, 0.05f, 0.15f); Col(em, c, new Color(1f, 0.5f, 0.3f)); Alpha(em, 0.1f, 0.6f);
            return g;
        }

        // ---- domain finale: cuts radiating in every direction, a huge flash and ground shock
        static GameObject DomainFinale(Transform parent, string name, Color c)
        {
            var g = Group(parent, name, P(new Vector3(0, 1.2f, 0)), avatarT.rotation);
            var ra = PS(g, "Radial", "Spark_1", true); Bursts(ra, new[] { 0f, 0.12f }, 90); Shape(ra, ParticleSystemShapeType.Sphere, 0.5f); Speed(ra, 25f, 45f);
            Life(ra, 0.2f, 0.45f); Size(ra, 0.08f, 0.16f); Col(ra, Color.white, c); Stretch(ra, 0.05f, 10f); { var m = ra.main; m.maxParticles = 300; }
            var ln = PS(g, "Lines", "KN_SlashLine", true); ln.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            Bursts(ln, new[] { 0.02f, 0.1f, 0.2f }, 10); Shape(ln, ParticleSystemShapeType.Sphere, 7f, 0, null, 0.6f); Life(ln, 0.2f, 0.4f); Col(ln, Color.white, c); RandRot(ln); Alpha(ln, 0f, 0.4f);
            { var m = ln.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.3f, 0.6f); m.startSizeY = new ParticleSystem.MinMaxCurve(6f, 13f); m.startSizeZ = 1f; }
            var fl = PS(g, "Flash", "StarImpactFlare"); Bursts(fl, new[] { 0f }, 1); Life(fl, 0.5f); Size(fl, 14f); Col(fl, Color.Lerp(c, Color.white, 0.3f)); RandRot(fl); Alpha(fl, 0f, 0.3f);
            var sh = PS(g, "Shock", "Ring_Shockwave2", P(new Vector3(0, 0.08f, 0)), avatarT.rotation); Render(sh, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(sh, new[] { 0f }, 1); Life(sh, 0.9f); Size(sh, 32f); Col(sh, c); Grow(sh, C(0, 0.03f, 1, 1f)); Alpha(sh, 0f, 0.3f);
            return g;
        }

        // ---- 空間切断, before the cut: hairline cracks in the air, energy pulled into the spot, dark distortion
        static GameObject WorldCutPre(Transform parent, string name, Vector3 p, Color c)
        {
            var g = Group(parent, name, P(p), FwdRot);
            var cr = PS(g, "Cracks", "KN_SlashLine", true); cr.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            Loop(cr, 18); Shape(cr, ParticleSystemShapeType.Sphere, 1.4f); Life(cr, 0.05f, 0.12f); Col(cr, Color.white, c); RandRot(cr);
            { var m = cr.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.03f, 0.07f); m.startSizeY = new ParticleSystem.MinMaxCurve(0.5f, 1.8f); m.startSizeZ = 1f; }
            var su = PS(g, "Suck", "Spark_1"); Loop(su, 70); Shape(su, ParticleSystemShapeType.Sphere, 2.8f, 0, null, 0.1f); Speed(su, -7f); Life(su, 0.38f);
            Size(su, 0.05f, 0.1f); Col(su, c, Color.white); Stretch(su, 0.06f, 2f); Alpha(su, 0.3f, 1f);
            var dk = PS(g, "Distort", "KN_Glow", false, true); Fudge(dk, 20f); Loop(dk, 5); Shape(dk, ParticleSystemShapeType.Sphere, 0.8f); Life(dk, 0.4f, 0.7f); Size(dk, 1f, 2.2f);
            Col(dk, InkCol); Alpha(dk, 0.3f, 0.6f);
            var co = PS(g, "Core", "KN_Glow"); Loop(co, 14); Life(co, 0.1f, 0.2f); Size(co, 0.5f, 1.0f); Col(co, Color.Lerp(c, Color.white, 0.3f));
            return g;
        }

        // ---- 空間切断: two giant cuts through space (red glow, a black gap opening, white edge, red rims), the space shattering, a split along the ground
        static GameObject WorldCut(Transform parent, string name, Vector3 p, Color c)
        {
            var g = Group(parent, name, P(p), FwdRot); var pos = P(p);
            var open = C(0, 0.02f, 0.05f, 1f, 1, 1f);
            foreach (var (n, deg, t, len, s) in new[] { ("1", 28f, 0f, 34f, 1f), ("2", -40f, 0.2f, 24f, 0.75f) })
            {
                LinePS(g, "Glow" + n, pos, Mat("KN_SlashLine"), c, 3.6f * s, len, deg, t, 1.6f, C(0, 1f, 0.15f, 1f, 1, 0f), open, 40f);
                LinePS(g, "Rim" + n, pos, Mat("KN_SlashLine", false, true), c, 2.1f * s, len * 0.92f, deg, t + 0.08f, 1.5f, C(0, 0.3f, 0.2f, 1f, 1, 0.2f), open, 40f);
                LinePS(g, "Void" + n, pos, InkMat("KN_SlashLine"), InkCol, 1.2f * s, len * 0.9f, deg, t + 0.05f, 1.6f, C(0, 0f, 0.12f, 0.5f, 0.35f, 1f, 0.75f, 0.9f, 1, 0f), open, 20f);
                LinePS(g, "Edge" + n, pos, Mat("KN_SlashLine", false, true), Color.white, 0.9f * s, len * 0.95f, deg, t, 1.2f, C(0, 0.6f, 0.08f, 1.3f, 0.5f, 0.7f, 1, 0f), open);
            }
            var echo = PS(g, "Echoes", "KN_SlashLine"); echo.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            echo.emission.SetBursts(new[] { new ParticleSystem.Burst(0.06f, 2), new ParticleSystem.Burst(0.14f, 2), new ParticleSystem.Burst(0.24f, 2), new ParticleSystem.Burst(0.34f, 2) }); { var m = echo.main; m.duration = 0.4f; }
            { var sh = echo.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(4f, 0.1f, 1.5f); }
            Life(echo, 0.35f, 0.6f); Col(echo, Color.white, c);
            { var m = echo.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.2f, 0.45f); m.startSizeY = new ParticleSystem.MinMaxCurve(12f, 24f); m.startSizeZ = 1f; m.startRotation = new ParticleSystem.MinMaxCurve(22f * Mathf.Deg2Rad, 34f * Mathf.Deg2Rad); }
            Alpha(echo, 0f, 0.3f);
            var fl = PS(g, "Flash", "StarImpactFlare"); Bursts(fl, new[] { 0f, 0.2f }, 1); Life(fl, 0.35f); Size(fl, 10f); Col(fl, Color.white); RandRot(fl); Alpha(fl, 0f, 0.2f);
            var rays = PS(g, "Rays", "Impact_Lightrays"); Bursts(rays, new[] { 0.02f }, 1); Life(rays, 0.6f); Size(rays, 16f); Col(rays, c); RandRot(rays); Grow(rays, C(0, 0.3f, 1, 1.2f)); Alpha(rays, 0f, 0.4f);
            var sh2 = PS(g, "Shock", "Ring_Shockwave2"); Bursts(sh2, new[] { 0.02f, 0.22f }, 1); Life(sh2, 0.7f); Size(sh2, 14f); Col(sh2, c); Grow(sh2, C(0, 0.05f, 1, 1f)); Alpha(sh2, 0f, 0.3f);
            var sd = PS(g, "Shards", "GlassShards_Pickbook", true); sd.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("GlassShards_Pickbook", false, true);
            Bursts(sd, new[] { 0.05f }, 45); Sheet(sd, 2, 2, true);
            { var sh = sd.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(0.4f, 12f, 0.4f); sh.rotation = new Vector3(0, 0, 28f); }
            Speed(sd, 0.5f, 1.5f); Life(sd, 1.2f, 2f); Size(sd, 0.2f, 0.7f); Col(sd, Color.white, Color.Lerp(c, Color.white, 0.4f)); RandRot(sd); Spin(sd, -200f, 200f);
            { var v = sd.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local; v.x = new ParticleSystem.MinMaxCurve(-3f, 3f); v.y = new ParticleSystem.MinMaxCurve(-1f, 1f); v.z = new ParticleSystem.MinMaxCurve(-1f, 3f); }
            Drag(sd, 1.2f); Alpha(sd, 0f, 0.6f);
            // the space around the cut shatters a moment later
            var sa = PS(g, "Shatter", "GlassShards_Pickbook", true); sa.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("GlassShards_Pickbook", false, true);
            Bursts(sa, new[] { 0.5f }, 110); Sheet(sa, 2, 2, true); { var m = sa.main; m.maxParticles = 200; }
            { var sh = sa.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(11f, 7f, 0.3f); }
            Speed(sa, 0f); Life(sa, 1.4f, 2.4f); Size(sa, 0.25f, 1.0f); Col(sa, Color.white, Color.Lerp(c, Color.white, 0.5f)); RandRot(sa); Spin(sa, -300f, 300f); Gravity(sa, 0.9f);
            { var v = sa.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local; v.x = new ParticleSystem.MinMaxCurve(-4f, 4f); v.y = new ParticleSystem.MinMaxCurve(-1f, 4f); v.z = new ParticleSystem.MinMaxCurve(-3f, 5f); }
            Drag(sa, 0.6f); Alpha(sa, 0f, 0.6f);
            var sf = PS(g, "ShatterFlash", "StarImpactFlare"); Bursts(sf, new[] { 0.5f }, 1); Life(sf, 0.4f); Size(sf, 12f); Col(sf, Color.Lerp(c, Color.white, 0.5f)); RandRot(sf); Alpha(sf, 0f, 0.25f);
            var ss = PS(g, "ShatterSparks", "Spark_1", true); Bursts(ss, new[] { 0.5f }, 120); { var sh = ss.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(10f, 6f, 0.3f); }
            Speed(ss, 2f, 9f); Life(ss, 0.3f, 0.8f); Size(ss, 0.05f, 0.12f); Col(ss, c, Color.white); Stretch(ss, 0.05f, 2.5f); Gravity(ss, 0.8f); { var m = ss.main; m.maxParticles = 200; }
            // split along the ground from the caster forward
            var gs = MeshPS(g, "GroundSplit", "KN_SlashLine", "Quad", avatarT.TransformPoint(new Vector3(0, 0.04f, 7f)), FwdRot * Quaternion.Euler(90f, 0, 0), new Vector3(0.9f, 14f, 1f));
            gs.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            Bursts(gs, new[] { 0f }, 1); Life(gs, 2.4f); Col(gs, Color.Lerp(c, Color.white, 0.3f));
            { var so = gs.sizeOverLifetime; so.enabled = true; so.separateAxes = true; so.x = new ParticleSystem.MinMaxCurve(1f, C(0, 0.2f, 0.1f, 1f, 1, 0.6f)); so.y = new ParticleSystem.MinMaxCurve(1f, C(0, 0.05f, 0.1f, 1f, 1, 1f)); so.z = new ParticleSystem.MinMaxCurve(1f, C(0, 1, 1, 1)); }
            Alpha(gs, 0f, 0.6f);
            var gd = PS(g, "GroundDust", "Smoke_DissipateFlipbook", avatarT.TransformPoint(new Vector3(0, 0.2f, 7f)), FwdRot, true, true); Fudge(gd, 50f);
            Bursts(gd, new[] { 0.03f }, 24); { var sh = gd.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(0.6f, 0.1f, 13f); }
            { var v = gd.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local; v.x = new ParticleSystem.MinMaxCurve(-2.5f, 2.5f); v.y = new ParticleSystem.MinMaxCurve(1f, 3f); v.z = new ParticleSystem.MinMaxCurve(0f, 0f); }
            Life(gd, 0.9f, 1.5f); Size(gd, 1.2f, 2.2f); Col(gd, MistCol, new Color(0.15f, 0.02f, 0.04f, 0.5f)); Sheet(gd, 4, 4, false); RandRot(gd); Drag(gd, 2.5f); Grow(gd, C(0, 0.5f, 1, 1.4f));
            return g;
        }

        // ---- energy ball held between the hands (scaled up by the FX clip while charging)
        static GameObject Orb(Transform parent, string name, Vector3 p, Color c)
        {
            var g = Group(parent, name, P(p), FwdRot);
            var co = PS(g, "Core", "KN_Glow"); Loop(co, 34); Life(co, 0.12f, 0.2f); Size(co, 0.5f, 0.7f); Col(co, Color.Lerp(c, Color.white, 0.4f));
            var fi = PS(g, "Fire", "FireFlipbook"); Loop(fi, 45); Sheet(fi, 4, 2, false); Shape(fi, ParticleSystemShapeType.Sphere, 0.12f); Speed(fi, 0.2f, 0.6f);
            Life(fi, 0.35f, 0.55f); Size(fi, 0.2f, 0.4f); Col(fi, c); RandRot(fi); Spin(fi, -180f, 180f);
            { var v = fi.velocityOverLifetime; v.enabled = true; v.orbitalY = new ParticleSystem.MinMaxCurve(6f); v.orbitalX = new ParticleSystem.MinMaxCurve(2f); v.orbitalZ = new ParticleSystem.MinMaxCurve(0f); }
            var su = PS(g, "Suck", "Spark_1"); Loop(su, 90); Shape(su, ParticleSystemShapeType.Sphere, 0.9f, 0, null, 0.1f); Speed(su, -2.7f); Life(su, 0.32f);
            Size(su, 0.05f, 0.1f); Col(su, c, Color.white); Stretch(su, 0.05f, 1.6f); Alpha(su, 0.3f, 1f);
            var fl = PS(g, "Flare", "tex_Flare_Soft_Arcane"); Loop(fl, 6); Life(fl, 0.35f, 0.5f); Size(fl, 1.1f, 1.6f); Col(fl, c); RandRot(fl); Alpha(fl, 0.2f, 0.5f);
            var ar = PS(g, "Arcs", "Electric_Pickbook2"); Loop(ar, 9); Sheet(ar, 1, 4, true); Life(ar, 0.07f, 0.12f); Size(ar, 0.5f, 0.8f); Col(ar, Color.Lerp(c, Color.white, 0.5f)); RandRot(ar);
            return g;
        }

        // ---- buff: light column, rings rising around the body, spiralling glints with trails, rising streaks
        static GameObject BuffAura(Transform parent, string name, Color c)
        {
            var g = Group(parent, name, avatarT.position, avatarT.rotation);
            var pi = MeshPS(g, "Pillar", "KN_AuraFade", "Tube", P(new Vector3(0, 2.0f, 0)), avatarT.rotation, new Vector3(1.5f, 2.0f, 1.5f));
            Bursts(pi, new[] { 0f }, 1); { var m = pi.main; m.loop = true; m.maxParticles = 1; }
            Life(pi, 1000f); Col(pi, c);
            var pi2 = MeshPS(g, "Pillar2", "KN_AuraFade", "Tube", P(new Vector3(0, 1.6f, 0)), avatarT.rotation, new Vector3(0.95f, 1.6f, 0.95f));
            Bursts(pi2, new[] { 0f }, 1); { var m = pi2.main; m.loop = true; m.maxParticles = 1; }
            Life(pi2, 1000f); Col(pi2, Color.Lerp(c, Color.white, 0.4f));
            var rg = PS(g, "RingsUp", "Ring_InnerOuterGlow", P(new Vector3(0, 0.1f, 0)), avatarT.rotation); Render(rg, ParticleSystemRenderMode.HorizontalBillboard);
            Loop(rg, 3.5f); Life(rg, 1.6f); Size(rg, 1.6f); Col(rg, c); Grow(rg, C(0, 1f, 1, 0.5f)); Alpha(rg, 0.1f, 0.6f);
            { var v = rg.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local; v.x = 0f; v.y = 1.5f; v.z = 0f; }
            var spi = PS(g, "Spiral", "Flare_Glint", P(new Vector3(0, 0.1f, 0)), Quaternion.LookRotation(Up, Fwd)); Loop(spi, 32);
            Shape(spi, ParticleSystemShapeType.Circle, 0.95f, 0, null, 0f); Life(spi, 1.4f); Size(spi, 0.08f, 0.16f); Col(spi, c, Color.white);
            { var v = spi.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local; v.x = 0f; v.y = 0f; v.z = 1.4f; v.orbitalZ = 4.5f; v.orbitalX = 0f; v.orbitalY = 0f; }
            var tr = spi.trails; tr.enabled = true; tr.ratio = 0.6f; tr.lifetime = 0.12f; tr.minVertexDistance = 0.03f; tr.inheritParticleColor = true;
            tr.widthOverTrail = new ParticleSystem.MinMaxCurve(0.6f, C(0, 1, 1, 0)); spi.GetComponent<ParticleSystemRenderer>().trailMaterial = Mat("Trail_TaperedSoft");
            Alpha(spi, 0.1f, 0.7f);
            var st = PS(g, "Streaks", "Spark_1", P(new Vector3(0, 0.05f, 0)), Quaternion.LookRotation(Up, Fwd)); Loop(st, 40);
            Shape(st, ParticleSystemShapeType.Cone, 0.65f, 0f, null, 0.2f); Speed(st, 3f, 6f); Life(st, 0.4f, 0.8f); Size(st, 0.06f, 0.14f); Col(st, c, Color.white); Stretch(st, 0.06f, 2f); Alpha(st, 0.1f, 0.6f);
            return g;
        }

        // ------------------------------------------------------------------ build
        public static string Build(GameObject avatar, Transform menuRoot)
        {
            avatarT = avatar.transform;
            mats.Clear();
            var an = avatar.GetComponent<Animator>();
            string Rel(Transform t) => AnimationUtility.CalculateTransformPath(t, avatar.transform);
            EnsureDir(Dir + "/Anim"); EnsureDir(Dir + "/Icons");
            ImportTextures();
            tube = MakeTube();

            var old = menuRoot.Find("魔法使い");
            if (old != null) Object.DestroyImmediate(old.gameObject);

            // ---- motions: humanoid clips copied out of the FBX files (loop settings of our own, the asset stays untouched)
            var clips = new Dictionary<string, AnimationClip>();
            AnimationClip Clip(string src, bool loop)
            {
                if (clips.TryGetValue(src, out var have)) return have;
                var fbx = AnimSrc + src + "_inplace.fbx";
                var orig = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview"))
                           ?? throw new Exception("clip missing: " + fbx);
                var c = Object.Instantiate(orig);
                var s = AnimationUtility.GetAnimationClipSettings(orig); s.loopTime = loop;
                AnimationUtility.SetAnimationClipSettings(c, s);
                return clips[src] = Save(c, $"{Dir}/Anim/KN_{src}.anim");
            }

            // ---- spells (times and hand positions read from the ground clips; the flying clips share the timing)
            var Red = new Color(1f, 0.16f, 0.2f);
            var col = new[]
            {
                new Color(0.72f, 0.38f, 1f), new Color(0.45f, 0.85f, 1f), new Color(1f, 0.83f, 0.3f), new Color(1f, 0.3f, 0.85f),
                new Color(1f, 0.38f, 0.1f), new Color(0.4f, 0.6f, 1f), new Color(0.3f, 1f, 0.5f),
            };
            Timeline = new List<SpellTL>
            {
                new SpellTL { key = "Arcane",    label = "アルカナ・コンボ",   ground = "attack_GroundAtk01", flying = "attack_FlyingAtk01", color = col[0], iconTex = "MagicCircle_1", preview = new[] { 1.2f, 1.9f, 3.1f, 3.7f } },
                new SpellTL { key = "Frost",     label = "フロスト・ショット", ground = "attack_GroundAtk02", flying = "attack_FlyingAtk02", color = col[1], iconTex = "Snowflakes_Highres", iconRect = new Rect(0, 0.5f, 0.5f, 0.5f), preview = new[] { 0.3f, 0.5f, 0.8f, 1.1f } },
                new SpellTL { key = "Lightning", label = "ライトニング・ツイン", ground = "attack_GroundAtk03", flying = "attack_FlyingAtk03", color = col[2], iconTex = "Electric_Pickbook2", iconRect = new Rect(0, 0.5f, 1f, 0.25f), preview = new[] { 1.0f, 1.5f, 1.65f, 2.05f } },
                new SpellTL { key = "Ray",       label = "マジェンタ・レイ",   ground = "attack_GroundAtk04", flying = "attack_FlyingAtk04", color = col[3], iconTex = "Ring_InnerOuterGlow", preview = new[] { 0.7f, 1.6f, 3.0f, 4.4f } },
                new SpellTL { key = "Nova",      label = "クリムゾン・ノヴァ", ground = "attack_GroundAtk05", flying = "attack_FlyingAtk05", color = col[4], iconTex = "SpiritSphereBloomy", preview = new[] { 1.0f, 2.5f, 4.2f, 4.55f } },
                new SpellTL { key = "Thunder",   label = "サンダー・フォール", ground = "attack_GroundAtk06", flying = "attack_FlyingAtk06", color = col[5], iconTex = "GroundCracks_Radial", preview = new[] { 1.5f, 2.08f, 2.3f, 3.0f } },
                new SpellTL { key = "Boost",     label = "ネオン・ブースト",   ground = "buff_Ground",        flying = "buff_Flying",        color = col[6], iconTex = "tex_Flare_Soft_Arcane", preview = new[] { 0.3f, 0.7f, 1.6f, 2.6f } },
                // 伏魔御厨子 (values 8..11)
                new SpellTL { key = "Kai",       label = "解",                 ground = "attack_GroundAtk02", flying = "attack_FlyingAtk02", color = Red, iconTex = "AnimeSlash_2", menu = "伏魔御厨子", preview = new[] { 0.4f, 0.55f, 0.8f, 1.05f } },
                new SpellTL { key = "Rensa",     label = "連斬",               ground = "attack_GroundAtk01", flying = "attack_FlyingAtk01", color = Red, iconTex = "AnimeSlash_HalfRing", menu = "伏魔御厨子", preview = new[] { 1.2f, 2.3f, 3.1f, 3.65f } },
                new SpellTL { key = "Domain",    label = "領域展開・伏魔御厨子", ground = "attack_GroundAtk05", flying = "attack_FlyingAtk05", color = Red, iconTex = "KN_ShrineTex", menu = "伏魔御厨子", preview = new[] { 1.3f, 1.75f, 2.9f, 4.55f } },
                new SpellTL { key = "WorldCut",  label = "空間切断",           ground = "attack_GroundAtk06", flying = "attack_FlyingAtk06", color = Red, iconTex = "KN_SlashLine", menu = "伏魔御厨子", preview = new[] { 1.6f, 2.06f, 2.3f, 3.0f } },
            };
            foreach (var s in Timeline) s.len = Clip(s.ground, false).length;
            foreach (var s in Timeline) Clip(s.flying, false);

            // ---- effect objects
            var root = new GameObject("魔法使い"); root.transform.SetParent(menuRoot, false);
            var fxRoot = Group(root.transform, "MageFX", avatarT.position, avatarT.rotation);
            var spell = Group(fxRoot.transform, "Spell", avatarT.position, avatarT.rotation);    // lifted while floating
            var ground = Group(fxRoot.transform, "Ground", avatarT.position, avatarT.rotation);  // stays on the ground
            var aura = Aura(spell.transform);
            // wall marks live here, outside the spell groups, so they stay after the spell has ended
            persist = Group(fxRoot.transform, "Persist", avatarT.position, avatarT.rotation);
            var chargeL = Charge(fxRoot.transform, "ChargeL", an, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal);
            var chargeR = Charge(fxRoot.transform, "ChargeR", an, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal);
            var shared = new[] { aura, chargeL, chargeR };

            SpellTL S(string k) => Timeline.First(x => x.key == k);
            var st = spell.transform; var gt = ground.transform;
            {
                var s = S("Arcane"); var c = s.color;
                s.On(chargeR, 0.3f, 1.78f);
                s.On(Bolt(st, "Arcane_Bolt1", new Vector3(-0.04f, 1.06f, 0.62f), c, 0.3f, 14f, 8f, new[] { 0f }), 1.78f);
                s.On(chargeL, 2.45f, 3.55f);
                s.On(Bolt(st, "Arcane_Bolt2", new Vector3(0f, 1.13f, 0.62f), c, 0.6f, 12f, 9f, new[] { 0f }), 3.55f);
                s.On(Nova(st, "Arcane_Nova", new Vector3(0f, 1.13f, 0.75f), c, 0.6f, 0f), 3.55f);
            }
            {
                var s = S("Frost"); var c = s.color;
                s.On(chargeL, 0.05f, 1.15f);
                s.On(Bolt(st, "Frost_Shards", new Vector3(0.04f, 1.17f, 0.62f), c, 0.32f, 16f, 8f, new[] { 0f, 0.28f, 0.56f }, snow: true), 0.38f);
            }
            {
                var s = S("Lightning"); var c = s.color;
                s.On(chargeL, 0.55f, 1.42f); s.On(chargeR, 0.55f, 1.42f);
                s.On(Lightning(st, "Lightning_A", new Vector3(-0.18f, 0.9f, 0.5f), c, 7f, 0f), 1.45f);
                s.On(chargeL, 1.5f, 1.98f);
                s.On(Lightning(st, "Lightning_B", new Vector3(-0.1f, 0.84f, 0.42f), c, 7f, 0f), 2.0f);
            }
            {
                var s = S("Ray"); var c = s.color;
                s.On(chargeL, 0.4f, 0.95f);
                s.On(Beam(st, "Ray_Beam", new Vector3(0.07f, 1.03f, 0.56f), c, 8f, 2.4f), 0.9f, 3.3f);
                s.On(chargeR, 3.5f, 4.28f);
                s.On(Bolt(st, "Ray_Finish", new Vector3(0.3f, 1.12f, 0.45f), c, 0.55f, 13f, 9f, new[] { 0f }), 4.3f);
                s.On(Nova(st, "Ray_Nova", new Vector3(0.3f, 1.12f, 0.6f), c, 0.7f, 0f), 4.3f);
            }
            {
                var s = S("Nova"); var c = s.color;
                s.On(chargeL, 0.45f, 1.5f); s.On(chargeR, 0.45f, 1.5f);
                s.On(Nova(st, "Nova_Clap", new Vector3(-0.02f, 1.02f, 0.36f), c, 0.45f, 0f), 1.55f);
                var orb = Orb(st, "Nova_Orb", new Vector3(-0.05f, 1.06f, 0.42f), c);
                s.On(orb, 1.55f, 4.42f);
                s.scale[orb] = C(0f, 0.3f, 1.55f, 0.3f, 1.8f, 0.55f, 4.3f, 1.0f, 4.42f, 1.15f);
                s.On(Bolt(st, "Nova_Blast", new Vector3(0f, 1.08f, 0.55f), c, 0.95f, 10f, 10f, new[] { 0f }), 4.42f);
                s.On(Nova(st, "Nova_Burst", new Vector3(0f, 1.08f, 0.7f), c, 1.3f, 0f), 4.42f);
            }
            {
                var s = S("Thunder"); var c = s.color; var target = new Vector3(0f, 0f, 1.8f);
                s.On(chargeL, 0.9f, 2.0f);
                s.On(StrikeMark(gt, "Thunder_Mark", target, c, 1.2f), 0.9f, 2.4f);
                s.On(SkyStrike(gt, "Thunder_Strike", target, c, 0f), 2.02f);
            }
            {
                var s = S("Boost"); var c = s.color;
                s.On(BuffAura(st, "Boost_Aura", c), 0.4f, 2.75f);
                s.On(Nova(st, "Boost_Burst", new Vector3(0f, 1.0f, 0.3f), c, 0.85f, 0f), 0.6f);
                s.On(Nova(st, "Boost_Final", new Vector3(0f, 1.2f, 0f), c, 0.65f, 0f), 2.55f);
            }
            {
                var s = S("Kai"); var c = s.color;
                s.On(chargeL, 0.05f, 1.1f);
                s.On(SlashFly(st, "Kai_Slashes", new Vector3(0.04f, 1.17f, 0.62f), c, new[] { 0f, 0.28f, 0.56f }, new[] { 62f, 118f, 90f }, 22f, 8f, 1f, true), 0.38f);
            }
            {
                var s = S("Rensa"); var c = s.color;
                s.On(chargeR, 0.3f, 1.78f); s.On(chargeL, 2.45f, 3.55f);
                s.On(SlashFly(st, "Rensa_Open", new Vector3(-0.04f, 1.06f, 0.62f), c, new[] { 0f }, new[] { 72f }, 16f, 2.6f, 1.2f), 1.75f);
                s.On(Whirl(st, "Rensa_Whirl", c, new[] { 0f, 0.45f, 0.9f, 1.3f }), 1.75f, 3.6f);
                s.On(SlashStorm(st, "Rensa_Storm", new Vector3(0f, 1.1f, 2.9f), c, 1.3f, 55f, 1.3f, 3.2f), 1.85f, 3.6f);
                s.On(CrossCut(st, "Rensa_Final", new Vector3(0f, 1.15f, 2.9f), c, 1.25f), 3.55f);
                s.On(CutBurst(st, "Rensa_After", new Vector3(0f, 1.15f, 2.9f), c, new[] { 0.35f, 0.5f, 0.62f }, 1.4f), 3.55f);
            }
            {
                var s = S("Domain"); var c = s.color; float dur = s.len - 1.55f + Tail;
                s.On(chargeL, 0.45f, 1.5f); s.On(chargeR, 0.45f, 1.5f);
                s.On(DomainSky(gt, "Domain_Sky", c, dur), 1.55f);
                s.On(DomainField(gt, "Domain_Field", c, dur), 1.55f);
                var shrine = Shrine(gt, "Domain_Shrine", new Vector3(0f, 0f, -5f), c);
                s.On(shrine, 1.55f);
                s.scale[shrine] = C(0f, 0.01f, 1.54f, 0.01f, 1.56f, 1f, s.len, 1f, s.len + 0.4f, 0.01f);
                var rise = C(0f, -8f, 1.55f, -8f, 1.75f, -3.5f, 2.05f, -0.6f, 2.35f, 0.15f, 2.55f, 0f);
                s.extra.Add((shrine.transform.Find("Riser").gameObject, typeof(Transform), "m_LocalPosition.y", rise));
                s.On(SlashStorm(gt, "Domain_Storm", new Vector3(0f, 1.2f, 0f), c, 7.5f, 70f, 1.5f, 4f, 0.55f), 2.0f, s.len + 0.3f);
                s.On(SlashStorm(gt, "Domain_Giant", new Vector3(0f, 2.5f, 0f), c, 9f, 9f, 4f, 9f, 0.4f), 2.3f, s.len);
                s.On(CrossCut(st, "Domain_Final", new Vector3(0f, 1.1f, 2.6f), c, 1.6f), 4.42f);
                s.On(DomainFinale(gt, "Domain_Finale", c), 4.42f);
            }
            {
                var s = S("WorldCut"); var c = s.color; var target = new Vector3(0f, 1.3f, 3.4f);
                s.On(chargeL, 0.8f, 2.0f);
                s.On(WorldCutPre(gt, "WorldCut_Pre", target, c), 0.9f, 2.05f);
                s.On(WorldCut(gt, "WorldCut_Cut", target, c), 2.0f);
            }

            // ---- sound effects: one AudioSource per clip, played by switching its object on (playOnAwake)
            var sfxRoot = Group(fxRoot.transform, "Sfx", P(new Vector3(0, 1.2f, 0.3f)), avatarT.rotation);
            var sfxObjs = new Dictionary<string, GameObject>();
            void Snd(string key, string file, float t, float vol = 0.7f, float until = -1f)
            {
                var s = S(key);
                if (!sfxObjs.TryGetValue(file, out var o))
                {
                    o = new GameObject(file.Replace("SFX_Vefects_", "")); o.transform.SetParent(sfxRoot.transform, false);
                    var a = o.AddComponent<AudioSource>(); a.clip = SfxClip(file); a.playOnAwake = true; a.loop = until > 0f; a.volume = vol;
                    a.spatialBlend = 1f; a.dopplerLevel = 0f; a.rolloffMode = AudioRolloffMode.Logarithmic; a.minDistance = 2f; a.maxDistance = 30f;
                    AddSpatial(o);
                    sfxObjs[file] = o;
                }
                float len = o.GetComponent<AudioSource>().clip.length;
                s.On(o, t, Mathf.Min(until > 0f ? until : t + len + 0.05f, s.len + Tail));
            }
            // ---- voice line (Mage/Voice/KN_Voice_<key>.mp3): 領域展開 uses the user's own clip
            var voiceRoot = Group(fxRoot.transform, "Voice", P(new Vector3(0, 1.5f, 0.1f)), avatarT.rotation);
            int voices = 0;
            void Voice(string key, float t)
            {
                var path = $"{Dir}/Voice/KN_Voice_{key}.mp3";
                if (!File.Exists(path)) return;
                var imp = (AudioImporter)AssetImporter.GetAtPath(path);
                imp.forceToMono = true; imp.loadInBackground = false;
                var st2 = imp.defaultSampleSettings; st2.loadType = AudioClipLoadType.DecompressOnLoad; st2.compressionFormat = AudioCompressionFormat.Vorbis; st2.quality = 0.6f;
                imp.defaultSampleSettings = st2; imp.SaveAndReimport();
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                var o = new GameObject("Voice_" + key); o.transform.SetParent(voiceRoot.transform, false);
                var a = o.AddComponent<AudioSource>(); a.clip = clip; a.playOnAwake = true; a.loop = false; a.volume = 1f;
                a.spatialBlend = 1f; a.dopplerLevel = 0f; a.rolloffMode = AudioRolloffMode.Logarithmic; a.minDistance = 2f; a.maxDistance = 25f;
                AddSpatial(o);
                var s = S(key); s.On(o, t, Mathf.Min(t + clip.length + 0.05f, s.len + Tail)); voices++;
            }
            Voice("Domain", 0f);   // only 領域展開 has a voice line

            const string MA = "SFX_Vefects_Stylized_Magic_Attack_", SL = "SFX_Vefects_Stylized_Slash_", AN = "SFX_Vefects_Anime_Stylized_";
            Snd("Arcane", MA + "Void_Cast", 0.3f); Snd("Arcane", MA + "Void_Projectile", 1.78f); Snd("Arcane", "SFX_Vefects_Flipbook_Explosion_Magic_01", 3.55f);
            Snd("Frost", MA + "Ice_Cast_02", 0.05f); Snd("Frost", MA + "Ice_Projectile", 0.38f); Snd("Frost", MA + "Ice_Hit", 0.85f);
            Snd("Lightning", AN + "Lightning_Cast", 0.55f); Snd("Lightning", AN + "Lightning_Launch", 1.45f); Snd("Lightning", "SFX_Vefects_Zap_Medium_02", 2.0f);
            Snd("Ray", MA + "Sound_Cast", 0.4f); Snd("Ray", "SFX_Vefects_Space_Laser_Shot", 0.9f); Snd("Ray", "SFX_Vefects_Space_Laser_Loop", 0.95f, 0.6f, 3.3f);
            Snd("Ray", "SFX_Vefects_Flipbook_Explosion_Magic_02", 4.3f);
            Snd("Nova", MA + "Fire_Cast", 0.45f); Snd("Nova", AN + "FireBall_Cast", 1.55f); Snd("Nova", "SFX_Vefects_Explosion_Hellfire", 4.42f);
            Snd("Thunder", MA + "Electric_Cast", 0.9f); Snd("Thunder", AN + "Lightning_Hit", 2.02f); Snd("Thunder", "SFX_Vefects_Explosion_Electric", 2.04f);
            Snd("Boost", AN + "Buff_Cast", 0.4f); Snd("Boost", "SFX_Vefects_Level_Up_02", 2.5f);
            Snd("Kai", SL + "Dark", 0.38f); Snd("Kai", SL + "Void", 0.66f); Snd("Kai", SL + "Generic", 0.94f); Snd("Kai", "SFX_Vefects_Flipbook_Slash_Classic", 0.75f);
            Snd("Rensa", MA + "Void_Cast", 0.3f); Snd("Rensa", SL + "Circle_Dark", 1.75f); Snd("Rensa", SL + "Dark", 2.1f); Snd("Rensa", SL + "Circle_Void", 2.5f);
            Snd("Rensa", SL + "Void", 2.9f); Snd("Rensa", SL + "Generic", 3.25f); Snd("Rensa", "SFX_Vefects_Explosion_Black", 3.55f); Snd("Rensa", SL + "Circle_Generic", 3.6f);
            Snd("Domain", MA + "Dark_Cast", 0.45f); Snd("Domain", "SFX_Vefects_Dark_Portal_Fade_In_01", 1.55f); Snd("Domain", SL + "Circle_Dark", 2.1f);
            Snd("Domain", SL + "Dark", 2.7f); Snd("Domain", SL + "Void", 3.3f); Snd("Domain", SL + "Circle_Void", 3.85f);
            Snd("Domain", "SFX_Vefects_Explosion_Black", 4.42f); Snd("Domain", SL + "Circle_Generic", 4.45f);
            Snd("WorldCut", MA + "Void_Cast", 0.9f); Snd("WorldCut", SL + "Void", 2.0f); Snd("WorldCut", "SFX_Vefects_Explosion_Black", 2.05f);
            Snd("WorldCut", "SFX_Vefects_Space_Shield_Broken", 2.45f);

            var cursed = CursedAura(st, Red);
            foreach (var s in Timeline)
            {
                var a = s.menu == "伏魔御厨子" ? cursed : aura;
                s.On(a, 0f, s.len); s.scale[a] = C(0f, 0f, 0.3f, 1f, s.len - 0.35f, 1f, s.len, 0f);
            }

            var groups = fxRoot.GetComponentsInChildren<Transform>(true)
                .Where(t => t.parent == spell.transform || t.parent == ground.transform || t.parent == fxRoot.transform || t.parent == sfxRoot.transform || t.parent == voiceRoot.transform)
                .Select(t => t.gameObject).Where(g => g != spell && g != ground && g != sfxRoot && g != voiceRoot && g != persist).ToList();
            foreach (var g in groups) g.SetActive(false);
            groupPath = groups.ToDictionary(g => g, g => Rel(g.transform));
            foreach (var s in Timeline)
            {
                s.activeP = s.active.ToDictionary(kv => groupPath[kv.Key], kv => kv.Value);
                s.scaleP = s.scale.ToDictionary(kv => groupPath[kv.Key], kv => kv.Value);
            }

            // ---- FX controller: effects per spell + height of the Spell container
            var ctrlFxPath = Dir + "/KN_Mage_FX.controller";
            AssetDatabase.DeleteAsset(ctrlFxPath);
            var fx = AnimatorController.CreateAnimatorControllerAtPath(ctrlFxPath);
            fx.RemoveLayer(0);
            fx.AddParameter(SpellParam, AnimatorControllerParameterType.Int);
            fx.AddParameter(LocoParam, AnimatorControllerParameterType.Float);
            fx.AddParameter(new AnimatorControllerParameter { name = SfxParam, type = AnimatorControllerParameterType.Bool, defaultBool = true });
            fx.AddParameter(new AnimatorControllerParameter { name = VoiceParam, type = AnimatorControllerParameterType.Bool, defaultBool = true });

            AnimationClip Clip2(string name, Action<AnimationClip> fill) { var c = new AnimationClip { name = name }; fill(c); return Save(c, $"{Dir}/Anim/{name}.anim"); }
            void Tint(AnimationClip c, GameObject g, Color col2, float end)
            {
                foreach (var r in g.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    var p = Rel(r.transform);
                    var tint = new Color(col2.r * 0.62f, col2.g * 0.62f, col2.b * 0.62f, 0.5f);
                    c.SetCurve(p, typeof(ParticleSystemRenderer), "material._TintColor.r", AnimationCurve.Constant(0, end, tint.r));
                    c.SetCurve(p, typeof(ParticleSystemRenderer), "material._TintColor.g", AnimationCurve.Constant(0, end, tint.g));
                    c.SetCurve(p, typeof(ParticleSystemRenderer), "material._TintColor.b", AnimationCurve.Constant(0, end, tint.b));
                    c.SetCurve(p, typeof(ParticleSystemRenderer), "material._TintColor.a", AnimationCurve.Constant(0, end, tint.a));
                }
            }
            var idleClip = Clip2("KN_MageFX_Idle", c =>
            {
                foreach (var g in groups) c.SetCurve(groupPath[g], typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1f / 60f, 0f));
            });
            var fxLayer = new AnimatorControllerLayer { name = "KN Mage FX", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Mage FX" } };
            AssetDatabase.AddObjectToAsset(fxLayer.stateMachine, fx); fx.AddLayer(fxLayer);
            var fsm = fxLayer.stateMachine;
            var fIdle = fsm.AddState("Idle", new Vector3(300, 0, 0)); fIdle.motion = idleClip; fIdle.writeDefaultValues = false; fsm.defaultState = fIdle;
            for (int i = 0; i < Timeline.Count; i++)
            {
                var s = Timeline[i]; int n = i + 1; float end = s.len + Tail;
                var clip = Clip2("KN_MageFX_" + s.key, c =>
                {
                    foreach (var g in groups)
                    {
                        var keys = new List<(float, float)> { (0f, 0f), (end, 0f) };
                        if (s.active.TryGetValue(g, out var ivs))
                        {
                            keys.Clear();
                            keys.Add((0f, ivs.Any(v => v.on <= 0f) ? 1f : 0f));
                            foreach (var v in ivs) { if (v.on > 0f) keys.Add((v.on, 1f)); keys.Add((v.off, 0f)); }
                            if (!keys.Any(k => k.Item1 >= end - 1e-4f)) keys.Add((end, 0f));
                        }
                        c.SetCurve(groupPath[g], typeof(GameObject), "m_IsActive", Step(keys));
                    }
                    foreach (var kv in s.scale)
                        foreach (var ax in new[] { "x", "y", "z" })
                            c.SetCurve(groupPath[kv.Key], typeof(Transform), "m_LocalScale." + ax, kv.Value);
                    foreach (var e in s.extra) c.SetCurve(Rel(e.go.transform), e.type, e.prop, e.curve);
                    foreach (var g in shared) Tint(c, g, s.color, end);
                });
                var stt = fsm.AddState("Fx " + s.key, new Vector3(560, 60 * i, 0)); stt.motion = clip; stt.writeDefaultValues = false;
                var tail = fsm.AddState("Tail " + s.key, new Vector3(820, 60 * i, 0)); tail.writeDefaultValues = false;   // holds the end of the clip until the param is cleared
                var t0 = fIdle.AddTransition(stt); t0.hasExitTime = false; t0.duration = 0; t0.AddCondition(AnimatorConditionMode.Equals, n, SpellParam);
                var t1 = stt.AddTransition(tail); t1.hasExitTime = true; t1.exitTime = 1f; t1.duration = 0;
                var t2 = stt.AddTransition(fIdle); t2.hasExitTime = false; t2.duration = 0; t2.AddCondition(AnimatorConditionMode.Greater, 0, SpellParam); t2.AddCondition(AnimatorConditionMode.NotEqual, n, SpellParam);
                var t3 = tail.AddTransition(fIdle); t3.hasExitTime = false; t3.duration = 0; t3.AddCondition(AnimatorConditionMode.NotEqual, n, SpellParam);
            }
            // height: release points of the floating motions are higher
            {
                var lift0 = Clip2("KN_MageFX_Lift0", c => c.SetCurve(Rel(spell.transform), typeof(Transform), "m_LocalPosition.y", AnimationCurve.Constant(0, 1f / 60f, 0f)));
                var lift1 = Clip2("KN_MageFX_LiftFly", c => c.SetCurve(Rel(spell.transform), typeof(Transform), "m_LocalPosition.y", AnimationCurve.Constant(0, 1f / 60f, FlyLift)));
                var tree = new BlendTree { name = "KN Mage Lift", blendType = BlendTreeType.Simple1D, blendParameter = LocoParam, useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(tree, fx);
                tree.children = new[] { new ChildMotion { motion = lift0, threshold = 0.7f, timeScale = 1f }, new ChildMotion { motion = lift1, threshold = 0.8f, timeScale = 1f } };
                var hl = new AnimatorControllerLayer { name = "KN Mage Lift", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Mage Lift" } };
                AssetDatabase.AddObjectToAsset(hl.stateMachine, fx); fx.AddLayer(hl);
                var hs = hl.stateMachine.AddState("Lift", new Vector3(300, 0, 0)); hs.motion = tree; hs.writeDefaultValues = false; hl.stateMachine.defaultState = hs;
            }
            // sound / voice on/off: the containers are switched by a saved bool (the spell clips only switch their children)
            void Switch(string label, string param, GameObject container)
            {
                var on = Clip2($"KN_MageFX_{label}On", c => c.SetCurve(Rel(container.transform), typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1f / 60f, 1f)));
                var off = Clip2($"KN_MageFX_{label}Off", c => c.SetCurve(Rel(container.transform), typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0, 1f / 60f, 0f)));
                var sl = new AnimatorControllerLayer { name = "KN Mage " + label, defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Mage " + label } };
                AssetDatabase.AddObjectToAsset(sl.stateMachine, fx); fx.AddLayer(sl);
                var sOn = sl.stateMachine.AddState("On", new Vector3(300, 0, 0)); sOn.motion = on; sOn.writeDefaultValues = false; sl.stateMachine.defaultState = sOn;
                var sOff = sl.stateMachine.AddState("Off", new Vector3(300, 80, 0)); sOff.motion = off; sOff.writeDefaultValues = false;
                var a1 = sOn.AddTransition(sOff); a1.hasExitTime = false; a1.duration = 0; a1.AddCondition(AnimatorConditionMode.IfNot, 0, param);
                var a2 = sOff.AddTransition(sOn); a2.hasExitTime = false; a2.duration = 0; a2.AddCondition(AnimatorConditionMode.If, 0, param);
            }
            Switch("Sfx", SfxParam, sfxRoot);
            Switch("Voice", VoiceParam, voiceRoot);
            EditorUtility.SetDirty(fx);

            // ---- Action controller: the cast motions (ground or flying by KN_Loco)
            var actPath = Dir + "/KN_Mage_Action.controller";
            AssetDatabase.DeleteAsset(actPath);
            var act = AnimatorController.CreateAnimatorControllerAtPath(actPath);
            act.RemoveLayer(0);
            act.AddParameter(SpellParam, AnimatorControllerParameterType.Int);
            act.AddParameter(LocoParam, AnimatorControllerParameterType.Float);
            BlendTree ByLoco(string name, Motion g, Motion f)
            {
                var t = new BlendTree { name = name, blendType = BlendTreeType.Simple1D, blendParameter = LocoParam, useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(t, act);
                t.children = new[] { new ChildMotion { motion = g, threshold = 0.7f, timeScale = 1f }, new ChildMotion { motion = f, threshold = 0.8f, timeScale = 1f } };
                return t;
            }
            var idleTree = ByLoco("Mage Idle", Clip("idle_Ground", true), Clip("idle_Flying", true));
            // This layer is merged above the other Action layers (EmoteBox). An empty state at layer weight 1 is NOT transparent for
            // a humanoid: it overrides the pose below with the muscle-zero pose (hips drop, knees bend: emotes / poses end up half
            // crouched). So the layer sits at weight 0 and is raised only while a spell plays (layer 0 of this controller; NDMF
            // remaps the index when merging).
            var al = new AnimatorControllerLayer { name = "KN Mage Cast", defaultWeight = 0f, stateMachine = new AnimatorStateMachine { name = "KN Mage Cast" } };
            AssetDatabase.AddObjectToAsset(al.stateMachine, act); act.AddLayer(al);
            var asm = al.stateMachine;
            void LayerWeight(AnimatorState st2, float goal)
            {
                var lc = st2.AddStateMachineBehaviour<VRCAnimatorLayerControl>();
                lc.playable = VRC_AnimatorLayerControl.BlendableLayer.Action; lc.layer = 0; lc.goalWeight = goal; lc.blendDuration = 0f;
            }
            var aIdle = asm.AddState("Idle", new Vector3(300, 0, 0)); aIdle.writeDefaultValues = false; asm.defaultState = aIdle;   // empty, at layer weight 0
            LayerWeight(aIdle, 0f);
            void Track(AnimatorState st2, bool anim)
            {
                var tc = st2.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                var v = anim ? VRC_AnimatorTrackingControl.TrackingType.Animation : VRC_AnimatorTrackingControl.TrackingType.Tracking;
                tc.trackingHead = v; tc.trackingLeftHand = v; tc.trackingRightHand = v; tc.trackingHip = v; tc.trackingLeftFoot = v; tc.trackingRightFoot = v;
                tc.trackingLeftFingers = v; tc.trackingRightFingers = v;
                tc.trackingEyes = VRC_AnimatorTrackingControl.TrackingType.NoChange; tc.trackingMouth = VRC_AnimatorTrackingControl.TrackingType.NoChange;
            }
            void Blend(AnimatorState st2, float goal, float dur)
            {
                var pc = st2.AddStateMachineBehaviour<VRCPlayableLayerControl>();
                pc.layer = VRC_PlayableLayerControl.BlendableLayer.Action; pc.goalWeight = goal; pc.blendDuration = dur;
            }
            for (int i = 0; i < Timeline.Count; i++)
            {
                var s = Timeline[i]; int n = i + 1;
                var cast = asm.AddState("Cast " + s.key, new Vector3(560, 80 * i, 0));
                cast.motion = ByLoco("Cast " + s.key, Clip(s.ground, false), Clip(s.flying, false)); cast.writeDefaultValues = false;
                Blend(cast, 1f, 0.3f); Track(cast, true); LayerWeight(cast, 1f);   // End / Stop keep it at 1 while the Action fade runs
                var end = asm.AddState("End " + s.key, new Vector3(820, 80 * i, 0)); end.motion = idleTree; end.writeDefaultValues = false;
                Blend(end, 0f, 0.5f); Track(end, false);
                var drv = end.AddStateMachineBehaviour<VRCAvatarParameterDriver>(); drv.localOnly = true;
                drv.parameters = new List<VRC_AvatarParameterDriver.Parameter> { new VRC_AvatarParameterDriver.Parameter { type = VRC_AvatarParameterDriver.ChangeType.Set, name = SpellParam, value = 0 } };
                var stop = asm.AddState("Stop " + s.key, new Vector3(820, 80 * i + 35, 0)); stop.motion = idleTree; stop.writeDefaultValues = false;
                Blend(stop, 0f, 0.4f); Track(stop, false);

                // no transition blend out of the empty Idle state: blending from it drops the hips to the floor for a moment.
                // The VRCPlayableLayerControl fade already smooths the start.
                var t0 = aIdle.AddTransition(cast); t0.hasExitTime = false; t0.hasFixedDuration = true; t0.duration = 0f; t0.AddCondition(AnimatorConditionMode.Equals, n, SpellParam);
                var t1 = cast.AddTransition(end); t1.hasExitTime = true; t1.exitTime = 0.94f; t1.hasFixedDuration = true; t1.duration = 0.25f;
                var t2 = cast.AddTransition(stop); t2.hasExitTime = false; t2.hasFixedDuration = true; t2.duration = 0.25f; t2.AddCondition(AnimatorConditionMode.NotEqual, n, SpellParam);
                var t3 = end.AddTransition(aIdle); t3.hasExitTime = true; t3.exitTime = 0.35f;   // ~0.7 s: after the 0.5 s fade-out t3.duration = 0f; t3.AddCondition(AnimatorConditionMode.NotEqual, n, SpellParam);
                var t4 = stop.AddTransition(aIdle); t4.hasExitTime = true; t4.exitTime = 0.25f; t4.duration = 0f;
            }
            EditorUtility.SetDirty(act);

            // ---- Base (locomotion): VRChat default with a 3-way Standing switch
            var locoPath = Dir + "/KN_Locomotion.controller";
            AssetDatabase.DeleteAsset(locoPath);
            if (!AssetDatabase.CopyAsset(VrcLocomotion, locoPath)) throw new Exception("could not copy " + VrcLocomotion);
            var loco = AssetDatabase.LoadAssetAtPath<AnimatorController>(locoPath);
            loco.AddParameter(LocoParam, AnimatorControllerParameterType.Float);
            var standing = loco.layers[0].stateMachine.states.First(x => x.state.name == "Standing").state;
            BlendTree Dir2D(string name, params (Motion m, float x, float z, float ts)[] ch)
            {
                var t = new BlendTree { name = name, blendType = BlendTreeType.FreeformDirectional2D, blendParameter = "VelocityX", blendParameterY = "VelocityZ", hideFlags = HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(t, loco);
                t.children = ch.Select(c => new ChildMotion { motion = c.m, position = new Vector2(c.x, c.z), timeScale = c.ts }).ToArray();
                return t;
            }
            AnimationClip G(string n2) => Clip("move_Ground_" + n2, true);
            AnimationClip F(string n2) => Clip("move_Flying_" + n2, true);
            var groundTree = Dir2D("Mage Ground",
                (Clip("idle_Ground", true), 0, 0, 1),
                (G("walk_front"), 0, 1.56f, 1), (G("walk_back"), 0, -1.56f, 1), (G("walk_left"), -1.56f, 0, 1), (G("walk_right"), 1.56f, 0, 1),
                (G("walk_frontL45"), -1.1f, 1.1f, 1), (G("walk_frontR45"), 1.1f, 1.1f, 1), (G("walk_backL45"), -1.1f, -1.1f, 1), (G("walk_backR45"), 1.1f, -1.1f, 1),
                (G("run_front"), 0, 3.4f, 1), (G("run_back"), 0, -2.6f, 1), (G("run_left"), -3f, 0, 1), (G("run_right"), 3f, 0, 1),
                (G("run_frontL45"), -2.44f, 2.44f, 1), (G("run_frontR45"), 2.44f, 2.44f, 1), (G("run_backL45"), -1.8f, -1.8f, 1), (G("run_backR45"), 1.8f, -1.8f, 1),
                (G("run_front"), 0, 5.96f, 1.4f));
            var flyTree = Dir2D("Mage Flying",
                (Clip("idle_Flying", true), 0, 0, 1),
                (F("front"), 0, 1.56f, 1), (F("back"), 0, -1.56f, 1), (F("left"), -1.56f, 0, 1), (F("right"), 1.56f, 0, 1),
                (F("frontL45"), -1.1f, 1.1f, 1), (F("frontR45"), 1.1f, 1.1f, 1), (F("backL45"), -1.1f, -1.1f, 1), (F("backR45"), 1.1f, -1.1f, 1),
                (F("front"), 0, 3.4f, 1.3f), (F("back"), 0, -2.6f, 1.3f), (F("left"), -3f, 0, 1.3f), (F("right"), 3f, 0, 1.3f),
                (F("frontL45"), -2.44f, 2.44f, 1.3f), (F("frontR45"), 2.44f, 2.44f, 1.3f), (F("backL45"), -1.8f, -1.8f, 1.3f), (F("backR45"), 1.8f, -1.8f, 1.3f),
                (F("front"), 0, 5.96f, 1.6f));
            var sw = new BlendTree { name = "KN Standing Switch", blendType = BlendTreeType.Simple1D, blendParameter = LocoParam, useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(sw, loco);
            sw.children = new[]
            {
                new ChildMotion { motion = standing.motion, threshold = 0f, timeScale = 1f },
                new ChildMotion { motion = standing.motion, threshold = 0.2f, timeScale = 1f },
                new ChildMotion { motion = groundTree, threshold = 0.3f, timeScale = 1f },
                new ChildMotion { motion = groundTree, threshold = 0.7f, timeScale = 1f },
                new ChildMotion { motion = flyTree, threshold = 0.8f, timeScale = 1f },
                new ChildMotion { motion = flyTree, threshold = 1f, timeScale = 1f },
            };
            standing.motion = sw;

            // ---- mage feet: with feet on Tracking, VRChat's IK plants them on the ground (idle foot planting), so the
            // mage stances and the dangling legs of the flying motions get pulled down. In both mage modes the feet follow the animation.
            // Jump / land (RestoreTracking etc.) and the end of a spell set the feet back to Tracking, so the Animation state
            // re-applies itself every 0.25 s (two empty states ping-pong; an empty state lasts 1 s at speed 1).
            {
                var fl = new AnimatorControllerLayer { name = "KN Mage Feet", defaultWeight = 0f, stateMachine = new AnimatorStateMachine { name = "KN Mage Feet", hideFlags = HideFlags.HideInHierarchy } };
                AssetDatabase.AddObjectToAsset(fl.stateMachine, loco);
                loco.AddLayer(fl);
                var feetSm = fl.stateMachine;
                AnimatorState FeetState(string name, bool anim, Vector3 pos)
                {
                    var st = feetSm.AddState(name, pos); st.writeDefaultValues = false; st.speed = 4f;
                    var tc = st.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                    var keep = VRC_AnimatorTrackingControl.TrackingType.NoChange;
                    tc.trackingHead = keep; tc.trackingLeftHand = keep; tc.trackingRightHand = keep; tc.trackingHip = keep;
                    tc.trackingLeftFingers = keep; tc.trackingRightFingers = keep; tc.trackingEyes = keep; tc.trackingMouth = keep;
                    tc.trackingLeftFoot = tc.trackingRightFoot = anim ? VRC_AnimatorTrackingControl.TrackingType.Animation : VRC_AnimatorTrackingControl.TrackingType.Tracking;
                    return st;
                }
                var fTrack = FeetState("Feet Tracking", false, new Vector3(300, 0, 0)); feetSm.defaultState = fTrack;
                var fA = FeetState("Feet Animation A", true, new Vector3(560, -60, 0));
                var fB = FeetState("Feet Animation B", true, new Vector3(560, 60, 0));
                AnimatorStateTransition FT(AnimatorState a, AnimatorState b, bool exit)
                {
                    var t = a.AddTransition(b); t.hasExitTime = exit; t.exitTime = 1f; t.hasFixedDuration = true; t.duration = 0f; return t;
                }
                const float mageAbove = 0.25f;   // between default (<=0.2) and the mage ground (0.3..0.7) / floating (>=0.8) ranges
                FT(fTrack, fA, false).AddCondition(AnimatorConditionMode.Greater, mageAbove, LocoParam);
                FT(fA, fB, true); FT(fB, fA, true);
                FT(fA, fTrack, false).AddCondition(AnimatorConditionMode.Less, mageAbove, LocoParam);
                FT(fB, fTrack, false).AddCondition(AnimatorConditionMode.Less, mageAbove, LocoParam);
            }
            EditorUtility.SetDirty(loco);

            // ---- MA wiring
            void Merge(AnimatorController c, VRCAvatarDescriptor.AnimLayerType type, bool replace, bool matchWd)
            {
                var m = root.AddComponent<ModularAvatarMergeAnimator>();
                m.animator = c; m.layerType = type; m.pathMode = MergeAnimatorPathMode.Absolute; m.matchAvatarWriteDefaults = matchWd;
                m.mergeAnimatorMode = replace ? MergeAnimatorMode.Replace : MergeAnimatorMode.Append;
            }
            Merge(loco, VRCAvatarDescriptor.AnimLayerType.Base, true, false);
            // Action goes through a VRCFury Full Controller, not MA: VRCFury's ActionConflictResolver turns every
            // PlayableLayerControl on Action into LayerControls for all layers of the same owner, and every MA-merged layer has
            // the same owner (the avatar descriptor). Merged with MA, EmoteBox's emote start raised KN Mage Cast to weight 1
            // too, and its empty Idle state overrode the emote with the muscle-zero pose (the body sank into the floor).
            // As its own owner, each controller only drives its own layers.
            if (!MergeWithVrcFury(root, act, VRCAvatarDescriptor.AnimLayerType.Action))
                Merge(act, VRCAvatarDescriptor.AnimLayerType.Action, false, false);
            Merge(fx, VRCAvatarDescriptor.AnimLayerType.FX, false, true);
            var prm = root.AddComponent<ModularAvatarParameters>();
            prm.parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = LocoParam, syncType = ParameterSyncType.Float, defaultValue = 0, saved = true },
                new ParameterConfig { nameOrPrefix = SpellParam, syncType = ParameterSyncType.Int, defaultValue = 0, saved = false },
                new ParameterConfig { nameOrPrefix = SfxParam, syncType = ParameterSyncType.Bool, defaultValue = 1, saved = true },
                new ParameterConfig { nameOrPrefix = VoiceParam, syncType = ParameterSyncType.Bool, defaultValue = 1, saved = true },
            };

            // ---- menu + icons
            var icons = new Dictionary<string, Texture2D>();
            Texture2D Icon(string key, string tex, Rect uv, Color c) => icons[key] = MakeIcon(key, tex, uv, c);
            var top = root.AddComponent<ModularAvatarMenuItem>();
            top.Control = new VRCExpressionsMenu.Control { name = "魔法使い", type = VRCExpressionsMenu.Control.ControlType.SubMenu, icon = Icon("Mage", "MagicCircle_1", new Rect(0, 0, 1, 1), col[0]) };
            top.MenuSource = SubmenuSource.Children;
            void Item(Transform parent, string label, string param, float value, Texture2D icon)
            {
                var g = new GameObject(label); g.transform.SetParent(parent, false);
                g.AddComponent<ModularAvatarMenuItem>().Control = new VRCExpressionsMenu.Control
                { name = label, type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = param }, value = value, icon = icon };
            }
            Item(root.transform, "通常モーション", LocoParam, 0, Icon("LocoNormal", "Ring_InnerOuterGlow", new Rect(0, 0, 1, 1), new Color(0.8f, 0.8f, 0.85f)));
            Item(root.transform, "魔法使いモーション", LocoParam, LocoGround, Icon("LocoGround", "SE_DECAL_Arcane", new Rect(0, 0, 1, 1), col[6]));
            Item(root.transform, "浮遊モーション", LocoParam, LocoFly, Icon("LocoFly", "tex_Flare_Soft_Arcane", new Rect(0, 0, 1, 1), col[1]));
            var spellMenu = new GameObject("魔法"); spellMenu.transform.SetParent(root.transform, false);
            var smi = spellMenu.AddComponent<ModularAvatarMenuItem>();
            smi.Control = new VRCExpressionsMenu.Control { name = "魔法", type = VRCExpressionsMenu.Control.ControlType.SubMenu, icon = Icon("Spells", "StarImpactFlare", new Rect(0, 0, 1, 1), col[4]) };
            smi.MenuSource = SubmenuSource.Children;
            var sukuna = new GameObject("伏魔御厨子"); sukuna.transform.SetParent(root.transform, false);
            var ski = sukuna.AddComponent<ModularAvatarMenuItem>();
            ski.Control = new VRCExpressionsMenu.Control { name = "伏魔御厨子", type = VRCExpressionsMenu.Control.ControlType.SubMenu, icon = Icon("Sukuna", "AnimeSlash_HalfRing", new Rect(0, 0, 1, 1), Red) };
            ski.MenuSource = SubmenuSource.Children;
            for (int i = 0; i < Timeline.Count; i++)
            {
                var s = Timeline[i];
                Item(s.menu == "伏魔御厨子" ? sukuna.transform : spellMenu.transform, s.label, SpellParam, i + 1, Icon("Spell_" + s.key, s.iconTex, s.iconRect, s.color));
            }

            Item(root.transform, "効果音", SfxParam, 1, Icon("Sfx", "Ring_Shockwave2", new Rect(0, 0, 1, 1), new Color(0.85f, 0.85f, 0.95f)));
            Item(root.transform, "ボイス", VoiceParam, 1, Icon("Voice", "Ring_InnerOuterGlow", new Rect(0, 0, 1, 1), new Color(1f, 0.6f, 0.8f)));
            var weapons = KemoNeonWeapons.Build(avatar, root.transform);

            SharedPaths = shared.Select(g => (groupPath[g], Timeline.Select(x => x.key).ToList())).ToList();
            AssetDatabase.SaveAssets();
            int systems = fxRoot.GetComponentsInChildren<ParticleSystem>(true).Length;
            return $"mage: spells={Timeline.Count} effectGroups={groups.Count} particleSystems={systems} sounds={sfxObjs.Count} voices={voices} clips={clips.Count} humanoid={clips.Values.All(c => c.humanMotion)} {weapons}";
        }

        // ------------------------------------------------------------------ icons: tinted effect texture on a dark glowing disc
        static Texture2D MakeIcon(string key, string tex, Rect uv, Color c)
        {
            var srcPath = $"{Dir}/Textures/{tex}.png";
            var src = new Texture2D(2, 2); src.LoadImage(File.ReadAllBytes(srcPath));
            const int N = 128;
            var o = new Texture2D(N, N, TextureFormat.RGBA32, false);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = (x + 0.5f) / N, v = (y + 0.5f) / N;
                    float r = new Vector2(u - 0.5f, v - 0.5f).magnitude * 2f;
                    float mask = Mathf.Clamp01((0.98f - r) * N * 0.5f);
                    float iu = 0.5f + (u - 0.5f) * 1.08f, iv = 0.5f + (v - 0.5f) * 1.08f;
                    var sp = (iu < 0 || iu > 1 || iv < 0 || iv > 1) ? Color.clear : src.GetPixelBilinear(uv.x + iu * uv.width, uv.y + iv * uv.height);
                    float I = Mathf.Clamp01(Mathf.Max(sp.r, sp.g, sp.b) * sp.a * 1.3f);
                    var bg = new Color(0.04f, 0.04f, 0.09f) + c * (0.35f * Mathf.Clamp01(1f - r));
                    var col = bg + c * I * 1.1f + Color.white * (I * I * 0.45f);
                    o.SetPixel(x, y, new Color(Mathf.Clamp01(col.r), Mathf.Clamp01(col.g), Mathf.Clamp01(col.b), mask));
                }
            var path = $"{Dir}/Icons/KN_Mage_{key}.png";
            File.WriteAllBytes(path, o.EncodeToPNG());
            Object.DestroyImmediate(o); Object.DestroyImmediate(src);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.alphaIsTransparency = true; imp.mipmapEnabled = false; imp.maxTextureSize = 128; imp.textureCompression = TextureImporterCompression.Compressed;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ preview: renders each spell at its preview times (needs Build in this domain)
        public static string Preview(string outPng, string onlyKey = null, bool flying = false, float camX = 2.4f, float camY = 1.6f, float camZ = 2.9f, float lookZ = 1.3f, float fov = 50f)
        {
            if (Timeline == null) return "run the rebuild first";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath("a4ee0b3e32d9c7b4ea441974e58338d9"));
            var go = (GameObject)Object.Instantiate(prefab);
            go.hideFlags = HideFlags.HideAndDontSave; go.transform.position = new Vector3(0, -300, 0);
            var an = go.GetComponent<Animator>();
            var fxRoot = go.transform.Find("KemoNeon_Menu/魔法使い/MageFX");
            var found = new Dictionary<string, Transform>();
            Transform Find(string avatarPath) => found.TryGetValue(avatarPath, out var t0) ? t0 : found[avatarPath] = go.transform.Find(avatarPath);
            foreach (var s0 in Timeline) foreach (var k0 in s0.activeP.Keys) Find(k0);   // resolve before the charges move to the hands
            // bone proxies are applied at build time by MA; do it by hand here
            Find(SharedPaths[1].path).SetParent(an.GetBoneTransform(HumanBodyBones.LeftHand), true);
            Find(SharedPaths[2].path).SetParent(an.GetBoneTransform(HumanBodyBones.RightHand), true);
            var shared = SharedPaths.Select(p => p.path).ToList();
            if (flying) fxRoot.Find("Spell").localPosition = new Vector3(0, FlyLift, 0);

            var camGo = new GameObject("tmpcam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>(); cam.enabled = false; cam.fieldOfView = fov; cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.09f, 0.14f); cam.nearClipPlane = 0.05f; cam.farClipPlane = 100f;
            var lgo = new GameObject("tmplight") { hideFlags = HideFlags.HideAndDontSave };
            var l = lgo.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 0.6f; lgo.transform.rotation = Quaternion.Euler(35, 150, 0);
            const int W = 360, H = 270;
            var rt = new RenderTexture(W, H, 24); cam.targetTexture = rt;
            var spells = Timeline.Where(s => onlyKey == null || s.key == onlyKey).ToList();
            var sheet = new Texture2D(W * 4, H * spells.Count, TextureFormat.RGB24, false);
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>();
            var origin = go.transform.position;
            cam.transform.position = origin + new Vector3(camX, camY, camZ); cam.transform.LookAt(origin + new Vector3(0, 1.05f, lookZ));
            AnimationMode.StartAnimationMode();
            try
            {
                for (int row = 0; row < spells.Count; row++)
                {
                    var s = spells[row];
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Dir}/Anim/KN_{(flying ? s.flying : s.ground)}.anim");
                    for (int k = 0; k < 4; k++)
                    {
                        float t = s.preview[k];
                        AnimationMode.BeginSampling(); AnimationMode.SampleAnimationClip(go, clip, Mathf.Min(t, clip.length)); AnimationMode.EndSampling();
                        foreach (var kv in s.activeP)
                        {
                            var g = Find(kv.Key);
                            var iv = kv.Value.FirstOrDefault(v => v.on <= t && t < v.off);
                            g.gameObject.SetActive(iv != null);
                            if (iv == null) continue;
                            if (s.scaleP.TryGetValue(kv.Key, out var sc)) g.localScale = Vector3.one * sc.Evaluate(t);
                            if (shared.Contains(kv.Key))
                                foreach (var r in g.GetComponentsInChildren<ParticleSystemRenderer>(true))
                                {
                                    var mpb = new MaterialPropertyBlock();
                                    mpb.SetColor("_TintColor", new Color(s.color.r * 0.62f, s.color.g * 0.62f, s.color.b * 0.62f, 0.5f));
                                    r.SetPropertyBlock(mpb);
                                }
                            foreach (var ps in g.GetComponentsInChildren<ParticleSystem>(true))
                            {
                                ps.useAutoRandomSeed = false; ps.randomSeed = 12345;
                                ps.Simulate(t - iv.on, false, true, true);
                            }
                        }
                        var temps = new List<GameObject>();
                        foreach (var smr in smrs)
                        {
                            if (!smr.enabled || !smr.gameObject.activeInHierarchy) continue;
                            var m = new Mesh(); smr.BakeMesh(m, true);
                            var tg = new GameObject("b") { hideFlags = HideFlags.HideAndDontSave };
                            tg.transform.SetPositionAndRotation(smr.transform.position, smr.transform.rotation);
                            tg.AddComponent<MeshFilter>().sharedMesh = m; tg.AddComponent<MeshRenderer>().sharedMaterials = smr.sharedMaterials;
                            temps.Add(tg); smr.enabled = false;
                        }
                        cam.Render();
                        RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, W, H), 0, 0); tex.Apply(); RenderTexture.active = null;
                        sheet.SetPixels(k * W, (spells.Count - 1 - row) * H, W, H, tex.GetPixels());
                        foreach (var tg in temps) { Object.DestroyImmediate(tg.GetComponent<MeshFilter>().sharedMesh); Object.DestroyImmediate(tg); }
                        foreach (var smr in smrs) smr.enabled = true;
                        foreach (var kv in s.activeP) Find(kv.Key).gameObject.SetActive(false);
                    }
                }
                sheet.Apply();
                File.WriteAllBytes(outPng, sheet.EncodeToPNG());
            }
            finally
            {
                AnimationMode.StopAnimationMode();
                Object.DestroyImmediate(go); Object.DestroyImmediate(camGo); Object.DestroyImmediate(lgo);
                rt.Release(); Object.DestroyImmediate(sheet); Object.DestroyImmediate(tex);
            }
            return "ok " + outPng;
        }
    }
}
