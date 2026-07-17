using UnityEngine;

namespace VGC.Utilities.Editor
{
    public static class VgcGUIUtility
    {
        public static GUIStyle CreateColorButtonStyle(ref Texture2D tex, Color color)
        {
            var colorButtonStyle = new GUIStyle(GUI.skin.button);
            tex = CreateTexture(1, 1, color);
            colorButtonStyle.normal.background = tex;
            return colorButtonStyle;
        }

        /// <summary>
        /// 単色テクスチャの作成(Alpha無し)
        /// </summary>
        /// <param name="width">幅</param>
        /// <param name="height">高さ</param>
        /// <param name="color">色</param>
        /// <returns></returns>
        static Texture2D CreateTexture(int width, int height, Color color)
        {
            Color[] pixels = new Color[width * height];
            for (int i = 0; i < pixels.Length; ++i)
            {
                pixels[i] = color;
            }

            Texture2D result = new Texture2D(width, height, TextureFormat.RGB24, false);
            result.SetPixels(pixels);
            result.Apply();
            return result;
        }
    }
}
