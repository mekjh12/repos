using OpenGL;
using System;

namespace Terrain.Plant
{
    /// <summary>
    /// # 밟힌 자리 (PlantTrample)
    /// 캐릭터 둘레의 포기를 눕히고, 지나간 자리는 천천히 일어서게 한다. 심은 것은 바꾸지 않고 그릴 때만 눕힌다
    /// 1. 캐릭터마다 `Press` 를 부른다. 지금 선 자리이다
    /// 2. `Update` 가 지나온 길에 자국을 남기고 오래된 것을 지운다
    /// 3. `Upload` 가 셰이더에 올린다 (`plant.vert`)
    /// </summary>
    public sealed class PlantTrample : IDisposable
    {
        private const int PRESS_FLOATS = 8;             // 자리 하나의 float 수
        private const int MAX_FEET = 16;                // 한 프레임에 눕히는 캐릭터 수
        private const int MAX_PRINTS = 48;              // 지나온 자국의 수
        private const float PRINT_STEP = 0.45f;         // 자국을 남기는 간격 (m)
        private const float HOLD_TIME = 0.5f;           // 자국이 그대로 있는 시간 (초)
        private const float RISE_TIME = 2.2f;           // 그 뒤 일어서는 데 걸리는 시간 (초)

        /// <summary>눌린 자리 하나</summary>
        private struct Mark
        {
            public Vertex3f Foot;       // 발의 자리 (월드)
            public Vertex3f Forward;    // 캐릭터가 보던 방향
            public float Radius;        // 눕히는 반지름 (m)
            public float Age;           // 밟힌 뒤의 시간 (초). 자국에만 쓴다
        }

        private readonly Mark[] _feet = new Mark[MAX_FEET];             // 지금 선 자리
        private readonly Mark[] _prints = new Mark[MAX_PRINTS];         // 지나온 자국
        private readonly float[] _data = new float[(MAX_FEET + MAX_PRINTS) * PRESS_FLOATS];     // 올릴 값
        private int _footCount;                                         // 지금 선 자리 수
        private int _printCount;                                        // 자국 수
        private uint _buffer;                                           // 올린 버퍼 (SSBO)

        /// <summary>올릴 자리 수</summary>
        public int Count => _footCount + _printCount;

        /// <summary>캐릭터 하나가 선 자리를 알린다. 프레임마다 부른다.</summary>
        /// <param name="foot">발의 자리 (월드)</param>
        /// <param name="forward">보는 방향</param>
        /// <param name="radius">눕히는 반지름 (m)</param>
        public void Press(Vertex3f foot, Vertex3f forward, float radius)
        {
            if (_footCount == MAX_FEET) return;
            _feet[_footCount++] = new Mark { Foot = foot, Forward = forward, Radius = radius };
        }

        /// <summary>앞 프레임의 자리를 비우고 자국을 늙게 한다. `Press` 보다 먼저 부른다.</summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        public void Update(float duration)
        {
            for (int i = _printCount - 1; i >= 0; i--)
            {
                _prints[i].Age += duration;
                if (_prints[i].Age > HOLD_TIME + RISE_TIME) _prints[i] = _prints[--_printCount];
            }
            for (int i = 0; i < _footCount; i++) LeavePrint(ref _feet[i]);
            _footCount = 0;
        }

        /// <summary>자리를 버퍼에 올려 묶고 그 수를 돌려준다. (GL 컨텍스트 필요)</summary>
        /// <param name="binding">SSBO 바인딩</param>
        public int Upload(uint binding)
        {
            int count = 0;
            for (int i = 0; i < _footCount; i++) Write(count++, ref _feet[i], 1.0f);
            for (int i = 0; i < _printCount; i++)
            {
                float t = Math.Max(0.0f, Math.Min(1.0f, (_prints[i].Age - HOLD_TIME) / RISE_TIME));
                Write(count++, ref _prints[i], 1.0f - t * t * (3.0f - 2.0f * t));
            }

            // 비어 있어도 버퍼는 묶어 둔다 (셰이더가 선언한 버퍼이므로)
            if (_buffer == 0) _buffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _buffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)(Math.Max(count, 1) * PRESS_FLOATS * sizeof(float)), _data, BufferUsage.StreamDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, binding, _buffer);
            return count;
        }

        public void Dispose()
        {
            if (_buffer != 0) Gl.DeleteBuffers(_buffer);
            _buffer = 0;
        }

        /// <summary>발 가까이에 자국이 있으면 새로 밟힌 것으로 하고, 없으면 하나 남긴다. 자리가 없으면 가장 오래된 것을 바꾼다.</summary>
        private void LeavePrint(ref Mark foot)
        {
            int oldest = 0;
            bool isNear = false;
            for (int i = 0; i < _printCount; i++)
            {
                float dx = _prints[i].Foot.x - foot.Foot.x;
                float dy = _prints[i].Foot.y - foot.Foot.y;
                float dz = _prints[i].Foot.z - foot.Foot.z;
                if (dx * dx + dy * dy + dz * dz < PRINT_STEP * PRINT_STEP)
                {
                    _prints[i].Age = 0.0f;
                    isNear = true;
                }
                if (_prints[i].Age > _prints[oldest].Age) oldest = i;
            }
            if (isNear) return;

            int index = _printCount < MAX_PRINTS ? _printCount++ : oldest;
            _prints[index] = foot;
            _prints[index].Age = 0.0f;
        }

        private void Write(int index, ref Mark mark, float strength)
        {
            int k = index * PRESS_FLOATS;
            _data[k] = mark.Foot.x;
            _data[k + 1] = mark.Foot.y;
            _data[k + 2] = mark.Foot.z;
            _data[k + 3] = mark.Radius;
            _data[k + 4] = mark.Forward.x;
            _data[k + 5] = mark.Forward.y;
            _data[k + 6] = strength;
        }
    }
}