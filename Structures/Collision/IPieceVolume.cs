namespace Structures
{
    /// <summary>
    /// # 부재의 속 모양 (IPieceVolume)
    /// 상자로 볼 수 없는 부재(지붕)의 속을 알려 준다. `PieceKind.Volume` 에 담기고 `StructureSight` 가 묻는다
    /// </summary>
    public interface IPieceVolume
    {
        /// <summary>크기 밖으로 나온 길이 (m)</summary>
        float Overhang { get; }

        /// <summary>몸체의 아랫면(`Piece.BottomZ`)보다 아래로 처지는 길이 (m)</summary>
        float Droop { get; }

        /// <summary>점이 속인가</summary>
        /// <param name="piece">조각</param>
        /// <param name="x">조각의 가운데에서 가로 방향 거리 (m)</param>
        /// <param name="y">조각의 가운데에서 세로 방향 거리 (m)</param>
        /// <param name="z">높이 (`Piece.TopZ` 와 같은 기준)</param>
        /// <param name="margin">겉에서 떨어져 있을 거리 (m)</param>
        bool IsInside(Piece piece, float x, float y, float z, float margin);
    }
}
