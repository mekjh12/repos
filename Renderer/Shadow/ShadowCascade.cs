using OpenGL;

namespace Renderer
{
    /// <summary>
    /// 캐스케이드 하나의 계산 결과 (읽기 전용 뷰).
    /// ShadowCascadeCalculator가 만들어 두고 Update 때마다 값만 갱신한다 (매 프레임 할당 없음).
    /// </summary>
    // 좌표 약속
    //  - 광원 공간: 월드 원점 기준, 축 = ShadowCascadeSet.AxisX/AxisY/AxisZ, Z = 빛이 나아가는 방향.
    //    텍셀 스냅이 월드에 고정된 격자 위에서 일어나도록 원점은 월드 원점이다.
    //  - 값은 double 로 계산해 float 로 내린다 (월드 좌표가 커도 스냅이 정확하도록).
    public sealed class ShadowCascade
    {
        /// <summary>캐스케이드 번호 (0 = 카메라에 가장 가까움).</summary>
        public int Index { get; internal set; }

        /// <summary>시선 방향 시작 거리 aₖ(m).</summary>
        // aₖ = bₖ₋₁ - Overlap * (bₖ₋₁ - bₖ₋₂),  b₋₁ = 0
        // 이전 캐스케이드와 겹치도록 bₖ₋₁ 보다 조금 작다.
        public float Near { get; internal set; }

        /// <summary>시선 방향 끝 거리 bₖ(m).</summary>
        // bₖ = Splits[k]
        public float Far { get; internal set; }

        /// <summary>섀도맵이 덮는 정사각형의 한 변 dₖ(m).</summary>
        // dₖ 는 정수이며 카메라가 움직여도 변하지 않는다.
        public float Diameter { get; internal set; }

        /// <summary>텍셀 하나의 실제 크기 (m).</summary>
        // Tₖ = dₖ / n   (n = 섀도맵 해상도)
        public float TexelSize { get; internal set; }

        /// <summary>깊이 범위 (m).</summary>
        // ZRange = z_max - z_min
        // 광원 공간 깊이를 [0, 1] 로 정규화할 때 쓴다: 깊이 = (z - z_min) / ZRange
        public float ZRange { get; internal set; }

        /// <summary>광원 공간에서 섀도맵 카메라의 x (텍셀 격자에 스냅됨).</summary>
        // LightX = floor((x_max + x_min) / (2 Tₖ)) * Tₖ
        public double LightX { get; internal set; }

        /// <summary>광원 공간에서 섀도맵 카메라의 y (텍셀 격자에 스냅됨).</summary>
        // LightY = floor((y_max + y_min) / (2 Tₖ)) * Tₖ
        public double LightY { get; internal set; }

        /// <summary>광원 공간에서 깊이 0 이 되는 평면의 z.</summary>
        // LightZMin = z_min - CasterExtension  (스냅 없음)
        public double LightZMin { get; internal set; }

        /// <summary>섀도맵 카메라의 월드 위치에서 카메라 위치를 뺀 값.</summary>
        // OriginFromCamera = sₖ(world) - camera.Position
        // 카메라 상대 좌표로 렌더할 때 쓴다 (정밀도).
        public Vertex3f OriginFromCamera { get; internal set; }

        /// <summary>이 캐스케이드 앞면(깊이 aₖ)의 블렌드 평면 (식 8.75). 캐스케이드 0 은 모두 0.</summary>
        // 카메라 상대 위치 p_rel 에 대해  uₖ = dot(f.xyz, p_rel) + f.w
        // uₖ = 0 → 이 캐스케이드 시작(aₖ),  uₖ = 1 → 이전 캐스케이드 끝(bₖ₋₁)
        public Vertex4f BlendPlane { get; internal set; }

        /// <summary>광원 view 행렬. 월드 좌표를 그대로 넣어 쓴다 (깊이 패스용).</summary>
        // 삼각형 감김이 뒤집히므로 깊이 패스는 면 컬링을 꺼야 한다.
        public Matrix4x4f LightView { get; internal set; }

        /// <summary>광원 직교 proj 행렬. 결과 좌표는 셰이더가 쓰는 섀도맵 좌표와 일치한다.</summary>
        public Matrix4x4f LightProj { get; internal set; }

        /// <summary>광원 상자 컬링 평면 6개 (월드). xyz = 안쪽 법선, w = 오프셋.</summary>
        // 안쪽 조건: dot(n, p) + w ≥ 0
        // 순서: 0,1 = x 의 min/max,  2,3 = y 의 min/max,  4 = z near (태양 쪽),  5 = z far
        // 배열은 한 번만 만들고 Update 때마다 내용만 채운다 (매 프레임 할당 없음).
        public Vertex4f[] CullPlanes { get; } = new Vertex4f[6];

        /// <summary>섀도맵을 다시 그려야 하는가. 그린 쪽이 false 로 되돌린다.</summary>
        // false 면 전에 그려 둔 섀도맵을 그대로 읽는다. 그동안 Diameter, LightX/Y, LightZMin, ZRange, 행렬, 컬링 평면은 그릴 때의 값이다.
        // Near, Far, BlendPlane, OriginFromCamera 와 좌표 변환은 매 프레임 지금 카메라로 구한다.
        public bool IsRenderNeeded { get; set; } = true;

        /// <summary>상자를 다시 맞춘 뒤 지난 프레임 수.</summary>
        public int Age { get; internal set; }

        /// <summary>캐스케이드 0 의 섀도맵 좌표를 이 캐스케이드의 좌표로 바꾸는 스케일 (식 8.83). 캐스케이드 0 은 (1, 1, 1).</summary>
        // 셰이더: coordₖ = coord₀ * CoordScale + CoordOffset
        public Vertex3f CoordScale { get; internal set; }

        /// <summary>캐스케이드 0 의 섀도맵 좌표를 이 캐스케이드의 좌표로 바꾸는 오프셋 (식 8.83). 캐스케이드 0 은 (0, 0, 0).</summary>
        public Vertex3f CoordOffset { get; internal set; }
    }
}