using OpenGL;
using System;
using System.Collections.Generic;

namespace Foliage.LSystem
{
    /// <summary>
    /// 파라메트릭 + 컨텍스트-센시티브 + 확률적 L-System 엔진.
    /// TreePresets에서 AddRule로 규칙을 등록하고 Generate로 문자열을 생성한다.
    /// </summary>
    public class LSystemUnif
    {
        // ① 수정: static → 인스턴스 필드
        GlobalParam _globalParam;
        Random _rnd;

        Dictionary<ProductionNumber, List<Production>> _productions;
        string _sentence;

        // ----------------------------------------------------------------
        // 공개 프로퍼티
        // ----------------------------------------------------------------

        public GlobalParam GlobalParameter => _globalParam;
        public string Sentence => _sentence;

        public Vertex3f RandomColor3
            => new Vertex3f((float)_rnd.NextDouble(), (float)_rnd.NextDouble(), (float)_rnd.NextDouble());

        public Vertex2f RandomVertex2f
            => new Vertex2f((float)_rnd.NextDouble(), (float)_rnd.NextDouble());

        public float RandomFloat(float min = 0.0f, float max = 1.0f)
            => (max - min) * (float)_rnd.NextDouble() + min;

        // ----------------------------------------------------------------
        // 생성자
        // ----------------------------------------------------------------

        public LSystemUnif(Random random)
        {
            _rnd = random;
            _globalParam = new GlobalParam();
        }

        // ----------------------------------------------------------------
        // 전역 파라미터
        // ----------------------------------------------------------------

        public float AddParameter(string key, float value)
        {
            if (!_globalParam.ContainsKey(key))
                _globalParam.Add(key, value);
            else
                _globalParam[key] = value;
            return value;
        }

        // ----------------------------------------------------------------
        // 규칙 등록
        // ----------------------------------------------------------------

        public void AddRule(ProductionNumber key, string alphabet, int varCount,
            string leftContext, int leftVarCount,
            Condition condition, MultiVariableFunc func, float probability = 1.0f)
        {
            MChar predecessor = new MChar(alphabet, varCount);
            MChar left = new MChar(leftContext, leftVarCount);
            Production production = new Production(condition, _globalParam, func,
                predecessor, left, MChar.Null, probability);
            AddRule(key, production);
        }

        public void AddRule(ProductionNumber key, string alphabet, int varCount,
            Condition condition, MultiVariableFunc func, float probability = 1.0f)
        {
            MChar predecessor = new MChar(alphabet, varCount);
            Production production = new Production(condition, _globalParam, func,
                predecessor, MChar.Null, MChar.Null, probability);
            AddRule(key, production);
        }

        public void AddRule(ProductionNumber key, Production production)
        {
            if (_productions == null)
                _productions = new Dictionary<ProductionNumber, List<Production>>();

            if (_productions.ContainsKey(key))
                _productions[key].Add(production);
            else
                _productions.Add(key, new List<Production> { production });
        }

        /// <summary>
        /// 등록된 모든 규칙을 초기화한다.
        /// </summary>
        public void ClearRules()
        {
            _productions?.Clear();
            _productions = null;
        }

        // ----------------------------------------------------------------
        // 문자열 생성
        // ----------------------------------------------------------------

        /// <summary>
        /// axiom을 n회 전개하여 MString을 반환한다.
        /// </summary>
        public MString Generate(MString axiom, int n, bool isPrintDebug = false)
        {
            MString mString = axiom;
            Console.WriteLine($"세대 생성: {n}");
            for (int i = 0; i < n; i++)
            {
                MString oldString = mString;

                Stack<MChar> stack = new Stack<MChar>();
                Stack<int> indexStack = new Stack<int>();
                int chNum = 0;

                MString[] nstr = new MString[oldString.Length];
                for (int j = 0; j < nstr.Length; j++)
                    nstr[j] = oldString[j].ToMString();

                for (int k = 0; k < oldString.Length; k++)
                {
                    MChar inChar = oldString[k];

                    // ---- 트리 경로 추적 (leftContext용) ----
                    if (inChar.Alphabet == "[")
                    {
                        indexStack.Push(chNum);
                        chNum = 0;
                    }
                    else if (inChar.Alphabet == "]")
                    {
                        for (int j = 0; j < chNum; j++) stack.Pop();
                        chNum = indexStack.Pop();
                    }
                    else
                    {
                        stack.Push(inChar);
                        chNum++;
                    }

                    // ---- leftChar 결정 ----
                    MChar leftChar;
                    if (stack.Count == 0)
                    {
                        leftChar = MChar.Null;
                    }
                    else
                    {
                        MChar temp = stack.Pop();
                        leftChar = (stack.Count == 0) ? MChar.Null : stack.Peek();
                        stack.Push(temp);
                    }

                    // ---- 각 Production 키 순회 ----
                    // ② 수정: 첫 번째로 매칭된 ProductionNumber에서 break.
                    bool matched = false;
                    foreach (KeyValuePair<ProductionNumber, List<Production>> items in _productions)
                    {
                        List<Production> satisfiedProd = new List<Production>();

                        foreach (Production prod in items.Value)
                        {
                            MChar mchar = prod.Predecessor;
                            if (!mchar.IsSameNumOfInParameter(inChar)) continue;

                            // Condition이 null이면 항상 true로 처리 (방어 코드)
                            bool condResult = prod.Condition == null
                                || prod.Condition(inChar, leftChar, MChar.Null);

                            if (prod.Left == MChar.Null)
                            {
                                if (condResult)
                                    satisfiedProd.Add(prod);
                            }
                            else
                            {
                                if (prod.Left.Alphabet == leftChar.Alphabet && condResult)
                                    satisfiedProd.Add(prod);
                            }
                        }

                        if (satisfiedProd.Count > 0)
                        {
                            // 확률 가중 선택
                            float sum = 0.0f;
                            foreach (Production prod in satisfiedProd) sum += prod.Probability;

                            float rand = sum * (float)_rnd.NextDouble();
                            int indexIncident = 0;
                            sum = 0.0f;
                            for (int a = 0; a < satisfiedProd.Count; a++)
                            {
                                sum += satisfiedProd[a].Probability;
                                if (rand < sum) { indexIncident = a; break; }
                            }

                            Production incidentProd = satisfiedProd[indexIncident];
                            nstr[k] = incidentProd.Func(inChar, leftChar, MChar.Null, incidentProd.GlobalParam);

                            matched = true;
                            break; // ② 수정: 첫 매칭 키에서 중단
                        }
                    }
                }

                // ⑤ 수정: O(n) Concat
                mString = MString.Concat(nstr);

                if (isPrintDebug) Console.WriteLine($"{i + 1} = {mString}");
            }

            _sentence = mString.ToString();
            return mString;
        }
    }
}