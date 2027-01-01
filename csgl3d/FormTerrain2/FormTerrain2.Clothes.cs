using Animate;
using Common.Theme;
using System;
using System.Collections.Generic;
using System.IO;
using UiCheckBox = UiText2.CheckBox;       // System.Windows.Forms.CheckBox 와 구분

namespace csgl3d
{
    // 옷 입고 벗기. 옷의 목록은 테마의 Actors/clothes.json, 처음 입는 옷은 actors.json 의 wears 에 적는다
    public partial class FormTerrain2
    {
        private const int CLOTH_COLUMNS = 2; // 메뉴 한 줄에 놓는 옷의 수

        private readonly Dictionary<string, Garment> _garments = new Dictionary<string, Garment>(); // 불러온 옷 (이름마다)
        private readonly Dictionary<string, UiCheckBox> _uiChkClothes = new Dictionary<string, UiCheckBox>(); // 옷마다의 체크박스

        /// <summary>옷의 모델을 불러오고 처음 옷차림을 입힌다. InitActor 에서 부른다 (GL 컨텍스트 필요).</summary>
        private void InitClothes(ActorModel player, PrimateRig rig)
        {
            foreach (ClothModel cloth in _theme.Clothes)
            {
                if (!File.Exists(cloth.FilePath))
                {
                    Console.WriteLine($"[경고] 옷 파일 누락: {cloth.FilePath}");
                    continue;
                }

                try
                {
                    _garments[cloth.Key] = Garment.Load(cloth.Key, cloth.Slot, cloth.Hides, cloth.FilePath, player.HipBone, rig);
                }
                catch (InvalidDataException e)
                {
                    Console.WriteLine($"[경고] {e.Message}");
                }
            }

            _human.Outfit = new Outfit(rig.TexturedModels);
            foreach (string key in player.Wears)
                if (_garments.TryGetValue(key, out Garment garment)) _human.Outfit.Wear(garment);
        }

        /// <summary>메뉴의 오른쪽 열에 옷마다 체크박스를 만든다. InitUi 에서 부른다.</summary>
        private void AddClothMenu()
        {
            UiText2.Rect row = default(UiText2.Rect);
            for (int i = 0; i < _theme.Clothes.Count; i++)
            {
                ClothModel cloth = _theme.Clothes[i];
                if (i % CLOTH_COLUMNS == 0) row = NextRowRect(1);

                string key = cloth.Key;
                _uiChkClothes[key] = AddMenuCheck("chkCloth_" + key, cloth.Title, () => ToggleCloth(key), $"{cloth.Title}를 입거나 벗습니다",
                    SplitRow(row, i % CLOTH_COLUMNS, CLOTH_COLUMNS));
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
