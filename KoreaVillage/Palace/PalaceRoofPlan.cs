using OpenGL;
using Structures;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>궁 지붕의 모양</summary>
    public enum PalaceRoofForm
    {
        Paljak,     // 팔작. 옆에 세모난 합각이 선다. 전각
        Ujingak,    // 우진각. 네 면이 끝까지 흐른다. 정사각형이면 사모지붕이 된다. 문루와 정자
        Matbae,     // 맞배. 앞뒤로만 흐른다. 회랑과 작은 전각
        TwoStory    // 이층. 처마를 한 겹 두르고 위층의 벽과 공포, 지붕까지 한 번에 올린다. 정전
    }

    /// <summary>
    /// # 짜 놓은 궁 지붕 (PalaceRoofPlan)
    /// `PalaceRoofPlanner` 가 만든다. 조각을 저장소에 더하는 것은 부르는 쪽이 한다
    /// </summary>
    public sealed class PalaceRoofPlan
    {
        /// <summary>놓을 조각</summary>
        public List<Piece> Pieces { get; } = new List<Piece>();

        /// <summary>미리 보여 줄 윤곽선. 두 점씩 한 줄이다 (월드)</summary>
        public List<Vertex3f> Outline { get; } = new List<Vertex3f>();

        /// <summary>용마루 방향의 기둥 줄 사이 (m)</summary>
        public float Width { get; internal set; }

        /// <summary>앞뒤의 기둥 줄 사이 (m)</summary>
        public float Depth { get; internal set; }

        /// <summary>가장 높은 곳 (월드)</summary>
        public float TopZ { get; internal set; }

        /// <summary>모양의 이름</summary>
        public static string GetName(PalaceRoofForm form)
        {
            switch (form)
            {
                case PalaceRoofForm.Paljak: return "팔작지붕";
                case PalaceRoofForm.Ujingak: return "우진각지붕";
                case PalaceRoofForm.Matbae: return "맞배지붕";
                default: return "이층 팔작";
            }
        }
    }
}
