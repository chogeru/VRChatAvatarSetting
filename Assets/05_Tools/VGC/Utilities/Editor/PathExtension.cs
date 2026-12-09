using UnityEngine;

namespace VGC.Utilities.Editor
{
    /// <summary>
    /// 絶対パス、Assetパスの相互変換
    /// 参考 https://www.create-forever.games/unity-absolute-path-assets-path/
    /// https://baba-s.hatenablog.com/entry/2023/01/25/134558
    /// </summary>
    public static class PathExtension
    {
        /// <summary>
        /// 最初に見つかった文字列のみを置換する
        /// </summary>
        /// <param name="self"></param>
        /// <param name="oldValue"></param>
        /// <param name="newValue"></param>
        /// <returns></returns>
        public static string ReplaceFirst(this string self, string oldValue, string newValue)
        {
            var startIndex = self.IndexOf(oldValue);

            if (startIndex == -1) return self;

            return self.Remove(startIndex, oldValue.Length).Insert(startIndex, newValue);
        }

        /// <summary>
        /// 絶対パスから Assets/ パスに変換する
        /// </summary>
        public static string AbsoluteToAssetsPath(this string self)
        {
            return self.Replace("\\", "/").ReplaceFirst(Application.dataPath, "Assets");
        }
        /// <summary>
        /// Assets/ パスから絶対パスに変換する
        /// </summary>
        public static string AssetsToAbsolutePath(this string self)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            return self.ReplaceFirst("Assets", Application.dataPath).Replace("/", "\\");
#else
        return self.ReplaceFirst("Assets", Application.dataPath);
#endif
        }
    }
}
