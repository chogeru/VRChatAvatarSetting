using System.Collections.Generic;
using UnityEngine;

namespace VGC.Utilities.Runtime
{
    /// <summary>
    /// Inspector上でDictionaryのようなものを表示するクラス
    /// https://qiita.com/k_yanase/items/fb64ccfe1c14567a907d参考
    /// </summary>
    [System.Serializable]
    public class TableBase<TKey, TValue, TKeyAndValue> where TKeyAndValue : KeyAndValue<TKey, TValue>
    {
        [SerializeField]
        private List<TKeyAndValue> _list;
        private Dictionary<TKey, TValue> table;
        
        public Dictionary<TKey, TValue> GetTable () {
            if (table == null) {
                table = ConvertListToDictionary(_list);
            }
            return table;
        }

        /// <summary>
        /// Editor Only
        /// </summary>
        public List<TKeyAndValue> GetList () {
            return _list;
        }

        static Dictionary<TKey, TValue> ConvertListToDictionary (List<TKeyAndValue> list) {
            Dictionary<TKey, TValue> dic = new Dictionary<TKey, TValue> ();
            foreach(TKeyAndValue pair in list){
                dic.Add(pair.Key, pair.Value);
            }
            return dic;
        }
    }

    /// <summary>
    /// シリアル化できる、KeyValuePair
    /// https://qiita.com/k_yanase/items/fb64ccfe1c14567a907d参考
    /// </summary>
    [System.Serializable]
    public class KeyAndValue<TKey, TValue>
    {
        [SerializeField]
        private TKey _key;
        [SerializeField]
        private TValue _value;
        
        public TValue Value => _value;
        public TKey Key => _key;
        
        public KeyAndValue(TKey key, TValue value)
        {
            _key = key;
            _value = value;
        }
        public KeyAndValue(KeyValuePair<TKey, TValue> pair)
        {
            _key = pair.Key;
            _value = pair.Value;
        }
    }
}