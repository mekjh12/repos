using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Terrain.Edit;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// 존 지형 편집 (최소 버전): CPU 고도(ElevCpuData)를 고치고, 같은 변화량을 존별 델타(ZoneEditData)에 쌓는다.
    /// 바뀐 부분만 GPU 고도 텍스처에 올리고, 편집이 멈추면 .edit 파일로 저장한다 (EnqueueIdleEditSaves).
    /// 존이 로드될 때 델타(메모리 우선, 없으면 .edit 파일)를 원본에 더해 GPU 까지 반영한다 (ApplyEditsOnLoad).
    /// 편집으로 높이가 존의 범위를 벗어나면 AABB 를 넓힌다 (ExpandHeightRange). 줄이지는 않는다.
    /// 고친 값은 SampleHeight 로 바로 읽힌다 (캐릭터 발 높이, 충돌).
    /// GPU 업로드는 마우스를 누르는 동안 여러 번 파더라도 프레임당 존마다 한 번만 한다 (FlushEditUploads).
    ///
    /// 텍셀 위치 : 코너 정렬. 텍셀 i 의 월드 위치 = 존 원점 + i × 간격 (간격 = 존 크기 / 256).
    ///             텍셀 256 은 이웃 존의 텍셀 0 과 같은 점이라, 경계에 걸친 브러시는
    ///             닿는 존 모두에 월드 좌표 기준으로 적용한다.
    /// 메인 스레드 전용.
    /// </summary>
    public partial class ZoneStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────

        private const int EDIT_TILE_SIZE = 257;             // 존 한 변 텍셀 수 (= 고도 포맷 TileSize)
        private const string EDIT_ELEV_PACK_NAME = "near_elev.pack";    // 원본 고도 pack 파일 이름 (서명용)
        private const float EDIT_SAVE_DELAY = 2f;           // 마지막 편집 후 저장까지 기다리는 시간 (초)
        private const float EDIT_SETTLE_DELAY = 0.3f;       // 마지막 편집 후 오차 맵과 나무 높이를 다시 맞출 때까지 기다리는 시간 (초)

        // ── 멤버 ─────────────────────────────────────────────────────

        private readonly List<(int, int)> _editTouched = new List<(int, int)>(4);  // 브러시가 닿는 존 키 (재사용)
        private ZoneEditStore _editStore;                   // 존별 편집 델타 저장소 (첫 편집 때 만든다)
        private ZoneEditSaver _editSaver;                   // .edit 파일 백그라운드 저장기 (첫 편집 때 만든다)
        private ZoneEditFile.PackSignature _editPackSignature;  // 원본 고도 pack 서명 (저장 헤더 기록 · 읽을 때 비교)
        private readonly System.Diagnostics.Stopwatch _editClock
            = System.Diagnostics.Stopwatch.StartNew();      // 편집 시각 기준 시계 (초)

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>편집 시계의 현재 시각 (초). ZoneEditData.LastEditTime 과 같은 기준.</summary>
        public float EditTime => (float)_editClock.Elapsed.TotalSeconds;

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>
        /// 브러시를 적용한다.
        /// 닿는 존이 하나라도 편집할 수 없으면(_cache 에 없거나 CPU 고도 없음) 아무것도 바꾸지 않고 false.
        /// </summary>
        public bool ApplyBrush(float worldX, float worldY, TerrainBrush brush)
        {
            if (brush.Depth <= 0f) return false;
            if (!TryCollectEditableZones(worldX, worldY, brush.Radius)) return false;

            bool changed = false;

            foreach ((int zx, int zy) key in _editTouched)
            {
                if (ApplyBrushToZone(_cache[key], key.zx, key.zy, worldX, worldY, brush))
                    changed = true;
            }
            return changed;
        }

        /// <summary>
        /// 업로드와 저장 요청을 한다. 프레임에 한 번 부른다 (메인 스레드, GL 컨텍스트).
        /// </summary>
        public void UpdateEdits()
        {
            FlushEditUploads();     // 지형 편집분을 GPU 에 올린다
            SettleIdleEdits();      // 편집이 멈춘 존의 오차 맵을 다시 굽는다
            EnqueueIdleEditSaves(); // 편집이 멈춘 존을 파일에 저장 요청
        }

        /// <summary>존의 땅이 바뀌고 멈출 때마다 달라지는 값. 고친 적도 논밭도 없으면 0.</summary>
        public int GetEditVersion(int zx, int zy)
        {
            int edits = _editStore != null && _editStore.TryGet(zx, zy, out ZoneEditData data) ? data.Version : 0;
            int farm = TryGetZone((zx, zy), out ZoneCachedTile tile) && _farmStates.TryGetValue(tile, out ZoneFarmState state) ? state.GroundVersion : 0;
            return unchecked(edits + farm * 1000003);       // 논밭을 만들거나 지워 땅이 바뀌어도 달라진다 (ZoneStreamer.Farm.cs)
        }

        // ── 비공개 함수 ──────────────────────────────────────────────

        /// <summary>
        /// 편집이 멈춘 지 EDIT_SETTLE_DELAY 초가 지난 존의 오차 맵을 다시 굽고 버전을 올린다. 프레임에 한 번 부른다.
        /// 다시 굽지 않으면 원래 땅에 맞춘 테셀 수가 남아, 깎은 터의 모서리가 뭉개져 보인다.
        /// </summary>
        private void SettleIdleEdits()
        {
            if (_editStore == null) return;

            float now = EditTime;
            foreach (ZoneEditData data in _editStore.Entries)
            {
                if (!data.NeedsSettle || data.NeedsGpuFlush || now - data.LastEditTime < EDIT_SETTLE_DELAY) continue;

                if (_cache.TryGetValue(data.Key, out ZoneCachedTile tile)) RebuildErrorMap(tile);
                data.ClearSettle();
            }
        }

        /// <summary>
        /// 바뀐 범위를 GPU 고도 텍스처에 올린다. 프레임에 한 번 부른다 (메인 스레드, GL 컨텍스트).
        /// 텍스처가 아직 없는 존은 범위를 남겨 두고, 캐시에서 사라진 존은 범위를 버린다.
        /// </summary>
        private void FlushEditUploads()
        {
            if (_editStore == null) return;

            foreach (ZoneEditData data in _editStore.Entries)
            {
                // gpu플러시가 필요한 경우만 처리한다.
                if (!data.NeedsGpuFlush) continue;

                if (!_cache.TryGetValue(data.Key, out ZoneCachedTile tile))
                {
                    data.TakeGpuDirty();
                    continue;
                }
                if (tile.ElevTexId == 0) continue;

                TexelRect rect = data.TakeGpuDirty();
                UploadElevRect(tile, rect);
                UploadEditMaskRect(tile, data, rect);   // 흙색 마스크 (ZoneStreamer.EditMask.cs)

                // 법선은 모든 존의 고도를 올린 뒤에 패치한다 (ZoneStreamer.NormalPatch.cs)
                _normalJobs.Add(new NormalPatchJob { Zx = data.Zx, Zy = data.Zy, Tile = tile, Rect = rect });
            }

            FlushNormalPatches();
        }

        /// <summary>
        /// 마지막 편집 후 EDIT_SAVE_DELAY 초가 지난 존을 저장 요청한다. 프레임에 한 번 부른다.
        /// 델타 사본을 만들어 넘기므로 저장 중에도 계속 편집할 수 있다.
        /// </summary>
        private void EnqueueIdleEditSaves()
        {
            if (_editStore == null || _editSaver == null) return;

            float now = EditTime;
            foreach (ZoneEditData data in _editStore.Entries)
            {
                if (!data.NeedsSave || now - data.LastEditTime < EDIT_SAVE_DELAY) continue;

                _editSaver.Enqueue(data.Zx, data.Zy, data.TakeSaveSnapshot());
            }
        }

        /// <summary>
        /// 편집 저장소를 만든다 (생성자에서 한 번). 백그라운드 로드 스레드가 시작 전에 파일 목록을 물을 수 있어야 하므로
        /// 첫 편집을 기다리지 않는다. 원본 고도 pack 의 크기·수정시각을 서명으로 기록해 둔다.
        /// </summary>
        private void InitEditStore()
        {
            _editStore = new ZoneEditStore(EditFolder);
            _editPackSignature = ZoneEditFile.MakePackSignature(Path.Combine(_basePath, EDIT_ELEV_PACK_NAME));
        }

        /// <summary>저장소와 저장기를 준비한다 (이미 있으면 아무것도 하지 않는다). 첫 편집 때 부른다.</summary>
        private void EnsureEditSaver()
        {
            if (_editStore == null) InitEditStore();
            if (_editSaver == null) _editSaver = new ZoneEditSaver(_editStore.Folder, _editPackSignature);
        }

        /// <summary>
        /// 시작 때 .edit 파일이 있던 존의 델타를 파일에서 읽는다. 없거나 읽기에 실패하면 null.
        /// 원본 pack 서명이 달라졌으면 경고만 남기고 그대로 쓴다.
        /// 스레드 안전: 백그라운드 로드 스레드에서도 부른다 (저장소의 파일 목록은 시작 후 바뀌지 않는다).
        /// </summary>
        private float[] ReadEditDeltaFile(int zx, int zy)
        {
            if (_editStore == null || !_editStore.HasFileAtStartup(zx, zy)) return null;

            string path = ZoneEditFile.GetFilePath(_editStore.Folder, zx, zy);
            if (!ZoneEditFile.TryRead(path, zx, zy, out float[] delta, out ZoneEditFile.PackSignature signature))
                return null;

            if (signature.Size != _editPackSignature.Size || signature.LastWriteTicks != _editPackSignature.LastWriteTicks)
                Console.WriteLine($"[ZoneStreamer] 편집 파일의 원본 pack 서명이 다릅니다 (맵을 다시 구웠을 수 있음): zone=({zx},{zy})");

            return delta;
        }

        /// <summary>
        /// 막 캐시에 등록한 존에 편집을 반영한다. 메인 스레드 전용.
        /// 델타는 메모리 우선, 없으면 fileDelta(백그라운드에서 읽은 것), 그래도 없으면 파일에서 읽는다.
        /// CPU 고도에 델타를 더하고, 고도 텍스처와 흙색 마스크를 전체 업로드한다 (같은 프레임이라 원본이 보이지 않는다).
        /// </summary>
        private void ApplyEditsOnLoad(int zx, int zy, ZoneCachedTile tile, float[] fileDelta)
        {
            if (_editStore == null || tile.ElevCpuData == null
                || tile.ElevCpuData.Length != EDIT_TILE_SIZE * EDIT_TILE_SIZE) return;

            if (!_editStore.TryGet(zx, zy, out ZoneEditData data))
            {
                float[] delta = fileDelta ?? ReadEditDeltaFile(zx, zy);
                if (delta == null) return;

                data = _editStore.RegisterFromFile(zx, zy, delta);
            }
            TexelRect bounds = data.GetNonZeroBounds();
            if (bounds.IsEmpty) return;

            float[] elev = tile.ElevCpuData;
            float[] add = data.Delta;
            for (int i = 0; i < elev.Length; i++)
            {
                if (add[i] == 0f) continue;
                elev[i] += add[i];
                ExpandHeightRange(tile, elev[i]);       // HiZ 가 쓰는 높이 범위 (ZoneStreamer.cs)
            }

            data.TakeGpuDirty();                        // 이번에 올리므로 밀린 범위는 필요 없다
            UploadElevRect(tile, bounds);               // GPU 에는 pack 원본이 이미 올라가 있으니 편집된 범위만 올린다
            UploadEditMaskRect(tile, data, bounds);     // 마스크는 처음 만들 때 내부에서 전체를 채운다
            PatchNormal(zx, zy, tile, bounds);          // 편집 범위 법선 (ZoneStreamer.NormalPatch.cs)
            PatchNeighborStrips(zx, zy, bounds);        // 가장자리에 닿으면 로드된 이웃의 가장자리도
        }

        /// <summary>
        /// 브러시 원이 겹치는 존을 _editTouched 에 모은다.
        /// 하나라도 편집할 수 없으면 목록을 비우고 false.
        /// </summary>
        private bool TryCollectEditableZones(float worldX, float worldY, float radius)
        {
            _editTouched.Clear();
            if (radius <= 0f) return false;

            // 브러시 원이 닿는 존 범위 (월드 좌표 → 존 좌표)
            float size = _worldZoneSize;
            int minZx = (int)Math.Floor((worldX - radius) / size);
            int maxZx = (int)Math.Floor((worldX + radius) / size);
            int minZy = (int)Math.Floor((worldY - radius) / size);
            int maxZy = (int)Math.Floor((worldY + radius) / size);

            // 1m마다 리스트에 모든 (zx, zy) 를 넣는다. 브러시가 커서 존이 많으면 느려질 수 있다.
            for (int zy = minZy; zy <= maxZy; zy++)
            {
                for (int zx = minZx; zx <= maxZx; zx++)
                {
                    // 은퇴 중인 존(_retiring)은 곧 해제되므로 _cache 만 본다
                    if (!_cache.TryGetValue((zx, zy), out var tile)
                        || tile.ElevCpuData == null
                        || tile.ElevCpuData.Length != EDIT_TILE_SIZE * EDIT_TILE_SIZE)
                    {
                        _editTouched.Clear();
                        return false;
                    }
                    _editTouched.Add((zx, zy));
                }
            }
            return true;
        }

        /// <summary>
        /// 한 존에 브러시를 적용한다.
        /// 텍셀의 월드 위치로 중심까지의 거리를 구해 변화량을 ElevCpuData 에 더한다.
        /// 바뀐 텍셀이 하나라도 있으면 true.
        /// </summary>
        private bool ApplyBrushToZone(ZoneCachedTile tile, int zx, int zy,
            float worldX, float worldY, TerrainBrush brush)
        {
            float spacing = _worldZoneSize / (float)(EDIT_TILE_SIZE - 1);
            float originX = zx * _worldZoneSize;
            float originY = zy * _worldZoneSize;
            float radius = brush.Radius;

            // 브러시 원이 존 안에서 차지하는 텍셀 범위 (0~256 으로 자름)
            TexelRect area = new TexelRect(
                (int)Math.Floor((worldX - radius - originX) / spacing),
                (int)Math.Floor((worldY - radius - originY) / spacing),
                (int)Math.Ceiling((worldX + radius - originX) / spacing),
                (int)Math.Ceiling((worldY + radius - originY) / spacing)).Clamp(EDIT_TILE_SIZE);
            if (area.IsEmpty) return false;

            float[] elev = tile.ElevCpuData;
            float radiusSq = radius * radius;
            ZoneEditData data = null;                       // 첫 변화가 있을 때 만든다

            // 브러시가 닿는 텍셀에 변화량을 더한다. 변화량이 0이면 델타에 기록하지 않는다.
            for (int y = area.MinY; y <= area.MaxY; y++)
            {
                float dy = originY + y * spacing - worldY;

                for (int x = area.MinX; x <= area.MaxX; x++)
                {
                    float dx = originX + x * spacing - worldX;
                    float distSq = dx * dx + dy * dy;
                    if (distSq >= radiusSq) continue;

                    float change = brush.GetHeightChange((float)Math.Sqrt(distSq));
                    if (change == 0f) continue;

                    if (data == null)
                    {
                        EnsureEditSaver();
                        data = _editStore.GetOrCreate(zx, zy);
                    }

                    int index = y * EDIT_TILE_SIZE + x;
                    elev[index] += change;
                    ExpandHeightRange(tile, elev[index]);
                    data.Delta[index] += change;
                }
            }

            if (data == null) return false;

            data.MarkEdited(area, EditTime);
            return true;
        }

        /// <summary>
        /// CPU 고도 배열의 사각형 한 부분만 고도 텍스처에 올린다.
        /// 배열 한 줄이 257 이므로 UNPACK_ROW_LENGTH 로 줄 간격을 알려 주고, SKIP 으로 시작 위치를 옮긴다.
        /// </summary>
        private void UploadElevRect(ZoneCachedTile tile, TexelRect rect)
        {
            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 1);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ROW_LENGTH, EDIT_TILE_SIZE);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_PIXELS, rect.MinX);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_ROWS, rect.MinY);

            Gl.BindTexture(TextureTarget.Texture2d, tile.ElevTexId);
            GCHandle pin = GCHandle.Alloc(tile.ElevCpuData, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                    rect.MinX, rect.MinY, rect.Width, rect.Height,
                    PixelFormat.Red, PixelType.Float, pin.AddrOfPinnedObject());
            }
            finally { pin.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            // 다른 업로드가 이어받지 않도록 원래 값으로 되돌린다
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ROW_LENGTH, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_PIXELS, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_ROWS, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 4);
        }

        /// <summary>
        /// 종료 시: 저장하지 않은 편집을 모두 요청하고, 다 쓸 때까지 기다린 뒤 저장기를 멈춘다.
        /// ZoneStreamer.Dispose 에서 부른다.
        /// </summary>
        protected void DisposeEditSaver()
        {
            if (_editStore == null || _editSaver == null) return;

            foreach (ZoneEditData data in _editStore.Entries)
            {
                if (data.NeedsSave)
                    _editSaver.Enqueue(data.Zx, data.Zy, data.TakeSaveSnapshot());
            }

            _editSaver.Dispose();
            _editSaver = null;
        }
    }
}