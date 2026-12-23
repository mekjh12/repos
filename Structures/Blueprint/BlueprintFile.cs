using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Structures
{
    /// <summary>
    /// # 도면 파일 (BlueprintFile)
    /// 도면 하나를 바이트로 바꾸고 되돌린다. 상태가 없다
    ///
    /// ## 형식 (little-endian)
    /// | 위치 | 이름 | 크기 |
    /// |---|---|---|
    /// | 0 | 매직 `ZBLP` | 4 |
    /// | 4 | 버전 | 4 |
    /// | 8 | 도면 번호 | 4 |
    /// | 12 | 조각 기록 크기 | 4 |
    /// | 16 | 조각 수 | 4 |
    /// | 20 | 이름의 바이트 수 | 4 |
    /// | 24 | 이름 (UTF-8) | |
    /// | 뒤 | 조각 (존 파일과 같은 28 바이트 기록) | 28 x 조각 수 |
    ///
    /// > 조각의 자리는 한 변 256 m 인 정사각형 안의 값이고, 도면의 원점은 그 가운데 (128, 128) 이다 (`Blueprint`)
    /// </summary>
    internal static class BlueprintFile
    {
        private const uint MAGIC = 0x504C425A;      // "ZBLP"
        private const int VERSION = 1;              // 형식 버전
        private const int HEADER_BYTES = 24;        // 머리말의 크기

        /// <summary>도면을 파일 내용으로 바꾼다.</summary>
        public static byte[] Encode(Blueprint blueprint)
        {
            byte[] name = Encoding.UTF8.GetBytes(blueprint.Name);
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(MAGIC);
                writer.Write(VERSION);
                writer.Write(blueprint.Id);
                writer.Write(StructureZoneFile.PIECE_BYTES);
                writer.Write(blueprint.Pieces.Count);
                writer.Write(name.Length);
                writer.Write(name);
                for (int i = 0; i < blueprint.Pieces.Count; i++) StructureZoneFile.WritePiece(writer, blueprint.Pieces[i]);
                return stream.ToArray();
            }
        }

        /// <summary>파일 내용을 도면으로 바꾼다. 형식이 맞지 않으면 null 이고 error 에 까닭이 들어간다.</summary>
        /// <param name="bytes">파일 내용</param>
        /// <param name="id">있어야 할 도면 번호</param>
        /// <param name="error">실패한 까닭. 성공이면 null</param>
        public static Blueprint Decode(byte[] bytes, int id, out string error)
        {
            error = null;
            if (bytes.Length < HEADER_BYTES) { error = "파일이 너무 짧음"; return null; }

            using (BinaryReader reader = new BinaryReader(new MemoryStream(bytes)))
            {
                if (reader.ReadUInt32() != MAGIC) { error = "도면 파일이 아님"; return null; }
                int version = reader.ReadInt32();
                if (version != VERSION) { error = $"모르는 버전 {version}"; return null; }
                if (reader.ReadInt32() != id) { error = "도면 번호가 파일 이름과 다름"; return null; }
                if (reader.ReadInt32() != StructureZoneFile.PIECE_BYTES) { error = "기록 크기가 다름"; return null; }
                int count = reader.ReadInt32();
                int nameBytes = reader.ReadInt32();
                if (count <= 0 || nameBytes < 0 || bytes.Length != HEADER_BYTES + nameBytes + (long)count * StructureZoneFile.PIECE_BYTES)
                {
                    error = "파일 크기가 다름";
                    return null;
                }

                string name = Encoding.UTF8.GetString(reader.ReadBytes(nameBytes));
                bool hasGrounded = false;
                List<Piece> pieces = new List<Piece>(count);
                for (int i = 0; i < count; i++)
                {
                    byte[] record = reader.ReadBytes(StructureZoneFile.PIECE_BYTES);
                    Piece piece = StructureZoneFile.ReadPiece(record, 0, 0, Blueprint.SPACE_SIZE, out bool isDamaged);
                    if (piece == null) { error = isDamaged ? $"{i}번째 조각의 값이 잘못됨" : $"{i}번째 조각이 모르는 부재임"; return null; }

                    hasGrounded |= piece.IsGrounded;
                    pieces.Add(piece);
                }
                if (!hasGrounded) { error = "땅에 닿은 부재가 없음"; return null; }

                Blueprint blueprint = new Blueprint(id, name, pieces);
                if (blueprint.Radius > Blueprint.MAX_RADIUS) { error = "너무 큼"; return null; }
                return blueprint;
            }
        }
    }
}