namespace Physics
{
    public class MatterIron : Matter
    {
        public MatterIron()
        {
            _specificGravity = SpecificGravityList.Fe;
            _friction = 0.4f;
            _restitution = 0.5f;
        }
    }
}