using Common.Abstractions;
using OpenGL;

namespace Animate
{
    // 1. 공통 인터페이스 정의
    public interface IAnimActor
    {
        string Name { get; }
        AnimRig AniRig { get; }
        Animator Animator { get; }
        Transform Transform { get; }
        ActorCollider Collider { get; }
        float MotionTime { get; }
        Motionable CurrentMotion { get; }
        Matrix4x4f[] AnimatedTransforms { get; }
        Matrix4x4f ModelMatrix { get; }
        PolygonMode PolygonMode { get; set; }
        bool CanUpdateInParallel { get; }    // `UpdateSeconds` 를 다른 캐릭터와 함께 여러 스레드에서 불러도 되는가

        // 공통 기능들
        void Update(int deltaTime);
        void UpdateSeconds(float seconds);   // 초 단위로 갱신 (정수 ms 의 올림 오차가 없다)
        void Render(Camera camera, Matrix4x4f vp, AnimateShader ashader);
        void SetMotion(string motionName, float blendingInterval = 0.2f);
        void SetMotionOnce(string motionName);
        void SetBlendMotionFactor(string name, float blendFactor);
    }
}