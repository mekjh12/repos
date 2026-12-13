using OpenGL;

namespace Physics
{
    /// <summary>
    /// # 관성텐서 (InertiaTensor)
    /// 기본 도형의 관성텐서를 만드는 정적 클래스
    ///
    /// ## 관성텐서란
    /// - 회전에 대한 질량. 값이 클수록 돌리기 어렵고, 돌던 것을 멈추기도 어렵다
    /// - 이 클래스의 도형은 좌표축에 대해 대칭이므로 대각 성분만 있다
    ///
    /// $$ I = \mathrm{diag}(I_{xx},\ I_{yy},\ I_{zz}) $$
    ///
    /// ## 공통 전제
    /// - 속이 꽉 차 있고 밀도가 균일하다
    /// - 무게중심을 원점으로 한 물체 로컬 좌표계 기준이다
    /// - 단위: 질량 $m$ (kg), 길이 (m), 관성모멘트 ($\mathrm{kg \cdot m^2}$)
    ///
    /// ## 도형별 공식
    ///
    /// ### 직육면체 `Cube` (각 축의 전체 길이 $d_x, d_y, d_z$)
    /// $$ I_{xx} = \frac{m}{12}(d_y^2 + d_z^2), \quad I_{yy} = \frac{m}{12}(d_x^2 + d_z^2), \quad I_{zz} = \frac{m}{12}(d_x^2 + d_y^2) $$
    ///
    /// ### 원기둥 `Cylinder` (반지름 $r$, 높이 $h$, 축은 Z)
    /// $$ I_{xx} = I_{yy} = \frac{m}{12}(3r^2 + h^2), \quad I_{zz} = \frac{1}{2}mr^2 $$
    ///
    /// ### 원뿔 `Cone` (밑면 반지름 $r$, 높이 $h$, 축은 Z)
    /// $$ I_{xx} = I_{yy} = \frac{3}{5}m\left(\frac{r^2}{4} + \frac{h^2}{16}\right), \quad I_{zz} = \frac{3}{10}mr^2 $$
    ///
    /// > 원뿔의 무게중심은 밑면에서 $h/4$ 지점이다. 충돌 형상과 그리기의 원점도 여기에 맞춰야 한다.
    ///
    /// ### 구 `Sphere` (반지름 $r$)
    /// $$ I_{xx} = I_{yy} = I_{zz} = \frac{2}{5}mr^2 $$
    ///
    /// ## 역행렬
    /// - `InverseDiagonal` : 대각 성분의 역수를 취한다
    ///
    /// $$ (I^{-1})_{ii} = 1 / I_{ii} \quad (I_{ii} \le 0 \text{ 이면 } 0) $$
    ///
    /// - 대각 성분만 계산하므로 일반 행렬의 역행렬로는 쓸 수 없다
    ///
    /// ## 비대각 성분 (관성곱)
    /// $$ I_{xy} = -\int xy\,dm, \quad I_{yz} = -\int yz\,dm, \quad I_{zx} = -\int zx\,dm $$
    ///
    /// - 이 클래스의 도형은 로컬 좌표축에 대해 대칭이라 세 값이 모두 0이다 (생략이 아니라 계산 결과)
    /// - 행렬이 대칭이므로 $I_{yx} = I_{xy}$, $I_{zy} = I_{yz}$, $I_{xz} = I_{zx}$ 도 0이다
    ///
    /// > [!WARNING]
    /// > **월드 좌표에서는 비대각 성분이 0이 아닐 수 있다.**
    /// > `InverseDiagonal` 은 로컬 텐서에만 쓴다.
    ///
    /// $R$ 은 로컬에서 월드로 바꾸는 회전행렬이다.
    ///
    /// $$ I_{world} = R\, I_{local}\, R^{T} $$
    /// $$ I_{world}^{-1} = R\, I_{local}^{-1}\, R^{T} $$
    ///
    /// - 로컬에서 역행렬을 구한 뒤 월드로 회전한다. 월드 텐서는 9개 성분을 모두 사용한다
    /// </summary>
    public static class InertiaTensor
    {
        /// <summary>
        /// 직육면체의 관성텐서. dx, dy, dz는 각 축 방향의 전체 길이이다.
        /// </summary>
        public static Matrix3x3f Cube(float mass, float dx = 1.0f, float dy = 1.0f, float dz = 1.0f)
        {
            Matrix3x3f imat = Matrix3x3f.Identity;
            float ddx = dx * dx;
            float ddy = dy * dy;
            float ddz = dz * dz;
            imat[0, 0] = mass * (1.0f / 12.0f) * (ddy + ddz);
            imat[1, 1] = mass * (1.0f / 12.0f) * (ddx + ddz);
            imat[2, 2] = mass * (1.0f / 12.0f) * (ddx + ddy);
            return imat;
        }

        /// <summary>
        /// 원기둥의 관성텐서. 축은 Z축이고 dh는 전체 높이이다.
        /// </summary>
        public static Matrix3x3f Cylinder(float mass, float dr = 1.0f, float dh = 1.0f)
        {
            Matrix3x3f imat = Matrix3x3f.Identity;
            float ddr = dr * dr;
            float ddh = dh * dh;
            imat[0, 0] = mass * (1.0f / 12.0f) * (ddh) + mass * (1.0f / 4.0f) * (ddr);
            imat[1, 1] = mass * (1.0f / 12.0f) * (ddh) + mass * (1.0f / 4.0f) * (ddr);
            imat[2, 2] = mass * (1.0f / 2.0f) * (ddr);
            return imat;
        }

        /// <summary>
        /// 원뿔의 관성텐서(무게중심 기준). 축은 Z축이고 dh는 전체 높이이다.
        /// Ixx = Iyy = 3/5 m (r^2/4 + h^2/16), Izz = 3/10 m r^2
        /// </summary>
        public static Matrix3x3f Cone(float mass, float dr = 1.0f, float dh = 1.0f)
        {
            Matrix3x3f imat = Matrix3x3f.Identity;
            float ddr = dr * dr;
            float ddh = dh * dh;
            imat[0, 0] = mass * (3.0f / 5.0f) * (ddr / 4.0f + ddh / 16.0f);
            imat[1, 1] = mass * (3.0f / 5.0f) * (ddr / 4.0f + ddh / 16.0f);
            imat[2, 2] = mass * (3.0f / 10.0f) * ddr;
            return imat;
        }

        public static Matrix3x3f Sphere(float mass, float dr = 1.0f)
        {
            Matrix3x3f imat = Matrix3x3f.Identity;
            float ddr = dr * dr;
            imat[0, 0] = mass * (2.0f / 5.0f) * (ddr);
            imat[1, 1] = mass * (2.0f / 5.0f) * (ddr);
            imat[2, 2] = mass * (2.0f / 5.0f) * (ddr);
            return imat;
        }

        /// <summary>
        /// 대각 관성텐서의 역행렬. 값이 작아도 예외가 나지 않는다.
        /// </summary>
        public static Matrix3x3f InverseDiagonal(Matrix3x3f tensor)
        {
            Matrix3x3f inverse = Matrix3x3f.Identity;
            for (int i = 0; i < 3; i++)
            {
                float value = tensor[(uint)i, (uint)i];
                inverse[(uint)i, (uint)i] = value > 0.0f ? 1.0f / value : 0.0f;
            }
            return inverse;
        }
    }
}