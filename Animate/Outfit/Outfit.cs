using Model3d;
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
        private readonly IReadOnlyList<TexturedModel> _body;                    // 몸의 모델
        private readonly List<Garment> _worn = new List<Garment>();             // 입은 옷
        private readonly List<TexturedModel> _models = new List<TexturedModel>(); // 그릴 모델

        /// <summary>그릴 모델. 가려지지 않은 몸과 옷이다</summary>
        public List<TexturedModel> Models => _models;

        /// <summary>흔들리는 자락이 있는 옷을 입었는가</summary>
        public bool HasHem { get; private set; }

        /// <summary>흔들리는 소매나 고름이 있는 옷을 입었는가</summary>
        public bool HasTrail { get; private set; }

        /// <summary>아무것도 입지 않은 옷차림을 만든다</summary>
        /// <param name="body">몸의 모델</param>
        public Outfit(IReadOnlyList<TexturedModel> body)
        {
            _body = body;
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

        private void Rebuild()
        {
            HashSet<string> hidden = new HashSet<string>();
            foreach (Garment garment in _worn) hidden.UnionWith(garment.HiddenMaterials);

            _models.Clear();
            AddVisible(_body, hidden);
            foreach (Garment garment in _worn) AddVisible(garment.Models, hidden);

            HasHem = _worn.Exists(garment => garment.HasHem);
            HasTrail = _worn.Exists(garment => garment.HasTrail);
        }

        private void AddVisible(IReadOnlyList<TexturedModel> models, HashSet<string> hidden)
        {
            foreach (TexturedModel model in models)
                if (model.MaterialName == null || !hidden.Contains(model.MaterialName)) _models.Add(model);
        }
    }
}
