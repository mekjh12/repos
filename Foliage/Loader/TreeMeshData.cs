using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Foliage
{
    /// <summary>CPU측 나무 메시 (GPU 업로드 전 데이터).</summary>
    public class TreeMeshData
    {
        /// <summary>정점 배열. 한 정점 = SplitOpt 합계(기본 26) float.</summary>
        public float[] Vertices;
        public uint[] Indices;
        /// <summary>속성별 float 수 (location 0..7). GpuLoader.LoadData에 그대로 넘긴다.</summary>
        public int[] SplitOpt = { 3, 3, 4, 3, 3, 4, 4, 2 };
        // ── 인덱스 구간 (이 순서로 이어져 있다) ───────────────────────
        //   [0, Stem)                      줄기
        //   [LeafIndexStart,   + Leaf)     잎   (A)
        //   [FruitIndexStart,  + Fruit)    열매 (K)
        //   [FlowerIndexStart, + Flower)   꽃   (B)
        //  예전 메시처럼 Leaf/Fruit/Flower가 모두 0이면 "줄기 이후 = 잎"으로 본다 (EffectiveLeafIndexCount).
        /// <summary>줄기 인덱스 수. [0, StemIndexCount) = 줄기.</summary>
        public int StemIndexCount;
        /// <summary>잎(A) 인덱스 수.</summary>
        public int LeafIndexCount;
        /// <summary>열매(K) 인덱스 수.</summary>
        public int FruitIndexCount;
        /// <summary>꽃(B) 인덱스 수.</summary>
        public int FlowerIndexCount;
        public float TreeHeight;

        public int LeafIndexStart => StemIndexCount;
        public int FruitIndexStart => StemIndexCount + EffectiveLeafIndexCount;
        public int FlowerIndexStart => FruitIndexStart + FruitIndexCount;

        /// <summary>잎 인덱스 수. 구간 정보가 없는 예전 메시면 줄기 이후 전부.</summary>
        public int EffectiveLeafIndexCount
        {
            get
            {
                if (LeafIndexCount > 0 || FruitIndexCount > 0 || FlowerIndexCount > 0) return LeafIndexCount;
                int total = Indices == null ? 0 : Indices.Length;
                return Math.Max(0, total - StemIndexCount);
            }
        }

        public int Stride { get { int s = 0; foreach (int c in SplitOpt) s += c; return s; } }
        public int VertexCount => Vertices == null ? 0 : Vertices.Length / Stride;
        /// <summary>TreeMeshData의 구성 정보를 콘솔에 출력한다.</summary>
        public void PrintDebugInfo()
        {
            Console.WriteLine("=== TreeMeshData Info ===");
            Console.WriteLine($"- Tree Height: {TreeHeight:F2}m");
            Console.WriteLine($"- Vertex Count: {VertexCount} (Stride: {Stride})");
            Console.WriteLine($"- Index Count: {(Indices != null ? Indices.Length : 0)}");
            Console.WriteLine($"- Stem Index Count: {StemIndexCount}");
            Console.WriteLine($"- Leaf Index Count: {EffectiveLeafIndexCount}");
            Console.WriteLine($"- Fruit Index Count: {FruitIndexCount}");
            Console.WriteLine($"- Flower Index Count: {FlowerIndexCount}");
            Console.WriteLine($"- SplitOpt: [{string.Join(", ", SplitOpt)}]");
        }
    }
}
