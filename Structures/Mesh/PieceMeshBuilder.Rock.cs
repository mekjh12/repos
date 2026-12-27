using OpenGL;

namespace Structures
{
    // 바위. 모양은 RockShape 가 만들고 여기서는 꼭짓점의 형식만 맞춘다
    // 텍스처 좌표는 쓰지 않는다. Structure.frag 가 세 방향에서 그림을 입힌다 (LAYER_ROCK)
    public sealed partial class PieceMeshBuilder
    {
        /// <summary>바위: 깎은 돌 한 덩이나 여러 덩이</summary>
        private void BuildRock(PieceKind kind)
        {
            RockShape.Mesh mesh = RockShape.Of(kind).Build(_lod);
            uint first = (uint)VertexCount;
            for (int i = 0; i < mesh.Positions.Count; i++)
            {
                Vertex3f normal = mesh.Normals[i];
                Vertex3f tangent = normal.x * normal.x + normal.y * normal.y < 1.0e-6f ? AXIS_X : Normalize(P(-normal.y, normal.x, 0.0f));
                AddVertex(mesh.Positions[i], mesh.Colors[i], normal, tangent, P(LAYER_ROCK, 0.0f, 0.0f));
            }
            for (int i = 0; i < mesh.Indices.Count; i++) _indices.Add(first + mesh.Indices[i]);
        }
    }
}
