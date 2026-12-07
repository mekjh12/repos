namespace Physics
{
    public class MatterWater : Matter
    {
        public MatterWater()
        {
            _specificGravity = SpecificGravityList.Water;
            _friction = 0.05f;
            _restitution = 0.0f;
        }
    }
}