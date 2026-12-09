using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.Collections.Generic;
using System.IO;
using System;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using VGC.Utilities.Editor;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VGC.Utilities.Localize.Editor;
using VGC.Utilities.Localize.Runtime;
using VGC.Utilities.UpdateCheck.Editor;
using VGC.VRCAvatars3Tools.Utilitys.Editor;

// ver 0.2.0
// Copyright (c) 2022 TKSP

// 名前空間の定義
namespace VGC
{

    public class FacialExpressionsSettingSystem : EditorWindow,ILocalize
    {
        // ローカライズフォルダのGUID
        const string LocalizeFolderGuid = "c27011e8dcdb56a47bce6d593dd29649"; // Assets/VGC/FacialExpressionsSettingSystem/Localize
        private LanguageData _texts;
        private bool _existCurrentLanguage;

        // バージョン設定のGUID
        private const string VersionSettingGuid = "b6d953066d0154146a89b14503000fae"; // Assets/VGC/FaceParticleAttachSystem/Config/VersionSetting.asset
        private VersionSetting _versionSetting;

        // EmptyAnimationパス
        private string _emptyAnimationPath = "Assets/05_Tools/VGC/VGCResources/EmptyAnimation.anim";

        // パラメーター名
        string _paramName = "VGCFacialExpressionSetting";

        /// <summary>
        /// アバター格納用変数
        /// </summary>
        private GameObject _targetAvatar;
        private GameObject _prevAvater = null;
        private VRCAvatarDescriptor _descriptor = null;

        /// <summary>
        /// 写真取得用の複製
        /// </summary>
        private GameObject _copyAvatar = null;
        private VRCAvatarDescriptor _cpDescriptor = null;

        /// <summary>
        /// 確認用のメッシュレンダラー(上記複製アバターのもの)
        /// </summary>
        private SkinnedMeshRenderer _faceMeshRenderer = null;

        private SkinnedMeshRenderer _prevfaceMeshRenderer = null;

        private SkinnedMeshRenderer _cpFaceMeshRenderer = null;

        // ブレンドシェイプ名のリスト
        private List<string> _targetBlendShapeNames;
        private List<float> _shapeValues = new List<float>();

        // トグルメニュー作成
        private bool _isToggleMenu = true;

        // WriteDefault設定
        private bool _writeDefault = false;

        /// <summary>
        /// プリセット
        /// </summary>
        private FacialExpressionsSettingSystemPreset _preset;
        private FacialExpressionsSettingSystemPreset _prevPreset;

        // Window初期化フラグ
        private bool _isInitialized = false;
        // 表情読み込みフラグ(プリセット選択された場合は-1以外で読み込みを走らせる)
        private int _loadPresetFacialIndex = -1;

        // アイコン生成フラグ
        private int _createIconFacialIndex = -1;

        //スクロール位置
        private Vector2 _dataScrollPosition = Vector2.zero;
        private Vector2 _infoScrollPosition = Vector2.zero;
        private Vector2 _windowScrollPosition = Vector2.zero;
        private Vector2 _textureContenerScrollPos = Vector2.zero;

        private List<Texture2D> _textures = new List<Texture2D>(FacialExpressionsSettingSystemPreset.MAX_COUNT);
        private List<Texture2D> _iconTextures = new List<Texture2D>(FacialExpressionsSettingSystemPreset.MAX_COUNT);
        public List<List<float>> _blendShapeValueDatas = new List<List<float>>(FacialExpressionsSettingSystemPreset.MAX_COUNT);
        int _selectedGridIndex = 0;

        /// <summary>
        /// キャプチャー用のシーン
        /// </summary>
        private Scene _previewScene;

        // カメラ
        private Camera _captureCamera;
        private Camera _iconCaptureCamera;

        // リセット用
        private Vector3 _startCameraEulerAngles = Vector3.zero;
        private Vector3 _startCameraPosition = Vector3.zero;

        // テクスチャサイズ
        private Vector2 _textureSize = new Vector2(200, 200);
        private Vector2 _previewTextureSize = new Vector2(500, 500);
        private Vector2 _iconTextureSize = new Vector2(128, 128);

        // テクスチャの配置する左上座標
        Vector2 _previewUpLeft = new Vector2(5.0f, 275.0f);

        // レンダーテクスチャ
        private RenderTexture _renderTexture;
        private RenderTexture _iconRenderTexture;

        // 表情固定するか
        bool _isFixedFace = true;

        //facemeshの自動取得エラーのための変数(初期化時にfalse)
        bool _faceMeshError;

        /// <summary>
        /// Windowメニュー作成
        /// </summary>
        [MenuItem("VGC/FacialExpressionsSettingSystem")]
        static void Open()
        {
            var window = GetWindow<FacialExpressionsSettingSystem>("FacialExpressionsSettingSystem");
            // ウィンドウサイズの指定
            window.minSize = new Vector2(1280, 720);
        }

        /// <summary>
        /// 生成時言語辞書とバージョン設定の初期化
        /// </summary>
        private void OnEnable()
        {
            _texts = LocalizeSetting.GetLanguageData(LocalizeFolderGuid, out _existCurrentLanguage);
            _versionSetting = AssetDatabase.LoadAssetAtPath<VersionSetting>(AssetDatabase.GUIDToAssetPath(VersionSettingGuid));
            if (_versionSetting)
            {
                _versionSetting.UpdateCheck();
            }
        }

        /// <summary>
        /// 言語辞書の更新
        /// </summary>
        public void OnChangeLanguage()
        {
            _texts = LocalizeSetting.GetLanguageData(LocalizeFolderGuid, out _existCurrentLanguage);
        }

        /// <summary>
        /// 初期化
        /// </summary>
        private void InitializeIfNeeded()
        {
            if (_isInitialized)
                return;

            // 白色のテクスチャで全体を埋める
            for (int i = 0; i < FacialExpressionsSettingSystemPreset.MAX_COUNT; i++)
            {
                // プレビューテクスチャ
                var texture = CreateTempTexture((int)_textureSize.x, (int)_textureSize.y, TextureFormat.RGB24, Color.white);
                texture.Apply();
                _textures.Add(texture);

                // アイコンテクスチャ
                texture = CreateTempTexture((int)_iconTextureSize.x, (int)_iconTextureSize.y, TextureFormat.RGBA32, Color.white);
                texture.Apply();
                _iconTextures.Add(texture);
            }

            // レンダーテクスチャ生成
            _renderTexture = new RenderTexture((int)_previewTextureSize.x, (int)_previewTextureSize.y, 24);
            _iconRenderTexture = new RenderTexture((int)_iconTextureSize.x, (int)_iconTextureSize.y, 24);

            _isInitialized = true;
            _faceMeshError = false;
        }

        private void OnDestroy()
        {
            ClosePreviewScene();
            // プリセットの保存
            if (_preset)
            {
                EditorUtility.SetDirty(_preset);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            RenderTexture.active = null;
            _renderTexture.Release();
            DestroyImmediate(_renderTexture);
            _iconRenderTexture.Release();
            DestroyImmediate(_iconRenderTexture);
            // 不要なので削除
            _textures.Clear();
            _iconTextures.Clear();
        }

        // 描画が反映される次のフレームまで待機させるためのフラグ
        private bool waitframe = true;

        // 環境によっては表情が更新されないため応急処置で24fpsで呼ぶ
        float _nextFrameTime = 0;
        // 24fps
        float _waitTime = (1 / 24f);

        private void Update()
        {
            // 24fps
            if (_nextFrameTime < Time.time)
            {
                WaitUpdate();
                _nextFrameTime = Time.time + _waitTime;
            }
        }

        // 表情が更新されないので毎回のUpdateで呼ばない対応用
        private void WaitUpdate()
        {
            // プリセット読み込みフラグが立っている場合
            if (_loadPresetFacialIndex != -1)
            {
                if (_loadPresetFacialIndex == _preset.dataCount)
                {
                    EditorUtility.ClearProgressBar();
                    _loadPresetFacialIndex = -1;
                    if (_preset.dataCount > 0)
                    {
                        _selectedGridIndex = 0;
                        LoadBlendShapeValuesOnClip(_selectedGridIndex);
                    }
                    else
                    {
                        _selectedGridIndex = -1;
                    }
                    waitframe = true;
                    return;
                }

                if (waitframe)
                {
                    LoadBlendShapeValuesOnClip(_loadPresetFacialIndex);
                    PreviewAvatarUpdate();
                    waitframe = false;
                    return;
                }

                if (_preset)
                {
                    if (_loadPresetFacialIndex < _preset.dataCount)
                    {
                        EditorUtility.DisplayProgressBar(
                    "Rendering Progress:", (_loadPresetFacialIndex + 1) + "/" + _preset.dataCount,
                    (_loadPresetFacialIndex + 1) / (float)_preset.dataCount);
                        CaptureTextureFromCamera(_captureCamera, _renderTexture);
                        var temp = _textures[_loadPresetFacialIndex];
                        RenderingTexture(ref temp, _renderTexture, TextureFormat.RGB24, _textureSize);
                        _textures[_loadPresetFacialIndex] = temp;
                        _loadPresetFacialIndex++;
                        waitframe = true;
                    }
                }
                else
                {
                    EditorUtility.ClearProgressBar();
                    _loadPresetFacialIndex = -1;
                    _selectedGridIndex = -1;
                    waitframe = true;
                }
            }
            // アイコン生成フラグが立っている場合
            else if (_createIconFacialIndex != -1)
            {
                if (_createIconFacialIndex == _preset.dataCount)
                {
                    EditorUtility.ClearProgressBar();
                    _createIconFacialIndex = -1;
                    if (_preset.dataCount > 0)
                    {
                        LoadBlendShapeValuesOnClip(_selectedGridIndex);
                    }
                    waitframe = true;
                    OnEndCaptureIcons();
                    return;
                }

                if (waitframe)
                {
                    LoadBlendShapeValuesOnClip(_createIconFacialIndex);
                    PreviewAvatarUpdate();
                    waitframe = false;
                    return;
                }

                if (_preset)
                {
                    if (_createIconFacialIndex < _preset.dataCount)
                    {
                        EditorUtility.DisplayProgressBar(
                    "Rendering Progress:", (_createIconFacialIndex + 1) + "/" + _preset.dataCount,
                    (_createIconFacialIndex + 1) / (float)_preset.dataCount);
                        CaptureTextureFromCamera(_iconCaptureCamera, _iconRenderTexture);
                        var temp = _iconTextures[_createIconFacialIndex];
                        RenderingTexture(ref temp, _iconRenderTexture, TextureFormat.RGBA32, _iconTextureSize);
                        _iconTextures[_createIconFacialIndex] = temp;
                        _createIconFacialIndex++;
                        waitframe = true;
                    }
                }
                else
                {
                    EditorUtility.ClearProgressBar();
                    _loadPresetFacialIndex = -1;
                    _selectedGridIndex = -1;
                    waitframe = true;
                }
            }
        }

        /// <summary>
        /// メニューのUI
        /// </summary>
        private void OnGUI()
        {
            LocalizeSetting.LocalizeGUI(_existCurrentLanguage);

            UpdateCheckUtility.UpdateCheckGUI(_versionSetting);

            if (_versionSetting && _versionSetting.IsUpdate)
            {
                GUILayout.Space(5);
            }

            InitializeIfNeeded();

            GUILayout.Label(_texts["0"]);

            // GameObject型のフィールドから値を取得
            _targetAvatar = EditorGUILayout.ObjectField(_texts["1"], _targetAvatar, typeof(GameObject), true) as GameObject;

            // 対象のSkinnedMeshRendererを表示
            GUILayout.Label(_texts["2"]);

            if (_faceMeshError)
            EditorGUILayout.HelpBox(_texts["47"], MessageType.Warning,true);

            _faceMeshRenderer = EditorGUILayout.ObjectField(_texts["3"], _faceMeshRenderer, typeof(SkinnedMeshRenderer), true) as SkinnedMeshRenderer;

            DrowPreset();
            DrawView();

            // 変更があるか検知
            bool isChanged = _targetAvatar != _prevAvater;
            bool faceisChanged = _faceMeshRenderer != _prevfaceMeshRenderer;

            if (isChanged || (faceisChanged && _faceMeshError))
            {
                _prevAvater = _targetAvatar;
                _prevfaceMeshRenderer = _faceMeshRenderer;
                if (_copyAvatar)
                {
                    DestroyImmediate(_copyAvatar.gameObject);
                    _copyAvatar = null;
                }
                if (_targetAvatar)
                {
                    // 更新
                    _descriptor = _targetAvatar.GetComponent<VRCAvatarDescriptor>();
                    if (_descriptor)
                    {
                        _writeDefault = LoadWriteDefault(_descriptor);

                        if (!_faceMeshRenderer)
                        {
                            if (_descriptor.VisemeSkinnedMesh)
                            {
                                _faceMeshRenderer = _descriptor.VisemeSkinnedMesh;
                            }
                            else
                            {
                                _faceMeshError = true;
                            }
                        }
                        else
                        {
                            _faceMeshError = false;
                        }
                    }

                    if (!_faceMeshError)
                    {
                        // プレビュー生成
                        Generate();
                    }
                }
                else
                {
                    _descriptor = null;
                    _cpDescriptor = null;
                    _faceMeshRenderer = null;
                    _cpFaceMeshRenderer = null;
                    _targetBlendShapeNames.Clear();
                    _shapeValues.Clear();
                    _selectedGridIndex = -1;
                    if (_preset)
                    {
                        EditorUtility.SetDirty(_preset);
                        AssetDatabase.SaveAssets();
                        AssetDatabase.Refresh();
                    }
                    _preset = null;
                    _prevPreset = null;
                    if (_copyAvatar)
                    {
                        DestroyImmediate(_copyAvatar.gameObject);
                        _copyAvatar = null;
                    }
                }
            }
        }

        /// <summary>
        /// FXLayerから最初に見つかったStateのWriteDefaultValueを返す
        /// </summary>
        /// <returns>WriteDefaultValue</returns>
        private bool LoadWriteDefault(VRCAvatarDescriptor descriptor)
        {
            bool retVal = false;

            if (!descriptor)
                return false;

            // コントローラーを取得
            AnimatorController fxLayer = descriptor.GetController(VRCAvatarDescriptor.AnimLayerType.FX, out int index);

            if (!fxLayer)
            {
                return false;
            }

            // 最初に見つかったStateのValueを返す
            foreach (var layer in fxLayer.layers)
            {
                foreach (var state in layer.stateMachine.states)
                {
                    return state.state.writeDefaultValues;
                }
            }

            return retVal;
        }

        void DrowPreset()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginDisabledGroup(!_targetAvatar);
            if (GUILayout.Button(_texts["4"], GUILayout.Width(100)))
            {
                CreatePreset();
            }

            GUILayout.Space(100);

            EditorGUI.BeginDisabledGroup(!_targetAvatar);
            _preset = EditorGUILayout.ObjectField(_texts["5"], _preset, typeof(FacialExpressionsSettingSystemPreset), false) as FacialExpressionsSettingSystemPreset;
            EditorGUI.EndDisabledGroup();

            if (_prevPreset != _preset && _preset)
            {
                if (_prevPreset)
                {
                    EditorUtility.SetDirty(_prevPreset);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }
                _selectedGridIndex = -1;
                EditorUtility.SetDirty(_preset);

                // 読み込み発生フラグを立てる
                _loadPresetFacialIndex = 0;
                // ウィンドウにフォーカスする
                Focus();
            }
            _prevPreset = _preset;

            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();
        }

        void CreatePreset()
        {
            if (!_descriptor)
            {
                EditorUtility.DisplayDialog("ERROR", _texts["6"], "OK");
                return;
            }

            VGCLib.CreateDirectory("FacialExpressionsSettingSystem/Presets");
            string path = EditorUtility.SaveFilePanel(_texts["7"], VGCLib.SavePath + "/FacialExpressionsSettingSystem/Presets", _targetAvatar.name, "asset");

            // 入力キャンセル
            if (path == "")
            {
                return;
            }

            var preset = CreateInstance<FacialExpressionsSettingSystemPreset>();
            preset.fileName = Path.GetFileName(path).Replace(".asset", "");

            EditorUtility.SetDirty(preset);

            string folderPath = Path.GetDirectoryName(path);

            if (!Directory.Exists(folderPath))
            {
                Directory.CreateDirectory(folderPath);
            }

            var assetPath = GetAssetsPath(path);

            AssetDatabase.CreateAsset(preset, assetPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            _preset = AssetDatabase.LoadAssetAtPath<FacialExpressionsSettingSystemPreset>(assetPath);
            EditorUtility.SetDirty(_preset);
        }

        private string GetAssetsPath(string fullPath)
        {
            int startIndex = fullPath.IndexOf("Assets/", StringComparison.Ordinal);
            if (startIndex == -1) startIndex = fullPath.IndexOf("Assets\\", StringComparison.Ordinal);
            if (startIndex == -1) return "";

            string assetPath = fullPath.Substring(startIndex);

            return assetPath;
        }

        void DrawView()
        {
            // プリセットが設定されている場合のみ描画
            if (_preset)
            {
                EditorGUILayout.BeginHorizontal();
                {
                    // 右側
                    EditorGUILayout.BeginVertical(GUILayout.Width(520));
                    _windowScrollPosition = GUILayout.BeginScrollView(_windowScrollPosition, EditorStyles.helpBox);
                    GUILayout.Label(_texts["8"]);
                    GUILayout.Space(2);
                    GUILayout.Label(_texts["9"]);
                    GUILayout.Label(_texts["10"] + _preset.dataCount + "/" + FacialExpressionsSettingSystemPreset.MAX_COUNT);

                    EditorGUI.BeginDisabledGroup(_preset.dataCount == FacialExpressionsSettingSystemPreset.MAX_COUNT);

                    if (GUILayout.Button(_texts["11"]))
                    {
                        int index = _preset.dataCount;
                        _preset.AddData(CreateAnimationClip(index));
                        if (_preset.dataCount == 1)
                        {
                            _selectedGridIndex = 0;
                        }

                        // 追加したテクスチャ反映
                        LoadBlendShapeValuesOnClip(index);
                        PreviewAvatarUpdate();
                        CaptureTextureFromCamera(_captureCamera, _renderTexture);
                        var temp = _textures[index];
                        RenderingTexture(ref temp, _renderTexture, TextureFormat.RGB24, _textureSize);
                        _textures[index] = temp;

                        // 元に戻す
                        LoadBlendShapeValuesOnClip(_selectedGridIndex);
                    }

                    // ここまで操作不可
                    EditorGUI.EndDisabledGroup();

                    GUILayout.Space(2);

                    if (0 < _preset.dataCount)
                    {

                        GUILayout.Label(_texts["12"], GUILayout.Width(150));

                        EditorGUILayout.BeginHorizontal();

                        bool isSwapLeft = _selectedGridIndex != 0;
                        bool isSwapRight = _preset.dataCount >= 2 && _selectedGridIndex != _preset.dataCount - 1;

                        // 左へ移動
                        if (isSwapLeft)
                        {
                            if (GUILayout.Button(_texts["13"]))
                            {
                                SaveBlendShapeValuesOnClip(_selectedGridIndex);
                                _preset.SwapLeft(_targetAvatar.name, _selectedGridIndex);
                                var temp = _textures[_selectedGridIndex];
                                _textures[_selectedGridIndex] = _textures[_selectedGridIndex - 1];
                                _textures[_selectedGridIndex - 1] = temp;
                                _selectedGridIndex--;
                                LoadBlendShapeValuesOnClip(_selectedGridIndex);
                            }
                        }

                        if (isSwapRight)
                        {
                            if (GUILayout.Button(_texts["14"]))
                            {
                                SaveBlendShapeValuesOnClip(_selectedGridIndex);
                                _preset.SwapRight(_targetAvatar.name, _selectedGridIndex);
                                var temp = _textures[_selectedGridIndex];
                                _textures[_selectedGridIndex] = _textures[_selectedGridIndex + 1];
                                _textures[_selectedGridIndex + 1] = temp;
                                _selectedGridIndex++;
                                LoadBlendShapeValuesOnClip(_selectedGridIndex);
                            }
                        }

                        EditorGUILayout.EndHorizontal();

                        if (!isSwapRight && !isSwapLeft)
                        {
                            // 右も左も移動できない
                            GUILayout.Space(19);
                        }

                        if (GUILayout.Button(_texts["15"]))
                        {
                            if (EditorUtility.DisplayDialog(string.Format(_texts["16"], _selectedGridIndex + 1), string.Format(_texts["17"], _selectedGridIndex + 1), _texts["18"], _texts["19"]))
                            {
                                _preset.DeleteData(_targetAvatar.name, _selectedGridIndex);
                                _textures.RemoveAt(_selectedGridIndex);
                                var texture = CreateTempTexture((int)_textureSize.x, (int)_textureSize.y, TextureFormat.RGB24, Color.white);
                                texture.Apply();
                                _textures.Add(texture);
                                if (_selectedGridIndex > _preset.dataCount - 1)
                                {
                                    _selectedGridIndex = _preset.dataCount - 1;
                                }
                                if (_preset.dataCount == 0)
                                {
                                    _selectedGridIndex = -1;
                                }
                                LoadBlendShapeValuesOnClip(_selectedGridIndex);
                            }
                        }
                    }
                    else
                    {
                        GUILayout.Space(22);
                        GUILayout.Space(39);
                    }

                    GUILayout.Space(4);
                    //ヘルプボックスを表示 
                    string help = _texts["20"] + "\n" +
                        _texts["21"] + "\n" +
                        _texts["22"] + "\n" +
                        _texts["23"] + "\n" +
                        _texts["24"];

                    GUILayout.Space(4);
                    GUILayout.Label(_texts["25"]);
                    GUILayout.Space(2);

                    EditorGUILayout.HelpBox(help, MessageType.Info);

                    DrowMainMenu();
                    DrawBottom();

                    GUILayout.Space(2);
                    EditorGUILayout.EndVertical();
                    GUILayout.EndScrollView();

                    // 右側の画面
                    EditorGUILayout.BeginVertical();
                    GUILayout.Label(_texts["26"]);

                    using (GUILayout.ScrollViewScope scroll = new GUILayout.ScrollViewScope(_dataScrollPosition, EditorStyles.helpBox))
                    {
                        _dataScrollPosition = scroll.scrollPosition;

                        // データリスト
                        RenderingMenu();
                    }
                    EditorGUILayout.EndVertical();

                }
                EditorGUILayout.EndHorizontal();

            }
        }

        void RenderingMenu()
        {
            EditorGUILayout.BeginHorizontal(GUI.skin.box);
            {
                int _columnMax = (int)Math.Ceiling((position.size.x - 830.0f) / (_textureSize.x + 20.0f));
                int loopCount = (int)Math.Ceiling((_preset.dataCount) / (float)_columnMax);

                _textureContenerScrollPos = EditorGUILayout.BeginScrollView(_textureContenerScrollPos, GUI.skin.box);
                EditorGUILayout.BeginVertical(GUI.skin.box);
                {
                    for (int i = 0; i < loopCount; i++)
                    {
                        EditorGUILayout.BeginHorizontal(GUI.skin.box);
                        for (int j = 0; j < _columnMax; j++)
                        {
                            int faceDataIndex = i * _columnMax + j;
                            EditorGUILayout.BeginVertical(GUI.skin.box);
                            {
                                GUI.backgroundColor = (_selectedGridIndex == faceDataIndex ? Color.cyan : Color.white);
                                GUILayout.Label(string.Format(_texts["27"], faceDataIndex + 1) + "    " + _preset.facialName[faceDataIndex], GUILayout.Width(_textureSize.x + 20), GUILayout.Height(20));
                                // 表情選択ボタン
                                if (GUILayout.Button("", GUILayout.Width(_textureSize.x + 20), GUILayout.Height(_textureSize.y + 20)))
                                {
                                    SaveBlendShapeValuesOnClip(_selectedGridIndex);
                                    // 選択されているボタン
                                    _selectedGridIndex = faceDataIndex;
                                    //Debug.Log("選択:" + _selectedGridIndex);
                                    LoadBlendShapeValuesOnClip(_selectedGridIndex);
                                }
                                GUI.backgroundColor = Color.white;

                                // 上からテクスチャ表示
                                var texture = _textures[faceDataIndex];
                                if (texture)
                                {
                                    EditorGUI.DrawPreviewTexture(new Rect(25 + (_textureSize.x + 32) * (j), 47 + (_textureSize.y + 60) * (i), _textureSize.x, _textureSize.y), texture);
                                }
                            }
                            EditorGUILayout.EndVertical();

                            if (faceDataIndex + 1 >= _preset.dataCount)
                                break;
                        }
                        EditorGUILayout.EndHorizontal();
                    }
                }
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndScrollView();
            }
            EditorGUILayout.EndHorizontal();
        }

        /// <summary>
        /// 特定の色で埋めたテクスチャを取得
        /// </summary>
        private static Texture2D CreateTempTexture(int width, int height, TextureFormat format, Color defaultColor = default)
        {
            var texture = new Texture2D(width, height, format, false);

            for (int y = 0; y < texture.height; y++)
                for (int x = 0; x < texture.width; x++)
                    texture.SetPixel(x, y, defaultColor);
            return texture;
        }

        private List<string> LoadBlendShapeNames()
        {
            List<string> retValList = new List<string>();
            if (!_cpDescriptor)
                return retValList;

            Mesh faceMesh = null;

            if (_cpFaceMeshRenderer)
            {
                faceMesh = _cpFaceMeshRenderer.sharedMesh;
            }

            if (_cpFaceMeshRenderer && faceMesh)
            {
                var relativePath = VGCLib.GetRelativePath(_cpDescriptor, _cpFaceMeshRenderer.gameObject);

                // 省くKey一覧
                var omitBlendShapeKeys = new List<string>();

                // リップシンクのKeyは省く
                // 無い場合は-none-になる
                foreach (var shapeName in _cpDescriptor.VisemeBlendShapes)
                {
                    if (shapeName != "-none-")
                        omitBlendShapeKeys.Add(shapeName);
                }

                // 瞬きのKeyは省く
                if (_descriptor.customEyeLookSettings.eyelidsSkinnedMesh == _cpFaceMeshRenderer)
                {
                    foreach (var shapeIndex in _descriptor.customEyeLookSettings.eyelidsBlendshapes)
                    {
                        if (shapeIndex != -1)
                        {
                            omitBlendShapeKeys.Add(faceMesh.GetBlendShapeName(shapeIndex));
                        }
                    }
                }

                // Keyを打つ
                for (int i = 0; i < faceMesh.blendShapeCount; i++)
                {
                    bool isOmit = false;
                    var name = faceMesh.GetBlendShapeName(i);
                    foreach (var key in omitBlendShapeKeys)
                    {
                        if (name == key)
                        {
                            isOmit = true;
                        }
                    }
                    if (!isOmit)
                    {
                        retValList.Add(name);
                    }
                }
            }
            return retValList;
        }

        AnimationClip CreateAnimationClip(int index)
        {
            if (!_cpDescriptor || !_cpFaceMeshRenderer)
                return null;

            var folderPath = "FacialExpressionsSettingSystem/" + _preset.fileName;
            string animationName = _targetAvatar.name + "_VGC_Faceial" + index + ".anim";

            // フォルダの作成
            VGCLib.CreateDirectory(folderPath);

            // 保存先のパスを作成
            var filePath = VGCLib.SavePath + "/" + folderPath + "/" + animationName;

            // Animationを新規作成して上書き保存
            var idleFaceClip = new AnimationClip();
            idleFaceClip = VGCLib.SaveAsset<AnimationClip>(idleFaceClip, filePath);

            var relativePath = VGCLib.GetRelativePath(_cpDescriptor, _cpFaceMeshRenderer.gameObject);

            foreach (var blendShapeName in _targetBlendShapeNames)
            {
                idleFaceClip.SetCurve(relativePath, typeof(SkinnedMeshRenderer), "blendShape." + blendShapeName, new AnimationCurve(new Keyframe(0f, 0f)));
            }
            if (_targetBlendShapeNames.Count == 0)
                Debug.LogError("Error, _targetBlendShapeNames iz Zero");

            AssetDatabase.SaveAssets();

            return idleFaceClip;
        }

        AnimationClip LoadAnimationClip(int index)
        {
            // アニメーションを選択して読み込む
            string path = EditorUtility.OpenFilePanel(_texts["28"], "Assets", "anim");

            // キャンセル
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            if (!_cpDescriptor || !_cpFaceMeshRenderer)
                return null;

            //Debug.Log($"{path}を選択しました");
            // 選択したアニメーションを読み込む
            var selectAnim = AssetDatabase.LoadAssetAtPath<AnimationClip>(AbsoluteToAssetsPath(path));

            // アニメーションの作成
            string animationName = _targetAvatar.name + "_VGC_Faceial" + index;
            // idleで初期化
            var faceClip = CreateAnimationClip(index);
            if (selectAnim)
            {
                var relativePath = VGCLib.GetRelativePath(_cpDescriptor, _cpFaceMeshRenderer.gameObject);
                // 通常のキーを出力 
                foreach (var binding in AnimationUtility.GetCurveBindings(selectAnim))
                {
                    if (binding.type != typeof(SkinnedMeshRenderer))
                    {
                        continue;
                    }
                    foreach (var blendShapeName in _targetBlendShapeNames)
                    {
                        if ("blendShape." + blendShapeName != binding.propertyName)
                        {
                            continue;
                        }
                        // keyの値を取得するためのカーブ
                        AnimationCurve curve = AnimationUtility.GetEditorCurve(selectAnim, binding);
                        if (curve.keys.Length == 0)
                        {
                            continue;
                        }
                        faceClip.SetCurve(relativePath, typeof(SkinnedMeshRenderer), "blendShape." + blendShapeName, new AnimationCurve(new Keyframe(0f, curve.keys[0].value)));
                    }
                }
            }

            return faceClip;
        }

        void PreviewAvatarUpdate()
        {
            if (_cpFaceMeshRenderer)
            {
                for (int i = 0; i < _shapeValues.Count; i++)
                {
                    int blendshapeIndex = _cpFaceMeshRenderer.sharedMesh.GetBlendShapeIndex(_targetBlendShapeNames[i]);
                    if (blendshapeIndex != -1)
                    {
                        _cpFaceMeshRenderer.SetBlendShapeWeight(blendshapeIndex, _shapeValues[i]);
                    }
                }
            }
        }

        /// <summary>
        /// 絶対パスから Assets/ パスに変換する
        /// </summary>
        public static string AbsoluteToAssetsPath(string absolutePath)
        {
            return absolutePath.Replace("\\", "/").Replace(Application.dataPath, "Assets");
        }

        void DrawBottom()
        {
            if (_descriptor)
            {
                GUILayout.Space(10);
                _isToggleMenu = EditorGUILayout.Toggle(_texts["29"], _isToggleMenu);
                // トグル
                EditorGUILayout.HelpBox(_texts["30"], MessageType.Info);

                GUILayout.Space(10);
                _writeDefault = EditorGUILayout.Toggle(_texts["31"], _writeDefault);
                //ヘルプボックスを表示 
                EditorGUILayout.HelpBox(_texts["32"], MessageType.Info);
                GUILayout.Space(10);

                GUILayout.Space(10);
                _isFixedFace = EditorGUILayout.Toggle(_texts["45"], _isFixedFace);
                //ヘルプボックスを表示 
                EditorGUILayout.HelpBox(_texts["46"], MessageType.Info);
                GUILayout.Space(10);


                GUILayout.Label(_texts["33"], GUILayout.ExpandWidth(false));

                EditorGUI.BeginDisabledGroup(!_targetAvatar || !_preset || _preset.dataCount == 0);

                if (GUILayout.Button(_texts["34"]))
                {
                    Setup();
                }
                EditorGUI.EndDisabledGroup();

                // targetAvaterがnullなら囲んだ領域を操作不可にする
                EditorGUI.BeginDisabledGroup(!_targetAvatar);

                GUILayout.Space(20);
                GUILayout.Label(_texts["35"]);
                // ボタン
                if (GUILayout.Button(_texts["36"]))
                {
                    DeleteFacialExpressionsSettingSystem(true);
                }

                GUILayout.Space(40);

                // ここまで操作不可
                EditorGUI.EndDisabledGroup();
            }
            else if (_targetAvatar)
            {
                GUILayout.Space(10);
                GUILayout.Label(_texts["6"]);
            }
        }

        void Setup()
        {
            if (!_descriptor)
            {
                EditorUtility.DisplayDialog("ERROR", _texts["6"], "OK");
                return;
            }

            // 現在の表情を保存
            SaveBlendShapeValuesOnClip(_selectedGridIndex);

            // システム削除
            DeleteFacialExpressionsSettingSystem(false);

            if(_isToggleMenu)
            {
                // アイコン生成フラグを立てる
                _createIconFacialIndex = 0;
                return;
            }

            SetupMain();
        }

        void SetupMain()
        {
            // リソース用フォルダパス
            var folderPath = _targetAvatar.name + "/FacialExpressionsSettingSystem";
            // フォルダの作成
            VGCLib.CreateDirectory(folderPath);

            // コントローラーの作成
            var controller = VGCLib.CreateOrResetAnimatorController(_descriptor, _descriptor.name + _paramName);

            // アニメーション作成
            var emptyClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(_emptyAnimationPath);
            if (_isToggleMenu)
            {
                List<AnimationClip> clips = new List<AnimationClip>(_preset.dataCount);
                for (int i = 0; i < _preset.dataCount; i++)
                {
                    string animationName = string.Format("VGC_Faceial{0}.anim", i + 1);
                    // 保存先のパスを作成
                    var filePath = VGCLib.SavePath + "/" + folderPath + "/" + animationName;
                    AssetDatabase.DeleteAsset(filePath);

                    if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(_preset.clips[i]), filePath))
                    {
                        EditorUtility.DisplayDialog("FAILED", _texts["37"], "OK");
                        return;
                    }
                    clips.Add(AssetDatabase.LoadAssetAtPath<AnimationClip>(filePath));
                }

                // Add parameters
                controller.AddParameter(_paramName, AnimatorControllerParameterType.Int);
                controller.AddLayer(_paramName);
                var rootStateMachine = controller.layers[0].stateMachine;
                var emptyState = rootStateMachine.AddState(emptyClip.name);
                emptyState.writeDefaultValues = _writeDefault;
                emptyState.motion = emptyClip;

                if (_isFixedFace)
                {
                    var atc = emptyState.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                    atc.trackingEyes = VRC.SDKBase.VRC_AnimatorTrackingControl.TrackingType.Tracking;
                    atc.trackingMouth = VRC.SDKBase.VRC_AnimatorTrackingControl.TrackingType.Tracking;
                }

                for (int i = 0; i < clips.Count; i++)
                {
                    var clip = clips[i];
                    var state = rootStateMachine.AddState(clip.name);
                    state.writeDefaultValues = _writeDefault;
                    state.motion = clip;

                    if (_isFixedFace)
                    {
                        var atc = state.AddStateMachineBehaviour<VRCAnimatorTrackingControl>();
                        atc.trackingEyes = VRC.SDKBase.VRC_AnimatorTrackingControl.TrackingType.Animation;
                        atc.trackingMouth = VRC.SDKBase.VRC_AnimatorTrackingControl.TrackingType.Animation;
                    }

                    var transitionOn = emptyState.AddTransition(state);
                    transitionOn.AddCondition(AnimatorConditionMode.Equals, i + 1, _paramName);
                    transitionOn.exitTime = 0;
                    transitionOn.hasFixedDuration = false;
                    transitionOn.duration = 0;
                    transitionOn.offset = 0;
                    transitionOn.hasExitTime = false;

                    var transitionOff = state.AddTransition(emptyState);
                    transitionOff.AddCondition(AnimatorConditionMode.NotEqual, i + 1, _paramName);
                    transitionOff.exitTime = 0;
                    transitionOff.hasFixedDuration = false;
                    transitionOff.duration = 0;
                    transitionOff.offset = 0;
                    transitionOff.hasExitTime = false;
                }
            }
            else
            {
                string animationName = "VGC_FaceialRadial.anim";
                // 保存先のパスを作成
                var filePath = VGCLib.SavePath + "/" + folderPath + "/" + animationName;
                var clip = new AnimationClip();
                AssetDatabase.CreateAsset(clip, filePath);
                clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(filePath);
                var relativePath = VGCLib.GetRelativePath(_cpDescriptor, _cpFaceMeshRenderer.gameObject);
                // キーを打つ
                // ブレンドシェイプを1つずつロード
                for (int i = 0; i < _targetBlendShapeNames.Count; i++)
                {
                    var keys = new Keyframe[_preset.dataCount];
                    for (int j = 0; j < _preset.dataCount; j++)
                    {
                        var bindings = AnimationUtility.GetCurveBindings(_preset.clips[j]);

                        foreach (var binding in bindings)
                        {
                            if (_targetBlendShapeNames[i] != binding.propertyName.Replace("blendShape.", ""))
                            {
                                continue;
                            }

                            // 取得できたら抜けて次の表情へ
                            AnimationCurve targetCurve = AnimationUtility.GetEditorCurve(_preset.clips[j], binding);
                            if (targetCurve.keys.Length == 0)
                            {
                                break;
                            }
                            // 0はEmptyAnimationとするので次のフレームからキー設定
                            keys[j] = new Keyframe((j + 1) / 60.0f, targetCurve.keys[0].value, Mathf.Infinity, Mathf.Infinity);
                            break;
                        }
                    }
                    clip.SetCurve(relativePath, typeof(SkinnedMeshRenderer), "blendShape." + _targetBlendShapeNames[i], new AnimationCurve(keys));
                }

                // Add parameters
                controller.AddParameter(_paramName, AnimatorControllerParameterType.Float);
                controller.AddLayer(_paramName);

                var rootStateMachine = controller.layers[0].stateMachine;
                var emptyState = rootStateMachine.AddState(emptyClip.name);
                var state = rootStateMachine.AddState(clip.name);

                emptyState.writeDefaultValues = _writeDefault;
                emptyState.motion = emptyClip;

                state.writeDefaultValues = _writeDefault;
                state.timeParameterActive = true;
                state.timeParameter = _paramName;
                state.motion = clip;

                var transitionOn = emptyState.AddTransition(state);
                transitionOn.AddCondition(AnimatorConditionMode.Greater, 0, _paramName);
                transitionOn.exitTime = 0;
                transitionOn.hasFixedDuration = false;
                transitionOn.duration = 0;
                transitionOn.offset = 0;
                transitionOn.hasExitTime = false;

                var transitionOff = state.AddTransition(emptyState);
                transitionOff.AddCondition(AnimatorConditionMode.Less, 0.01f, _paramName);
                transitionOff.exitTime = 0;
                transitionOff.hasFixedDuration = false;
                transitionOff.duration = 0;
                transitionOff.offset = 0;
                transitionOff.hasExitTime = false;
            }

            // 保存
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // FXLayerに追加
            AnimatorController fxLayer = _descriptor.GetController(VRCAvatarDescriptor.AnimLayerType.FX, out int index);

            if (fxLayer)
            {
                // アバターに設定されているfxLayerにsourceのレイヤーとパラメータを追加
                VGCUtility.MargeAnimatorController(controller, fxLayer);

                var leftHandLayer = FindAnimatorControllerLayer(fxLayer, "Left Hand");
                if(leftHandLayer != null)
                {
                    var tempTransition = leftHandLayer.stateMachine.anyStateTransitions;
                    for(int i = 0; i<tempTransition.Length; i++)
                    {
                        var transition = tempTransition[i];
                        transition.AddCondition(AnimatorConditionMode.Equals, 0, _paramName);
                    }
                    leftHandLayer.stateMachine.anyStateTransitions = tempTransition;
                }

                var rightHandLayer = FindAnimatorControllerLayer(fxLayer, "Right Hand");
                if (rightHandLayer != null)
                {
                    var tempTransition = rightHandLayer.stateMachine.anyStateTransitions;
                    for (int i = 0; i < tempTransition.Length; i++)
                    {
                        var transition = tempTransition[i];
                        transition.AddCondition(AnimatorConditionMode.Equals, 0, _paramName);
                    }
                    rightHandLayer.stateMachine.anyStateTransitions = tempTransition;
                }


            }
            else
            {
                // FxLayerが設定されていないので新規作成して追加
                string controllerPath = AssetDatabase.GetAssetPath(controller);
                VGCLib.CopyAndAttachAnimationLayer(_descriptor, VRCAvatarDescriptor.AnimLayerType.FX, controllerPath);
            }

            // パラメータ作成
            var param = VGCLib.CreateVGCParameters(_descriptor, _paramName);
            if (_isToggleMenu)
            {
                param.parameters = new VRCExpressionParameters.Parameter[1];
                var setParam = new VRCExpressionParameters.Parameter();
                setParam.saved = true;
                setParam.name = _paramName;
                setParam.valueType = VRCExpressionParameters.ValueType.Int;
                setParam.defaultValue = 0;
                param.parameters[0] = setParam;
            }
            else
            {
                param.parameters = new VRCExpressionParameters.Parameter[1];
                var setParam = new VRCExpressionParameters.Parameter();
                setParam.saved = true;
                setParam.name = _paramName;
                setParam.valueType = VRCExpressionParameters.ValueType.Float;
                setParam.defaultValue = 0;
                param.parameters[0] = setParam;
            }
            EditorUtility.SetDirty(param);

            // メニュー作成
            var menu = VGCLib.CreateVGCMenu(_descriptor, _paramName);
            menu.controls.Clear();
            if (_isToggleMenu)
            {
                // スコープ内で沢山使用するため格納場所変数の定義
                VRCExpressionsMenu.Control controll;

                int subMenuCount = (int)Math.Ceiling(_preset.dataCount / 7.0f);
                List<VRCExpressionsMenu> subMenuList = new List<VRCExpressionsMenu>(subMenuCount);

                for (int i = 0; i < subMenuCount; i++)
                {
                    var subSubMenu = VGCLib.CreateVGCMenu(_descriptor, _paramName + string.Format("SubSub{0}", (i + 1)));
                    subSubMenu.controls.Clear();
                    for (int j = 0; j < 8; j++)
                    {
                        int faceIndex = (i * 7) + j;
                        if (faceIndex > _preset.dataCount)
                            break;

                        controll = new VRCExpressionsMenu.Control();
                        if (j == 0)
                        {
                            controll.type = VRCExpressionsMenu.Control.ControlType.Button;
                            controll.parameter = new VRCExpressionsMenu.Control.Parameter();
                            controll.parameter.name = _paramName;
                            controll.value = 0;
                            controll.name = "Unlock";
                        }
                        else
                        {

                            controll.type = VRCExpressionsMenu.Control.ControlType.Toggle;
                            controll.parameter = new VRCExpressionsMenu.Control.Parameter();
                            controll.parameter.name = _paramName;
                            controll.value = faceIndex;
                            controll.name = _preset.facialName[faceIndex - 1];
                            // リソース用フォルダパス
                            var iconFolderPath = _targetAvatar.name + "/FacialExpressionsSettingSystem/Icon";
                            var path = VGCLib.SavePath + "/" + iconFolderPath + "/FaceIcon" + faceIndex.ToString("00") + ".png";
                            controll.icon = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                        }
                        subSubMenu.controls.Add(controll);
                    }
                    EditorUtility.SetDirty(subSubMenu);
                    subMenuList.Add(subSubMenu);
                }

                VRCExpressionsMenu subMenu = null;

                // サブメニューが一つのみ
                if (subMenuCount == 1)
                {
                    subMenu = subMenuList[0];
                }
                // 階層構造化
                else
                {
                    subMenu = VGCLib.CreateVGCMenu(_descriptor, _paramName + "Sub");
                    subMenu.controls.Clear();

                    for (int i = 0; i < subMenuList.Count; i++)
                    {
                        controll = new VRCExpressionsMenu.Control();
                        controll.type = VRCExpressionsMenu.Control.ControlType.SubMenu;
                        controll.parameter = new VRCExpressionsMenu.Control.Parameter();
                        controll.subMenu = subMenuList[i];
                        controll.name = "Page" + (i + 1).ToString();
                        subMenu.controls.Add(controll);
                    }
                    EditorUtility.SetDirty(subMenu);
                }
                controll = new VRCExpressionsMenu.Control();
                controll.type = VRCExpressionsMenu.Control.ControlType.SubMenu;
                controll.parameter = new VRCExpressionsMenu.Control.Parameter();
                controll.subMenu = subMenu;
                controll.name = _paramName;
                menu.controls.Add(controll);
                EditorUtility.SetDirty(menu);
            }
            else
            {
                var controll = new VRCExpressionsMenu.Control();
                controll.type = VRCExpressionsMenu.Control.ControlType.RadialPuppet;
                controll.subParameters = new VRCExpressionsMenu.Control.Parameter[1];
                controll.subParameters[0] = new VRCExpressionsMenu.Control.Parameter();
                controll.subParameters[0].name = _paramName;
                controll.name = _paramName;

                menu.controls.Add(controll);
                EditorUtility.SetDirty(menu);
            }
            AssetDatabase.SaveAssets();

            // パラメータの追加
            string paramPath = AssetDatabase.GetAssetPath(param);
            VGCLib.SetupParam(_descriptor, paramPath);
            // メニューの追加
            string menuPath = AssetDatabase.GetAssetPath(menu);
            VGCLib.SetupMenu(_descriptor, menuPath);

            EditorUtility.DisplayDialog("SUCCESS", _texts["38"], "OK");
        }

        AnimatorControllerLayer FindAnimatorControllerLayer(AnimatorController controller, string layerName)
        {
            for (int i = 0; i< controller.layers.Length; i++)
            {
                if (controller.layers[i].name == layerName)
                {
                    return controller.layers[i];
                }
            }

            // 見つからなかった
            return null;
        }

        void DeleteFacialExpressionsSettingSystem(bool showCompleateMessage)
        {
            if (!_descriptor)
            {
                EditorUtility.DisplayDialog("ERROR", _texts["6"], "OK");
                return;
            }

            VGCLib.DeleteExpressionParameters(ref _descriptor, _paramName);
            VGCLib.DeleteExpressionsMenu(ref _descriptor, _paramName);

            // FXLayerから削除
            AnimatorController fxLayer = _descriptor.GetController(VRCAvatarDescriptor.AnimLayerType.FX, out _);

            if (fxLayer)
            {
                var leftHandLayer = FindAnimatorControllerLayer(fxLayer, "Left Hand");
                if (leftHandLayer != null)
                {
                    var tempTransition = leftHandLayer.stateMachine.anyStateTransitions;

                    AnimatorCondition condition = new AnimatorCondition();
                    condition.parameter = _paramName;
                    condition.mode = AnimatorConditionMode.Equals;
                    condition.threshold = 0;
                    for (int i = 0; i < tempTransition.Length; i++)
                    {
                        var transition = tempTransition[i];
                        transition.RemoveCondition(condition);
                    }

                    leftHandLayer.stateMachine.anyStateTransitions = tempTransition;
                }

                var rightHandLayer = FindAnimatorControllerLayer(fxLayer, "Right Hand");
                if (rightHandLayer != null)
                {
                    var tempTransition = rightHandLayer.stateMachine.anyStateTransitions;

                    AnimatorCondition condition = new AnimatorCondition();
                    condition.parameter = _paramName;
                    condition.mode = AnimatorConditionMode.Equals;
                    condition.threshold = 0;
                    for (int i = 0; i < tempTransition.Length; i++)
                    {
                        var transition = tempTransition[i];
                        transition.RemoveCondition(condition);
                    }
                    rightHandLayer.stateMachine.anyStateTransitions = tempTransition;
                }

                VGCLib.DeleteAnimationLayer(ref fxLayer, _paramName);
                VGCLib.DeleteAnimationParameter(ref fxLayer, _paramName);
            }

            if (showCompleateMessage)
            {
                EditorUtility.DisplayDialog("SUCCESS", _texts["39"], "OK");
            }

            Repaint();
        }


        void LoadBlendShapeValuesOnClip(int index)
        {
            if (!_preset || index == -1)
                return;

            _shapeValues.Clear();

            var selectClip = _preset.clips[index];
            var relativePath = VGCLib.GetRelativePath(_cpDescriptor, _cpFaceMeshRenderer.gameObject);
            var bindings = AnimationUtility.GetCurveBindings(selectClip);
            for (int i = 0; i < _targetBlendShapeNames.Count; i++)
            {
                foreach (var binding in bindings)
                {
                    if (_targetBlendShapeNames[i] != binding.propertyName.Replace("blendShape.", ""))
                    {
                        continue;
                    }

                    // keyの値を取得するためのカーブ
                    AnimationCurve curve = AnimationUtility.GetEditorCurve(selectClip, binding);
                    if (curve.keys.Length == 0)
                    {
                        _shapeValues.Add(0.0f);
                    }
                    else
                    {
                        _shapeValues.Add(curve.keys[0].value);
                    }
                    break;
                }
            }
        }

        void SaveBlendShapeValuesOnClip(int index)
        {
            if (!_preset || index == -1)
                return;

            var selectClip = _preset.clips[index];
            var relativePath = VGCLib.GetRelativePath(_cpDescriptor, _cpFaceMeshRenderer.gameObject);

            if (selectClip)
            {
                for (int i = 0; i < _targetBlendShapeNames.Count; i++)
                {
                    selectClip.SetCurve(relativePath, typeof(SkinnedMeshRenderer), "blendShape." + _targetBlendShapeNames[i], new AnimationCurve(new Keyframe(0f, _shapeValues[i])));
                }
            }
        }

        void DrowMainMenu()
        {
            if (GUILayout.Button(_texts["40"]))
            {
                ResetCamera();
            }

            PreviewAvatarUpdate();
            CameraControll();
            CaptureTextureFromCamera(_captureCamera, _renderTexture);

            // 選択中のテクスチャに反映
            if (_selectedGridIndex != -1)
            {
                var temp = _textures[_selectedGridIndex];
                RenderingTexture(ref temp, _renderTexture, TextureFormat.RGB24, _textureSize);
                _textures[_selectedGridIndex] = temp;
            }

            Rect rect = new Rect(_previewUpLeft.x, _previewUpLeft.y, _renderTexture.width, _renderTexture.height);

            // プレビュー表示
            GUILayout.Space(530);
            EditorGUI.DrawPreviewTexture(rect, _renderTexture);

            if (_selectedGridIndex != -1)
            {
                if (GUILayout.Button(_texts["41"]))
                {
                    var loadAnim = LoadAnimationClip(_selectedGridIndex);
                    if (loadAnim)
                    {
                        _preset.clips[_selectedGridIndex] = loadAnim;
                        LoadBlendShapeValuesOnClip(_selectedGridIndex);
                    }
                }
                EditorGUILayout.HelpBox(_texts["42"], MessageType.Info);
                GUILayout.Space(10);
                //
                _preset.facialName[_selectedGridIndex] = EditorGUILayout.TextField(_texts["43"], _preset.facialName[_selectedGridIndex]);
                EditorGUILayout.HelpBox(_texts["44"], MessageType.Info);
                GUILayout.Space(10);
            }

            // ブレンドシェイプ表示
            if (_targetBlendShapeNames.Count != _shapeValues.Count || _targetBlendShapeNames.Count == 0)
                return;

            using (GUILayout.ScrollViewScope scrollInfo = new GUILayout.ScrollViewScope(_infoScrollPosition, EditorStyles.helpBox, GUILayout.MinHeight(300)))
            {
                _infoScrollPosition = scrollInfo.scrollPosition;

                for (int i = 0; i < _shapeValues.Count; i++)
                {
                    _shapeValues[i] = EditorGUILayout.Slider(_targetBlendShapeNames[i], _shapeValues[i], 0.0f, 100.0f);
                }
            }
        }

        /// <summary>
        /// プレビューシーンを開く
        /// </summary>
        private void OpenPreviewScene()
        {
            // 既に開かれている
            if (_previewScene.IsValid())
                return;

            // シーン作成
            _previewScene = EditorSceneManager.NewPreviewScene();

            // カメラ追加
            var cameraObject = new GameObject();
            var iconCameraObject = new GameObject();
            _captureCamera = cameraObject.AddComponent<Camera>();
            _iconCaptureCamera = iconCameraObject.AddComponent<Camera>();
            
            // gameSceneに映さない
            _captureCamera.enabled = false;
            _captureCamera.scene = _previewScene;
            _captureCamera.cameraType = CameraType.Preview;
            _iconCaptureCamera.enabled = false;
            _iconCaptureCamera.scene = _previewScene;
            _iconCaptureCamera.cameraType = CameraType.Preview;

            // 背景フェード
            _iconCaptureCamera.clearFlags = CameraClearFlags.SolidColor;
            _iconCaptureCamera.backgroundColor = new Color(1.0f, 1.0f, 1.0f, 0.0f);

            // プレビューシーンに移動
            EditorSceneManager.MoveGameObjectToScene(_copyAvatar, _previewScene);
            EditorSceneManager.MoveGameObjectToScene(cameraObject, _previewScene);
            EditorSceneManager.MoveGameObjectToScene(iconCameraObject, _previewScene);

            // ライト追加
            var lightObject = new GameObject("Directional Light");
            lightObject.transform.SetPositionAndRotation(
                Vector3.zero,
                Quaternion.Euler(60f, 45f, 0f)
            );
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.shadows = LightShadows.Soft;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            EditorSceneManager.MoveGameObjectToScene(lightObject, _previewScene);
        }

        /// <summary>
        /// プレビューシーンを閉じる
        /// </summary>
        private void ClosePreviewScene()
        {
            if (_previewScene.IsValid())
            {
                EditorSceneManager.ClosePreviewScene(_previewScene);
            }
        }

        /// <summary>
        /// カメラの映像をテクスチャに描画する。
        /// </summary>
        private void CaptureTextureFromCamera(Camera camera, RenderTexture renderTexture)
        {
            Repaint();
            var prevCameraTargetTexture = camera.targetTexture;
            var prevCameraNearClipPlane = camera.nearClipPlane;
            var prevCameraAspect = camera.aspect;
            try
            {
                camera.targetTexture = renderTexture;
                camera.nearClipPlane = 0.01f;
                camera.aspect = (float)renderTexture.width / renderTexture.height;
                // renderTextureにカメラの映像を描画
                camera.Render();
            }
            finally
            {
                // 元に戻す
                camera.targetTexture = prevCameraTargetTexture;
                camera.nearClipPlane = prevCameraNearClipPlane;
                camera.aspect = prevCameraAspect;
            }
        }

        /// <summary>
        /// 描画情報を対象のテクスチャに焼き付け
        /// </summary>
        private void RenderingTexture(ref Texture2D targetTexture, RenderTexture renderTexture, TextureFormat format, Vector2 textureSize)
        {
            // テクスチャに描画
            RenderTexture.active = renderTexture;
            var texture = new Texture2D(renderTexture.width, renderTexture.height, format, false);
            texture.ReadPixels(new Rect(0, 0, renderTexture.width, renderTexture.height), 0, 0);
            texture.Apply();

            if (textureSize == new Vector2(renderTexture.width, renderTexture.height))
            {
                targetTexture = texture;
            }
            else
            {
                targetTexture = VGCLib.GetResized(texture, (int)textureSize.x, (int)textureSize.y);
            }
            RenderTexture.active = null;
        }

        /// <summary>
        /// カメラの位置をリセットする
        /// </summary>
        /// <param name="index"></param>
        /// <param name="position"></param>
        /// <param name="eulerAngles"></param>
        private void ResetCamera()
        {
            if (_captureCamera)
            {
                _captureCamera.transform.position = _startCameraPosition;
                _captureCamera.transform.eulerAngles = _startCameraEulerAngles;
            }
            if (_iconCaptureCamera)
            {
                _iconCaptureCamera.transform.position = _startCameraPosition;
                _iconCaptureCamera.transform.eulerAngles = _startCameraEulerAngles;
            }
        }

        /// <summary>
        /// カメラの移動制御
        /// </summary>
        void CameraControll()
        {
            Event m_Event = Event.current;

            var pos = m_Event.mousePosition;
            Rect rect = new Rect(_previewUpLeft.x, _previewUpLeft.y, _renderTexture.width, _renderTexture.height);

            // ドラッグ
            if (m_Event.type == EventType.MouseDrag)
            {
                if (rect.Contains(pos))
                {
                    // 右クリックドラッグ
                    if (m_Event.button == 1)
                    {
                        // マウス移動で回転
                        _captureCamera.transform.eulerAngles = _captureCamera.transform.eulerAngles + new Vector3(m_Event.delta.y, m_Event.delta.x, 0.0f) * 0.1f;
                    }
                    // ホイール長押しドラッグ
                    else if (m_Event.button == 2)
                    {
                        _captureCamera.transform.position += _captureCamera.transform.rotation * new Vector3(m_Event.delta.x * 0.01f, m_Event.delta.y * 0.01f, 0);
                    }
                }
            }

            // ホイール
            if (m_Event.type == EventType.ScrollWheel)
            {
                if (rect.Contains(pos))
                {
                    _captureCamera.transform.position -= _captureCamera.transform.forward * m_Event.delta.y * 0.01f;
                }
            }

            // カーソルの見た目変更
            if (m_Event.button == 1)
            {
                EditorGUIUtility.AddCursorRect(rect, MouseCursor.FPS);
            }
            else if (m_Event.button == 2)
            {
                EditorGUIUtility.AddCursorRect(rect, MouseCursor.Pan);
            }
        }

        /// <summary>
        /// 表情プレビューを設定する。アバター設定時に一度しか呼ばれない想定
        /// </summary>
        void Generate()
        {
            _copyAvatar = Instantiate(_targetAvatar, Vector3.zero, Quaternion.identity);
            _cpDescriptor = _copyAvatar.GetComponent<VRCAvatarDescriptor>();
            if (!_cpDescriptor)
            {
                DestroyImmediate(_copyAvatar.gameObject);
                _copyAvatar = null;
                return;
            }

            // Animatorの取得
            Animator animator = _copyAvatar.GetComponent<Animator>();
            if (!animator)
            {
                DestroyImmediate(_copyAvatar.gameObject);
                _copyAvatar = null;
                return;
            }

            var headBone = animator.GetBoneTransform(HumanBodyBones.Head);

            if (!headBone)
            {
                DestroyImmediate(_copyAvatar.gameObject);
                _copyAvatar = null;
                return;
            }

            // targetAvatarのものが設定されている
            if (_faceMeshRenderer)
            {
                var relativePath = VGCLib.GetRelativePath(_descriptor, _faceMeshRenderer.gameObject);
                var rendererObj = _cpDescriptor.transform.Find(relativePath);
                if (rendererObj)
                {
                    _cpFaceMeshRenderer = rendererObj.GetComponent<SkinnedMeshRenderer>();
                }
                else
                {
                    _cpFaceMeshRenderer = null;
                }
            }

            _targetBlendShapeNames = LoadBlendShapeNames();
            OpenPreviewScene();

            _startCameraEulerAngles = new Vector3(0, 180, 0);
            _startCameraPosition = headBone.transform.position + new Vector3(0, 0.07f, 0.3f);

            ResetCamera();
        }

        void OnEndCaptureIcons()
        {
            CreateIcons();
            SetupMain();
        }

        private void CreateIcons()
        {
            if (_iconTextures.Count == 0)
                return;

            // リソース用フォルダパス
            var folderPath = _targetAvatar.name + "/FacialExpressionsSettingSystem/Icon";
            // フォルダの作成
            VGCLib.CreateDirectory(folderPath);

            var settings = new UnityEditor.TextureImporterSettings();
            // アイコン画像の作成
            for (int i = 0; i < _preset.dataCount; i++)
            {
                var path = VGCLib.SavePath + "/" + folderPath + "/FaceIcon" + (i + 1).ToString("00") + ".png";

                try
                {
                    File.WriteAllBytes(path, _iconTextures[i].EncodeToPNG());
                }
                catch
                {
                    continue;
                }

                AssetDatabase.Refresh();

                var importer = UnityEditor.AssetImporter.GetAtPath(path) as UnityEditor.TextureImporter;

                // Settings をロード
                importer.ReadTextureSettings(settings);

                // mipMap
                settings.streamingMipmaps = true;

                // Settings を適応
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
            }
        }

    }
}
