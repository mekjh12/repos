using Physics.Mathematics;
using System;

namespace Physics.Collision
{
    /// <summary>
    /// 그리드의 셀.<br/>
    /// 항목 배열을 한 번 확보한 뒤 계속 재사용하므로, 매 스텝 Clear/Add를 반복해도 힙 할당이 없다.
    /// (용량이 모자랄 때만 두 배로 늘린다.)<br/>
    /// [참고] Broad Phase Collision Detection Using Spatial Partitioning - Build New Games
    /// </summary>
    public class GridCell
    {
        const int INITIAL_CAPACITY = 8;   // 셀이 처음 확보하는 항목 수 (큰 평면이 모든 셀에 들어가므로 4로는 금방 모자란다)

        /// <summary>
        /// 셀에 담기는 항목. 강체와 함께 AABB 복사본과 셀 범위의 시작 인덱스를 들고 있어서
        /// 넓은 단계에서 강체 객체를 따라가지 않고 이 배열만 읽는다.
        /// </summary>
        public struct Entry
        {
            public RigidBody Body;   // 강체
            public Aabb Box;         // 분배 시점의 AABB 복사본
            public int MinX;         // 강체가 걸친 셀 범위의 최소 x 인덱스
            public int MinY;         // 강체가 걸친 셀 범위의 최소 y 인덱스
        }

        Entry[] _entries;   // 항목 배열 (용량만큼 확보, 재사용)
        int _count;         // 현재 항목 수

        /// <summary>
        /// 셀의 강체 갯수
        /// </summary>
        public int Count => _count;

        /// <summary>
        /// 항목 배열. 유효한 항목은 0 ~ Count-1 이다. (핫 경로에서 ref로 읽기 위해 노출한다.)
        /// </summary>
        public Entry[] Entries => _entries;

        /// <summary>
        /// 인덱싱
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public RigidBody this[int index]
        {
            get => _entries[index].Body;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        public GridCell()
        {
            _entries = new Entry[INITIAL_CAPACITY];
        }

        /// <summary>
        /// 셀에 강체를 추가한다. (셀 범위 정보가 없는 단순 추가)
        /// </summary>
        /// <param name="body"></param>
        public void Add(RigidBody body)
        {
            Add(body, body.AABB, 0, 0);
        }

        /// <summary>
        /// 셀에 강체를 추가한다.
        /// </summary>
        /// <param name="body">강체</param>
        /// <param name="box">분배 시점의 AABB</param>
        /// <param name="minX">강체가 걸친 셀 범위의 최소 x 인덱스</param>
        /// <param name="minY">강체가 걸친 셀 범위의 최소 y 인덱스</param>
        public void Add(RigidBody body, Aabb box, int minX, int minY)
        {
            if (_count == _entries.Length)
            {
                Array.Resize(ref _entries, _entries.Length * 2);
            }

            _entries[_count].Body = body;
            _entries[_count].Box = box;
            _entries[_count].MinX = minX;
            _entries[_count].MinY = minY;
            _count++;
        }

        /// <summary>
        /// 셀에 강체를 제거한다.
        /// </summary>
        /// <param name="body"></param>
        public void Remove(RigidBody body)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_entries[i].Body != body) continue;

                // 뒤의 항목을 앞으로 당겨 순서를 유지한다.
                for (int j = i + 1; j < _count; j++)
                {
                    _entries[j - 1] = _entries[j];
                }

                _count--;
                _entries[_count] = default(Entry);
                return;
            }
        }

        /// <summary>
        /// 셀의 강체를 모두 제거한다. 배열은 남기고 강체 참조만 비운다.
        /// </summary>
        public void Clear()
        {
            Array.Clear(_entries, 0, _count);
            _count = 0;
        }
    }
}