using OpenGL;
using System;

namespace Landscape
{
    /// <summary>
    /// # 물을 그리지 않는 배의 속 (RiverHulls)
    /// 이번 프레임에 떠 있는 배의 속을 모아 두었다가 수면과 물살 셰이더에 올린다 (`inc_water_hull.glsl`)
    ///
    /// - 배를 아는 쪽이 매 프레임 `Add` 로 넣고, 강을 다 그린 `RiverRenderer` 가 `Clear` 로 비운다
    /// - 자리는 월드 좌표로 받고, 올릴 때 카메라 상대 자리로 바꾼다
    ///
    /// ! `CAPACITY` 를 넘는 것은 버린다. 가까운 것부터 넣어야 한다
    /// </summary>
    public sealed class RiverHulls
    {
        /// <summary>한 번에 가리는 배의 수</summary>
        public const int CAPACITY = 8;

        private readonly Vertex4f[] _places = new Vertex4f[CAPACITY];      // 한가운데의 수면 (월드), w = 앞으로 1 m 갈 때 오르는 높이
        private readonly Vertex4f[] _shapes = new Vertex4f[CAPACITY];      // 앞쪽 xy, 길이의 절반, 안너비의 절반

        /// <summary>넣은 수</summary>
        public int Count { get; private set; }

        /// <summary>배 하나의 속을 넣는다</summary>
        /// <param name="center">한가운데의 수면 (월드)</param>
        /// <param name="yaw">앞이 보는 방향 (라디안)</param>
        /// <param name="pitch">앞이 들린 각 (도)</param>
        /// <param name="halfLength">속 길이의 절반 (m)</param>
        /// <param name="halfWidth">가운데 속 너비의 절반 (m)</param>
        public void Add(Vertex3f center, float yaw, float pitch, float halfLength, float halfWidth)
        {
            if (Count >= CAPACITY) return;

            _places[Count] = new Vertex4f(center.x, center.y, center.z, (float)Math.Tan(pitch * Math.PI / 180.0));
            _shapes[Count] = new Vertex4f((float)Math.Cos(yaw), (float)Math.Sin(yaw), halfLength, halfWidth);
            Count++;
        }

        /// <summary>모두 비운다</summary>
        public void Clear() => Count = 0;

        /// <summary>바인딩한 셰이더에 올린다</summary>
        /// <param name="eye">카메라 자리 (월드)</param>
        /// <param name="locCount">uHullCount 위치</param>
        /// <param name="locPlaces">uHullPlace 의 칸마다의 위치</param>
        /// <param name="locShapes">uHullShape 의 칸마다의 위치</param>
        internal void Load(Vertex3f eye, int locCount, int[] locPlaces, int[] locShapes)
        {
            Gl.Uniform1(locCount, Count);
            for (int i = 0; i < Count; i++)
            {
                Vertex4f place = _places[i], shape = _shapes[i];
                Gl.Uniform4(locPlaces[i], place.x - eye.x, place.y - eye.y, place.z - eye.z, place.w);
                Gl.Uniform4(locShapes[i], shape.x, shape.y, shape.z, shape.w);
            }
        }
    }
}
