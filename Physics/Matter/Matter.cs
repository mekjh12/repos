namespace Physics
{
    /// <summary>
    /// # 물질 (Matter)
    /// 물체가 무엇으로 이루어졌는지를 나타내는 기반 클래스
    ///
    /// ## 속성
    /// - `SpecificGravity` : 비중. 물의 밀도를 1로 본 상대 밀도 (읽기 전용, 파생 클래스에서 정한다)
    /// - `Friction` : 마찰계수. 0이면 미끄럽고 클수록 잘 안 미끄러진다 (기본값 0.5)
    /// - `Restitution` : 반발계수. 0이면 튀지 않고 1이면 완전 탄성 (기본값 0.3)
    ///
    /// ## 두 물질이 닿을 때
    /// - 마찰계수 : 두 값의 기하평균 `sqrt(a * b)`. 한쪽이 0이면 마찰이 없다
    /// - 반발계수 : 두 값 중 큰 쪽 `max(a, b)`. 한쪽만 잘 튀는 물질이어도 튄다
    ///
    /// ## 미리 정의된 물질
    /// - `Matter.Tree` : 나무
    /// - `Matter.Iron` : 철
    /// - `Matter.Water` : 물
    ///
    /// > 부를 때마다 새 인스턴스를 만든다.
    /// > 따라서 마찰·반발계수를 바꿔도 다른 물체의 물질에는 영향이 없다.
    /// </summary>
    public abstract class Matter
    {
        protected float _specificGravity = 1.0f;   // 비중
        protected float _friction = 0.5f;          // 마찰계수 (0: 미끄러움)
        protected float _restitution = 0.3f;       // 반발계수 (0: 튀지 않음, 1: 완전 탄성)

        /// <summary>
        /// 물질의 비중
        /// </summary>
        public float SpecificGravity => _specificGravity;

        /// <summary>
        /// 물질의 마찰계수. 두 물질이 닿을 때는 두 값의 기하평균을 쓴다.
        /// </summary>
        public float Friction
        {
            get => _friction;
            set => _friction = value;
        }

        /// <summary>
        /// 물질의 반발계수. 두 물질이 닿을 때는 큰 쪽 값을 쓴다.
        /// </summary>
        public float Restitution
        {
            get => _restitution;
            set => _restitution = value;
        }

        public static Matter Tree => new MatterTree();

        public static Matter Iron => new MatterIron();

        public static Matter Water => new MatterWater();
    }
}