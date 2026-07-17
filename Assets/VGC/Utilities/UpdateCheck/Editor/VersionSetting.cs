#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VGC.Utilities.Editor;

namespace VGC.Utilities.UpdateCheck.Editor
{
    [CreateAssetMenu(fileName = "VersionSetting", menuName = "VGC/VersionSetting", order = 1)]
    public class VersionSetting : ScriptableObject
    {
        [SerializeField] private string _sheetId = "1BLXiNrOM4CF-fGewpPxbrId7NIK2SmUheweMqoSMG_M";

        [SerializeField] private string _sheetName = "バージョン管理";

        [SerializeField] private string _key;

        [SerializeField] private string _version = "1.0.0";
        public string Version => _version;

        private bool _isUpdate;
        private string _url;
        public bool IsUpdate => _isUpdate;
        public string URL => _url;
        
        /// <summary>
        /// チェック中か
        /// </summary>
        private bool _isChecking;
        
        public void UpdateCheck()
        {
            if(_isChecking)
                return;

            _isChecking = true;
            
            if (_sheetId != "" && _sheetName != "")
            {
                GSSReader.LoadGoogleSpreadSheet(_sheetId, _sheetName, 1, OnSuccessLoadGSS, OnErrorLoadGSS);
            }
        }

        #region GSS Callback

        private void OnSuccessLoadGSS(List<string[]> result)
        {
            foreach (var row in result)
            {
                if (row[0] == _key)
                {
                    if (row.Length < 3)
                        break;
                    
                    _isUpdate = UpdateCheckUtility.IsUpdate(_version, row[1]);
                    _url = row[2];
                    //Debug.Log($"IsUpdate:{_isUpdate}, URL:{_url}");
                    break;
                }
            }
            
            _isChecking = false;
        }

        private void OnErrorLoadGSS(string error)
        {
            EditorUtility.DisplayDialog("テキストの取得に失敗しました。", error, "OK");
            Debug.LogError(error);
            _isChecking = false;
        }

        #endregion
    }
}
#endif
