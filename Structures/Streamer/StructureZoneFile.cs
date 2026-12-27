using Common;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Structures
{
    /// <summary>
    /// # 구조물 존 파일 (StructureZoneFile)
    /// 존 하나의 구조물을 바이트로 바꾸고, 파일로 읽고 쓴다. 상태가 없어 어느 스레드에서나 부를 수 있다
    ///
    /// ## 파일
    /// `{폴더}\r_{rx}_{ry}\zone_{zx}_{zy}.struct` (little-endian). 폴더 하나에 파일이 너무 많지 않게 리전으로 나눈다
    ///
    /// | 위치 | 이름 | 크기 |
    /// |---|---|---|
    /// | 0 | 매직 `ZSTR` | 4 |
    /// | 4 | 파일 버전 | 4 |
    /// | 8 | 존 X, 존 Y | 8 |
    /// | 16 | 존 크기 (m) | 4 |
    /// | 20 | 원본 고도 pack 의 크기, 수정 시각 | 16 |
    /// | 36 | 예약 | 4 |
    /// | 40 | 본문 | |
    ///
    /// ## 본문 (나중에 만들 원본 pack 의 항목과 같은 형식)
    /// 1. 머리말 20 바이트: 버전 u16, 건물 기록 크기 u16, 조각 기록 크기 u16, 예약 u16, 지운 수 u32, 건물 수 u32, 조각 수 u32
    /// 2. 원본에서 지운 번호 (u32 x 지운 수). 저절로 난 바위 가운데 지운 것이다 (`RockField`)
    /// 3. 건물 (32 바이트 x 건물 수): 번호 u32, 도면 번호 u32, LocalX, LocalY, BaseZ, BottomZ, Yaw (f32), 표시 u32 (`Building.Flags`)
    /// 4. 조각 (28 바이트 x 조각 수): 번호 u32, 종류 u16, 표시 u8, 크기 u8 (%, 0 = 100), LocalX, LocalY, TopZ, BottomZ, Yaw (f32)
    ///    - 바위는 BottomZ 의 자리에 기울기를 적는다 (`PackTilt`). 바닥 높이는 꼭대기와 크기에서 나온다
    ///
    /// ---
    /// > 모르는 종류의 조각, 도면을 찾을 수 없는 건물은 그대로 보관했다가 다시 쓴다 (`StructureZone`)
    /// > 임시 파일에 쓴 뒤 바꾸므로 쓰는 도중에 꺼져도 앞의 파일이 남는다
    /// </summary>
    public static class StructureZoneFile
    {
        public const int BUILDING_BYTES = 32;               // 건물 기록 하나의 크기
        public const int PIECE_BYTES = 28;                  // 조각 기록 하나의 크기

        private const uint MAGIC = 0x5254535A;              // "ZSTR"
        private const int FILE_VERSION = 1;                 // 파일 머리말의 버전
        private const int BODY_VERSION = 1;                 // 본문의 버전
        private const int FILE_HEADER_BYTES = 40;           // 파일 머리말의 크기
        private const int BODY_HEADER_BYTES = 20;           // 본문 머리말의 크기
        private const byte FLAG_GROUNDED = 1;               // 조각 표시: 땅까지 기초가 내려간다
        private const byte FLAG_GENERATED = 2;              // 조각 표시: 마을 만들기가 놓았다 (`Piece.IsGenerated`)
        private const byte FLAG_DOOR_FLIPPED = 4;           // 조각 표시: 문이 처음과 반대로 되어 있다 (`Piece.IsDoorFlipped`)
        private const float TILT_BASE = -100000.0f;         // 바위의 기울기를 적을 때 빼는 기준. 바닥 높이는 꼭대기보다 낮아야 읽을 때 걸러지지 않는다
        private const string EXTENSION = ".struct";         // 확장자
        private const string TEMP_EXTENSION = ".tmp";       // 쓰는 중인 파일의 확장자
        private const string BAD_EXTENSION = ".bad";        // 읽지 못한 파일에 덧붙이는 확장자

        /// <summary>원본 고도 pack 의 크기와 수정 시각. 맵을 다시 구웠는지 알아보는 데 쓴다</summary>
        public struct PackSignature
        {
            public long Size;   // 크기 (바이트). 파일이 없으면 0
            public long Time;   // 수정 시각 (UTC ticks)
        }

        /// <summary>존 파일의 경로</summary>
        public static string GetPath(string folder, int zoneX, int zoneY)
        {
            const int ZONES_PER_REGION = Constants.TERRAIN_REGION_SIZE / Constants.TERRAIN_ZONE_SIZE;

            int regionX = (int)Math.Floor(zoneX / (double)ZONES_PER_REGION);
            int regionY = (int)Math.Floor(zoneY / (double)ZONES_PER_REGION);
            return Path.Combine(folder,
                string.Format(CultureInfo.InvariantCulture, "r_{0}_{1}", regionX, regionY),
                string.Format(CultureInfo.InvariantCulture, "zone_{0}_{1}{2}", zoneX, zoneY, EXTENSION));
        }

        /// <summary>폴더에 있는 존 파일의 번호를 모두 모은다.</summary>
        public static void CollectZones(string folder, ICollection<(int x, int y)> output)
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                foreach (string path in Directory.EnumerateFiles(folder, "zone_*" + EXTENSION, SearchOption.AllDirectories))
                {
                    string[] parts = Path.GetFileNameWithoutExtension(path).Split('_');
                    if (parts.Length == 3 && int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int zoneX)
                        && int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int zoneY)) output.Add((zoneX, zoneY));
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine($"[Structure] 저장 폴더를 읽지 못함: {folder}  {ex.Message}");
            }
        }

        /// <summary>고도 pack 의 서명을 만든다. 파일이 없거나 읽을 수 없으면 0 이다.</summary>
        public static PackSignature MakeSignature(string packPath)
        {
            PackSignature signature = new PackSignature();
            try
            {
                FileInfo info = new FileInfo(packPath);
                if (info.Exists)
                {
                    signature.Size = info.Length;
                    signature.Time = info.LastWriteTimeUtc.Ticks;
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine($"[Structure] 고도 pack 정보를 읽지 못함: {ex.Message}");
            }
            return signature;
        }

        /// <summary>존을 파일 내용으로 바꾼다.</summary>
        public static byte[] Encode(StructureZone zone, int zoneSize, PackSignature signature)
        {
            int unknownCount = zone.UnknownPieces.Length / PIECE_BYTES;
            int unknownBuildingCount = zone.UnknownBuildings.Length / BUILDING_BYTES;
            int size = FILE_HEADER_BYTES + BODY_HEADER_BYTES + zone.RemovedIds.Length * sizeof(uint)
                + zone.UnknownBuildings.Length + zone.Buildings.Count * BUILDING_BYTES + zone.UnknownPieces.Length + zone.Pieces.Count * PIECE_BYTES;

            using (MemoryStream stream = new MemoryStream(size))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(MAGIC);
                writer.Write(FILE_VERSION);
                writer.Write(zone.ZoneX);
                writer.Write(zone.ZoneY);
                writer.Write(zoneSize);
                writer.Write(signature.Size);
                writer.Write(signature.Time);
                writer.Write(0);

                writer.Write((ushort)BODY_VERSION);
                writer.Write((ushort)BUILDING_BYTES);
                writer.Write((ushort)PIECE_BYTES);
                writer.Write((ushort)0);
                writer.Write((uint)zone.RemovedIds.Length);
                writer.Write((uint)(zone.Buildings.Count + unknownBuildingCount));
                writer.Write((uint)(zone.Pieces.Count + unknownCount));

                for (int i = 0; i < zone.RemovedIds.Length; i++) writer.Write(zone.RemovedIds[i]);
                writer.Write(zone.UnknownBuildings);
                for (int i = 0; i < zone.Buildings.Count; i++) WriteBuilding(writer, zone.Buildings[i]);
                writer.Write(zone.UnknownPieces);
                for (int i = 0; i < zone.Pieces.Count; i++) WritePiece(writer, zone.Pieces[i]);

                return stream.ToArray();
            }
        }

        /// <summary>
        /// 파일 내용을 존으로 바꾼다. 형식이 맞지 않으면 null 이고 error 에 까닭이 들어간다.
        /// </summary>
        /// <param name="bytes">파일 내용</param>
        /// <param name="zoneX">있어야 할 존 X</param>
        /// <param name="zoneY">있어야 할 존 Y</param>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        /// <param name="findBlueprint">번호로 도면을 찾는 함수. 없으면 null 을 돌려준다. 부르는 스레드에서 불린다</param>
        /// <param name="signature">저장할 때의 고도 pack 서명</param>
        /// <param name="error">실패한 까닭. 성공이면 null</param>
        public static StructureZone Decode(byte[] bytes, int zoneX, int zoneY, int zoneSize, Func<int, Blueprint> findBlueprint,
            out PackSignature signature, out string error)
        {
            signature = new PackSignature();
            error = null;
            if (bytes.Length < FILE_HEADER_BYTES + BODY_HEADER_BYTES) { error = "파일이 너무 짧음"; return null; }

            using (BinaryReader reader = new BinaryReader(new MemoryStream(bytes)))
            {
                if (reader.ReadUInt32() != MAGIC) { error = "구조물 파일이 아님"; return null; }
                int version = reader.ReadInt32();
                if (version != FILE_VERSION) { error = $"모르는 파일 버전 {version}"; return null; }
                if (reader.ReadInt32() != zoneX || reader.ReadInt32() != zoneY) { error = "존 번호가 다름"; return null; }
                if (reader.ReadInt32() != zoneSize) { error = "존 크기가 다름"; return null; }
                signature.Size = reader.ReadInt64();
                signature.Time = reader.ReadInt64();
                reader.ReadInt32();

                version = reader.ReadUInt16();
                if (version != BODY_VERSION) { error = $"모르는 본문 버전 {version}"; return null; }
                if (reader.ReadUInt16() != BUILDING_BYTES || reader.ReadUInt16() != PIECE_BYTES) { error = "기록 크기가 다름"; return null; }
                reader.ReadUInt16();
                long removedCount = reader.ReadUInt32();
                long buildingCount = reader.ReadUInt32();
                long pieceCount = reader.ReadUInt32();

                long expected = FILE_HEADER_BYTES + BODY_HEADER_BYTES + removedCount * sizeof(uint)
                    + buildingCount * BUILDING_BYTES + pieceCount * PIECE_BYTES;
                if (bytes.Length != expected) { error = $"파일 크기가 다름 ({bytes.Length} / {expected})"; return null; }

                StructureZone zone = new StructureZone(zoneX, zoneY, zoneSize);
                zone.RemovedIds = new uint[removedCount];
                for (int i = 0; i < removedCount; i++) zone.RemovedIds[i] = reader.ReadUInt32();

                using (MemoryStream unknown = new MemoryStream())
                {
                    for (long i = 0; i < buildingCount; i++)
                    {
                        byte[] record = reader.ReadBytes(BUILDING_BYTES);
                        Building building = ReadBuilding(record, zoneX, zoneY, zoneSize, findBlueprint, out bool isDamaged);

                        if (isDamaged) { error = $"{i}번째 건물의 값이 잘못됨"; return null; }
                        if (building != null)
                        {
                            zone.AddBuilding(building);
                            continue;
                        }
                        unknown.Write(record, 0, record.Length);
                        zone.ReserveId(BitConverter.ToUInt32(record, 0));
                    }
                    zone.UnknownBuildings = unknown.ToArray();
                }

                using (MemoryStream unknown = new MemoryStream())
                {
                    for (long i = 0; i < pieceCount; i++)
                    {
                        byte[] record = reader.ReadBytes(PIECE_BYTES);
                        Piece piece = ReadPiece(record, zoneX, zoneY, zoneSize, out bool isDamaged);

                        if (isDamaged) { error = $"{i}번째 조각의 값이 잘못됨"; return null; }
                        if (piece != null)
                        {
                            zone.Add(piece);
                            continue;
                        }
                        unknown.Write(record, 0, record.Length);
                        zone.ReserveId(BitConverter.ToUInt32(record, 0));
                    }
                    zone.UnknownPieces = unknown.ToArray();
                }
                return zone;
            }
        }

        /// <summary>파일을 읽는다. 없으면 null. 읽는 데 실패하면 예외를 던진다.</summary>
        public static byte[] Read(string path)
        {
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        /// <summary>파일을 쓴다. 실패하면 경고하고 false 이며, 앞의 파일은 그대로 남는다.</summary>
        public static bool Write(string path, byte[] bytes)
        {
            string temp = path + TEMP_EXTENSION;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (FileStream stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);     // 디스크까지 내린 뒤에 바꾼다
                }

                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return true;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine($"[Structure] 저장 실패: {path}  {ex.Message}");
                return false;
            }
        }

        /// <summary>파일을 지운다. 없으면 아무것도 하지 않는다. 실패하면 false.</summary>
        public static bool Delete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine($"[Structure] 파일을 지우지 못함: {path}  {ex.Message}");
                return false;
            }
        }

        /// <summary>읽지 못한 파일의 이름을 바꿔 둔다. 다음 저장이 덮어쓰지 않게 하려는 것이다. 실패하면 false.</summary>
        public static bool SetAside(string path)
        {
            try
            {
                string target = path + BAD_EXTENSION;
                for (int i = 2; File.Exists(target); i++) target = path + BAD_EXTENSION + i.ToString(CultureInfo.InvariantCulture);
                File.Move(path, target);
                Console.WriteLine($"[Structure] 읽지 못한 파일을 따로 둠: {target}");
                return true;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine($"[Structure] 읽지 못한 파일을 옮기지도 못함: {path}  {ex.Message}");
                return false;
            }
        }

        /// <summary>파일을 다룰 때 날 수 있는 오류인가</summary>
        public static bool IsFileError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException;
        }

        /// <summary>조각 기록을 쓴다. (도면 파일도 쓴다)</summary>
        internal static void WritePiece(BinaryWriter writer, Piece piece)
        {
            writer.Write(piece.Id);
            writer.Write((ushort)piece.Kind.Id);
            writer.Write((byte)((piece.IsGrounded ? FLAG_GROUNDED : 0) | (piece.IsGenerated ? FLAG_GENERATED : 0)
                | (piece.IsDoorFlipped ? FLAG_DOOR_FLIPPED : 0)));
            writer.Write((byte)(piece.ScalePercent == 100 ? 0 : piece.ScalePercent));
            writer.Write(piece.LocalX);
            writer.Write(piece.LocalY);
            writer.Write(piece.TopZ);
            writer.Write(piece.Kind.IsRock ? PackTilt(piece) : piece.BottomZ);
            writer.Write(piece.Yaw);
        }

        /// <summary>조각 기록을 읽는다. 모르는 종류이면 null. 숫자가 아니거나 존을 벗어난 값이 있으면 isDamaged 가 true 이다.</summary>
        internal static Piece ReadPiece(byte[] record, int zoneX, int zoneY, int zoneSize, out bool isDamaged)
        {
            uint id = BitConverter.ToUInt32(record, 0);
            PieceKind kind = PieceKind.Find(BitConverter.ToUInt16(record, 4));
            bool isGrounded = (record[6] & FLAG_GROUNDED) != 0;
            int scale = record[7] == 0 ? 100 : record[7];
            float localX = BitConverter.ToSingle(record, 8);
            float localY = BitConverter.ToSingle(record, 12);
            float topZ = BitConverter.ToSingle(record, 16);
            float bottomZ = BitConverter.ToSingle(record, 20);
            float yaw = BitConverter.ToSingle(record, 24);

            isDamaged = !IsPlaceValid(localX, localY, topZ, bottomZ, yaw, zoneSize);
            if (isDamaged || kind == null) return null;

            float tiltX = 0.0f, tiltY = 0.0f;
            if (kind.IsRock)
            {
                scale = Math.Max(PieceKind.ROCK_SCALE_MIN, Math.Min(PieceKind.ROCK_SCALE_MAX, scale));
                UnpackTilt(bottomZ, out tiltX, out tiltY);
                bottomZ = topZ - kind.Thickness * scale * 0.01f;
            }
            return new Piece(kind, zoneX, zoneY, localX, localY, topZ, bottomZ, yaw, isGrounded, scale, tiltX, tiltY)
            {
                Id = id,
                IsGenerated = (record[6] & FLAG_GENERATED) != 0,
                IsDoorFlipped = kind.IsDoor && (record[6] & FLAG_DOOR_FLIPPED) != 0
            };
        }

        /// <summary>바위의 기울기를 float 하나에 담는다. 0.01 씩 끊어 두 바이트로 적는다</summary>
        private static float PackTilt(Piece rock)
        {
            int x = Math.Max(0, Math.Min(255, (int)Math.Round(rock.TiltX * 100.0f) + 128));
            int y = Math.Max(0, Math.Min(255, (int)Math.Round(rock.TiltY * 100.0f) + 128));
            return TILT_BASE - (x * 256 + y);
        }

        private static void UnpackTilt(float packed, out float tiltX, out float tiltY)
        {
            int code = Math.Max(0, Math.Min(65535, (int)(TILT_BASE - packed)));
            tiltX = (code / 256 - 128) * 0.01f;
            tiltY = (code % 256 - 128) * 0.01f;
        }

        private static void WriteBuilding(BinaryWriter writer, Building building)
        {
            writer.Write(building.Id);
            writer.Write(building.Blueprint.Id);
            writer.Write(building.LocalX);
            writer.Write(building.LocalY);
            writer.Write(building.BaseZ);
            writer.Write(building.BottomZ);
            writer.Write(building.Yaw);
            writer.Write(building.Flags);
        }

        /// <summary>건물 기록을 읽는다. 도면을 찾을 수 없으면 null. 숫자가 아니거나 존을 벗어난 값이 있으면 isDamaged 가 true 이다.</summary>
        private static Building ReadBuilding(byte[] record, int zoneX, int zoneY, int zoneSize, Func<int, Blueprint> findBlueprint, out bool isDamaged)
        {
            uint id = BitConverter.ToUInt32(record, 0);
            int blueprintId = BitConverter.ToInt32(record, 4);
            float localX = BitConverter.ToSingle(record, 8);
            float localY = BitConverter.ToSingle(record, 12);
            float baseZ = BitConverter.ToSingle(record, 16);
            float bottomZ = BitConverter.ToSingle(record, 20);
            float yaw = BitConverter.ToSingle(record, 24);

            isDamaged = !IsPlaceValid(localX, localY, baseZ, bottomZ, yaw, zoneSize);
            Blueprint blueprint = isDamaged ? null : findBlueprint(blueprintId);
            return blueprint == null ? null : new Building(blueprint, zoneX, zoneY, localX, localY, baseZ, bottomZ, yaw)
            {
                Id = id,
                Flags = BitConverter.ToUInt32(record, 28)
            };
        }

        /// <summary>존 안의 자리로 쓸 수 있는 값들인가. 숫자가 아닌 값이 섞여 있으면 false 이다.</summary>
        private static bool IsPlaceValid(float localX, float localY, float topZ, float bottomZ, float yaw, int zoneSize)
        {
            const float MARGIN = 1.0f;    // 반올림으로 존을 조금 벗어난 것은 괜찮다 (m)

            // NaN 은 어떤 비교도 거짓이므로 모두 "맞는가" 로 묻는다
            return localX >= -MARGIN && localX <= zoneSize + MARGIN && localY >= -MARGIN && localY <= zoneSize + MARGIN
                && bottomZ <= topZ && Math.Abs(topZ) < 1.0e6f && Math.Abs(bottomZ) < 1.0e6f && Math.Abs(yaw) < 1.0e3f;
        }
    }
}