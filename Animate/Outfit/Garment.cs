using Model3d;
using System.Collections.Generic;
using System.IO;

namespace Animate
{
    /// <summary>
    /// # 옷 한 벌 (Garment)
    /// 몸과 **같은 뼈대**에 가중치를 준 모델. 몸의 뼈 행렬을 그대로 쓰므로 따로 움직임을 풀지 않는다
    /// > 모델은 한 번만 읽고 여러 사람이 함께 쓴다
    /// > 누가 무엇을 입었는지는 `Outfit` 이 들고 있다
    /// </summary>
    public sealed class Garment
    {
        private const string HEM_BONE = "hem_0_0";          // 자락 뼈의 첫째
        private const string TRAIL_BONE = "goreum_0_0";     // 고름 뼈의 첫째

        private readonly string[] _hiddenMaterials;         // 이 옷을 입으면 그리지 않는 재질 (몸과 다른 옷)
        private readonly List<TexturedModel> _models;       // 옷의 모델
        private readonly List<TexturedModel> _farModels;    // 멀리서 그리는 가벼운 모델 (파일이 없으면 _models)

        /// <summary>물들일 때 쓰는 천의 밝기 (0 ~ 1). 그림의 평균 밝기이다</summary>
        public float DyeBase { get; private set; } = 1.0f;

        /// <summary>멀리서 그리는 가벼운 모델. `_lod` 파일이 없으면 `Models` 와 같다</summary>
        public IReadOnlyList<TexturedModel> FarModels => _farModels;

        /// <summary>옷의 이름</summary>
        public string Key { get; private set; }

        /// <summary>자리. 한 자리에는 한 벌만 입는다</summary>
        public string Slot { get; private set; }

        /// <summary>흔들리는 자락이 있는가. 있으면 `HemSway` 가 자락 뼈를 돌린다</summary>
        public bool HasHem { get; private set; }

        /// <summary>흔들리는 소매나 고름이 있는가. 있으면 `TrailSway` 가 그 뼈를 돌린다</summary>
        public bool HasTrail { get; private set; }

        /// <summary>이 옷을 입으면 그리지 않는 재질 (몸과 다른 옷)</summary>
        public IReadOnlyList<string> HiddenMaterials => _hiddenMaterials;

        /// <summary>옷의 모델</summary>
        public IReadOnlyList<TexturedModel> Models => _models;

        private Garment(string key, string slot, string[] hiddenMaterials, List<TexturedModel> models, List<TexturedModel> farModels, bool hasHem, bool hasTrail)
        {
            _farModels = farModels ?? models;
            Key = key;
            Slot = slot;
            _hiddenMaterials = hiddenMaterials ?? new string[0];
            _models = models;
            HasHem = hasHem;
            HasTrail = hasTrail;
        }

        /// <summary>
        /// 옷 파일을 읽는다 (GL 컨텍스트 필요)
        /// ! 뼈의 이름이나 차례가 몸과 다르면 예외를 던진다
        /// </summary>
        /// <param name="key">옷의 이름</param>
        /// <param name="slot">자리</param>
        /// <param name="hiddenMaterials">입으면 그리지 않는 재질 (몸과 다른 옷)</param>
        /// <param name="file">옷 모델 파일 (.dae)</param>
        /// <param name="hipBoneName">엉덩이 뼈의 이름</param>
        /// <param name="body">입을 몸의 리그</param>
        /// <param name="dyeBase">물들일 때 쓰는 천의 밝기 (0 ~ 1)</param>
        public static Garment Load(string key, string slot, string[] hiddenMaterials, string file, string hipBoneName, AnimRig body, float dyeBase = 1.0f)
        {
            AniRigLoader.LoadFile(file, hipBoneName, out Armature armature, out _, out List<TexturedModel> models, out _, out _);

            // 옷의 뼈는 몸에서도 같은 번호여야 한다. 몸에는 부착용 뼈가 뒤에 더 붙어 있어 수는 다르다
            string[] bones = armature.BoneNames;
            for (int i = 0; i < bones.Length; i++)
                if (body.Armature.GetBoneIndex(bones[i]) != i)
                    throw new InvalidDataException($"{file}: 옷의 뼈대가 몸과 다름 ({i}번 뼈 {bones[i]}, 몸에서는 {body.Armature.GetBoneIndex(bones[i])}번)");

            return new Garment(key, slot, hiddenMaterials, models, LoadFarModels(file, hipBoneName),
                armature.IsExistBoneIndex(HEM_BONE), armature.IsExistBoneIndex(TRAIL_BONE)) { DyeBase = dyeBase };
        }

        /// <summary>
        /// 모델 파일 곁의 가벼운 모양(`이름_lod.dae`)을 읽는다 (GL 컨텍스트 필요)
        /// > 뼈의 차례는 원래 파일과 같아야 한다. 원래 파일에서 구워 만들기 때문에 같다
        /// </summary>
        /// <param name="file">원래 모델 파일 (.dae)</param>
        /// <param name="hipBoneName">엉덩이 뼈의 이름</param>
        /// <returns>파일이 없으면 null</returns>
        public static List<TexturedModel> LoadFarModels(string file, string hipBoneName)
        {
            string far = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "_lod.dae");
            if (!File.Exists(far)) return null;

            AniRigLoader.LoadFile(far, hipBoneName, out _, out _, out List<TexturedModel> models, out _, out _);
            return models;
        }
    }
}
