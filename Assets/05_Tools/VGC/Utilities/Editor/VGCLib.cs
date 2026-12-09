using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

// ver 5.0.0
// Copyright (c) 2021 TKSP

// 名前空間の定義
namespace VGC.Utilities.Editor
{
    public static class VGCLib
    {
        // 新規作成アセットのフォルダパス
        public static readonly string SavePath = "Assets/05_Tools/VGC/CreateAssets";

        /// <summary>
        /// 保存先フォルダ内にフォルダ階層を作成する
        /// </summary>
        /// <param name="directoryPath">フォルダパス</param>
        public static void CreateDirectory(string directoryPath)
        {
            var dirPath = $"{SavePath}/{directoryPath}";
            if (!Directory.Exists(dirPath ))
            {
                Directory.CreateDirectory(dirPath);
                AssetDatabase.Refresh();
            }
        }

        /// <summary>
        /// AnimatorControllerを新規作成か初期化
        /// </summary>
        /// <param name="avatarDescriptor">アバター</param>
        /// <param name="fileName">ファイル名(.controller無し)</param>
        /// <returns>AnimatorController</returns>
        public static AnimatorController CreateOrResetAnimatorController(VRCAvatarDescriptor avatarDescriptor, string fileName)
        {
            if (!avatarDescriptor)
                return null;
            
            CreateDirectory(avatarDescriptor.gameObject.name);
            
            var filePath = $"{SavePath}/{avatarDescriptor.gameObject.name}/{fileName}.controller";
            // コントローラーを新規作成して上書き保存
            var controller = new AnimatorController();
            controller = SaveAsset<AnimatorController>(controller, filePath);
            return controller;
        }

        /// <summary>
        /// AnimationClipを新規作成か初期化
        /// </summary>
        /// <param name="avatarDescriptor">アバター</param>
        /// <param name="fileName">ファイル名(.anim無し)</param>
        /// <returns>AnimationClip</returns>
        public static AnimationClip CreateOrResetAnimationClip(VRCAvatarDescriptor avatarDescriptor, string fileName)
        {
            if (!avatarDescriptor || string.IsNullOrEmpty(fileName))
                return null;
            
            return CreateEmptyClip($"{SavePath}/{avatarDescriptor.gameObject.name}/{fileName}.anim");
        }

        /// <summary>
        /// EmptyなAnimationClipを作成する。
        /// 既に存在するパスを指定した場合は上書きされる。
        /// </summary>
        /// <param name="saveFileAssetPath">拡張子含めた保存先パス</param>
        /// <returns>空のAnimationClip</returns>
        public static AnimationClip CreateEmptyClip(string saveFileAssetPath)
        {
            var dirPath = Path.GetDirectoryName(saveFileAssetPath);
            if (string.IsNullOrEmpty(dirPath))
            {
                throw new Exception("[VGCLib.CreateEmptyClip] The correct path was not specified.");
            }
            
            if (!Directory.Exists(dirPath))
            {
                Directory.CreateDirectory(dirPath);
                AssetDatabase.Refresh();
            }
            var clip = new AnimationClip();
            AssetDatabase.CreateAsset(clip, saveFileAssetPath);
            return clip;
        }

        /// <summary>
        /// pathのコントローラーをコピーして対象アバターの指定type先にアタッチする
        /// </summary>
        /// <param name="avatarDescriptor">対象のアバターを指定</param>
        /// <param name="type">レイヤータイプ</param>
        /// <param name="path">ソースコントローラーのパス</param>
        /// <param name="fileName">保存ファイル名を指定(しない場合はデフォルト)</param>
        public static void CopyAndAttachAnimationLayer(VRCAvatarDescriptor avatarDescriptor, VRCAvatarDescriptor.AnimLayerType type, string path, string fileName = "")
        {
            if (!avatarDescriptor)
                return;

            // フォルダの作成
            CreateDirectory(avatarDescriptor.gameObject.name);

            // カスタムレイヤーの有効化
            avatarDescriptor.customizeAnimationLayers = true;

            // コントローラーの場所を取得
            avatarDescriptor.GetController(type, out int index);

            // ファイル名の指定が無い場合ファイル名を作成
            if (string.IsNullOrEmpty(fileName))
            {
                string layerName = Enum.GetName(typeof(VRCAvatarDescriptor.AnimLayerType), type);
                fileName = avatarDescriptor.gameObject.name + layerName + "Controller.controller";
            }

            // 保存先のパスを作成
            var filePath = $"{SavePath}/{avatarDescriptor.gameObject.name}/{fileName}";

            // 既に存在するのであればそれを使用する
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(filePath);

            if (!controller)
            {
                // 元ファイルのコピーを作成し、保存
                AssetDatabase.CopyAsset(path, filePath);
                controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(filePath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
            // アバターにアタッチ
            var customLayer = avatarDescriptor.baseAnimationLayers[index];
            customLayer.isDefault = false;
            customLayer.animatorController = controller;
            avatarDescriptor.baseAnimationLayers[index] = customLayer;
        }

        /// <summary>
        /// パスに指定したVRCExpressionParametersの追加を行う
        /// </summary>
        /// <param name="avatarDescriptor">アバターのVRCAvatarDescriptorを指定</param>
        /// <param name="path">リソースのパス</param>
        public static void SetupParam(VRCAvatarDescriptor avatarDescriptor, string path)
        {
            var sourceParam = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(path);

            // Expressionsのカスタマイズを有効化
            avatarDescriptor.customExpressions = true;

            // パラメータが無ければ空のパラメータを作成してアタッチ
            if (!avatarDescriptor.expressionParameters)
            {
                avatarDescriptor.expressionParameters = CreateVGCParameters(avatarDescriptor);
            }

            // パラメータの追加処理
            AddExpressionParameters(avatarDescriptor.expressionParameters, sourceParam);
        }

        /// <summary>
        /// パスに指定したVRCExpressionMenuの追加を行う
        /// </summary>
        /// <param name="avatarDescriptor">アバターのVRCAvatarDescriptorを指定</param>
        /// <param name="path">リソースのパス</param>
        /// <param name="overwrite">上書きするならtrue</param>
        public static void SetupMenu(VRCAvatarDescriptor avatarDescriptor, string path, bool overwrite = false)
        {
            var sourceMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path);

            // Expressionsのカスタマイズを有効化
            avatarDescriptor.customExpressions = true;

            // メニューが無ければ空のメニューを作成してアタッチ
            if (!avatarDescriptor.expressionsMenu)
            {
                avatarDescriptor.expressionsMenu = CreateVGCMenu(avatarDescriptor);
            }

            // メニューの項目追加処理
            AddExpressionMenu(avatarDescriptor.expressionsMenu, sourceMenu, overwrite);
        }

        /// <summary>
        /// アバター用のVRCExpressionParametersを新規作成し、返す
        /// </summary>
        /// <param name="avatarDescriptor">対象のVRCAvatarDescriptor</param>
        /// <returns>作成したVRCExpressionParameters</returns>
        public static VRCExpressionParameters CreateVGCParameters(VRCAvatarDescriptor avatarDescriptor, string fileName = "")
        {
            if (!avatarDescriptor)
                return null;

            // 保存先パスの作成
            var objName = avatarDescriptor.gameObject.name;
            var fileKey = string.IsNullOrEmpty(fileName) ? objName : fileName;
            var path = $"{SavePath}/{objName}/VGC_{fileKey}Parameters.asset";

            // 既に保存されていればそれを返す
            var vgcParam = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(path);
            if (!vgcParam)
            {
                // フォルダの作成
                CreateDirectory(avatarDescriptor.gameObject.name);

                // ScriptableObjectの作成
                vgcParam = ScriptableObject.CreateInstance<VRCExpressionParameters>();
                // 初期化
                vgcParam.parameters = new VRCExpressionParameters.Parameter[0];
                // 作成して保存
                AssetDatabase.CreateAsset(vgcParam, path);
                AssetDatabase.SaveAssets();
            }
            return vgcParam;
        }

        /// <summary>
        /// アバター用のVRCExpressionsMenuを新規作成し、返す
        /// </summary>
        /// <param name="avatarDescriptor">対象のVRCAvatarDescriptor</param>
        /// <returns>作成したVRCExpressionsMenu</returns>
        public static VRCExpressionsMenu CreateVGCMenu(VRCAvatarDescriptor avatarDescriptor, string fileName = "")
        {
            if (!avatarDescriptor)
                return null;

            // 保存先パスの作成
            var objName = avatarDescriptor.gameObject.name;
            var fileKey = string.IsNullOrEmpty(fileName) ? objName : fileName;
            var path = $"{SavePath}/{objName}/VGC_{fileKey}Menu.asset";

            // 既に保存されていればそれを返す
            var vgcMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path);
            if (!vgcMenu)
            {
                // フォルダの作成
                CreateDirectory(avatarDescriptor.gameObject.name);
                // ScriptableObjectの作成
                vgcMenu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
                AssetDatabase.CreateAsset(vgcMenu, path);
                AssetDatabase.SaveAssets();
            }
            return vgcMenu;
        }

        /// <summary>
        /// 指定タイプのAnimatorControllerを取得するVRCAvatarDescriptorの拡張メソッド
        /// </summary>
        /// <param name="descriptor">VRCAvatarDescriptorを指定</param>
        /// <param name="type">タイプ指定</param>
        /// <param name="index">配列の何番目にあるか返す</param>
        /// <returns>
        /// 指定タイプのAnimatorControllerを返す
        /// 存在しなければnull
        /// </returns>
        public static AnimatorController GetController(this VRCAvatarDescriptor descriptor, VRCAvatarDescriptor.AnimLayerType type, out int index)
        {
            var layers = descriptor.baseAnimationLayers;
            index = -1;
            if (!descriptor.customizeAnimationLayers || layers.Length == 0)
                return null;

            // レイヤーを検索
            for (int i = 0; i < layers.Length; i++)
            {
                if (layers[i].type != type)
                    continue;
                
                // AnimatorControllerがnullでも変数が見つかると格納場所を取得できる
                index = i;
                // AnimatorControllerがあれば返す
                return layers[i].animatorController as AnimatorController;
            }
            return null;
        }

        /// <summary>
        /// VRCExpressionParametersにパラメータを追加する
        /// </summary>
        /// <param name="target">対象のパラメータ</param>
        /// <param name="addSource">追加するパラメータ</param>
        public static void AddExpressionParameters(VRCExpressionParameters target, VRCExpressionParameters addSource)
        {
            if (!target || !addSource)
                return;

            if (target == addSource)
            {
                // 完全一致
                return;
            }
            // 一致した追加パラメータを保存しておく
            List<VRCExpressionParameters.Parameter> matchParams = new List<VRCExpressionParameters.Parameter>();

            if (target.parameters.Length != 0)
            {
                foreach (var src in addSource.parameters)
                {
                    foreach (var dst in target.parameters)
                    {
                        if (src.name == dst.name)
                        {
                            if (!matchParams.Contains(src))
                                matchParams.Add(src);

                            break;
                        }
                    }
                }
            }

            // 追加する全てがターゲットに含まれる場合何もしない
            if (matchParams.Count == addSource.parameters.Length)
            {
                Debug.Log("既にパラメータが追加されています。");
                return;
            }

            // 設定するパラメータ配列の作成
            int newParamLength = target.parameters.Length + addSource.parameters.Length - matchParams.Count;
            VRCExpressionParameters.Parameter[] newParams = new VRCExpressionParameters.Parameter[newParamLength];

            for (int i = 0; i < target.parameters.Length; i++)
            {
                newParams[i] = target.parameters[i];
            }

            int index = target.parameters.Length;


            for (int i = 0; i < addSource.parameters.Length; i++)
            {
                // 一致した項目になければ追加
                if (!matchParams.Contains(addSource.parameters[i]))
                {
                    newParams[index] = addSource.parameters[i];
                    index++;
                }
            }

            // 空欄は削除
            int count = 0;
            for (int i = 0; i < newParams.Length; i++)
            {
                if (newParams[i].name == "")
                {
                    count++;
                }
            }

            if (count != 0)
            {
                VRCExpressionParameters.Parameter[] addParams = new VRCExpressionParameters.Parameter[newParams.Length - count];
                count = 0;
                for (int i = 0; i < newParams.Length; i++)
                {
                    if (newParams[i].name != "")
                    {
                        addParams[count] = newParams[i];
                        count++;
                    }
                }
                newParams = addParams;
            }

            // パラメータの上書き
            target.parameters = newParams;
            EditorUtility.SetDirty(target);
            AssetDatabase.SaveAssets();

        }

        /// <summary>
        /// メニューが追加できるか確認する
        /// </summary>
        /// <param name="target">追加する対象のメニュー</param>
        /// <param name="addSource">追加するメニュー</param>
        /// <returns>追加可能か追加済みならtrue</returns>
        public static bool CheckAddMenuEnabled(VRCExpressionsMenu target, VRCExpressionsMenu addSource)
        {

            if (!addSource)
                return false;

            if (!target)
                return true;

            // 名称が一致した追加項目を保存しておく
            List<VRCExpressionsMenu.Control> matchParams = new List<VRCExpressionsMenu.Control>();
            for (int i = 0; i < addSource.controls.Count; i++)
            {
                for (int j = 0; j < target.controls.Count; j++)
                {
                    if (addSource.controls[i].name == target.controls[j].name)
                    {
                        if (!matchParams.Contains(addSource.controls[i]))
                            matchParams.Add(addSource.controls[i]);

                        break;
                    }
                }
            }

            if (matchParams.Count == addSource.controls.Count)
            {
                // 既に追加されている
                return true;
            }

            if (target.controls.Count + addSource.controls.Count - matchParams.Count > VRCExpressionsMenu.MAX_CONTROLS)
            {
                //EditorUtility.DisplayDialog("ERROR", "メニューの空き項目が足りないため、拡張できません。", "OK");
                return false;
            }

            return true;
        }

        /// <summary>
        /// VRCExpressionsMenuに項目を追加する
        /// </summary>
        /// <param name="target">対象のメニュー</param>
        /// <param name="addSource">追加するメニュー</param>
        /// <param name="overwrite">上書きするならtrue</param>
        public static void AddExpressionMenu(VRCExpressionsMenu target, VRCExpressionsMenu addSource, bool overwrite)
        {

            if (!target || !addSource)
                return;

            if (target == addSource)
            {
                // 完全一致
                return;
            }

            // 名称が一致した追加項目を保存しておく
            List<VRCExpressionsMenu.Control> matchParams = new List<VRCExpressionsMenu.Control>();
            for (int i = 0; i < addSource.controls.Count; i++)
            {
                for (int j = 0; j < target.controls.Count; j++)
                {
                    if (addSource.controls[i].name == target.controls[j].name)
                    {
                        if (!matchParams.Contains(addSource.controls[i]))
                        {
                            if (overwrite)
                            {
                                target.controls[j] = addSource.controls[i];
                            }
                            matchParams.Add(addSource.controls[i]);
                        }
                        break;
                    }
                }
            }

            if (matchParams.Count == addSource.controls.Count)
            {
                if (!overwrite)
                {
                    Debug.Log("既にメニューが設定されています。");
                }
                else
                {
                    EditorUtility.SetDirty(target);
                    AssetDatabase.SaveAssets();
                }
                return;
            }

            if (target.controls.Count + addSource.controls.Count - matchParams.Count > VRCExpressionsMenu.MAX_CONTROLS)
            {
                //Debug.Log(target.controls.Count + "," + addSource.controls.Count + "," + matchParams.Count);
                EditorUtility.DisplayDialog("ERROR", "メニューの空き項目が足りないため、拡張できませんでした。", "OK");
                return;
            }

            // 追加
            for (int i = 0; i < addSource.controls.Count; i++)
            {
                if (!target.controls.Contains(addSource.controls[i]))
                    target.controls.Add(addSource.controls[i]);
            }

            EditorUtility.SetDirty(target);
            AssetDatabase.SaveAssets();
        }


        /// <summary>
        /// ControllerのLayersに追加するControllerのLayersと一致するものが存在するか判定する
        /// </summary>
        /// <param name="avatarDescriptor">VRCAvatarDescriptorを指定</param>
        /// <param name="type">アバターの判定対象レイヤータイプを指定</param>
        /// <param name="path">判定したいAnimatorControllerのパス</param>
        /// <param name="enabled">含まれていたらtrueを返す</param>
        /// <param name="enabledText">表示する文字列を返す</param>
        public static void CheckAddAnimationLayer(VRCAvatarDescriptor avatarDescriptor, VRCAvatarDescriptor.AnimLayerType type, string path, out List<bool> enabled, out List<string> enabledText)
        {
            enabled = new List<bool>();
            enabledText = new List<string>();

            if (!avatarDescriptor)
                return;

            // カスタムレイヤーの有効化
            avatarDescriptor.customizeAnimationLayers = true;

            // コントローラーの場所を取得
            var target = avatarDescriptor.GetController(type, out _);

            var source = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);

            string layerName = Enum.GetName(typeof(VRCAvatarDescriptor.AnimLayerType), type);

            if (!target)
            {
                for (int i = 0; i < source.layers.Length; i++)
                {
                    enabled.Add(false);
                    enabledText.Add(layerName + "コントローラーに" + source.layers[i].name + "のLayerが追加されている");
                }
            }
            else
            {
                for (int i = 0; i < source.layers.Length; i++)
                {
                    bool enabledName = false;
                    for (int j = 0; j < target.layers.Length; j++)
                    {
                        if (source.layers[i].name == target.layers[j].name)
                        {
                            enabledName = true;
                            break;
                        }
                    }
                    enabled.Add(enabledName);
                    enabledText.Add(layerName + "コントローラーに" + source.layers[i].name + "のLayerが追加されている");
                }
            }
        }

        /// <summary>
        /// ControllerのParametersに追加するControllerのParametersと一致するものが存在するか判定する
        /// </summary>
        /// <param name="avatarDescriptor">VRCAvatarDescriptorを指定</param>
        /// <param name="type">アバターの判定対象レイヤータイプを指定</param>
        /// <param name="path">判定したいAnimatorControllerのパス</param>
        /// <param name="enabled">含まれていたらtrueを返す</param>
        /// <param name="enabledText">表示する文字列を返す</param>
        public static void CheckAddAnimationParam(VRCAvatarDescriptor avatarDescriptor, VRCAvatarDescriptor.AnimLayerType type, string path, out List<bool> enabled, out List<string> enabledText)
        {
            enabled = new List<bool>();
            enabledText = new List<string>();

            if (!avatarDescriptor)
                return;

            // カスタムレイヤーの有効化
            avatarDescriptor.customizeAnimationLayers = true;

            // コントローラーの場所を取得
            var target = avatarDescriptor.GetController(type, out _);

            var source = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);

            string layerName = Enum.GetName(typeof(VRCAvatarDescriptor.AnimLayerType), type);

            if (!target)
            {
                for (int i = 0; i < source.parameters.Length; i++)
                {
                    enabled.Add(false);
                    enabledText.Add(layerName + "コントローラーに" + source.parameters[i].name + "のParameterが追加されている");
                }
            }
            else
            {
                for (int i = 0; i < source.parameters.Length; i++)
                {
                    bool enabledName = false;
                    for (int j = 0; j < target.parameters.Length; j++)
                    {
                        if (source.parameters[i].name == target.parameters[j].name)
                        {
                            enabledName = true;
                            break;
                        }
                    }
                    enabled.Add(enabledName);
                    enabledText.Add(layerName + "コントローラーに" + source.parameters[i].name + "のParameterが追加されている");
                }
            }
        }

        /// <summary>
        /// ExpressionParametersに追加するExpressionParametersと一致するものが存在するか判定する
        /// </summary>
        /// <param name="avatarDescriptor">VRCAvatarDescriptorを指定</param>
        /// <param name="path">判定したいExpressionParametersのパス</param>
        /// <param name="enabled">含まれていたらtrueを返す</param>
        /// <param name="enabledText">表示する文字列を返す</param>
        public static void CheckAddExpressionParam(VRCAvatarDescriptor avatarDescriptor, string path, out List<bool> enabled, out List<string> enabledText)
        {
            enabled = new List<bool>();
            enabledText = new List<string>();

            if (!avatarDescriptor)
                return;

            var sourceParam = AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(path);
            // Expressionsのカスタマイズを有効化
            avatarDescriptor.customExpressions = true;

            // パラメータが無ければ全部false
            if (!avatarDescriptor.expressionParameters)
            {
                for (int i = 0; i < sourceParam.parameters.Length; i++)
                {
                    enabled.Add(false);
                    enabledText.Add("ExpressionParametersに" + sourceParam.parameters[i].name + "が追加されている");
                }
            }
            else
            {
                var targetParam = avatarDescriptor.expressionParameters;

                for (int i = 0; i < sourceParam.parameters.Length; i++)
                {
                    bool enabledName = false;
                    for (int j = 0; j < targetParam.parameters.Length; j++)
                    {
                        if (sourceParam.parameters[i].name == targetParam.parameters[j].name)
                        {
                            enabledName = true;
                            break;
                        }
                    }
                    enabled.Add(enabledName);
                    enabledText.Add("ExpressionParametersに" + sourceParam.parameters[i].name + "が追加されている");
                }
            }
        }

        /// <summary>
        /// ExpressionsMenuに追加するExpressionsMenuと一致するものが存在するか判定する
        /// </summary>
        /// <param name="avatarDescriptor">VRCAvatarDescriptorを指定</param>
        /// <param name="path">判定したいExpressionsMenuのパス</param>
        /// <param name="enabled">含まれていたらtrueを返す</param>
        /// <param name="enabledText">表示する文字列を返す</param>
        public static void CheckAddExpressionMenu(VRCAvatarDescriptor avatarDescriptor, string path, out List<bool> enabled, out List<string> enabledText, bool overwrite = false)
        {
            enabled = new List<bool>();
            enabledText = new List<string>();

            if (!avatarDescriptor)
                return;

            var sourceMenu = AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path);
            // Expressionsのカスタマイズを有効化
            avatarDescriptor.customExpressions = true;

            // メニューが無ければ全部false
            if (!avatarDescriptor.expressionsMenu)
            {
                for (int i = 0; i < sourceMenu.controls.Count; i++)
                {
                    enabled.Add(false);
                    enabledText.Add("ExpressionMenuに" + sourceMenu.controls[i].name + "が追加されている");
                }
            }
            else
            {
                var targetMenu = avatarDescriptor.expressionsMenu;

                for (int i = 0; i < sourceMenu.controls.Count; i++)
                {
                    bool enabledName = false;
                    for (int j = 0; j < targetMenu.controls.Count; j++)
                    {
                        if (sourceMenu.controls[i].name == targetMenu.controls[j].name)
                        {

                            if (overwrite)
                            {
                                switch (targetMenu.controls[j].type)
                                {
                                    case VRCExpressionsMenu.Control.ControlType.Button:
                                        {
                                            if (sourceMenu.controls[i].parameter == targetMenu.controls[j].parameter)
                                                enabledName = true;
                                        }
                                        break;
                                    case VRCExpressionsMenu.Control.ControlType.Toggle:
                                        {
                                            if (sourceMenu.controls[i].parameter == targetMenu.controls[j].parameter && sourceMenu.controls[i].value == targetMenu.controls[j].value)
                                                enabledName = true;
                                        }
                                        break;
                                    case VRCExpressionsMenu.Control.ControlType.SubMenu:
                                        {
                                            if (sourceMenu.controls[i].subMenu == targetMenu.controls[j].subMenu)
                                                enabledName = true;
                                        }
                                        break;
                                    // TODO: 必要に応じて追加
                                    default:
                                        enabledName = true;
                                        break;
                                }
                            }
                            else
                            {
                                enabledName = true;
                            }
                            break;
                        }
                    }
                    enabled.Add(enabledName);
                    if (overwrite)
                    {
                        enabledText.Add("ExpressionMenuの" + sourceMenu.controls[i].name + "が更新されている");
                    }
                    else
                    {
                        enabledText.Add("ExpressionMenuに" + sourceMenu.controls[i].name + "が追加されている");
                    }
                }
            }
        }
        
        /// <summary>
        /// アバターの子のアニメーションパスを取得する
        /// </summary>
        /// <param name="avatarDescriptor">アバターを指定</param>
        /// <param name="targetObject">対象のオブジェクト</param>
        /// <returns></returns>
        public static string GetRelativePath(VRCAvatarDescriptor avatarDescriptor, GameObject targetObject)
        {
            string objectAnimPath = "";
            if (targetObject.transform.parent == avatarDescriptor.transform)
            {
                objectAnimPath = targetObject.name;
            }
            else
            {
                List<Transform> parents = new List<Transform>();
                Transform parent = targetObject.transform.parent;
                while (true)
                {
                    parents.Add(parent);
                    parent = parent.parent;
                    // ターゲットアバターまで来たらぬける
                    if (parent == avatarDescriptor.transform)
                        break;
                    
                    // parentがnullなら無効
                    if (!parent)
                    {
                        Debug.LogError("アバターの子じゃありません！親子関係を確認してください。");
                        return "";
                    }
                }

                // 反転
                parents.Reverse();

                for (int i = 0; i < parents.Count; i++)
                {
                    if (i == 0)
                    {
                        objectAnimPath = parents[i].name;
                    }
                    else
                    {
                        objectAnimPath += "/" + parents[i].name;
                    }
                }

                // 自身を追加
                objectAnimPath += "/" + targetObject.name;
            }

            return objectAnimPath;
        }

        /// <summary>
        /// アセットを上書きで保存する。無い場合は新規作成。
        /// </summary>
        /// <typeparam name="T">型指定</typeparam>
        /// <param name="obj">保存するオブジェクト</param>
        /// <param name="filePath">保存先パス</param>
        /// <returns>保存したオブジェクト</returns>
        public static T SaveAsset<T>(UnityEngine.Object obj, string filePath) where T : UnityEngine.Object
        {
            // アセットデータベースを検索して既存のファイルがあれば取得する
            var existAsset = AssetDatabase.LoadMainAssetAtPath(filePath);
            if (existAsset != null)
            {
                // 既存のアセットに上書き
                EditorUtility.CopySerialized(obj, existAsset);
                AssetDatabase.SaveAssets();
                return existAsset as T;
            }
            else
            {
                // 新しくアセット生成
                AssetDatabase.CreateAsset(obj, filePath);
                AssetDatabase.Refresh();
                return obj as T;
            }
        }

        /// <summary>
        /// Texture2Dのリサイズ
        /// </summary>
        /// <param name="texture">元のテクスチャ</param>
        /// <param name="width">リサイズ後の横幅</param>
        /// <param name="height">リサイズ後の高さ</param>
        /// <returns>リサイズ後のテクスチャ</returns>
        public static Texture2D GetResized(this Texture2D texture, int width, int height)
        {
            // リサイズ後のサイズを持つRenderTextureを一時的に作成して書き込む
            var rt = RenderTexture.GetTemporary(width, height);
            Graphics.Blit(texture, rt);

            // 設定しているRenderTextureを避難
            var tempRenderTexture = RenderTexture.active;
            // リサイズ後のサイズを持つTexture2Dを作成してRenderTextureから書き込む
            RenderTexture.active = rt;
            var ret = new Texture2D(width, height);
            ret.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            ret.Apply();
            // 元に戻す
            RenderTexture.active = tempRenderTexture;
            // 削除
            RenderTexture.ReleaseTemporary(rt);
            return ret;
        }

        /// <summary>
        /// コントロール名が一致するExpressionParametersの要素を削除する
        /// </summary>
        /// <param name="descriptor">対象のアバター</param>
        /// <param name="paramName">削除するパラメーター名</param>
        public static void DeleteExpressionParameters(ref VRCAvatarDescriptor descriptor, string paramName)
        {
            if (descriptor.expressionParameters)
            {
                DeleteExpressionParameters(ref descriptor.expressionParameters, paramName);
            }
        }

        /// <summary>
        /// コントロール名が一致するExpressionParametersの要素を削除する
        /// </summary>
        /// <param name="param">対象のパラメータ</param>
        /// <param name="paramName">削除するパラメーター名</param>
        public static void DeleteExpressionParameters(ref VRCExpressionParameters param, string paramName)
        {
            var source = param.parameters;

            if (source.Length == 0)
                return;

            var newArray = new VRCExpressionParameters.Parameter[source.Length - 1];

            //param.parameters
            int index = 0;
            foreach (var parameter in source)
            {
                if (parameter.name == paramName)
                {
                    break;
                }
                index++;
            }

            // 見つからなかった
            if (index == source.Length)
            {
                return;
            }

            // 一致したindexの削除
            Array.Copy(source, 0, newArray, 0, index);
            Array.Copy(source, index + 1, newArray, index, source.Length - index - 1);
            param.parameters = newArray;
            EditorUtility.SetDirty(param);
        }

        /// <summary>
        /// コントロール名が一致するExpressionMenuの要素を削除する
        /// </summary>
        /// <param name="descriptor">対象のアバター</param>
        /// <param name="menuName">削除するコントロール名</param>
        public static void DeleteExpressionsMenu(ref VRCAvatarDescriptor descriptor, string menuName)
        {
            if (descriptor.expressionsMenu)
            {
                DeleteExpressionsMenu(ref descriptor.expressionsMenu, menuName);
            }
        }

        /// <summary>
        /// コントロール名が一致するExpressionMenuの要素を削除する
        /// </summary>
        /// <param name="menu">対象のメニュー</param>
        /// <param name="menuName">削除するコントロール名</param>
        public static void DeleteExpressionsMenu(ref VRCExpressionsMenu menu, string menuName)
        {
            for (int i = menu.controls.Count - 1; i >= 0; i--)
            {
                if (menu.controls[i].name != menuName)
                    continue;
                
                menu.controls.Remove(menu.controls[i]);
                EditorUtility.SetDirty(menu);
            }
        }

        /// <summary>
        /// アニメーションコントローラーから指定の名称のレイヤーを削除する
        /// </summary>
        /// <param name="controller">コントローラー</param>
        /// <param name="layerName">削除するレイヤー名</param>
        public static void DeleteAnimationLayer(ref AnimatorController controller, string layerName)
        {
            int index = 0;
            foreach (var layer in controller.layers)
            {
                if (layer.name == layerName)
                {
                    break;
                }
                index++;
            }

            // 見つからなかった
            if (index == controller.layers.Length)
            {
                return;
            }

            controller.RemoveLayer(index);
        }

        /// <summary>
        /// アニメーションコントローラーから指定の名称のパラメーターを削除する
        /// </summary>
        /// <param name="controller">コントローラー</param>
        /// <param name="paramName">削除するパラメーター名</param>
        public static void DeleteAnimationParameter(ref AnimatorController controller, string paramName)
        {
            int index = 0;
            foreach (var param in controller.parameters)
            {
                if (param.name == paramName)
                {
                    break;
                }
                index++;
            }

            // 見つからなかった
            if (index == controller.parameters.Length)
            {
                return;
            }

            controller.RemoveParameter(index);
        }

        /// <summary>
        /// Projectのアセットを選択する
        /// </summary>
        /// <param name="path">パス</param>
        public static void SelectAsset(string path)
        {
            var targetAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            Selection.activeObject = targetAsset;
            EditorGUIUtility.PingObject(targetAsset);
        }

        /// <summary>
        /// アセットを選択する
        /// </summary>
        /// <param name="path">パス</param>
        public static void SelectObject(UnityEngine.Object obj)
        {
            Selection.activeObject = obj;
            EditorGUIUtility.PingObject(obj);
        }

        // デフォルトレイヤーGUID
        static string _defaultBaseLayerGUID = "4e4e1a372a526074884b7311d6fc686b";
        static string _defaultHandLayerGUID = "404d228aeae421f4590305bc4cdaba16";
        static string _defaultActionLayerGUID = "3e479eeb9db24704a828bffb15406520";
        static string _defaultSittingLayerGUID = "1268460c14f873240981bf15aa88b21a";
        static string _defaultTPoseLayerGUID = "00121b5812372b74f9012473856d8acf";
        static string _defaultIKPoseLayerGUID = "a9b90a833b3486e4b82834c9d1f7c4ee";

        /// <summary>
        /// デフォルトレイヤーパス取得
        /// </summary>
        public static string GetDefaultLayerPath(VRCAvatarDescriptor.AnimLayerType type)
        {
            string guid = "";
            switch (type)
            {
                case VRCAvatarDescriptor.AnimLayerType.Action:
                    guid = _defaultActionLayerGUID;
                    break;
                case VRCAvatarDescriptor.AnimLayerType.Base:
                    guid = _defaultBaseLayerGUID;
                    break;
                case VRCAvatarDescriptor.AnimLayerType.FX:
                    guid = _defaultHandLayerGUID;
                    break;
                case VRCAvatarDescriptor.AnimLayerType.Gesture:
                    guid = _defaultHandLayerGUID;
                    break;
                case VRCAvatarDescriptor.AnimLayerType.Sitting:
                    guid = _defaultSittingLayerGUID;
                    break;
                case VRCAvatarDescriptor.AnimLayerType.TPose:
                    guid = _defaultTPoseLayerGUID;
                    break;
                case VRCAvatarDescriptor.AnimLayerType.IKPose:
                    guid = _defaultIKPoseLayerGUID;
                    break;
            }
            return AssetDatabase.GUIDToAssetPath(guid);
        }

        /// <summary>
        /// デフォルトレイヤー取得
        /// </summary>
        public static AnimatorController GetDefaultLayer(VRCAvatarDescriptor.AnimLayerType type)
        {
            string path = GetDefaultLayerPath(type);

            if (path == "")
                return null;

            return AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        }
    }
}