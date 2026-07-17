using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VGC.Utilities.Editor;

// ver 0.0.2
// Copyright (c) 2022 TKSP

// 名前空間の定義
namespace VGC
{
    [Serializable]
    public class FacialExpressionsSettingSystemPreset : ScriptableObject
    {
        // 最大数
        public const int MAX_COUNT = 50;

        /// <summary>
        /// アニメーションクリップ
        /// </summary>
        public List<AnimationClip> clips = new List<AnimationClip>();
        public List<string> facialName = new List<string>();

        public int dataCount = 0;
        public string fileName;

        public void AddData(AnimationClip clip)
        {
            if (clips.Count == MAX_COUNT)
                return;

            clips.Add(clip);
            facialName.Add("Facial:" + (dataCount+1));
            dataCount++;
        }

        public void DeleteData(string avatarName, int index)
        {
            if (index < 0)
                return;

            if (clips.Count <= index || facialName.Count <= index)
                return;

            var path = AssetDatabase.GetAssetPath(clips[index]);
            clips.RemoveAt(index);
            AssetDatabase.DeleteAsset(path);
            facialName.RemoveAt(index);
            dataCount--;
            RenameClips(avatarName);
        }

        public void SwapRight(string avatarName, int index)
        {
            if (index < 0)
                return;

            if (clips.Count <= index+1 || facialName.Count <= index + 1)
                return;

            var temp = clips[index];
            clips[index] = clips[index + 1];
            clips[index + 1] = temp;

            var facialTemp = facialName[index];
            facialName[index] = facialName[index + 1];
            facialName[index + 1] = facialTemp;
            RenameClips(avatarName);
        }

        public void SwapLeft(string avatarName, int index)
        {
            if (index <= 0)
                return;

            var temp = clips[index];
            clips[index] = clips[index - 1];
            clips[index - 1] = temp;

            var facialTemp = facialName[index];
            facialName[index] = facialName[index - 1];
            facialName[index - 1] = facialTemp;
            RenameClips(avatarName);
        }

        /// <summary>
        /// 順番通りにアニメーション名を変更する
        /// </summary>
        /// <param name="avatarName">アバター名を設定</param>
        void RenameClips(string avatarName)
        {
            var folderPath = VGCLib.SavePath + "/" + avatarName + "/FacialExpressionsSettingSystem/" + this.fileName;
            for (int index = 0; index < clips.Count; index++)
            {
                var renamePath = folderPath + $"/{avatarName}_VGC_Faceial{index}.anim";
                var temp = AssetDatabase.LoadAssetAtPath<AnimationClip>(renamePath);
                if (temp == clips[index])
                {
                    continue;
                }

                var path = AssetDatabase.GetAssetPath(clips[index]);
                if (path == renamePath)
                {
                    continue;
                }

                if (temp)
                {
                    var tempPath = AssetDatabase.GetAssetPath(temp);
                    AssetDatabase.RenameAsset(tempPath, $"{avatarName}_VGC_Faceial{index}t");
                }
                AssetDatabase.RenameAsset(path, $"{avatarName}_VGC_Faceial{index}");
            }
        }
    }
}