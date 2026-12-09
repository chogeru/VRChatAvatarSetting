using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using nadena.dev.modular_avatar.core;

public static class SVHairAndBandageSetup
{
    private const string AvatarRootName = "Luchika_Kisekae";

    private struct ColorOption
    {
        public string Label;
        public string FileName;
        public bool IsDefault;
    }

    // ---------------------------------------------------------------
    // Bandage color (3-way discrete swap)
    // ---------------------------------------------------------------

    private const string BandageBasePath = "Assets/02_Outfits_Textures/VAlice/セーラー戦乙女/_Material/A_Bandage,Socks/";
    private const string LegRendererPath = "SailorValkyrie_Luchika_Code05/A_Bandages Leg";

    private static readonly ColorOption[] BandageOptions =
    {
        new ColorOption { Label = "Default", FileName = "A_Bandage,Socks.mat", IsDefault = true },
        new ColorOption { Label = "Blood", FileName = "A_Bandage,Socks_blood.mat", IsDefault = false },
        new ColorOption { Label = "Dirt", FileName = "A_Bandage,Socks_dirt.mat", IsDefault = false },
    };

    [MenuItem("Tools/SV Outfit Color/Build Bandage Color")]
    public static void BuildBandageColor()
    {
        var avatarRoot = GameObject.Find(AvatarRootName);
        if (avatarRoot == null)
        {
            Debug.LogError("SVHairAndBandageSetup: avatar root not found.");
            return;
        }

        BuildDiscreteColorMenu(
            avatarRoot,
            holderName: "SV_BandageColor",
            menuLabel: "包帯の色",
            paramName: "SV_BandageColor",
            targets: new[] { (LegRendererPath, 0) },
            materialFolder: BandageBasePath,
            options: BandageOptions);
    }

    // ---------------------------------------------------------------
    // Main hair color (Luchika_Hair.mat variants)
    // ---------------------------------------------------------------

    private const string HairFolder = "Assets/01_Avatars/KOYORI LABO/Avatar_Luchika/Model/Materials/Luchika_Hair/";

    private static readonly string[] MainHairPaths =
    {
        "Luchika_Hair_Arch",
        "Luchika_Hair_Back",
        "Luchika_Hair_Bang",
        "Luchika_Hair_Base",
        "Luchika_Hair_Side_1",
        "Luchika_Hair_Side_2",
    };

    private static readonly ColorOption[] HairOptions = BuildNumberedOptions("Luchika_Hair", 8);

    [MenuItem("Tools/SV Outfit Color/Build Hair Color")]
    public static void BuildHairColor()
    {
        var avatarRoot = GameObject.Find(AvatarRootName);
        if (avatarRoot == null)
        {
            Debug.LogError("SVHairAndBandageSetup: avatar root not found.");
            return;
        }

        var targets = new List<(string, int)>();
        foreach (var p in MainHairPaths) targets.Add((p, 0));

        BuildDiscreteColorMenu(
            avatarRoot,
            holderName: "SV_HairColor",
            menuLabel: "髪色",
            paramName: "SV_HairColor",
            targets: targets.ToArray(),
            materialFolder: HairFolder,
            options: HairOptions);
    }

    // ---------------------------------------------------------------
    // Ear inner-hair color (innerhair.mat variants) - ear slot 1
    // ---------------------------------------------------------------

    private const string InnerHairFolder = "Assets/02_Outfits_Textures/ReLEA/Mofu_kemo_set/Materials/innerhair/";
    private const string EarPath = "Luchika_Mofu_kemo_set/ear";
    private const int EarInnerHairSlot = 1;
    private const int EarGoldSlot = 2;

    private static readonly ColorOption[] InnerHairOptions = BuildNumberedOptions("innerhair", 8);

    [MenuItem("Tools/SV Outfit Color/Build Ear Inner Hair Color")]
    public static void BuildEarInnerHairColor()
    {
        var avatarRoot = GameObject.Find(AvatarRootName);
        if (avatarRoot == null)
        {
            Debug.LogError("SVHairAndBandageSetup: avatar root not found.");
            return;
        }

        BuildDiscreteColorMenu(
            avatarRoot,
            holderName: "SV_EarInnerHairColor",
            menuLabel: "耳の内側の色",
            paramName: "SV_EarInnerHairColor",
            targets: new[] { (EarPath, EarInnerHairSlot) },
            materialFolder: InnerHairFolder,
            options: InnerHairOptions);
    }

    // ---------------------------------------------------------------
    // Ear gold decoration color (gold.mat variants) - ear slot 2
    // ---------------------------------------------------------------

    private const string GoldFolder = "Assets/02_Outfits_Textures/ReLEA/Mofu_kemo_set/Materials/gold/";

    private static readonly ColorOption[] GoldOptions = BuildNumberedOptions("gold", 4);

    [MenuItem("Tools/SV Outfit Color/Build Ear Gold Color")]
    public static void BuildEarGoldColor()
    {
        var avatarRoot = GameObject.Find(AvatarRootName);
        if (avatarRoot == null)
        {
            Debug.LogError("SVHairAndBandageSetup: avatar root not found.");
            return;
        }

        BuildDiscreteColorMenu(
            avatarRoot,
            holderName: "SV_EarGoldColor",
            menuLabel: "耳の装飾の色",
            paramName: "SV_EarGoldColor",
            targets: new[] { (EarPath, EarGoldSlot) },
            materialFolder: GoldFolder,
            options: GoldOptions);
    }

    [MenuItem("Tools/SV Outfit Color/Build All Hair & Ear Colors")]
    public static void BuildAllHairAndEarColors()
    {
        BuildHairColor();
        BuildEarInnerHairColor();
        BuildEarGoldColor();
    }

    // ---------------------------------------------------------------
    // Shared helpers
    // ---------------------------------------------------------------

    private static ColorOption[] BuildNumberedOptions(string baseName, int variantCount)
    {
        var options = new List<ColorOption>
        {
            new ColorOption { Label = "Default", FileName = baseName + ".mat", IsDefault = true },
        };
        for (int i = 1; i <= variantCount; i++)
        {
            options.Add(new ColorOption
            {
                Label = baseName + " " + i,
                FileName = baseName + " " + i + ".mat",
                IsDefault = false,
            });
        }
        return options.ToArray();
    }

    private static void BuildDiscreteColorMenu(
        GameObject avatarRoot,
        string holderName,
        string menuLabel,
        string paramName,
        (string rendererPath, int slotIndex)[] targets,
        string materialFolder,
        ColorOption[] options)
    {
        var targetTransforms = new List<(Transform transform, int slotIndex)>();
        foreach (var (path, slot) in targets)
        {
            var tr = avatarRoot.transform.Find(path);
            if (tr == null)
            {
                Debug.LogError("SVHairAndBandageSetup: " + path + " not found.");
                return;
            }
            targetTransforms.Add((tr, slot));
        }

        var old = avatarRoot.transform.Find(holderName);
        if (old != null) Object.DestroyImmediate(old.gameObject);

        var holder = new GameObject(holderName);
        holder.transform.SetParent(avatarRoot.transform, false);

        var holderMenuItem = holder.AddComponent<ModularAvatarMenuItem>();
        holderMenuItem.label = menuLabel;
        holderMenuItem.PortableControl.Type = PortableControlType.SubMenu;
        holderMenuItem.MenuSource = SubmenuSource.Children;
        holder.AddComponent<ModularAvatarMenuInstaller>();

        int value = 101;
        foreach (var opt in options)
        {
            var itemObj = new GameObject(opt.Label);
            itemObj.transform.SetParent(holder.transform, false);
            itemObj.SetActive(true); // must stay active: affected renderers are not children of this object

            var menuItem = itemObj.AddComponent<ModularAvatarMenuItem>();
            menuItem.label = opt.Label;
            menuItem.PortableControl.Type = PortableControlType.Toggle;
            menuItem.PortableControl.Parameter = paramName;
            menuItem.PortableControl.Value = value;
            menuItem.automaticValue = false;
            menuItem.isDefault = opt.IsDefault;
            menuItem.isSaved = true;
            menuItem.isSynced = true;

            if (!opt.IsDefault)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(materialFolder + opt.FileName);
                if (mat == null)
                {
                    Debug.LogError("SVHairAndBandageSetup: could not load " + materialFolder + opt.FileName);
                }
                else
                {
                    var setter = itemObj.AddComponent<ModularAvatarMaterialSetter>();
                    var list = new List<MaterialSwitchObject>();
                    foreach (var (transform, slotIndex) in targetTransforms)
                    {
                        list.Add(new MaterialSwitchObject
                        {
                            Object = new AvatarObjectReference(transform.gameObject),
                            MaterialIndex = slotIndex,
                            Material = mat,
                        });
                    }
                    setter.Objects = list;
                }
            }

            value++;
        }

        EditorSceneManager.MarkSceneDirty(holder.scene);
        Debug.Log("SVHairAndBandageSetup: built " + holderName + " (" + options.Length + " options).");
    }
}
