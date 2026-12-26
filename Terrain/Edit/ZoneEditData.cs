using System;

namespace Terrain.Edit
{
    /// <summary>
    /// 편집된 존 하나의 편집 상태. 메인 스레드 전용.
    ///
    ///   · Delta     : 편집 고도 − pack 원본 (257×257, 행 우선, index = y * 257 + x)
    ///   · GpuDirty  : 아직 GPU 에 올리지 않은 영역 (프레임 끝 플러시 후 비움)
    ///   · Settle    : 스윙이 멈추면 error map / edge level / AABB 를 다시 계산해야 함
    ///   · Save      : 파일에 아직 저장하지 않은 편집이 있음
    ///
    /// 게임 실행 중에는 메모리에서 지우지 않는다 (ZoneEditStore 참고).
    /// </summary>
    public sealed class ZoneEditData
    {
        // ── 상수 ─────────────────────────────────────────────────────

        public const int TILE_SIZE = 257;                       // 존 한 변 텍셀 수
        public const int TEXEL_COUNT = TILE_SIZE * TILE_SIZE;   // 66,049

        // ── 멤버 ─────────────────────────────────────────────────────

        private readonly int _zx;                   // 존 X 좌표
        private readonly int _zy;                   // 존 Y 좌표
        private readonly float[] _delta;            // 고도 델타 (편집 − 원본)

        private TexelRect _gpuDirty = TexelRect.Empty;  // GPU 미반영 영역 (누적 합집합)
        private bool _needsSettle;                  // error map / edge level / AABB 재계산 필요
        private bool _needsSave;                    // 파일 미저장 편집 있음
        private float _lastEditTime;                // 마지막 편집 시각 (초)
        private int _version;                       // 편집이 멈출 때마다 1 씩 는다

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>존 X 좌표.</summary>
        public int Zx => _zx;

        /// <summary>존 Y 좌표.</summary>
        public int Zy => _zy;

        /// <summary>존 키 (zx, zy).</summary>
        public (int, int) Key => (_zx, _zy);

        /// <summary>고도 델타 배열 (직접 읽고 쓴다, 길이 TEXEL_COUNT).</summary>
        public float[] Delta => _delta;

        /// <summary>GPU 에 아직 올리지 않은 영역.</summary>
        public TexelRect GpuDirty => _gpuDirty;

        /// <summary>GPU 플러시가 필요한지 여부.</summary>
        public bool NeedsGpuFlush => !_gpuDirty.IsEmpty;

        /// <summary>error map / edge level / AABB 재계산이 필요한지 여부.</summary>
        public bool NeedsSettle => _needsSettle;

        /// <summary>파일 저장이 필요한지 여부.</summary>
        public bool NeedsSave => _needsSave;

        /// <summary>마지막 편집 시각 (초).</summary>
        public float LastEditTime => _lastEditTime;

        /// <summary>편집이 멈출 때마다 달라지는 값. 땅의 높이를 기억해 두는 쪽(숲)이 다시 읽을 때를 안다.</summary>
        public int Version => _version;

        // ── 생성자 ───────────────────────────────────────────────────

        /// <summary>
        /// 편집 데이터를 만든다.
        /// delta 가 null 이면 0 으로 채운 새 배열을, 아니면 전달된 배열(파일에서 읽은 것)을 그대로 쓴다.
        /// 전달된 배열 길이가 TEXEL_COUNT 가 아니면 예외.
        /// </summary>
        public ZoneEditData(int zx, int zy, float[] delta = null)
        {
            if (delta != null && delta.Length != TEXEL_COUNT)
                throw new ArgumentException(
                    $"[ZoneEditData] 델타 길이 불일치: {delta.Length} (필요 {TEXEL_COUNT})", nameof(delta));

            _zx = zx;
            _zy = zy;
            _delta = delta ?? new float[TEXEL_COUNT];
        }

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>
        /// 편집이 일어났음을 기록한다.
        /// GpuDirty 에 rect 를 합치고, Settle / Save 필요로 표시하고, 시각을 갱신한다.
        /// rect 가 비어 있으면(바뀐 텍셀 없음) 아무것도 하지 않는다.
        /// </summary>
        public void MarkEdited(TexelRect rect, float time)
        {
            if (rect.IsEmpty) return;

            _gpuDirty = _gpuDirty.Union(rect.Clamp(TILE_SIZE));
            _needsSettle = true;
            _needsSave = true;
            _lastEditTime = time;
        }

        /// <summary>GpuDirty 를 꺼내고 비운다. 비어 있으면 Empty 반환.</summary>
        public TexelRect TakeGpuDirty()
        {
            TexelRect rect = _gpuDirty;
            _gpuDirty = TexelRect.Empty;
            return rect;
        }

        /// <summary>Settle 필요 표시를 지우고 Version 을 올린다.</summary>
        public void ClearSettle()
        {
            _needsSettle = false;
            _version++;
        }

        /// <summary>
        /// 저장용 델타 사본을 만들고 Save 필요 표시를 지운다.
        /// </summary>
        // 사본은 저장 스레드로 넘어가므로 원본 배열은 계속 편집해도 된다.
        // 사본을 뜬 뒤 다시 편집하면 MarkEdited 가 Save 를 다시 켠다.
        public float[] TakeSaveSnapshot()
        {
            var copy = new float[TEXEL_COUNT];
            Array.Copy(_delta, copy, TEXEL_COUNT);
            _needsSave = false;
            return copy;
        }

        /// <summary>델타가 0 이 아닌 텍셀을 감싸는 사각형. 전부 0 이면 Empty.</summary>
        public TexelRect GetNonZeroBounds()
        {
            return GetNonZeroBounds(_delta);
        }

        // ── 정적 함수 ────────────────────────────────────────────────

        /// <summary>
        /// 델타 배열의 0 이 아닌 텍셀을 감싸는 사각형. 전부 0 이면 Empty.
        /// 배열이 null 이거나 길이가 TEXEL_COUNT 가 아니면 Empty.
        /// </summary>
        public static TexelRect GetNonZeroBounds(float[] delta)
        {
            if (delta == null || delta.Length != TEXEL_COUNT) return TexelRect.Empty;

            int minX = int.MaxValue, minY = int.MaxValue;
            int maxX = int.MinValue, maxY = int.MinValue;

            for (int y = 0; y < TILE_SIZE; y++)
            {
                int row = y * TILE_SIZE;
                for (int x = 0; x < TILE_SIZE; x++)
                {
                    if (delta[row + x] == 0f) continue;

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            return new TexelRect(minX, minY, maxX, maxY);   // 전부 0 이면 Min > Max → Empty
        }
    }
}