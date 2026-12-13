using Physics.Mathematics;
using System;

namespace Physics
{
    /// <summary>
    /// # 그리드 셀 (GridCell)
    /// 그리드의 한 칸. 이 칸에 걸친 강체의 항목을 **동적 목록**과 **정적 목록** 두 개로 나눠 담는다
    ///
    /// ## 두 목록
    /// | 목록 | 담는 것 | 채우는 때 |
    /// |---|---|---|
    /// | 동적 목록 | 동적·키네마틱 강체 | 매 갱신 비우고 다시 채운다 (`Add`, `Clear`) |
    /// | 정적 목록 | 정적 강체 | 등록할 때 한 번 넣고 제거할 때만 뺀다 (`AddStatic`, `RemoveStatic`) |
    ///
    /// ## 동작
    /// 1. 항목 배열을 한 번 확보한 뒤 계속 재사용한다 -> 매 갱신 `Clear`/`Add` 를 반복해도 힙 할당이 없다
    /// 2. 용량이 모자랄 때만 배열을 두 배로 늘린다
    /// 3. 항목에는 강체와 함께 AABB 복사본, 셀 범위의 시작 인덱스, 몸체 종류가 들어 있다 -> 넓은 단계가 강체 객체를 따라가지 않고 이 배열만 읽는다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `DynamicCount` | 동적 목록의 항목 수 |
    /// | `DynamicEntries` | 동적 항목 배열 (유효한 항목은 0 ~ DynamicCount-1) |
    /// | `StaticCount` | 정적 목록의 항목 수 |
    /// | `StaticEntries` | 정적 항목 배열 (유효한 항목은 0 ~ StaticCount-1) |
    /// | `this[index]` | index 번째 동적 항목의 강체 |
    ///
    /// ---
    /// > 참고: Broad Phase Collision Detection Using Spatial Partitioning (Build New Games)
    /// > `Clear` 는 동적 목록만 비운다. 정적 목록은 그대로 둔다
    /// ! 항목 배열은 용량이 늘어나면 새 배열로 바뀐다. 참조를 오래 들고 있으면 안 된다
    /// ! `Remove`, `RemoveStatic` 은 순서를 유지하려고 뒤의 항목을 당기므로 항목 수에 비례해 느리다
    /// </summary>
    public class GridCell
    {
        const int INITIAL_CAPACITY = 8;          // 동적 목록이 처음 확보하는 항목 수
        const int INITIAL_STATIC_CAPACITY = 4;   // 정적 목록이 처음 확보하는 항목 수 (정적 강체는 드물다)

        /// <summary>
        /// 셀에 담기는 항목. 강체와 함께 AABB 복사본, 셀 범위의 시작 인덱스, 몸체 종류를 들고 있다.
        /// </summary>
        public struct Entry
        {
            public RigidBody Body;   // 강체
            public Aabb Box;         // 분배 시점의 AABB 복사본
            public int MinX;         // 강체가 걸친 셀 범위의 최소 x 인덱스
            public int MinY;         // 강체가 걸친 셀 범위의 최소 y 인덱스
            public BodyType Type;    // 몸체 종류 (강체 객체를 따라가지 않고 판별하려고 복사해 둔다)
        }

        Entry[] _dynamicEntries;   // 동적 항목 배열 (용량만큼 확보, 재사용. Array.Resize 가 ref 를 받으므로 필드로 둔다)
        Entry[] _staticEntries;    // 정적 항목 배열 (용량만큼 확보, 재사용)

        /// <summary>동적 목록의 항목(강체) 수</summary>
        public int DynamicCount { get; private set; }

        /// <summary>정적 목록의 항목(강체) 수</summary>
        public int StaticCount { get; private set; }

        /// <summary>동적 항목 배열. 유효한 항목은 0 ~ DynamicCount-1 이다. (핫 경로에서 ref 로 읽기 위해 노출한다.)</summary>
        public Entry[] DynamicEntries => _dynamicEntries;

        /// <summary>정적 항목 배열. 유효한 항목은 0 ~ StaticCount-1 이다. (핫 경로에서 ref 로 읽기 위해 노출한다.)</summary>
        public Entry[] StaticEntries => _staticEntries;

        /// <summary>index 번째 동적 항목의 강체</summary>
        public RigidBody this[int index] => _dynamicEntries[index].Body;

        /// <summary>
        /// 생성자
        /// </summary>
        public GridCell()
        {
            _dynamicEntries = new Entry[INITIAL_CAPACITY];
            _staticEntries = new Entry[INITIAL_STATIC_CAPACITY];
        }

        /// <summary>
        /// 동적 목록에 강체(동적·키네마틱)를 추가한다. 용량이 모자라면 배열을 두 배로 늘린다.
        /// </summary>
        /// <param name="body">강체</param>
        /// <param name="box">분배 시점의 AABB</param>
        /// <param name="minX">강체가 걸친 셀 범위의 최소 x 인덱스</param>
        /// <param name="minY">강체가 걸친 셀 범위의 최소 y 인덱스</param>
        public void Add(RigidBody body, Aabb box, int minX, int minY)
        {
            if (DynamicCount == _dynamicEntries.Length)
            {
                Array.Resize(ref _dynamicEntries, _dynamicEntries.Length * 2);
            }

            _dynamicEntries[DynamicCount].Body = body;
            _dynamicEntries[DynamicCount].Box = box;
            _dynamicEntries[DynamicCount].MinX = minX;
            _dynamicEntries[DynamicCount].MinY = minY;
            _dynamicEntries[DynamicCount].Type = body.BodyType;
            DynamicCount++;
        }

        /// <summary>
        /// 정적 목록에 강체를 추가한다. 용량이 모자라면 배열을 두 배로 늘린다.
        /// - 등록할 때 한 번만 부른다
        /// </summary>
        /// <param name="body">정적 강체</param>
        /// <param name="box">등록 시점의 AABB</param>
        /// <param name="minX">강체가 걸친 셀 범위의 최소 x 인덱스</param>
        /// <param name="minY">강체가 걸친 셀 범위의 최소 y 인덱스</param>
        public void AddStatic(RigidBody body, Aabb box, int minX, int minY)
        {
            if (StaticCount == _staticEntries.Length)
            {
                Array.Resize(ref _staticEntries, _staticEntries.Length * 2);
            }

            _staticEntries[StaticCount].Body = body;
            _staticEntries[StaticCount].Box = box;
            _staticEntries[StaticCount].MinX = minX;
            _staticEntries[StaticCount].MinY = minY;
            _staticEntries[StaticCount].Type = BodyType.Static;
            StaticCount++;
        }

        /// <summary>
        /// 동적 목록에서 강체를 제거한다. 없으면 아무것도 하지 않는다.
        /// - 뒤의 항목을 앞으로 당겨 순서를 유지한다
        /// </summary>
        /// <param name="body">제거할 강체</param>
        public void Remove(RigidBody body)
        {
            for (int i = 0; i < DynamicCount; i++)
            {
                if (_dynamicEntries[i].Body != body) continue;

                Array.Copy(_dynamicEntries, i + 1, _dynamicEntries, i, DynamicCount - i - 1);

                DynamicCount--;
                _dynamicEntries[DynamicCount] = default(Entry);
                return;
            }
        }

        /// <summary>
        /// 정적 목록에서 강체를 제거한다. 없으면 아무것도 하지 않는다.
        /// - 뒤의 항목을 앞으로 당겨 순서를 유지한다
        /// </summary>
        /// <param name="body">제거할 정적 강체</param>
        public void RemoveStatic(RigidBody body)
        {
            for (int i = 0; i < StaticCount; i++)
            {
                if (_staticEntries[i].Body != body) continue;

                Array.Copy(_staticEntries, i + 1, _staticEntries, i, StaticCount - i - 1);

                StaticCount--;
                _staticEntries[StaticCount] = default(Entry);
                return;
            }
        }

        /// <summary>
        /// 동적 목록의 항목을 모두 제거한다. 배열은 남기고 강체 참조만 비운다.
        /// ! 정적 목록은 비우지 않는다
        /// </summary>
        public void Clear()
        {
            Array.Clear(_dynamicEntries, 0, DynamicCount);
            DynamicCount = 0;
        }
    }
}