using Common;
using OpenGL;
using System.Collections.Generic;
using Terrain.Edit;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// 지형 편집 후 존 법선 갱신 (GPU 컴퓨트 패치).
    /// <para>
    /// 법선은 고도에서 나오는 파생값이라 저장하지 않는다.
    /// 고도가 바뀐 사각형(실시간 편집) 또는 델타의 0 이 아닌 범위(존 로드)를
    /// 1텍셀 넓혀서 <see cref="ZoneNormalPatchShader"/> 로 다시 계산한다.
    /// </para>
    /// <para>
    /// 가장자리 텍셀은 이웃 존 고도를 읽어야 정확하므로,
    /// 사각형이 존 가장자리 1텍셀 안쪽까지 닿으면 이웃 존의 맞닿은 가장자리도 함께 패치한다.
    /// 이웃이 나중에 로드되면 맞닿은 가장자리만 다시 패치한다.
    /// 대각선 방향 이웃 존의 코너 1텍셀은 처리하지 않는다 (필요하면 나중에 추가).
    /// </para>
    /// <para>
    /// 한 프레임에 여러 존이 바뀌면 고도 업로드를 모두 끝낸 뒤에 패치해야 한다
    /// (이웃 존의 고도가 아직 낡은 채로 읽히지 않도록). 그래서 실시간 편집은
    /// _normalJobs 에 모아 두었다가 FlushNormalPatches 로 한꺼번에 처리한다.
    /// </para>
    /// 메인 스레드 전용. 항상 고도 업로드 뒤에 부른다.
    /// </summary>
    public partial class ZoneStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int NORMAL_PATCH_HALO = 1;            // 법선 재계산 범위를 넓히는 텍셀 수 (중앙차분이 이웃 1칸을 읽는다)

        // ── 구조체 ───────────────────────────────────────────────────
        /// <summary>한 프레임 안에서 모아 두는 법선 패치 작업 하나.</summary>
        private struct NormalPatchJob
        {
            public int Zx;                  // 존 X
            public int Zy;                  // 존 Y
            public ZoneCachedTile Tile;     // 패치할 존
            public TexelRect Rect;          // 고도가 바뀐 사각형 (넓히기 전)
        }

        // ── 멤버 ─────────────────────────────────────────────────────
        private ZoneNormalPatchShader _normalPatchShader;   // 법선 패치 컴퓨트 셰이더 (생성자에서 만든다)
        private readonly List<NormalPatchJob> _normalJobs
            = new List<NormalPatchJob>(8);                  // 이번 프레임 법선 패치 작업 (재사용)

        // ── 비공개 함수 ──────────────────────────────────────────────
        /// <summary>법선 패치 셰이더를 만든다 (생성자에서 한 번).</summary>
        private void InitNormalPatch()
        {
            _normalPatchShader = new ZoneNormalPatchShader(StrRes.PROJECT_PATH);
        }

        /// <summary>
        /// 모아 둔 법선 패치 작업을 처리한다. 고도 업로드를 모두 끝낸 뒤 프레임에 한 번 부른다.
        /// 존마다 자기 사각형과 이웃 가장자리를 패치한다.
        /// </summary>
        private void FlushNormalPatches()
        {
            for (int i = 0; i < _normalJobs.Count; i++)
            {
                NormalPatchJob job = _normalJobs[i];
                PatchNormal(job.Zx, job.Zy, job.Tile, job.Rect);
                PatchNeighborStrips(job.Zx, job.Zy, job.Rect);
            }
            _normalJobs.Clear();
        }

        /// <summary>
        /// 존 하나의 사각형 법선을 다시 계산한다.
        /// 사각형을 1텍셀 넓혀 존 범위로 자르고, 이웃 고도 핸들을 모아 셰이더를 실행한다.
        /// 법선 텍스처가 없는 존(NormalTexId == 0)은 건너뛴다.
        /// </summary>
        /// <param name="rect">고도가 바뀐 사각형 (넓히기 전)</param>
        private void PatchNormal(int zx, int zy, ZoneCachedTile tile, TexelRect rect)
        {
            if (_normalPatchShader == null || tile == null) return;
            if (tile.NormalTexId == 0 || tile.ElevHandle == 0) return;

            TexelRect area = rect.Expand(NORMAL_PATCH_HALO).Clamp(EDIT_TILE_SIZE);
            if (area.IsEmpty) return;

            ZoneNeighborHandles neighbors = GetNeighborHandles(zx, zy);
            _normalPatchShader.Patch(tile.ElevHandle, neighbors, tile.NormalTexId, area);
        }

        /// <summary>존이 로드돼 있으면 PatchNormal 을 부른다. 없으면 아무것도 하지 않는다.</summary>
        private void PatchNormalIfLoaded(int zx, int zy, TexelRect rect)
        {
            if (TryGetZone((zx, zy), out ZoneCachedTile tile))
                PatchNormal(zx, zy, tile, rect);
        }

        /// <summary>
        /// 고도가 바뀐 사각형이 존 가장자리 1텍셀 안쪽까지 닿으면
        /// 이웃 존의 맞닿은 가장자리(공유 줄과 그 안쪽 한 줄)를 패치한다.
        /// 이웃의 공유 줄(예: 왼쪽 존의 256번 열)을 "바뀐 줄"로 보고 PatchNormal 이 1텍셀 넓히게 한다.
        /// 이웃이 로드돼 있지 않으면 건너뛴다 (이웃이 나중에 로드될 때 PatchSharedEdgesOnLoad 가 처리).
        /// </summary>
        /// <param name="rect">고도가 바뀐 사각형 (넓히기 전)</param>
        private void PatchNeighborStrips(int zx, int zy, TexelRect rect)
        {
            if (rect.IsEmpty) return;
            int last = EDIT_TILE_SIZE - 1;

            if (rect.MinX <= NORMAL_PATCH_HALO)         // 왼쪽 가장자리 → 왼쪽 존의 오른쪽 끝 열
                PatchNormalIfLoaded(zx - 1, zy, new TexelRect(last, rect.MinY, last, rect.MaxY));

            if (rect.MaxX >= last - NORMAL_PATCH_HALO)  // 오른쪽 가장자리 → 오른쪽 존의 왼쪽 끝 열
                PatchNormalIfLoaded(zx + 1, zy, new TexelRect(0, rect.MinY, 0, rect.MaxY));

            if (rect.MinY <= NORMAL_PATCH_HALO)         // 아래 가장자리 → 아래 존의 위쪽 끝 행
                PatchNormalIfLoaded(zx, zy - 1, new TexelRect(rect.MinX, last, rect.MaxX, last));

            if (rect.MaxY >= last - NORMAL_PATCH_HALO)  // 위 가장자리 → 위 존의 아래쪽 끝 행
                PatchNormalIfLoaded(zx, zy + 1, new TexelRect(rect.MinX, 0, rect.MaxX, 0));
        }

        /// <summary>
        /// 방금 로드된 존과 이미 로드된 이웃 사이의 공유 가장자리를 다시 패치한다.
        /// 이웃의 편집(델타)이 맞닿은 가장자리 1텍셀 안쪽에 닿는 경우에만 한다.
        /// (이 존 자신의 편집이 이웃에 미치는 영향은 ApplyEditsOnLoad 가 PatchNeighborStrips 로 처리한다.)
        /// 존 캐시 등록과 ApplyEditsOnLoad 가 끝난 직후에 부른다.
        /// </summary>
        private void PatchSharedEdgesOnLoad(int zx, int zy, ZoneCachedTile tile)
        {
            if (_editStore == null) return;
            int last = EDIT_TILE_SIZE - 1;

            // 오른쪽 이웃의 왼쪽 가장자리 편집 → 이 존의 오른쪽 끝 열
            if (_editStore.TryGet(zx + 1, zy, out ZoneEditData right) && TryGetZone((zx + 1, zy), out _))
            {
                TexelRect b = right.GetNonZeroBounds();
                if (!b.IsEmpty && b.MinX <= NORMAL_PATCH_HALO)
                    PatchNormal(zx, zy, tile, new TexelRect(last, b.MinY, last, b.MaxY));
            }

            // 왼쪽 이웃의 오른쪽 가장자리 편집 → 이 존의 왼쪽 끝 열
            if (_editStore.TryGet(zx - 1, zy, out ZoneEditData left) && TryGetZone((zx - 1, zy), out _))
            {
                TexelRect b = left.GetNonZeroBounds();
                if (!b.IsEmpty && b.MaxX >= last - NORMAL_PATCH_HALO)
                    PatchNormal(zx, zy, tile, new TexelRect(0, b.MinY, 0, b.MaxY));
            }

            // 위 이웃의 아래 가장자리 편집 → 이 존의 위쪽 끝 행
            if (_editStore.TryGet(zx, zy + 1, out ZoneEditData up) && TryGetZone((zx, zy + 1), out _))
            {
                TexelRect b = up.GetNonZeroBounds();
                if (!b.IsEmpty && b.MinY <= NORMAL_PATCH_HALO)
                    PatchNormal(zx, zy, tile, new TexelRect(b.MinX, last, b.MaxX, last));
            }

            // 아래 이웃의 위 가장자리 편집 → 이 존의 아래쪽 끝 행
            if (_editStore.TryGet(zx, zy - 1, out ZoneEditData down) && TryGetZone((zx, zy - 1), out _))
            {
                TexelRect b = down.GetNonZeroBounds();
                if (!b.IsEmpty && b.MaxY >= last - NORMAL_PATCH_HALO)
                    PatchNormal(zx, zy, tile, new TexelRect(b.MinX, 0, b.MaxX, 0));
            }
        }

        /// <summary>로드돼 있는 이웃 4개의 고도 핸들을 모은다. 없는 방향은 0.</summary>
        private ZoneNeighborHandles GetNeighborHandles(int zx, int zy)
        {
            ZoneNeighborHandles handles = default(ZoneNeighborHandles);

            if (TryGetZone((zx - 1, zy), out ZoneCachedTile tile)) handles.Left = tile.ElevHandle;
            if (TryGetZone((zx + 1, zy), out tile)) handles.Right = tile.ElevHandle;
            if (TryGetZone((zx, zy - 1), out tile)) handles.Down = tile.ElevHandle;
            if (TryGetZone((zx, zy + 1), out tile)) handles.Up = tile.ElevHandle;

            return handles;
        }

        /// <summary>법선 패치 셰이더를 해제한다 (Dispose 에서 호출).</summary>
        private void DisposeNormalPatch()
        {
            _normalJobs.Clear();
            _normalPatchShader?.Dispose();
            _normalPatchShader = null;
        }
    }
}