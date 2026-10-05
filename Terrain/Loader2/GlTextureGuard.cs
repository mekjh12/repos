using OpenGL;
using System;
using System.Collections.Generic;

/// <summary>
/// 등록된 텍스처가 다른 코드에 의해 삭제/재사용됐는지 감시한다 (디버그용).
/// </summary>
public static class GlTextureGuard
{
    private static readonly Dictionary<uint, (int width, string owner)> _owned
        = new Dictionary<uint, (int, string)>();

    public static void Register(uint id, int width, string owner) => _owned[id] = (width, owner);
    public static void Unregister(uint id) => _owned.Remove(id);

    public static void Check(string where)
    {
        var broken = new List<uint>();

        foreach (var kv in _owned)
        {
            uint id = kv.Key;
            bool alive = Gl.IsTexture(id);
            int w = 0;

            if (alive)
            {
                Gl.BindTexture(TextureTarget.Texture2d, id);
                Gl.GetTexLevelParameter(TextureTarget.Texture2d, 0, GetTextureParameter.TextureWidth, out w);
                Gl.BindTexture(TextureTarget.Texture2d, 0);
            }

            if (!alive || w != kv.Value.width)
            {
                Console.WriteLine($"[TexGuard] ★ [{where}] {kv.Value.owner} 텍스처 id={id} 파괴됨 " +
                                  $"(alive={alive}, width={w}, 기대={kv.Value.width})");
                broken.Add(id);
            }
        }

        foreach (uint id in broken) _owned.Remove(id);   // 같은 ID 반복 로그 방지
        while (Gl.GetError() != ErrorCode.NoError) { }   // 다른 타깃 바인딩 오류 정리
    }
}