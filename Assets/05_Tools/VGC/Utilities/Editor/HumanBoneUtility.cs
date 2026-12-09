using System.Text.RegularExpressions;
using UnityEngine;

// ver 4.0.0
// Copyright (c) 2022 さたにあ
// Copyright (c) 2023 TKSP

namespace VGC.Utilities.Editor
{
    /// <summary>
    /// ボーン検索用クラス
    /// </summary>
    public static class HumanBoneUtility
    {
        private static Transform FindBoneRecursive(HumanBodyBones bone, Transform parent, string matchPattern, string word = null)
        {
            foreach (Transform child in parent)
            {
                if (Regex.IsMatch(child.name, matchPattern, RegexOptions.IgnoreCase))
                {
                    if (!string.IsNullOrEmpty(word))
                    {
                        if (!Regex.IsMatch(child.name, word, RegexOptions.IgnoreCase))
                        {
                            if (child.childCount > 0)
                            {
                                Transform temp = FindBoneRecursive(bone, child, matchPattern, word);
                                if (temp != null)
                                    return temp;
                            }
                        }
                    }
                    return child;
                }
            }
            return null;
        }
        
        public static Transform FindBone(HumanBodyBones bone, Transform parent, string matchPattern, string word = "")
        {
            if (parent == null)
                return null;

            return FindBoneRecursive(bone, parent, matchPattern, word);
        }
    }
}
