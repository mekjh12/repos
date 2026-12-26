using System;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Farm
{
    /// <summary>
    /// # 마을 하나의 논밭 (Farmland)
    /// 마을 둘레의 배미를 모은 것. 파일 하나에 담는다. 손으로 놓은 배미는 하나씩 따로 담는다
    ///
    /// ## 파일 (`farm_x_y.farm`)
    /// | 차례 | 내용 | 크기 |
    /// |---|---|---|
    /// | 머리말 | "FARM", 버전, 가운데 X, Y (double), 배미 수, 손으로 놓았는가 (버전 2 부터) | 29 바이트 |
    /// | 배미마다 | 종류, 방향, 땅빛, 점 수, 가운데 X, Y (float, 논밭의 가운데에서), 높이, 기울기 둘 | 24 바이트 |
    /// | 그 뒤 | 둘레의 점 (short 둘씩, cm) | 점마다 4 바이트 |
    /// </summary>
    public sealed class Farmland
    {
        private const uint MAGIC = 0x4D524146;      // "FARM"
        private const int VERSION = 2;              // 파일 형식의 버전. 1 도 읽는다
        private const int MAX_PLOTS = 4096;         // 파일이 망가졌는지 보는 배미 수의 한계

        private readonly FarmPlot[] _plots;         // 배미

        /// <summary>가운데의 월드 X (마을의 가운데)</summary>
        public double X { get; }

        /// <summary>가운데의 월드 Y</summary>
        public double Y { get; }

        /// <summary>손으로 놓았는가. 마을의 논밭을 지울 때 남는다</summary>
        public bool IsHandMade { get; }

        /// <summary>배미</summary>
        public IReadOnlyList<FarmPlot> Plots => _plots;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="x">가운데의 월드 X</param>
        /// <param name="y">가운데의 월드 Y</param>
        /// <param name="plots">배미</param>
        /// <param name="isHandMade">손으로 놓았는가</param>
        public Farmland(double x, double y, FarmPlot[] plots, bool isHandMade = false)
        {
            X = x;
            Y = y;
            IsHandMade = isHandMade;
            _plots = plots ?? throw new ArgumentNullException(nameof(plots));
        }

        /// <summary>파일 내용으로 바꾼다.</summary>
        public byte[] Encode()
        {
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(MAGIC);
                writer.Write(VERSION);
                writer.Write(X);
                writer.Write(Y);
                writer.Write(_plots.Length);
                writer.Write(IsHandMade);
                foreach (FarmPlot plot in _plots)
                {
                    writer.Write((byte)plot.Kind);
                    writer.Write(plot.Direction);
                    writer.Write(plot.Tone);
                    writer.Write((byte)(plot.Points.Length / 2));
                    writer.Write((float)(plot.X - X));
                    writer.Write((float)(plot.Y - Y));
                    writer.Write(plot.Height);
                    writer.Write(plot.SlopeX);
                    writer.Write(plot.SlopeY);
                    for (int i = 0; i < plot.Points.Length; i++) writer.Write(plot.Points[i]);
                }
                writer.Flush();
                return stream.ToArray();
            }
        }

        /// <summary>파일 내용에서 읽는다. 내용이 맞지 않으면 예외를 던진다.</summary>
        public static Farmland Decode(byte[] bytes)
        {
            using (BinaryReader reader = new BinaryReader(new MemoryStream(bytes)))
            {
                if (reader.ReadUInt32() != MAGIC) throw new InvalidDataException("논밭 파일이 아님");
                int version = reader.ReadInt32();
                if (version < 1 || version > VERSION) throw new InvalidDataException($"모르는 버전 {version}");

                double x = reader.ReadDouble(), y = reader.ReadDouble();
                int count = reader.ReadInt32();
                if (count < 0 || count > MAX_PLOTS) throw new InvalidDataException($"배미 수가 이상함 ({count})");

                bool isHandMade = version >= 2 && reader.ReadBoolean();
                FarmPlot[] plots = new FarmPlot[count];
                for (int i = 0; i < count; i++)
                {
                    FarmKind kind = (FarmKind)reader.ReadByte();
                    byte direction = reader.ReadByte(), tone = reader.ReadByte();
                    short[] points = new short[reader.ReadByte() * 2];
                    float dx = reader.ReadSingle(), dy = reader.ReadSingle();
                    float height = reader.ReadSingle(), slopeX = reader.ReadSingle(), slopeY = reader.ReadSingle();
                    for (int k = 0; k < points.Length; k++) points[k] = reader.ReadInt16();
                    plots[i] = new FarmPlot(kind, x + dx, y + dy, height, slopeX, slopeY, direction, tone, points);
                }
                return new Farmland(x, y, plots, isHandMade);
            }
        }
    }
}