using Common.Abstractions;
using OpenGL;
using System.Collections.Generic;

namespace Light
{
    /// <summary>
    /// # 광원의 그림자를 드리우는 것 (ILocalShadowCaster)
    /// `LocalShadowMaps` 가 섀도맵을 그릴 때 부른다. 무엇을 그릴지는 게임이 정한다
    ///
    /// - **움직이지 않는 것** (집, 담) : 한 번 그려 두고 `Version` 이 바뀔 때까지 다시 쓴다
    /// - **움직이는 것** (캐릭터) : 가까운 광원에만, 매 프레임 그 위에 덧그린다
    ///
    /// ---
    /// > 묶여 있는 프레임버퍼는 깊이만 있다. 면 제거를 끈 채로 불리고, 그렇게 둔 채로 돌아온다
    /// </summary>
    public interface ILocalShadowCaster
    {
        /// <summary>움직이지 않는 것이 바뀔 때마다 달라지는 값</summary>
        int Version { get; }

        /// <summary>광원의 한 면에 움직이지 않는 것을 그린다.</summary>
        /// <param name="camera">화면의 카메라</param>
        /// <param name="lightViewProj">월드 좌표 기준의 광원 투영 x 뷰 행렬 (원근)</param>
        /// <param name="position">광원의 자리 (월드)</param>
        /// <param name="radius">빛이 닿는 거리 (m)</param>
        void DrawStatic(Camera camera, Matrix4x4f lightViewProj, Vertex3f position, float radius);

        /// <summary>빛이 닿는 곳의 움직이는 것을 감싸는 공을 넣는다. 그릴 면을 고르는 데 쓴다.</summary>
        /// <param name="position">광원의 자리 (월드)</param>
        /// <param name="radius">빛이 닿는 거리 (m)</param>
        /// <param name="spheres">xyz = 가운데 (월드), w = 반지름. 비운 채로 넘어온다</param>
        void CollectMovers(Vertex3f position, float radius, List<Vertex4f> spheres);

        /// <summary>광원의 한 면에 `CollectMovers` 로 알린 것을 그린다.</summary>
        void DrawMovers(Camera camera, Matrix4x4f lightViewProj, Vertex3f position, float radius);
    }
}
