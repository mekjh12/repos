using OpenGL;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 바위 둘레의 물살 (RiverWakes)
    /// 물에 박혀 수면 위로 나온 바위와 기둥을 찾아, 그 둘레의 거품과 하류로 뻗는 꼬리를 그린다 (`RiverWake.frag`)
    ///
    /// - 저절로 난 바위와 놓은 바위, 기둥, 다리(디딤돌, 섶다리의 다리)를 함께 본다
    /// - 캐릭터 둘레의 존 아홉 개만 본다. 존이 바뀌었는지는 `StructureZone.Version` 으로 안다
    /// - 바위 하나가 네모 하나이다. 한 번에 모두 그린다
    /// > 가려졌는지는 셰이더가 G-버퍼의 깊이로 본다. 바위에 가려지는 것도 이것으로 된다
    /// </summary>
    internal sealed class RiverWakes : IDisposable
    {
        private const int RADIUS = 1;                       // 살피는 거리 (존). 셰이더의 uFade 는 존 하나보다 짧아야 한다
        private const int FLOATS = 8;                       // 물살 하나의 float 수: 자리 3, 반지름, 흐름 2, 수면의 비탈, 난수
        private const float AWASH = 0.10f;                  // 수면 밑으로 이만큼 잠긴 바위까지 물살을 만든다 (m)
        private const float MIN_RADIUS = 0.12f;             // 가장 작은 반지름 (m)
        private const float LEG_SPREAD = 0.36f;             // 섶다리의 가운데에서 통나무까지 (다리의 폭에 대한 비율)
        private const float LEG_RADIUS = 0.13f;             // 통나무 둘레의 물살의 반지름 (m)
        private const float FALL_REACH = 4.0f;              // 수면의 비탈을 재는 거리 (m)

        private readonly StructureStore _store;             // 놓은 바위와 기둥
        private readonly int _zoneSize;                     // 존 한 변 (m)
        private readonly RiverWakeShader _shader;           // 물살 셰이더
        private readonly uint _vao;                         // 꼭짓점 배열
        private readonly uint _buffer;                      // 물살의 버퍼
        private readonly List<float> _wakes = new List<float>();        // 올릴 물살 (재사용)
        private int _stamp;                                 // 마지막으로 올린 때의 둘레 (`GetStamp`)

        /// <summary>그리는 물살의 수</summary>
        public int Count { get; private set; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="store">구조물 저장소. 저절로 난 바위(`Wild`)도 여기서 읽는다</param>
        public RiverWakes(string projectPath, StructureStore store)
        {
            const int STRIDE = FLOATS * sizeof(float);
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _zoneSize = store.ZoneSize;
            _shader = new RiverWakeShader(projectPath);
            _vao = Gl.GenVertexArray();
            _buffer = Gl.GenBuffer();
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            for (uint i = 0; i < 2; i++)
            {
                Gl.VertexAttribPointer(i, 4, VertexAttribType.Float, false, STRIDE, (IntPtr)(i * 4 * sizeof(float)));
                Gl.EnableVertexAttribArray(i);
                Gl.VertexAttribDivisor(i, 1);
            }
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        /// <summary>둘레의 바위가 바뀌었으면 물살을 새로 올린다. 매 프레임 부른다.</summary>
        /// <param name="map">강의 지도</param>
        /// <param name="centerX">캐릭터의 존 X</param>
        /// <param name="centerY">캐릭터의 존 Y</param>
        public void Update(RiverMap map, int centerX, int centerY)
        {
            int stamp = GetStamp(map, centerX, centerY);
            if (stamp == _stamp) return;

            _stamp = stamp;
            _wakes.Clear();
            for (int y = centerY - RADIUS; y <= centerY + RADIUS; y++)
            {
                for (int x = centerX - RADIUS; x <= centerX + RADIUS; x++)
                {
                    if (map.Find(x, y) == null) continue;
                    Collect(map, _store.FindZone(x, y));
                    Collect(map, _store.Wild?.FindZone(x, y));
                }
            }
            Count = _wakes.Count / FLOATS;
            if (Count == 0) return;

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            StructureInstanceBuffer.SetData(BufferTarget.ArrayBuffer, _wakes.ToArray(), _wakes.Count * sizeof(float), BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        /// <summary>물살을 그린다. 수면 위에 알파로 덮으므로 수면 뒤에 부른다.</summary>
        /// <param name="depth">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="ripple">잔물결과 거품의 무늬</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        /// <param name="time">시계 (초)</param>
        public void Render(uint depth, uint ripple, uint airLut, int width, int height, float time)
        {
            if (Count == 0) return;

            _shader.Bind();
            _shader.LoadFrame(depth, ripple, airLut, width, height, time);
            Gl.BindVertexArray(_vao);
            Gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, Count);
            _shader.Unbind();
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            _shader.Dispose();
            Gl.DeleteVertexArrays(_vao);
            Gl.DeleteBuffers(_buffer);
        }

        /// <summary>둘레의 바위를 섞은 값. 존을 읽거나 치우거나 고치면 달라진다</summary>
        private int GetStamp(RiverMap map, int centerX, int centerY)
        {
            int stamp = map.GetHashCode();
            unchecked
            {
                stamp = (stamp * 31 + centerX) * 31 + centerY;
                for (int y = centerY - RADIUS; y <= centerY + RADIUS; y++)
                {
                    for (int x = centerX - RADIUS; x <= centerX + RADIUS; x++)
                    {
                        StructureZone zone = _store.FindZone(x, y), wild = _store.Wild?.FindZone(x, y);
                        stamp = stamp * 31 + (zone == null ? 0 : zone.GetHashCode() * 31 + zone.Version);
                        stamp = stamp * 31 + (wild == null ? 0 : wild.GetHashCode() * 31 + wild.Version);
                    }
                }
            }
            return stamp;
        }

        /// <summary>존의 바위와 기둥 가운데 물 위로 나온 것을 담는다.</summary>
        private void Collect(RiverMap map, StructureZone zone)
        {
            if (zone == null) return;
            foreach (Piece piece in zone.Pieces)
            {
                if (!piece.Kind.IsRock && piece.Kind.Role != PieceRole.Post && piece.Kind.Role != PieceRole.Bridge) continue;

                float x = piece.ZoneX * (float)_zoneSize + piece.LocalX, y = piece.ZoneY * (float)_zoneSize + piece.LocalY;
                if (!map.TrySample(x, y, _zoneSize, out float level, out Vertex2f flow, out float shore) || shore > piece.Radius) continue;
                if (piece.TopZ < level - AWASH || piece.BottomZ > level) continue;

                float speed = (float)Math.Sqrt(flow.x * flow.x + flow.y * flow.y), fall = 0.0f;
                if (speed > 1.0e-3f && map.TrySample(x + flow.x / speed * FALL_REACH, y + flow.y / speed * FALL_REACH, _zoneSize, out float lower, out _, out _))
                    fall = (lower - level) / FALL_REACH;
                if (piece.Kind != PieceKind.BridgeLeg)
                {
                    AddWake(x, y, level, GetRadius(piece, level), flow, fall);
                    continue;
                }

                // 섶다리의 다리는 통나무 두 개이다
                float side = piece.Depth * LEG_SPREAD, sin = (float)Math.Sin(piece.Yaw), cos = (float)Math.Cos(piece.Yaw);
                AddWake(x - sin * side, y + cos * side, level, LEG_RADIUS, flow, fall);
                AddWake(x + sin * side, y - cos * side, level, LEG_RADIUS, flow, fall);
            }
        }

        private void AddWake(float x, float y, float level, float radius, Vertex2f flow, float fall)
        {
            _wakes.Add(x);
            _wakes.Add(y);
            _wakes.Add(level);
            _wakes.Add(radius);
            _wakes.Add(flow.x);
            _wakes.Add(flow.y);
            _wakes.Add(fall);
            _wakes.Add(RockPlanner.Hash((int)Math.Floor(x * 8.0f), (int)Math.Floor(y * 8.0f), 0, 77));
        }

        /// <summary>수면에서 잘린 자리와 넓이가 같은 원의 반지름 (m). 기둥은 두께의 절반이다</summary>
        private static float GetRadius(Piece piece, float level)
        {
            const int SAMPLES = 14;     // 바위를 살피는 칸의 한 변의 수
            if (!piece.Kind.IsRock) return Math.Max(MIN_RADIUS, (piece.Width + piece.Depth) * 0.25f);

            RockShape shape = RockShape.Of(piece.Kind);
            float cut = (level - piece.TopZ) / piece.Scale;         // 바위 좌표에서 수면의 높이
            int count = 0;
            for (int y = 0; y < SAMPLES; y++)
                for (int x = 0; x < SAMPLES; x++)
                    if (shape.GetHeight(((x + 0.5f) / SAMPLES - 0.5f) * piece.Kind.Width, ((y + 0.5f) / SAMPLES - 0.5f) * piece.Kind.Depth) >= cut) count++;
            return Math.Max(MIN_RADIUS, (float)Math.Sqrt(count * piece.Width * piece.Depth / (SAMPLES * SAMPLES * Math.PI)));
        }
    }
}
