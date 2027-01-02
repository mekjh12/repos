using Animate;
using Common.Theme;
using System;
using System.Collections.Generic;
using System.IO;
using UiCheckBox = UiText2.CheckBox;       // System.Windows.Forms.CheckBox 와 구분

namespace csgl3d
{
    // 옷 입고 벗기. 옷의 목록은 테마의 Actors/clothes.json, 처음 입는 옷은 actors.json 의 wears 에 적는다
    // 옷은 몸마다 따로 굽는다. 어느 몸의 옷인지는 clothes.json 의 body 에 적는다
    public partial class FormTerrain2
    {
        private const int CLOTH_COLUMNS = 3; // 메뉴 한 줄에 놓는 옷의 수
        private const string FACE_SLOT = "face"; // 얼굴의 자리 (clothes.json 의 slot)

        private Dictionary<string, Garment> _garments = new Dictionary<string, Garment>(); // 불러온 주인공의 옷 (이름마다)
        private readonly Dictionary<string, UiCheckBox> _uiChkClothes = new Dictionary<string, UiCheckBox>(); // 옷마다의 체크박스

        /// <summary>옷의 모델을 불러오고 처음 옷차림을 입힌다. InitActor 에서 부른다 (GL 컨텍스트 필요).</summary>
        private void InitClothes(ActorModel player, PrimateRig rig)
        {
            _garments = LoadGarments(player, rig);
            Dress(_human, player, rig, _garments);
        }

        /// <summary>그 캐릭터의 몸에 맞는 옷을 모두 불러온다 (GL 컨텍스트 필요).</summary>
        private Dictionary<string, Garment> LoadGarments(ActorModel actor, PrimateRig rig)
        {
            Dictionary<string, Garment> garments = new Dictionary<string, Garment>();
            foreach (ClothModel cloth in _theme.Clothes)
            {
                if (!cloth.Fits(actor)) continue;
                if (!File.Exists(cloth.FilePath))
                {
                    Console.WriteLine($"[경고] 옷 파일 누락: {cloth.FilePath}");
                    continue;
                }

                try
                {
                    garments[cloth.Key] = Garment.Load(cloth.Key, cloth.Slot, cloth.Hides, cloth.FilePath, actor.HipBone, rig, cloth.DyeBase);
                }
                catch (InvalidDataException e)
                {
                    Console.WriteLine($"[경고] {e.Message}");
                }
            }
            return garments;
        }

        /// <summary>처음 옷차림을 입힌다.</summary>
        private static void Dress(Human human, ActorModel actor, PrimateRig rig, Dictionary<string, Garment> garments,
            List<Model3d.TexturedModel> farBody = null)
        {
            human.Outfit = new Outfit(rig.TexturedModels, farBody);
            foreach (string key in actor.Wears)
                if (garments.TryGetValue(key, out Garment garment)) human.Outfit.Wear(garment);
        }

        /// <summary>메뉴의 첫째 열에 주인공의 옷마다 체크박스를 만든다. InitUi 에서 부른다.</summary>
        private void AddClothMenu()
        {
            ActorModel player = _theme.GetActor(ThemeProfile.PLAYER);
            if (player == null) return;

            UiText2.Rect row = default(UiText2.Rect);
            int count = 0;
            foreach (ClothModel cloth in _theme.Clothes)
            {
                if (!cloth.Fits(player)) continue;

                int column = count++ % CLOTH_COLUMNS;
                if (column == 0) row = NextRowRect(0);

                string key = cloth.Key;
                string tooltip = cloth.Slot == FACE_SLOT ? "얼굴을 바꿉니다. 끄면 본래 얼굴로 돌아갑니다" : $"{cloth.Title}를 입거나 벗습니다";
                _uiChkClothes[key] = AddMenuCheck("chkCloth_" + key, cloth.Title, () => ToggleCloth(key), tooltip,
                    SplitRow(row, column, CLOTH_COLUMNS));
            }
        }

        /// <summary>옷 체크박스를 지금 옷차림에 맞춘다. UpdateUi 에서 부른다.</summary>
        private void UpdateClothMenu()
        {
            foreach (KeyValuePair<string, UiCheckBox> pair in _uiChkClothes)
                pair.Value.IsChecked = _human?.Outfit != null && _human.Outfit.IsWearing(pair.Key);
        }

        private void ToggleCloth(string key)
        {
            if (_human?.Outfit == null || !_garments.TryGetValue(key, out Garment garment)) return;

            if (_human.Outfit.IsWearing(key)) _human.Outfit.TakeOff(key);
            else _human.Outfit.Wear(garment);
        }
    }
}
