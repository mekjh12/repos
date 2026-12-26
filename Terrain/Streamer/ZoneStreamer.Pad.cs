using Common.Abstractions;
using System;
using System.Collections.Generic;
using Terrain.Edit;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>터를 닦으면 땅이 얼마나 바뀌는가</summary>
    public struct PadResult
    {
        public float Cut;       // 네모 안에서 가장 많이 깎는 깊이 (m)
        public float Fill;      // 네모 안에서 가장 많이 돋우는 높이 (m)
    }

    /// <summary>
    /// # 터 닦기 (ZoneStreamer.Pad)
    /// 네모난 자리의 땅을 한 높이로 고르거나 원래 땅으로 되돌린다. 모양은 `TerrainPad` 가 정한다
    ///
    /// - 곡괭이와 같은 길을 쓴다. 바뀐 만큼을 존마다의 델타에 쌓으므로 저장, 흙색, 법선이 저절로 따라온다 (`ZoneStreamer.Edit.cs`)
    /// - 지켜야 할 자리(구조물이 선 땅)는 바꾸지 않는다. 집이 뜨거나 묻히지 않는다
    ///
    /// ! 메인 스레드 전용이다
    /// </summary>
    public partial class ZoneStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float KEEP_MARGIN = 1.45f;        // 지킬 자리의 둘레에서 이만큼까지는 땅을 바꾸지 않는다 (m). 지형 칸의 대각선(1.41 m)보다 커야 모서리의 땅이 따라 움직이지 않는다
        private const float KEEP_FADE = 1.5f;           // 그 밖에서 서서히 바꾸기 시작하는 폭 (m)
        private const float DELTA_EPSILON = 1e-4f;      // 원래 높이와의 차이가 이보다 작으면 고치지 않은 것으로 본다 (m)

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>터를 닦는다. 닿는 존이 하나라도 올라와 있지 않으면 아무것도 바꾸지 않고 false.</summary>
        /// <param name="pad">터</param>
        /// <param name="keeps">땅을 바꾸지 않을 자리. 없으면 null</param>
        public bool ApplyPad(TerrainPad pad, IReadOnlyList<GroundRect> keeps)
        {
            if (!TryCollectEditableZones(pad.X, pad.Y, pad.Radius)) return false;

            EnsureEditSaver();
            foreach ((int zx, int zy) key in _editTouched) ApplyPadToZone(_cache[key], key.zx, key.zy, pad, keeps);
            return true;
        }

        /// <summary>터를 닦으면 얼마나 깎고 돋우는지 잰다. 땅은 바꾸지 않는다. 높이를 모르는 곳이 있으면 false.</summary>
        public bool TryMeasurePad(TerrainPad pad, out PadResult result)
        {
            result = new PadResult();
            if (!TrySurveyPad(pad, out _, out float lowest, out float highest)) return false;

            result.Cut = Math.Max(0f, highest - pad.Height);
            result.Fill = Math.Max(0f, pad.Height - lowest);
            return true;
        }

        /// <summary>네모 안의 평균 높이. 이 높이로 고르면 깎는 흙과 돋우는 흙의 양이 같다. 높이를 모르는 곳이 있으면 false.</summary>
        public bool TryGetPadAverage(TerrainPad pad, out float average)
        {
            return TrySurveyPad(pad, out average, out _, out _);
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>네모 안을 약 1 m 간격으로 읽는다. 높이를 모르는 곳이 있으면 false.</summary>
        private bool TrySurveyPad(TerrainPad pad, out float average, out float lowest, out float highest)
        {
            average = 0f;
            lowest = float.MaxValue;
            highest = float.MinValue;
            int stepsX = Math.Max(1, (int)Math.Ceiling(pad.HalfX * 2f)), stepsY = Math.Max(1, (int)Math.Ceiling(pad.HalfY * 2f));

            double sum = 0.0;
            for (int j = 0; j <= stepsY; j++)
                for (int i = 0; i <= stepsX; i++)
                {
                    pad.ToWorld(i * 2f / stepsX - 1f, j * 2f / stepsY - 1f, out float x, out float y);
                    float? height = SampleHeight(x, y);
                    if (!height.HasValue) return false;

                    sum += height.Value;
                    lowest = Math.Min(lowest, height.Value);
                    highest = Math.Max(highest, height.Value);
                }
            average = (float)(sum / ((stepsX + 1) * (stepsY + 1)));
            return true;
        }

        /// <summary>한 존의 텍셀마다 터를 닦은 높이로 바꾸고 바뀐 만큼을 델타에 쌓는다.</summary>
        private void ApplyPadToZone(ZoneCachedTile tile, int zx, int zy, TerrainPad pad, IReadOnlyList<GroundRect> keeps)
        {
            float spacing = _worldZoneSize / (float)(EDIT_TILE_SIZE - 1);
            float originX = zx * _worldZoneSize, originY = zy * _worldZoneSize;
            float radius = pad.Radius;
            TexelRect area = new TexelRect(
                (int)Math.Floor((pad.X - radius - originX) / spacing),
                (int)Math.Floor((pad.Y - radius - originY) / spacing),
                (int)Math.Ceiling((pad.X + radius - originX) / spacing),
                (int)Math.Ceiling((pad.Y + radius - originY) / spacing)).Clamp(EDIT_TILE_SIZE);
            if (area.IsEmpty) return;

            bool isEdited = _editStore.TryGet(zx, zy, out ZoneEditData data);
            if (!isEdited && pad.Mode == PadMode.Restore) return;       // 고친 적이 없는 존

            float[] elev = tile.ElevCpuData;
            TexelRect changed = TexelRect.Empty;
            for (int y = area.MinY; y <= area.MaxY; y++)
                for (int x = area.MinX; x <= area.MaxX; x++)
                {
                    float worldX = originX + x * spacing, worldY = originY + y * spacing;
                    float distance = pad.GetDistance(worldX, worldY);
                    if (distance >= pad.Reach) continue;

                    int index = y * EDIT_TILE_SIZE + x;
                    float delta = data != null ? data.Delta[index] : 0f;
                    float current = elev[index], original = current - delta;
                    float change = pad.GetHeight(distance, current, original) - current;
                    if (change == 0f) continue;

                    change *= GetKeepWeight(keeps, worldX, worldY);
                    if (change == 0f) continue;

                    if (data == null) data = _editStore.GetOrCreate(zx, zy);
                    delta += change;
                    if (Math.Abs(delta) < DELTA_EPSILON) delta = 0f;
                    data.Delta[index] = delta;
                    elev[index] = original + delta;
                    ExpandHeightRange(tile, elev[index]);
                    changed = changed.Union(new TexelRect(x, y, x, y));
                }
            data?.MarkEdited(changed, EditTime);
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        /// <summary>땅을 바꿀 비율 (0 = 지켜야 할 자리, 1 = 마음대로).</summary>
        private static float GetKeepWeight(IReadOnlyList<GroundRect> keeps, float x, float y)
        {
            if (keeps == null) return 1f;

            float weight = 1f;
            for (int i = 0; i < keeps.Count && weight > 0f; i++)
            {
                GroundRect rect = keeps[i];
                float dx = x - rect.X, dy = y - rect.Y;
                float outX = Math.Max(Math.Abs(dx * rect.Cos + dy * rect.Sin) - rect.HalfX, 0f);
                float outY = Math.Max(Math.Abs(-dx * rect.Sin + dy * rect.Cos) - rect.HalfY, 0f);
                float t = Math.Min(Math.Max(((float)Math.Sqrt(outX * outX + outY * outY) - KEEP_MARGIN) / KEEP_FADE, 0f), 1f);
                weight = Math.Min(weight, t * t * (3f - 2f * t));
            }
            return weight;
        }
    }
}