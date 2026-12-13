namespace Physics
{
    public interface IForceGenerator
    {
         void UpdateForce(PhysicsBody rigidBody, float duration);
    }
}
