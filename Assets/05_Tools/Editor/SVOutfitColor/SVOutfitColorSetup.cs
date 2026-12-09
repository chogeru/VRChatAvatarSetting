using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using nadena.dev.modular_avatar.core;

public static class SVOutfitColorSetup
{
    private const string ParamName = "SV_OutfitColor";
    private const string BasePath = "Assets/02_Outfits_Textures/VAlice/セーラー戦乙女/For_Luchika/";
    private const string DefaultCodeName = "SailorValkyrie_Luchika_Code05";

    private static readonly string[] AllCodes =
    {
        "SailorValkyrie_Luchika_Code01",
        "SailorValkyrie_Luchika_Code02",
        "SailorValkyrie_Luchika_Code03",
        "SailorValkyrie_Luchika_Code04",
        "SailorValkyrie_Luchika_Code05",
        "SailorValkyrie_Luchika_Code06",
        "SailorValkyrie_Luchika_Code07",
        "SailorValkyrie_Luchika_Code08",
        "SailorValkyrie_Luchika_Code09",
        "SailorValkyrie_Luchika_Code10",
        "SailorValkyrie_Luchika_Code11",
        "SailorValkyrie_Luchika_Code12",
    };

    [MenuItem("Tools/SV Outfit Color/Build Menu")]
    public static void Build()
    {
        var liveRoot = GameObject.Find("Luchika_Kisekae/" + DefaultCodeName);
        if (liveRoot == null)
        {
            Debug.LogError("SVOutfitColorSetup: live " + DefaultCodeName + " object not found in scene.");
            return;
        }

        var baselineTransforms = CollectRenderTransforms(liveRoot.transform);

        var oldHolder = GameObject.Find("Luchika_Kisekae/SV_OutfitColor");
        if (oldHolder != null) Object.DestroyImmediate(oldHolder);

        var holder = new GameObject("SV_OutfitColor");
        holder.transform.SetParent(liveRoot.transform.parent, false);

        var holderMenuItem = holder.AddComponent<ModularAvatarMenuItem>();
        holderMenuItem.label = "衣装カラー";
        holderMenuItem.PortableControl.Type = PortableControlType.SubMenu;
        holderMenuItem.MenuSource = SubmenuSource.Children;

        holder.AddComponent<ModularAvatarMenuInstaller>();

        int builtCount = 0;
        foreach (var codeName in AllCodes)
        {
            // Offset by 100 so every value is > 1: MA infers a shared menu-item parameter's
            // VRC type (Bool vs Int) per-item from Control.value, and a value of exactly 1
            // reads as Bool while others read as Int, corrupting the shared int parameter.
            int value = 100 + int.Parse(codeName.Substring(codeName.Length - 2));
            bool isDefault = codeName == DefaultCodeName;

            var itemObj = new GameObject(codeName.Replace("SailorValkyrie_Luchika_", ""));
            itemObj.transform.SetParent(holder.transform, false);
            // Must stay active: the affected renderers live under a different branch (SailorValkyrie_Luchika_Code05),
            // not under this toggle object, so MA adds an implicit "this GameObject is active" condition to every
            // reactive rule here. If we authored it inactive, the rule could never become true.
            itemObj.SetActive(true);

            var menuItem = itemObj.AddComponent<ModularAvatarMenuItem>();
            menuItem.label = itemObj.name;
            menuItem.PortableControl.Type = PortableControlType.Toggle;
            menuItem.PortableControl.Parameter = ParamName;
            menuItem.PortableControl.Value = value;
            menuItem.automaticValue = false;
            menuItem.isDefault = isDefault;
            menuItem.isSaved = true;
            menuItem.isSynced = true;

            if (!isDefault)
            {
                var entries = BuildSetterEntries(codeName, baselineTransforms);
                if (entries.Count > 0)
                {
                    var setterComp = itemObj.AddComponent<ModularAvatarMaterialSetter>();
                    setterComp.Objects = entries;
                    builtCount++;
                }
                else
                {
                    Debug.LogWarning("SVOutfitColorSetup: no material differences found for " + codeName);
                }
            }
        }

        EditorSceneManager.MarkSceneDirty(holder.scene);
        Debug.Log("SVOutfitColorSetup: build complete. " + builtCount + " color variants wired.");
    }

    private static Dictionary<string, Transform> CollectRenderTransforms(Transform root)
    {
        var dict = new Dictionary<string, Transform>();
        CollectRenderTransformsRecursive(root, root, dict);
        return dict;
    }

    private static void CollectRenderTransformsRecursive(Transform root, Transform current, Dictionary<string, Transform> dict)
    {
        if (current.GetComponent<SkinnedMeshRenderer>() != null || current.GetComponent<MeshRenderer>() != null)
            dict[GetPath(root, current)] = current;

        foreach (Transform child in current)
            CollectRenderTransformsRecursive(root, child, dict);
    }

    private static Dictionary<string, Material[]> CollectMaterials(Transform root)
    {
        var dict = new Dictionary<string, Material[]>();
        CollectMaterialsRecursive(root, root, dict);
        return dict;
    }

    private static void CollectMaterialsRecursive(Transform root, Transform current, Dictionary<string, Material[]> dict)
    {
        var smr = current.GetComponent<SkinnedMeshRenderer>();
        if (smr != null) dict[GetPath(root, current)] = smr.sharedMaterials;

        var mr = current.GetComponent<MeshRenderer>();
        if (mr != null) dict[GetPath(root, current)] = mr.sharedMaterials;

        foreach (Transform child in current)
            CollectMaterialsRecursive(root, child, dict);
    }

    private static string GetPath(Transform root, Transform target)
    {
        if (target == root) return "";
        var path = target.name;
        var p = target.parent;
        while (p != null && p != root)
        {
            path = p.name + "/" + path;
            p = p.parent;
        }
        return path;
    }

    private static List<MaterialSwitchObject> BuildSetterEntries(string codeName, Dictionary<string, Transform> baselineTransforms)
    {
        var entries = new List<MaterialSwitchObject>();

        string assetPath = BasePath + codeName + ".prefab";
        var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        if (prefabAsset == null)
        {
            Debug.LogError("SVOutfitColorSetup: could not load " + assetPath);
            return entries;
        }

        var contents = PrefabUtility.LoadPrefabContents(assetPath);
        try
        {
            var codeDict = CollectMaterials(contents.transform);
            foreach (var kv in codeDict)
            {
                if (!baselineTransforms.TryGetValue(kv.Key, out var targetTransform)) continue;

                var baseRenderer = targetTransform.GetComponent<Renderer>();
                var baseMats = baseRenderer.sharedMaterials;
                var codeMats = kv.Value;
                int count = Mathf.Min(baseMats.Length, codeMats.Length);
                for (int i = 0; i < count; i++)
                {
                    var from = baseMats[i];
                    var to = codeMats[i];
                    if (from == to) continue;
                    if (to == null) continue;

                    entries.Add(new MaterialSwitchObject
                    {
                        Object = new AvatarObjectReference(targetTransform.gameObject),
                        MaterialIndex = i,
                        Material = to,
                    });
                }
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        return entries;
    }
}
