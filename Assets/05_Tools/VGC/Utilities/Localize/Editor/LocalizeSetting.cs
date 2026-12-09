
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using VGC.Utilities.Localize.Runtime;

#if UNITY_EDITOR
using System.Reflection;
using UnityEditor;
using UnityEditorInternal;
#endif

using SystemLanguage = UnityEngine.SystemLanguage;

namespace VGC.Utilities.Localize.Editor
{
    public class LocalizeSetting : ScriptableObject
    {
        #region 取得用static定義

        private const string SettingDirectoryPath = "Assets/05_Tools/VGC/Utilities/Localize/Config";
        private const string SettingFileName = "LocalizeSetting.asset";
        private static LocalizeSetting _instance;
        public static LocalizeSetting Instance
        {
            get
            {
#if UNITY_EDITOR
                if (_instance)
                    return _instance;

                if (!Directory.Exists(SettingDirectoryPath))
                {
                    Directory.CreateDirectory(SettingDirectoryPath);
                    AssetDatabase.Refresh();
                }

                var settingPath = $"{SettingDirectoryPath}/{SettingFileName}";
                if (!File.Exists(settingPath))
                {
                    var scriptableObj = CreateInstance(typeof(LocalizeSetting));
                    AssetDatabase.CreateAsset(scriptableObj, settingPath);
                }
                
                _instance = AssetDatabase.LoadAssetAtPath<LocalizeSetting>(settingPath);
#endif
                return _instance;
            }
        }
        #endregion
        
        /// <summary>
        /// 使用可能言語管理クラス
        /// </summary>
        [Serializable]
        public class LanguageInfo
        {
            [SerializeField]
            private SystemLanguage _language;

            public SystemLanguage Language
            {
                get => _language;
                set => _language = value;
            }

            [SerializeField]
            private string _name;

            public string Name
            {
                get => _name;
                set => _name = value;
            }

            internal LanguageInfo(SystemLanguage language, string name)
            {
                _language = language;
                _name = name;
            }
        }
        
        /// <summary>
        /// 使用可能言語情報(増やす場合はLocalizeSettingのInspectorから)
        /// </summary>
        [SerializeField]
        private LanguageInfo[] _languageInfos =
        {
            new LanguageInfo(SystemLanguage.Japanese, "日本語"),
            new LanguageInfo(SystemLanguage.English, "English"),
            new LanguageInfo(SystemLanguage.Korean, "한국어"),
        };

        public LanguageInfo[] LanguageInfos => _languageInfos;
        
        [SerializeField, HideInInspector] private SystemLanguage _defaultLanguage = SystemLanguage.Japanese;
        [SerializeField, HideInInspector] private SystemLanguage _currentLanguage;

        public SystemLanguage DefaultLanguage => _defaultLanguage;
        public SystemLanguage CurrentLanguage => _currentLanguage;
        public int CurrentLanguageSelectIndex
        {
            get 
            {
                for (int i = 0; i < Instance.LanguageInfos.Length; i++)
                {
                    if (Instance.LanguageInfos[i].Language == _currentLanguage)
                    {
                        return i;
                    }
                }

                return 0;
            }
        }

        public delegate void LanguageChangingCallback(int languageId);
        public static event LanguageChangingCallback LanguageChanging = delegate {  };
        
#if UNITY_EDITOR
        
        public void SetLanguage(SystemLanguage language)
        {
            _currentLanguage = language;
            OnChangeLanguage();
        }

        /// <summary>
        /// EditorWindowの言語変更とコールバックに登録されている言語変更を呼ぶ
        /// </summary>
        public void OnChangeLanguage()
        {
            Debug.Log($"LocalizeSetting:OnChangeLanguage {_currentLanguage}");
            
            // ILocalizeを実装しているEditorWindowのOnChangeLanguageを実行
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window.GetType().GetInterfaces().Contains(typeof(ILocalize)))
                {
                    var method = window.GetType().GetMethod(nameof(ILocalize.OnChangeLanguage));
                    if (method != null)
                    {
                        Debug.Log($"Invoke: {window.GetType()}.OnChangeLanguage");
                        method.Invoke(window, new object[] {});
                        // 適用したEditorWindowの描画更新
                        window.Repaint();
                    }
                }
            }
            
            // ILocalizeを実装しているEditorのOnChangeLanguageを実行
            foreach (var editor in Resources.FindObjectsOfTypeAll<UnityEditor.Editor>())
            {
                // ILocalizeを実装している場合はOnChangeLanguageを実行
                if (editor.GetType().GetInterfaces().Contains(typeof(ILocalize)))
                {
                    var method = editor.GetType().GetMethod(nameof(ILocalize.OnChangeLanguage));
                    if (method != null)
                    {
                        Debug.Log($"Invoke: {editor.GetType()}.OnChangeLanguage");
                        method.Invoke(editor, new object[] {});
                        // 適用したEditorWindowの描画更新
                        editor.Repaint();
                    }
                }
            }
            
            LanguageChanging((int)_currentLanguage);
            
            // Inspectorの描画更新
            RepaintInspector();
            // シーンの描画更新
            EditorApplication.QueuePlayerLoopUpdate();
        }

        /// <summary>
        /// Inspector描画更新
        /// </summary>
        private static void RepaintInspector()
        {
            var assembly  = Assembly.Load( "UnityEditor" );
            var type      = assembly.GetType( "UnityEditor.InspectorWindow" );
            var inspector = EditorWindow.GetWindow( type );
            
            inspector.Repaint();
        }
        
        #region 設定

        public static LanguageData GetLanguageData(string localizeFolderGuid)
        {
            return GetLanguageData(localizeFolderGuid, out _);
        }

        /// <summary>
        /// ローカライズテキストの取得
        /// 取得したLanguageData[key]でテキスト取得可能
        /// </summary>
        public static LanguageData GetLanguageData(string localizeFolderGuid, out bool existCurrentLanguage)
        {
            existCurrentLanguage = false;
            var folderPath = AssetDatabase.GUIDToAssetPath(localizeFolderGuid);
            // フォルダパスから_currentLanguageに一致する
            if(string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
                return null;
            
            var files = Directory.GetFiles(folderPath, "*.asset", SearchOption.TopDirectoryOnly).ToArray();
            LanguageData firstLanguageData = null;
            LanguageData defaultLanguageData = null;
            for (int i = 0; i < files.Length; i++)
            {
                var languageData = AssetDatabase.LoadAssetAtPath<LanguageData>(files[i]);
                if (i == 0)
                {
                    firstLanguageData = languageData;
                }
                if (languageData && languageData.SystemLanguage == Instance.CurrentLanguage)
                {
                    existCurrentLanguage = true;
                    return languageData;
                }
                if (languageData && languageData.SystemLanguage == Instance.DefaultLanguage)
                {
                    defaultLanguageData = languageData;
                }
            }

            if (defaultLanguageData)
                return defaultLanguageData;
            
            return firstLanguageData;
        }

        /// <summary>
        /// OnGUI内でテキスト選択覧の表示
        /// </summary>
        public static void LocalizeGUI(bool existCurrentLanguage = true)
        {
            EditorGUI.BeginChangeCheck();
            int selectIndex = EditorGUILayout.Popup("Language", Instance.CurrentLanguageSelectIndex, Instance.LanguageInfos.Select(x => x.Name).ToArray());
            if (EditorGUI.EndChangeCheck())
            {
                Instance.SetLanguage(Instance.LanguageInfos[selectIndex].Language);
            }

            if (!existCurrentLanguage)
            {
                EditorGUILayout.HelpBox($"{Instance.CurrentLanguage.ToString()} not found. Use {Instance.DefaultLanguage.ToString()} instead.", MessageType.Warning);
            }
        }
        #endregion
        
#endif
    }
    
#if UNITY_EDITOR
    [CustomEditor(typeof(LocalizeSetting))]
    public class LocalizeSettingEditor : UnityEditor.Editor
    {
        private LocalizeSetting _localizeSetting;
        private int _selectLanguageInfoIndex;
        private SerializedProperty _currentLanguage;
        private ReorderableList _reorderableList;
        private SerializedProperty _languageInfosProp;
        private List<LocalizeSetting.LanguageInfo> _languageInfoList;

        private void OnEnable()
        {
            _localizeSetting = target as LocalizeSetting;
            _currentLanguage = serializedObject.FindProperty("_currentLanguage");
            _languageInfosProp = serializedObject.FindProperty("_languageInfos");
            _languageInfoList = _localizeSetting.LanguageInfos.ToList();
            
            _reorderableList = new ReorderableList(
                elements            : _languageInfoList,    //要素
                elementType         : typeof(LocalizeSetting.LanguageInfo), //要素の種類
                draggable           : false,           //ドラッグして要素を入れ替えられるか
                displayHeader       : true,           //ヘッダーを表示するか
                displayAddButton    : true,           //要素追加用の+ボタンを表示するか
                displayRemoveButton : true            //要素削除用の-ボタンを表示するか
            );
            
            _reorderableList.drawHeaderCallback += rect => EditorGUI.LabelField(rect, "Language Setting");
            _reorderableList.drawElementCallback += DrawElement;
            _reorderableList.onAddCallback += Add;
            _reorderableList.onRemoveCallback += Remove;
            _reorderableList.onChangedCallback += OnChanged;
            _reorderableList.elementHeightCallback += index => 50f;
        }
        
        private void DrawElement(Rect rect, int index, bool isActive, bool isFocused)
        {
            EditorGUI.BeginChangeCheck();
            var languageInfoProp = _languageInfosProp.GetArrayElementAtIndex(index);
            var languageProp = languageInfoProp.FindPropertyRelative("_language");
            var nameProp = languageInfoProp.FindPropertyRelative("_name");
            
            rect.y += 5f;
            rect.height = EditorGUIUtility.singleLineHeight;
            _languageInfoList[index].Language = (SystemLanguage)EditorGUI.EnumPopup(rect, (SystemLanguage)languageProp.intValue);
            rect.y += EditorGUIUtility.singleLineHeight;
            _languageInfoList[index].Name = EditorGUI.TextField(rect, nameProp.stringValue);
            if (EditorGUI.EndChangeCheck())
            {
                languageProp.intValue = (int)_languageInfoList[index].Language;
                nameProp.stringValue = _languageInfoList[index].Name;
            
                EditorUtility.SetDirty(_localizeSetting);
                serializedObject.ApplyModifiedProperties();
                serializedObject.Update();
                AssetDatabase.SaveAssets();
            }
        }
        
        private void Add(ReorderableList list)
        {
            _languageInfoList.Add(new LocalizeSetting.LanguageInfo(SystemLanguage.Afrikaans, ""));//現在の要素の個数を文字列で追加する
        }
        
        private void Remove(ReorderableList list)
        {
            _languageInfoList.RemoveAt(_languageInfoList.Count - 1);
        }
        
        private void OnChanged(ReorderableList list)
        {
            _languageInfosProp.arraySize = _languageInfoList.Count;
            for (int i = 0; i < _languageInfosProp.arraySize; i++)
            {
                var arrayProp = _languageInfosProp.GetArrayElementAtIndex(i);
                arrayProp.FindPropertyRelative("_language").intValue = (int)_languageInfoList[i].Language;
                arrayProp.FindPropertyRelative("_name").stringValue = _languageInfoList[i].Name;
            }
            
            EditorUtility.SetDirty(_localizeSetting);
            serializedObject.ApplyModifiedProperties();
            serializedObject.Update();
            AssetDatabase.SaveAssets();
        }
        
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            GUILayout.Space(5f);
            
            EditorGUI.BeginChangeCheck();
            int selectLanguageIndex = EditorGUILayout.Popup("Language", _localizeSetting.CurrentLanguageSelectIndex, _localizeSetting.LanguageInfos.Select(x => x.Name).ToArray());
            if (EditorGUI.EndChangeCheck())
            {
                _currentLanguage.intValue = (int)_localizeSetting.LanguageInfos[selectLanguageIndex].Language;
                // 変更を適用してからコールバックを実行
                serializedObject.ApplyModifiedProperties();
                _localizeSetting.OnChangeLanguage();
            }
            
            GUILayout.Space(5f);
            
            _reorderableList.DoLayoutList();
        }
    }
#endif
}
