#if UNITY_EDITOR
using System;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using VGC.Utilities.Localize.Editor;

namespace VGC.Utilities.UpdateCheck.Editor
{
    public static class UpdateCheckUtility
    {
        private const string LocalizeFolderGuid = "2162a0abe4752ee4ca61edce721d2f44"; // Assets/VGC/Utilities/UpdateCheck/Localize
        private static LanguageData _texts;
        private static SystemLanguage _currentLanguage;
        private static bool _isInit;
        
        private static void Init()
        {
            if(_isInit)
                return;
            
            _texts = LocalizeSetting.GetLanguageData(LocalizeFolderGuid);
            _currentLanguage = LocalizeSetting.Instance.CurrentLanguage;
            _isInit = true;
        }
        
        [InitializeOnLoadMethod]
        private static void RegisterLanguageChangingEvent()
        {
            // 言語設定が切り替わったときに言語辞書を更新
            LocalizeSetting.LanguageChanging += id =>
            {
                OnChangeLanguage();
            };
        }
        
        private static void OnChangeLanguage()
        {
            Init();
            
            if(_currentLanguage == LocalizeSetting.Instance.CurrentLanguage)
                return;
            
            _texts = LocalizeSetting.GetLanguageData(LocalizeFolderGuid);
            _currentLanguage = LocalizeSetting.Instance.CurrentLanguage;
        }
        
        public static void UpdateCheckGUI(VersionSetting versionSetting)
        {
            if (!versionSetting)
                return;
            
            UpdateCheckGUI(versionSetting.IsUpdate, versionSetting.URL);
        }
        
        public static void UpdateCheckGUI(bool isUpdate, string downloadURL)
        {
            if (!isUpdate)
                return;

            Init();
            
            if (!string.IsNullOrEmpty(downloadURL))
            {
                EditorGUILayout.LabelField(_texts["0"]);

                GUIStyle style = new GUIStyle(GUI.skin.button)
                {
                    normal =
                    {
                        textColor = Color.red
                    }
                };

                if (GUILayout.Button(_texts["1"], style))
                {
                    var uri = new Uri(downloadURL);
                    Application.OpenURL(uri.AbsoluteUri);
                }
                
                EditorGUILayout.HelpBox(_texts["2"], MessageType.Warning);
            }
            else
            {
                GUIStyle style = new GUIStyle(GUI.skin.label)
                {
                    normal =
                    {
                        textColor = Color.red
                    }
                };
                EditorGUILayout.LabelField(_texts["0"], style);
                
                EditorGUILayout.HelpBox(_texts["2"], MessageType.Warning);
            }
        }

        public static bool IsUpdate(string currentVersion, string compareVersion)
        {
            Regex regex = new Regex(@"^(?<Major>\d+)\.(?<Minor>\d+)\.(?<Patch>\d+)$");
            
            var leftMatch = regex.Match(currentVersion);
            var rightMatch = regex.Match(compareVersion);

            var leftVec = new Vector3Int(int.Parse(leftMatch.Groups["Major"].Value), int.Parse(leftMatch.Groups["Minor"].Value), int.Parse(leftMatch.Groups["Patch"].Value));
            var rightVec = new Vector3Int(int.Parse(rightMatch.Groups["Major"].Value), int.Parse(rightMatch.Groups["Minor"].Value), int.Parse(rightMatch.Groups["Patch"].Value));

            return CompareTo(leftVec, rightVec) < 0;
        }
        
        private static int CompareTo(Vector3Int left, Vector3Int right)
        {
            var x = left.x.CompareTo(right.x);
            if (x != 0) return x;

            x = left.y.CompareTo(right.y);
            if (x != 0) return x;

            x = left.z.CompareTo(right.z);
            return x;
        }
    }
}
#endif