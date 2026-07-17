using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace VGC.Utilities.Editor
{
    public static class GSSReader
    {
        /// <summary>
        /// Editor上でUnityWebRequestで通信をする
        /// </summary>
        /// <param name="self">対象のUnityWebRequest</param>
        /// <param name="onSuccess">成功時に呼ぶアクション</param>
        /// <param name="onError">失敗時に呼ぶアクション</param>
        static void EditorSendWebRequest(this UnityWebRequest self, Action onSuccess = null, Action onError = null)
        {
            self.SendWebRequest();

            void UpdateFunc()
            {
                if (self.isDone)
                {
                    try
                    {
                        if (self.result == UnityWebRequest.Result.ProtocolError || self.result == UnityWebRequest.Result.ConnectionError || !string.IsNullOrEmpty(self.error))
                        {
                            onError?.Invoke();
                        }
                        else
                        {
                            onSuccess?.Invoke();
                        }
                    }
                    finally
                    {
                        EditorApplication.update -= UpdateFunc;
                    }
                }
            }

            EditorApplication.update += UpdateFunc;
        }

        /// <summary>
        /// GoogleSpreadSheetをブラウザで開く
        /// </summary>
        /// <param name="sheetId">シートID</param>
        /// <param name="gid">gid</param>
        public static void OpenGSSForBrowser(string sheetId, string gid = "")
        {
            if (sheetId != "")
            {
                var uri = new Uri("https://docs.google.com/spreadsheets/d/" + sheetId + "/edit#gid=" + gid);
                Application.OpenURL(uri.AbsoluteUri);
            }
        }

        /// <summary>
        /// GoogleSpreadSheetの読み込み
        /// </summary>
        /// <param name="sheetId">シートID</param>
        /// <param name="sheetName">シート名</param>
        /// <param name="skipLineCount"></param>
        /// <param name="onSuccess">成功時に呼ぶアクション</param>
        /// <param name="onError">失敗時に呼ぶアクション</param>
        public static void LoadGoogleSpreadSheet(string sheetId, string sheetName, int skipLineCount = 0, Action<List<string[]>> onSuccess = null, Action<string> onError = null)
        {
            UnityWebRequest request = UnityWebRequest.Get("https://docs.google.com/spreadsheets/d/" + sheetId + "/gviz/tq?tqx=out:csv&sheet=" + sheetName);
            request.EditorSendWebRequest(() =>
            {
                onSuccess?.Invoke(ConvertToArrayListFromGSSText(request.downloadHandler.text, skipLineCount));
            }, () => onError?.Invoke(request.error));
        }

        /// <summary>
        /// 取得したテキストをマス目ごとに分割
        /// </summary>
        /// <param name="gssText">取得したGSSテキスト</param>
        /// <param name="skipLineCount"></param>
        /// <returns>マス目ごとのテキスト配列</returns>
        static List<string[]> ConvertToArrayListFromGSSText(string gssText, int skipLineCount)
        {
            var arrayList = new List<string[]>();
            var reader = new StringReader(gssText);
            
            Debug.Log(gssText);
            
            for (int i = 0; i < skipLineCount; i++)
            {
                reader.ReadLine();
            }

            while (reader.Peek() != -1)
            {
                // 一行ずつ読み込み
                // GSSからは["入力文字","入力文字"]のように取得される。
                var line = reader.ReadLine();
                
                // 先頭と最後の"を取り除く
                line = line.TrimStart('\"');
                line = line.Remove(line.Length - 1, 1);
                
                // ","で分割
                string[] delimiter = { "\",\"" };
                string[] elements = line.Split(delimiter, StringSplitOptions.None);
                
                arrayList.Add(elements);
            }
            return arrayList;
        }
    }
}