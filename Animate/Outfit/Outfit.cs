using Model3d;
using OpenGL;
using System.Collections.Generic;

namespace Animate
{
    /// <summary>
    /// # 옷차림 (Outfit)
    /// 한 사람이 지금 입은 것. 그릴 모델의 목록을 만든다
    /// > 목록은 입고 벗을 때만 다시 만든다. 매 프레임에는 만들지 않는다
    /// </summary>
    public sealed class Outfit
    {
        private static readonly Vertex4f NO_DYE = new Vertex4f(1.0f, 1.0f, 1.0f, 0.0f);   // 물들이지 않음

        private readonly IReadOnlyList<TexturedModel> _body;                    // 몸의 모델
        private readonly List<Garment> _worn = new List<Garment>();             // 입은 옷
        private readonly List<TexturedModel> _models = new List<TexturedModel>(); // 그릴 모델
        private readonly IReadOnlyList<TexturedModel> _farBody;                 // 몸의 가벼운 모델
        private readonly List<TexturedModel> _farModels = new List<TexturedModel>(); // 멀리서 그릴 모델
        private readonly List<Vertex4f> _dyes = new List<Vertex4f>();           // 그릴 모델마다의 물감
        private readonly List<Vertex4f> _farDyes = new List<Vertex4f>();        // 멀리서 그릴 모델마다의 물감
        private readonly Dictionary<string, Vertex3f> _colors = new Dictionary<string, Vertex3f>(); // 자리마다 물들일 색

        /// <summary>그릴 모델. 가려지지 않은 몸과 옷이다</summary>
        public List<TexturedModel> Models => _models;

        /// <summary>멀리서 그릴 가벼운 모델</summary>
        public List<TexturedModel> FarModels => _farModels;

        /// <summary>`Models` 와 같은 차례의 물감</summary>
        public List<Vertex4f> Dyes => _dyes;

        /// <summary>`FarModels` 와 같은 차례의 물감</summary>
        public List<Vertex4f> FarDyes => _farDyes;

        /// <summary>흔들리는 자락이 있는 옷을 입었는가</summary>
        public bool HasHem { get; private set; }

        /// <summary>흔들리는 소매나 고름이 있는 옷을 입었는가</summary>
        public bool HasTrail { get; private set; }

        /// <summary>아무것도 입지 않은 옷차림을 만든다</summary>
        /// <param name="body">몸의 모델</param>
        /// <param name="farBody">몸의 가벼운 모델. null 이면 멀리서도 `body` 를 그린다</param>
        public Outfit(IReadOnlyList<TexturedModel> body, IReadOnlyList<TexturedModel> farBody = null)
        {
            _body = body;
            _farBody = farBody ?? body;
            Rebuild();
        }

        /// <summary>그 옷을 입고 있는가</summary>
        public bool IsWearing(string key) => _worn.Exists(garment => garment.Key == key);

        /// <summary>옷을 입는다. 같은 자리의 옷은 벗는다</summary>
        public void Wear(Garment garment)
        {
            _worn.RemoveAll(worn => worn.Slot == garment.Slot);
            _worn.Add(garment);
            Rebuild();
        }

        /// <summary>옷을 벗는다. 입고 있지 않으면 아무것도 하지 않는다</summary>
        public void TakeOff(string key)
        {
            if (_worn.RemoveAll(garment => garment.Key == key) > 0) Rebuild();
        }

        /// <summary>그 자리의 옷을 물들인다. 끈과 고름은 그대로 둔다</summary>
        /// <param name="slot">자리</param>
        /// <param name="color">물들일 색 (0 ~ 1)</param>
        public void SetDye(string slot, Vertex3f color)
        {
            _colors[slot] = color;
            Rebuild();
        }

        private void Rebuild()
        {
            HashSet<string> hidden = new HashSet<string>();
            foreach (Garment garment in _worn) hidden.UnionWith(garment.HiddenMaterials);

            _models.Clear();
            _farModels.Clear();
            _dyes.Clear();
            _farDyes.Clear();
            AddVisible(_body, hidden, _models, _dyes, NO_DYE);
            AddVisible(_farBody, hidden, _farModels, _farDyes, NO_DYE);
            foreach (Garment garment in _worn)
            {
                Vertex4f dye = GetDye(garment);
                AddVisible(garment.Models, hidden, _models, _dyes, dye);
                AddVisible(garment.FarModels, hidden, _farModels, _farDyes, dye);
            }

            HasHem = _worn.Exists(garment => garment.HasHem);
            HasTrail = _worn.Exists(garment => garment.HasTrail);
        }

        private Vertex4f GetDye(Garment garment)
        {
            if (!_colors.TryGetValue(garment.Slot, out Vertex3f color)) return NO_DYE;

            float scale = 1.0f / (garment.DyeBase > 0.05f ? garment.DyeBase : 1.0f);
            return new Vertex4f(color.x * scale, color.y * scale, color.z * scale, 1.0f);
        }

        private static void AddVisible(IReadOnlyList<TexturedModel> source, HashSet<string> hidden,
            List<TexturedModel> models, List<Vertex4f> dyes, Vertex4f dye)
        {
            foreach (TexturedModel model in source)
            {
                string name = model.MaterialName;
                if (name != null && hidden.Contains(name)) continue;

                bool isCord = name != null && (name.Contains("goreum") || name.Contains("sejodae"));    // 띠와 고름
                models.Add(model);
                dyes.Add(isCord ? NO_DYE : dye);
            }
        }
    }
}
