//? #version 450 core

#ifndef INC_EARTH_GLSL
#define INC_EARTH_GLSL

// 지구 반지름 (m)
const float EARTH_RADIUS       = 6371000.0;                 // 지구 반지름(m), 곡률 보정용, 6371km

// 지구 곡률 낙차 (h ≈ d²/2R)
//
// 피타고라스: R² + d² = (R+h)²  →  d² = 2Rh + h²
// h ≪ R 이므로 h² ≈ 0  →  h ≈ d²/2R
//
// 동치: √(R²+d²) = R·√(1+ε),  ε = d²/R²
// 테일러: √(1+ε) = 1 + ε/2 - ε²/8 + ε³/16 - ...  (|ε| ≪ 1)
//       ≈ 1 + ε/2                                  (1차 근사)
// 따라서: R·(1 + d²/2R²) = R + d²/2R  →  h = d²/2R
//
// offset: 카메라 피봇 기준 월드 XY 오프셋 (m)
float CurvatureDrop(vec2 offset)
{
    return dot(offset, offset) / (2.0 * EARTH_RADIUS);
}

#endif