using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;

namespace UiText2
{
    /// <summary>
    /// 폴더 하나의 PNG 를 모두 텍스처로 읽어 이름으로 찾는다. 칸의 그림(SlotContent.IconTexture)에 쓴다.
    /// 이름은 확장자를 뺀 파일 이름이다. 만들 때와 Dispose 때 GL 컨텍스트가 있어야 하고, 찾을 때는 없어도 된다.
    /// </summary>
    public sealed class IconSet : IDisposable
    {
        private readonly Dictionary<string, uint> _textures = new Dictionary<string, uint>();      // 이름 -> 텍스처 번호

        /// <param name="folder">PNG 가 든 폴더. 없으면 빈 묶음이 된다</param>
        public IconSet(string folder)
        {
            if (!Directory.Exists(folder))
            {
                Console.WriteLine($"[UI] 그림 폴더가 없음: {folder}");
                return;
            }
            foreach (string path in Directory.GetFiles(folder, "*.png"))
            {
                try
                {
                    _textures[Path.GetFileNameWithoutExtension(path)] = LoaderFont.LoadTexture(path);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is OutOfMemoryException)       // 깨진 그림 (GDI+ 는 여러 예외를 낸다)
                {
                    Console.WriteLine($"[UI] 그림을 읽지 못함: {path} ({ex.Message})");
                }
            }
        }

        /// <summary>그림의 수</summary>
        public int Count
        {
            get { return _textures.Count; }
        }

        /// <summary>그 이름의 텍스처 번호. 없으면 0</summary>
        public uint Find(string name)
        {
            return name != null && _textures.TryGetValue(name, out uint texture) ? texture : 0;
        }

        public void Dispose()
        {
            foreach (uint texture in _textures.Values)
                if (texture != 0) Gl.DeleteTextures(texture);
            _textures.Clear();
        }
    }
}
