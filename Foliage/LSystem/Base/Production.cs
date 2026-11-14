namespace Foliage.LSystem
{
	// ----------------------------------------------------------------
	// 델리게이트
	// ----------------------------------------------------------------

	/// <summary>컨텍스트 조건 판별 함수. true면 이 Production이 적용된다.</summary>
	public delegate bool Condition(MChar mchar, MChar pchar, MChar nchar);

	/// <summary>후계자 문자열을 생성하는 함수.</summary>
	public delegate MString MultiVariableFunc(MChar mchar, MChar pchar, MChar nchar, GlobalParam g);

	// ----------------------------------------------------------------
	// Production
	// ----------------------------------------------------------------

	/// <summary>
	/// 파라메트릭·컨텍스트·확률적 L-System의 단일 생성 규칙.
	/// predecessor : 조건(condition)을 만족하면 func를 실행해 후계자를 생성한다.
	/// </summary>
	public struct Production
	{
		MultiVariableFunc _func;
		Condition _condition;
		MChar _left;
		MChar _right;
		MChar _predecessor;
		GlobalParam _g;
		float _probability;

		public MChar Predecessor => _predecessor;
		public float Probability => _probability;
		public MChar Left => _left;
		public MChar Right => _right;
		public GlobalParam GlobalParam => _g;
		public MultiVariableFunc Func => _func;
		public Condition Condition => _condition;

		public Production(Condition condition, GlobalParam g, MultiVariableFunc func,
			MChar predecessor, MChar left, MChar right, float probability)
		{
			_func = func;
			_g = g;
			_condition = condition;
			_left = left;
			_right = right;
			_probability = probability;
			_predecessor = predecessor;
		}
	}
}