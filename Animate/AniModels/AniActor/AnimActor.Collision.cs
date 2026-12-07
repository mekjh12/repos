using System;

namespace Animate
{
	public abstract partial class AnimActor<TAction> : IAnimActor where TAction : struct, Enum
	{
		// ── 충돌 크기 ────────────────────────────────────────────────
		private ActorCollider _collider = new ActorCollider();   // 충돌 크기 (기본 0.3 m × 1.8 m). 액터마다 따로 가진다

		/// <summary>충돌 크기 (세운 원기둥). 모델에 맞게 Radius·Height 를 바꾼다. null 을 넣으면 기본값으로 되돌린다.</summary>
		public ActorCollider Collider
		{
			get => _collider;
			set => _collider = value ?? new ActorCollider();
		}
	}
}