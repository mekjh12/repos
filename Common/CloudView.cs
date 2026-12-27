using OpenGL;

namespace Common
{
    /// <summary>
    /// # 이번 프레임에 보이는 구름 (CloudView)
    /// 구름 지도 두 장과 그것을 읽는 데 필요한 값. 셰이더는 `inc_cloud_sample.glsl` 로 읽는다
    ///
    /// - 다음 장을 굽는 동안 앞 장에서 뒤 장으로 서서히 넘어간다
    /// - `Height` 가 0 이면 구름이 없다
    /// </summary>
    public struct CloudView
    {
        public uint PreviousMap;            // 사라지는 장
        public uint CurrentMap;             // 나타나는 장
        public float Blend;                 // 0 = 사라지는 장, 1 = 나타나는 장
        public Vertex3f PreviousOffset;     // 사라지는 장을 구운 뒤 카메라와 구름이 움직인 거리 (m)
        public Vertex3f CurrentOffset;      // 나타나는 장을 구운 뒤 카메라와 구름이 움직인 거리 (m)
        public float Height;                // 카메라에서 구름까지의 높이 (m)
    }
}
