namespace Structures
{
    /// <summary>GPU 버퍼에 존 단위로 올리는 내용. 저장소의 존(`StructureZone`)과 먼 존(`StructureFarZone`)이 있다.</summary>
    internal interface IStructureContent
    {
        /// <summary>존 X</summary>
        int ZoneX { get; }

        /// <summary>존 Y</summary>
        int ZoneY { get; }

        /// <summary>내용이 바뀔 때마다 달라지는 값</summary>
        int Version { get; }

        /// <summary>그릴 조각 수</summary>
        int DrawCount { get; }
    }
}