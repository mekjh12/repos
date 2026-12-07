namespace Physics
{
    public class MatterInfinity : Matter
    {
        public MatterInfinity()
        {
            _specificGravity = SpecificGravityList.Infinity;
            _friction = 0.6f;
            _restitution = 0.3f;
        }
    }
}