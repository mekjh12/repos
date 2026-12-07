namespace Physics
{
    /// <summary>
    /// 물질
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