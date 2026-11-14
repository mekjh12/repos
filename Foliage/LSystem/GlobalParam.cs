using System.Collections.Generic;

namespace Foliage.LSystem
{
    /// <summary>
    /// L-System 전체에서 공유하는 전역 파라미터 저장소.
    /// delta, taper, Tx/Ty/Tz, e 등 렌더링에 쓰이는 값들을 보관한다.
    /// </summary>
    public class GlobalParam
    {
        Dictionary<string, float> _value;

        public GlobalParam()
        {
            _value = new Dictionary<string, float>();
        }

        /// <summary>새 키를 추가하고 값을 반환한다.</summary>
        public float Add(string key, float value)
        {
            _value.Add(key, value);
            return value;
        }

        public bool ContainsKey(string key) => _value.ContainsKey(key);

        public float this[string key]
        {
            get => _value[key];
            set => _value[key] = value;
        }
    }
}