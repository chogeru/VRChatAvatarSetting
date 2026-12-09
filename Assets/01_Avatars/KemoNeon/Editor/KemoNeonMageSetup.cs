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
        public const string LocoParam = "KN_Loco", SpellParam = "KN_Mage";
        public const float LocoGround = 0.5f, LocoFly = 1f;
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

        // ------------------------------------------------------------------ helpers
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

        // ================================================================== 伏魔御厨子 (original effects)
        static Quaternion SideQuad => FwdRot * Quaternion.Euler(0f, 90f, 0f);   // quad X axis pointing backwards: the slash crescent bulges forward

        // ---- 解: crescent slashes flying forward, a swish at the hand, cuts where they land
        static GameObject SlashFly(Transform parent, string name, Vector3 p, Color c, float[] shots, float speed, float range)
        {
            var g = Group(parent, name, P(p), FwdRot);
            float travel = range / speed;
            var cr = MeshPS(g, "Crescent", "AnimeSlash_2", "Quad", P(p), SideQuad, new Vector3(1.5f, 1.5f, 1f));
            cr.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("AnimeSlash_2", false, true);
            { var m = cr.main; m.simulationSpace = ParticleSystemSimulationSpace.World; m.startRotation3D = true; m.startRotationX = new ParticleSystem.MinMaxCurve(-1.1f, 1.1f); m.startRotationY = 0f; m.startRotationZ = 0f; }
            Bursts(cr, shots, 2); Shape(cr, ParticleSystemShapeType.Cone, 0.05f, 4f); Speed(cr, speed); Life(cr, travel); Col(cr, Color.white, Color.Lerp(c, Color.white, 0.5f));
            Grow(cr, C(0, 0.6f, 0.2f, 1f, 1, 1.4f)); Alpha(cr, 0f, 0.75f);
            var tr = cr.trails; tr.enabled = true; tr.ratio = 1f; tr.lifetime = 0.25f; tr.minVertexDistance = 0.05f; tr.worldSpace = true; tr.dieWithParticles = false;
            tr.inheritParticleColor = false; tr.colorOverLifetime = new ParticleSystem.MinMaxGradient(c); tr.widthOverTrail = new ParticleSystem.MinMaxCurve(0.25f, C(0, 1, 1, 0));
            cr.GetComponent<ParticleSystemRenderer>().trailMaterial = Mat("Trail_TaperedSoft");
            var sw = PS(g, "Swish", "AnimeSlash_HalfRing"); Bursts(sw, shots, 1); Life(sw, 0.16f); Size(sw, 0.9f, 1.2f); Col(sw, c); RandRot(sw); Grow(sw, C(0, 0.5f, 1, 1.3f)); Alpha(sw, 0f, 0.3f);
            var hit = Group(g.transform, "Hit", P(p) + Fwd * range, FwdRot);
            var cut = PS(hit, "Cut", "KN_SlashLine", true); cut.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            Bursts(cut, shots.Select(x => x + travel), 3); Shape(cut, ParticleSystemShapeType.Sphere, 0.5f);
            { var m = cut.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.15f, 0.3f); m.startSizeY = new ParticleSystem.MinMaxCurve(2f, 3.5f); m.startSizeZ = 1f; }
            Life(cut, 0.12f, 0.22f); Col(cut, Color.white, c); RandRot(cut); Alpha(cut, 0f, 0.4f);
            var hs = PS(hit, "Sparks", "Spark_1", true); Bursts(hs, shots.Select(x => x + travel), 30); Shape(hs, ParticleSystemShapeType.Sphere, 0.3f); Speed(hs, 3f, 10f); Life(hs, 0.15f, 0.45f);
            Size(hs, 0.05f, 0.12f); Col(hs, c, Color.white); Stretch(hs, 0.04f, 2f); Gravity(hs, 0.6f);
            return g;
        }

        // ---- a cloud of instant cuts in a region (連斬 target, domain)
        static GameObject SlashStorm(Transform parent, string name, Vector3 center, Color c, float radius, float rate, float sizeMin, float sizeMax, float shell = 1f)
        {
            var g = Group(parent, name, P(center), avatarT.rotation);
            var sl = PS(g, "Slashes", "AnimeSlash_2", true); sl.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("AnimeSlash_2", false, true);
            Loop(sl, rate); Shape(sl, ParticleSystemShapeType.Sphere, radius, 0, null, shell); Life(sl, 0.08f, 0.16f); Size(sl, sizeMin, sizeMax);
            Col(sl, Color.white, c); RandRot(sl); Grow(sl, C(0, 0.5f, 1, 1.25f)); Alpha(sl, 0f, 0.5f); { var m = sl.main; m.maxParticles = 400; }
            var ln = PS(g, "Lines", "KN_SlashLine", true); ln.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            Loop(ln, rate * 0.7f); Shape(ln, ParticleSystemShapeType.Sphere, radius, 0, null, shell); Life(ln, 0.06f, 0.12f);
            { var m = ln.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(sizeMin * 0.06f, sizeMax * 0.08f); m.startSizeY = new ParticleSystem.MinMaxCurve(sizeMin * 1.2f, sizeMax * 1.6f); m.startSizeZ = 1f; m.maxParticles = 400; }
            Col(ln, Color.white, c); RandRot(ln); Alpha(ln, 0f, 0.4f);
            var sp = PS(g, "Sparks", "Spark_1", true); Loop(sp, rate * 2.5f); Shape(sp, ParticleSystemShapeType.Sphere, radius, 0, null, shell); Speed(sp, 3f, 9f);
            Life(sp, 0.15f, 0.4f); Size(sp, 0.04f, 0.1f); Col(sp, c, Color.white); Stretch(sp, 0.04f, 2f); Gravity(sp, 0.5f); { var m = sp.main; m.maxParticles = 600; }
            var fl = PS(g, "Flicker", "StarImpactFlare", true); Loop(fl, rate * 0.25f); Shape(fl, ParticleSystemShapeType.Sphere, radius, 0, null, shell);
            Life(fl, 0.08f, 0.14f); Size(fl, sizeMin * 0.8f, sizeMax); Col(fl, c); RandRot(fl);
            return g;
        }

        // ---- big X cut (two crossing slash lines) with a burst
        static GameObject CrossCut(Transform parent, string name, Vector3 p, Color c, float s)
        {
            var g = Group(parent, name, P(p), FwdRot);
            foreach (var (n, deg) in new[] { ("CutA", 40f), ("CutB", -40f) })
            {
                var ps = PS(g, n, "KN_SlashLine"); ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
                Bursts(ps, new[] { n == "CutA" ? 0f : 0.08f }, 1); Life(ps, 0.55f); Col(ps, Color.white);
                { var m = ps.main; m.startSize3D = true; m.startSizeX = 0.7f * s; m.startSizeY = 6f * s; m.startSizeZ = 1f; m.startRotation = deg * Mathf.Deg2Rad; }
                var so = ps.sizeOverLifetime; so.enabled = true; so.separateAxes = true;
                so.x = new ParticleSystem.MinMaxCurve(1f, C(0, 1f, 0.3f, 0.6f, 1, 0f)); so.y = new ParticleSystem.MinMaxCurve(1f, C(0, 0.1f, 0.06f, 1f, 1, 1.1f)); so.z = new ParticleSystem.MinMaxCurve(1f, C(0, 1, 1, 1));
                var glow = PS(g, n + "Glow", "KN_SlashLine"); Bursts(glow, new[] { n == "CutA" ? 0f : 0.08f }, 1); Life(glow, 0.7f); Col(glow, c);
                { var m = glow.main; m.startSize3D = true; m.startSizeX = 2.2f * s; m.startSizeY = 7f * s; m.startSizeZ = 1f; m.startRotation = deg * Mathf.Deg2Rad; }
                Alpha(glow, 0f, 0.3f);
            }
            Nova(g.transform, "Burst", Vector3.zero, c, 0.9f * s, 0.05f).transform.SetPositionAndRotation(P(p), FwdRot);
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

        static GameObject Shrine(Transform parent, string name, Vector3 p)
        {
            var g = Group(parent, name, P(p), FwdRot);
            var mo = new GameObject("Mesh"); mo.transform.SetParent(g.transform, false);
            mo.AddComponent<MeshFilter>().sharedMesh = MakeShrine();
            var mr = mo.AddComponent<MeshRenderer>();
            var path = $"{Dir}/Materials/KN_Mage_Shrine.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Unlit/Texture")); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = Shader.Find("Unlit/Texture"); mat.mainTexture = Tex("KN_ShrineTex"); EditorUtility.SetDirty(mat);
            mr.sharedMaterial = mat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            // red glow at its base
            var gl = PS(g, "BaseGlow", "Ring_InnerOuterGlow", P(p) + Up * 0.05f, avatarT.rotation); Render(gl, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(gl, new[] { 0f }, 1); { var m = gl.main; m.loop = true; m.maxParticles = 1; } Life(gl, 1000f); Size(gl, 8f); Col(gl, new Color(1f, 0.1f, 0.12f, 0.8f));
            return g;
        }

        // ---- domain: expansion shock, dark red pool, cut marks on the ground, embers
        static GameObject DomainField(Transform parent, string name, Color c, float dur)
        {
            var g = Group(parent, name, avatarT.position, avatarT.rotation);
            var pool = PS(g, "Pool", "KN_Glow", P(new Vector3(0, 0.02f, 0)), avatarT.rotation, false, true); Render(pool, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(pool, new[] { 0f }, 1); Life(pool, dur); Size(pool, 20f); Col(pool, new Color(0.22f, 0f, 0.03f, 0.9f)); Grow(pool, C(0, 0f, 0.12f, 1f, 1, 1f)); Alpha(pool, 0f, 0.9f);
            var sh = PS(g, "Shock", "Ring_Shockwave2", P(new Vector3(0, 0.08f, 0)), avatarT.rotation); Render(sh, ParticleSystemRenderMode.HorizontalBillboard);
            Bursts(sh, new[] { 0f, 0.12f }, 1); Life(sh, 1.1f); Size(sh, 26f); Col(sh, c); Grow(sh, C(0, 0.02f, 1, 1f)); Alpha(sh, 0f, 0.3f);
            var wall = PS(g, "Wave", "Ring_InnerOuterGlow", P(new Vector3(0, 1.2f, 0)), avatarT.rotation); Bursts(wall, new[] { 0f }, 1); Life(wall, 0.7f); Size(wall, 18f); Col(wall, c);
            Grow(wall, C(0, 0.05f, 1, 1f)); Alpha(wall, 0f, 0.3f);
            var fl = PS(g, "Flash", "StarImpactFlare", P(new Vector3(0, 1.1f, 0.4f)), avatarT.rotation); Bursts(fl, new[] { 0f }, 1); Life(fl, 0.5f); Size(fl, 7f); Col(fl, c); RandRot(fl); Alpha(fl, 0f, 0.3f);
            var cuts = PS(g, "GroundCuts", "KN_SlashLine", P(new Vector3(0, 0.04f, 0)), Quaternion.LookRotation(Up, Fwd), true);
            Render(cuts, ParticleSystemRenderMode.HorizontalBillboard); { var e = cuts.emission; e.rateOverTime = 14f; var m = cuts.main; m.loop = true; m.duration = 1f; m.startDelay = 0.4f; m.maxParticles = 200; }
            Shape(cuts, ParticleSystemShapeType.Circle, 8f, 0, null, 0.75f);
            { var m = cuts.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.15f, 0.3f); m.startSizeY = new ParticleSystem.MinMaxCurve(1.5f, 3.5f); m.startSizeZ = 1f; }
            Life(cuts, 2f, 3f); Col(cuts, c, Color.Lerp(c, Color.white, 0.4f)); RandRot(cuts); Alpha(cuts, 0f, 0.6f);
            var em = PS(g, "Embers", "KN_Glow", P(new Vector3(0, 0.1f, 0)), Quaternion.LookRotation(Up, Fwd), true); Loop(em, 50);
            Shape(em, ParticleSystemShapeType.Cone, 8f, 0f, null, 1f); Speed(em, 0.5f, 2f); Life(em, 1.5f, 3f); Size(em, 0.05f, 0.14f); Col(em, c, new Color(1f, 0.5f, 0.3f)); Alpha(em, 0.1f, 0.6f);
            return g;
        }

        // ---- 空間切断: one giant diagonal cut through space, a void opening inside it, echo cuts, shards, a split along the ground
        static GameObject WorldCut(Transform parent, string name, Vector3 p, Color c)
        {
            var g = Group(parent, name, P(p), FwdRot);
            const float Deg = 28f;
            void Line(string n, Material mat, float w, float len, Color col, float life, AnimationCurve width, float delay = 0f)
            {
                var ps = PS(g, n, "KN_SlashLine"); ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
                Bursts(ps, new[] { delay }, 1); Life(ps, life); Col(ps, col);
                { var m = ps.main; m.startSize3D = true; m.startSizeX = w; m.startSizeY = len; m.startSizeZ = 1f; m.startRotation = Deg * Mathf.Deg2Rad; }
                var so = ps.sizeOverLifetime; so.enabled = true; so.separateAxes = true;
                so.x = new ParticleSystem.MinMaxCurve(1f, width); so.y = new ParticleSystem.MinMaxCurve(1f, C(0, 0.02f, 0.05f, 1f, 1, 1f)); so.z = new ParticleSystem.MinMaxCurve(1f, C(0, 1, 1, 1));
            }
            Line("Glow", Mat("KN_SlashLine"), 3.2f, 34f, c, 1.4f, C(0, 1f, 0.15f, 1f, 1, 0f));
            Line("Edge", Mat("KN_SlashLine", false, true), 0.9f, 32f, Color.white, 1.3f, C(0, 0.6f, 0.08f, 1.2f, 0.6f, 0.9f, 1, 0f));
            Line("Void", Mat("KN_SlashLine", true), 0.5f, 30f, new Color(0f, 0f, 0f, 1f), 1.3f, C(0, 0f, 0.1f, 0.4f, 0.4f, 1f, 1, 0f), 0.04f);
            var echo = PS(g, "Echoes", "KN_SlashLine"); echo.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            echo.emission.SetBursts(new[] { new ParticleSystem.Burst(0.06f, 2), new ParticleSystem.Burst(0.14f, 2), new ParticleSystem.Burst(0.24f, 2) }); { var m = echo.main; m.duration = 0.4f; }
            { var sh = echo.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(3.5f, 0.1f, 1.5f); }
            Life(echo, 0.35f, 0.6f); Col(echo, Color.white, c);
            { var m = echo.main; m.startSize3D = true; m.startSizeX = new ParticleSystem.MinMaxCurve(0.2f, 0.4f); m.startSizeY = new ParticleSystem.MinMaxCurve(12f, 22f); m.startSizeZ = 1f; m.startRotation = new ParticleSystem.MinMaxCurve((Deg - 6f) * Mathf.Deg2Rad, (Deg + 6f) * Mathf.Deg2Rad); }
            Alpha(echo, 0f, 0.3f);
            var fl = PS(g, "Flash", "StarImpactFlare"); Bursts(fl, new[] { 0f }, 1); Life(fl, 0.35f); Size(fl, 9f); Col(fl, Color.white); RandRot(fl); Alpha(fl, 0f, 0.2f);
            var sh2 = PS(g, "Shock", "Ring_Shockwave2"); Bursts(sh2, new[] { 0.02f }, 1); Life(sh2, 0.7f); Size(sh2, 12f); Col(sh2, c); Grow(sh2, C(0, 0.05f, 1, 1f)); Alpha(sh2, 0f, 0.3f);
            var sd = PS(g, "Shards", "GlassShards_Pickbook", true); sd.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("GlassShards_Pickbook", false, true);
            Bursts(sd, new[] { 0.05f }, 45); Sheet(sd, 2, 2, true);
            { var sh = sd.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(0.4f, 12f, 0.4f); sh.rotation = new Vector3(0, 0, Deg); }
            Speed(sd, 0.5f, 1.5f); Life(sd, 1.2f, 2f); Size(sd, 0.2f, 0.7f); Col(sd, Color.white, Color.Lerp(c, Color.white, 0.4f)); RandRot(sd); Spin(sd, -200f, 200f);
            { var v = sd.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local; v.x = new ParticleSystem.MinMaxCurve(-3f, 3f); v.y = new ParticleSystem.MinMaxCurve(-1f, 1f); v.z = new ParticleSystem.MinMaxCurve(-1f, 3f); }
            Drag(sd, 1.2f); Alpha(sd, 0f, 0.6f);
            // split along the ground from the caster forward
            var gs = MeshPS(g, "GroundSplit", "KN_SlashLine", "Quad", avatarT.TransformPoint(new Vector3(0, 0.04f, 7f)), FwdRot * Quaternion.Euler(90f, 0, 0), new Vector3(0.9f, 14f, 1f));
            gs.GetComponent<ParticleSystemRenderer>().sharedMaterial = Mat("KN_SlashLine", false, true);
            Bursts(gs, new[] { 0f }, 1); Life(gs, 2.4f); Col(gs, Color.Lerp(c, Color.white, 0.3f));
            { var so = gs.sizeOverLifetime; so.enabled = true; so.separateAxes = true; so.x = new ParticleSystem.MinMaxCurve(1f, C(0, 0.2f, 0.1f, 1f, 1, 0.6f)); so.y = new ParticleSystem.MinMaxCurve(1f, C(0, 0.05f, 0.1f, 1f, 1, 1f)); so.z = new ParticleSystem.MinMaxCurve(1f, C(0, 1, 1, 1)); }
            Alpha(gs, 0f, 0.6f);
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
                s.On(SlashFly(st, "Kai_Slashes", new Vector3(0.04f, 1.17f, 0.62f), c, new[] { 0f, 0.28f, 0.56f }, 18f, 7f), 0.38f);
            }
            {
                var s = S("Rensa"); var c = s.color;
                s.On(chargeR, 0.3f, 1.78f); s.On(chargeL, 2.45f, 3.55f);
                s.On(SlashFly(st, "Rensa_Open", new Vector3(-0.04f, 1.06f, 0.62f), c, new[] { 0f }, 16f, 2.6f), 1.75f);
                s.On(SlashStorm(st, "Rensa_Storm", new Vector3(0f, 1.1f, 2.9f), c, 1.1f, 30f, 1.2f, 2.8f), 1.85f, 3.6f);
                s.On(CrossCut(st, "Rensa_Final", new Vector3(0f, 1.15f, 2.9f), c, 1f), 3.55f);
            }
            {
                var s = S("Domain"); var c = s.color; float dur = s.len - 1.55f + Tail;
                s.On(chargeL, 0.45f, 1.5f); s.On(chargeR, 0.45f, 1.5f);
                s.On(DomainField(gt, "Domain_Field", c, dur), 1.55f);
                var shrine = Shrine(gt, "Domain_Shrine", new Vector3(0f, 0f, -5f));
                s.On(shrine, 1.55f);
                s.scale[shrine] = C(0f, 0.01f, 1.55f, 0.01f, 1.75f, 0.35f, 2.4f, 1f, s.len, 1f, s.len + 0.4f, 0.01f);
                s.On(SlashStorm(gt, "Domain_Storm", new Vector3(0f, 1.2f, 0f), c, 7.5f, 60f, 1.5f, 4f, 0.55f), 2.0f, s.len + 0.3f);
                s.On(CrossCut(st, "Domain_Final", new Vector3(0f, 1.1f, 2.6f), c, 1.5f), 4.42f);
            }
            {
                var s = S("WorldCut"); var c = s.color;
                s.On(chargeL, 0.8f, 2.0f);
                s.On(WorldCut(gt, "WorldCut_Cut", new Vector3(0f, 1.3f, 3.4f), c), 2.0f);
            }
            foreach (var s in Timeline) { s.On(aura, 0f, s.len); s.scale[aura] = C(0f, 0f, 0.3f, 1f, s.len - 0.35f, 1f, s.len, 0f); }

            var groups = fxRoot.GetComponentsInChildren<Transform>(true)
                .Where(t => t.parent == spell.transform || t.parent == ground.transform || t.parent == fxRoot.transform)
                .Select(t => t.gameObject).Where(g => g != spell && g != ground).ToList();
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
            var al = new AnimatorControllerLayer { name = "KN Mage Cast", defaultWeight = 1f, stateMachine = new AnimatorStateMachine { name = "KN Mage Cast" } };
            AssetDatabase.AddObjectToAsset(al.stateMachine, act); act.AddLayer(al);
            var asm = al.stateMachine;
            var aIdle = asm.AddState("Idle", new Vector3(300, 0, 0)); aIdle.writeDefaultValues = false; asm.defaultState = aIdle;   // empty: other Action layers show through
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
                Blend(cast, 1f, 0.3f); Track(cast, true);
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
            EditorUtility.SetDirty(loco);

            // ---- MA wiring
            void Merge(AnimatorController c, VRCAvatarDescriptor.AnimLayerType type, bool replace, bool matchWd)
            {
                var m = root.AddComponent<ModularAvatarMergeAnimator>();
                m.animator = c; m.layerType = type; m.pathMode = MergeAnimatorPathMode.Absolute; m.matchAvatarWriteDefaults = matchWd;
                m.mergeAnimatorMode = replace ? MergeAnimatorMode.Replace : MergeAnimatorMode.Append;
            }
            Merge(loco, VRCAvatarDescriptor.AnimLayerType.Base, true, false);
            Merge(act, VRCAvatarDescriptor.AnimLayerType.Action, false, false);
            Merge(fx, VRCAvatarDescriptor.AnimLayerType.FX, false, true);
            var prm = root.AddComponent<ModularAvatarParameters>();
            prm.parameters = new List<ParameterConfig>
            {
                new ParameterConfig { nameOrPrefix = LocoParam, syncType = ParameterSyncType.Float, defaultValue = 0, saved = true },
                new ParameterConfig { nameOrPrefix = SpellParam, syncType = ParameterSyncType.Int, defaultValue = 0, saved = false },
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

            SharedPaths = shared.Select(g => (groupPath[g], Timeline.Select(x => x.key).ToList())).ToList();
            AssetDatabase.SaveAssets();
            int systems = fxRoot.GetComponentsInChildren<ParticleSystem>(true).Length;
            return $"mage: spells={Timeline.Count} effectGroups={groups.Count} particleSystems={systems} clips={clips.Count} humanoid={clips.Values.All(c => c.humanMotion)}";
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
