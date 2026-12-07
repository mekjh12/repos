namespace Physics
{
    public class MatterTree : Matter
    {
        public MatterTree()
        {
            _specificGravity = SpecificGravityList.Tree;
            _friction = 0.5f;
            _restitution = 0.4f;
        }
    }
}