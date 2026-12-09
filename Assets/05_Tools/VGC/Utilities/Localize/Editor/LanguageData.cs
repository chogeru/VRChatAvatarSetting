
using System.Collections.Generic;
using UnityEngine;
using VGC.Utilities.Runtime;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.IMGUI.Controls;
#endif

namespace VGC.Utilities.Localize.Editor
{
    /// <summary>
    /// 言語一つ分のデータ
    /// </summary>
    // [CreateAssetMenu(fileName = "LanguageData", menuName = "VGC/LanguageData", order = 0)]
    public sealed class LanguageData : ScriptableObject, ISerializationCallbackReceiver
    {
        [System.Serializable]
        public class SerializablePair : KeyAndValue<string, string>
        {
            public SerializablePair (string key, string value) : base (key, value)
            {
            }
        }

        [SerializeField, HideInInspector] 
        private SystemLanguage _systemLanguage;

        public SystemLanguage SystemLanguage
        {
            get => _systemLanguage;
            set => _systemLanguage = value;
        }

        [SerializeField, HideInInspector]
        private List<SerializablePair> _pairList = new List<SerializablePair>();

        public List<SerializablePair> PairList
        {
            get => _pairList;
            set
            {
                _pairList = value;
                OnAfterDeserialize();
            }
        }

        public void SetPair(int listIndex, SerializablePair pair)
        {
            if (listIndex < PairList.Count)
            {
                _pairList[listIndex] = pair;
                OnAfterDeserialize();
            }
        }

        private Dictionary<string, string> _dictionary;
        public int Count => _dictionary.Count;

        public string this[string key] => GetText(key);
        private string GetText(string key)
        {
            if (_dictionary.TryGetValue(key, out string value))
            {
                return value;
            }
            return key;
        }
        
        public void OnBeforeSerialize()
        {
        }
        
        public void OnAfterDeserialize()
        {
            _dictionary = new Dictionary<string, string>();
            foreach (var text in _pairList)
            {
                _dictionary.Add(text.Key, text.Value);
            }
        }
    }

#if UNITY_EDITOR
    [CustomEditor(typeof(LanguageData))]
    public class LanguageDataEditor : UnityEditor.Editor
    {
        private TreeViewState _treeViewState;
        private LanguageData _data;
        private LanguageDataTreeView _treeView;
        private SearchField _searchField;
        private SerializedProperty _systemLanguage;
        
        private void OnEnable()
        {
            _data = target as LanguageData;
            _systemLanguage = serializedObject.FindProperty("_systemLanguage");
            
            if(_treeViewState == null)
                _treeViewState = new TreeViewState();
            
            _treeView = LanguageDataTreeView.CreateInstance(_data, _treeViewState);

            _searchField = new SearchField();
            _searchField.downOrUpArrowKeyPressed += _treeView.SetFocusAndEnsureSelectedItem;
        }
        
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            
            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.PropertyField(_systemLanguage);
            EditorGUI.EndDisabledGroup();
            
            _treeView.searchString = _searchField.OnGUI(_treeView.searchString);

            var rect = EditorGUILayout.GetControlRect(false, 200);
            _treeView.OnGUI(rect);

            GUILayout.Space(10);

            SelectedMessageView();
        }

        /// <summary>
        /// 選択されたPairのValue編集画面
        /// </summary>
        private void SelectedMessageView()
        {
            EditorGUI.BeginChangeCheck();
            foreach (var selection in _treeView.GetSelection())
            {
                GUILayout.Space(10);
                var selected = _data.PairList[selection];
                GUILayout.Label(selected.Key, EditorStyles.boldLabel);
                EditorGUI.indentLevel++;
                string newVal = EditorGUILayout.TextArea(selected.Value, EditorStyles.wordWrappedLabel);
                _data.SetPair(selection, new LanguageData.SerializablePair(selected.Key, newVal));
                EditorGUI.indentLevel--;
            }

            if (EditorGUI.EndChangeCheck())
            {
                EditorUtility.SetDirty(_data);
                AssetDatabase.SaveAssets();
            }
        }
    }
    
    public class LanguageDataTreeView : TreeView
    {
        private readonly LanguageData _languageData;

        private LanguageDataTreeView(
            LanguageData languageData,
            TreeViewState state,
            MultiColumnHeader multiColumnHeader)
            : base(state, multiColumnHeader)
        {
            _languageData = languageData;

            showAlternatingRowBackgrounds = true;
            showBorder = true;

            Reload();
        }
        
        public static LanguageDataTreeView CreateInstance(
            LanguageData languageData,
            TreeViewState treeViewState
            )
        {
            if (treeViewState == null)
            {
                treeViewState = new TreeViewState();
            }
            
            var indexColumn = new MultiColumnHeaderState.Column()
            {
                headerContent = new GUIContent("Index"),
                headerTextAlignment = TextAlignment.Center,
                canSort = false,
                width = 30,
                minWidth = 30,
                autoResize = true,
                allowToggleVisibility = false,
            };

            var keyColumn = new MultiColumnHeaderState.Column()
            {
                headerContent = new GUIContent("Key"),
                headerTextAlignment = TextAlignment.Center,
                canSort = false,
                width = 100,
                minWidth = 50,
                autoResize = true,
                allowToggleVisibility = false,
            };

            var valueColumn = new MultiColumnHeaderState.Column()
            {
                headerContent = new GUIContent("Value"),
                headerTextAlignment = TextAlignment.Center,
                canSort = false,
                width = 150,
                minWidth = 50,
                autoResize = true,
                allowToggleVisibility = false,
            };

            var headerState = new MultiColumnHeaderState(
                new[]
                {
                    indexColumn,
                    keyColumn,
                    valueColumn
                });

            var header = new MultiColumnHeader(headerState)
            {
                canSort = false
            };
            header.ResizeToFit();

            return new LanguageDataTreeView(
                languageData,
                treeViewState,
                header);
        }
        
        protected override TreeViewItem BuildRoot()
        {
            var root = new TreeViewItem {id = -1, depth = -1, displayName = "Root"};
            /*var root = new TreeViewItem();
                id: -1,
                depth: -1,
                displayName: "Root");
                */

            return root;
        }

        protected override IList<TreeViewItem> BuildRows(TreeViewItem root)
        {
            var rows = GetRows();
            if (rows == null)
            {
                rows = new List<TreeViewItem>();
            }
            rows.Clear();

            var langList = _languageData.PairList;

            for (int id = 0; id < langList.Count; id++)
            {
                var serializablePair = langList[id];
                if (searchString != null &&
                    !serializablePair.Key.Contains(searchString) &&
                    !serializablePair.Value.Contains(searchString))
                {
                    continue;
                }

                var viewItem = new TreeViewItem()
                {
                    id = id,
                    displayName = serializablePair.Key
                };

                root.AddChild(viewItem);
                rows.Add(viewItem);
            }

            SetupDepthsFromParentsAndChildren(root);

            return rows;
        }

        protected override void RowGUI(RowGUIArgs args)
        {
            var columnsCount = args.GetNumVisibleColumns();
            var index = args.item.id;
            var item = _languageData.PairList[index];
            
            var centeredStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.UpperCenter
            };
            
            for (var columnIndex = 0; columnIndex < columnsCount; columnIndex++)
            {
                var columnID = args.GetColumn(columnIndex);
                var rect = args.GetCellRect(columnIndex);

                switch (columnID)
                {
                    case 0:
                        GUI.Label(rect, index.ToString(), centeredStyle);
                        break;
                    case 1:
                        GUI.Label(rect, item.Key);
                        break;
                    case 2:
                        GUI.Label(rect, item.Value);
                        break;
                }
            }
        }
    }
#endif
}
