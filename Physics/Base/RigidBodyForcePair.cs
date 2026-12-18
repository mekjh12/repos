namespace Physics
{
    /// <summary>
    /// 강체와 힘의 순서쌍
    /// </summary>
    public struct RigidBodyForcePair
    {
        public RigidBody RigidBody;
        public IForceGenerator ForceGenerator;
    }

}
