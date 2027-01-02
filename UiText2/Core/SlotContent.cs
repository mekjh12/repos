using OpenGL;

namespace UiText2
{
    /// <summary>
    /// 칸 하나의 내용물 묶음. 칸끼리 통째로 복사·교환하는 데 쓴다 (드래그 앤 드롭).
    /// 단축키 글자(KeyLabel)는 칸 "위치"에 속하므로 포함하지 않는다. 문자열은 참조만 복사하므로 힙 할당이 없다.
    /// </summary>
    public struct SlotContent
    {
        public int ItemId;            // 아이템 종류 번호 (0 = 비어 있음). 의미는 호스트가 정한다
        public uint IconTexture;      // 아이콘 텍스처 id (0 = 없음)
        public Vertex4f IconColor;    // 텍스처가 없을 때 칠하는 색
        public string IconLabel;      // 텍스처가 없을 때 쓰는 짧은 글자
        public string Caption;        // 아이콘 아래에 쓰는 이름 (null 이나 빈 글자 = 없음. 그때는 아이콘이 칸을 채운다)
        public int Count;             // 수량
        public float Cooldown;        // 쿨다운 남은 비율 0~1
        public string Tooltip;        // 툴팁 글자

        /// <summary>비어 있는 내용물인가 (ItemId 가 0 이고 아이콘 텍스처도 글자도 없음).</summary>
        public bool IsEmpty
        {
            get { return ItemId == 0 && IconTexture == 0 && string.IsNullOrEmpty(IconLabel); }
        }
    }
}